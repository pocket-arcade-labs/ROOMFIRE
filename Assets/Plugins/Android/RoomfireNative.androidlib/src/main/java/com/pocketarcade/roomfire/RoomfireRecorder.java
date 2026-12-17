package com.pocketarcade.roomfire;

import android.media.Image;
import android.media.MediaCodec;
import android.media.MediaCodecInfo;
import android.media.MediaCodecList;
import android.media.MediaFormat;
import android.media.MediaMuxer;
import android.util.Log;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.TimeUnit;

/**
 * ROOMFIRE native clip encoder (Android): NV12 frames + float PCM -> H.264/HEVC + AAC in an .mp4.
 * Called from C# through raw JNI. push* copy the caller's direct buffers into pooled arrays and
 * return; a single worker thread feeds MediaCodec and MediaMuxer. Frames are dropped (never
 * queued without bound) when the encoder falls behind, so gameplay never waits on it.
 */
public final class RoomfireRecorder {
    private static final String TAG = "ROOMFIRE";
    private static final int IDLE = 0, RECORDING = 1, FINISHING = 2, DONE = 3, FAILED = -1;
    private static final int POOL = 4;
    private static final long TIMEOUT_US = 5_000;

    private static volatile int state = IDLE;
    private static Worker worker;

    private RoomfireRecorder() {}

    public static boolean hevcSupported() {
        for (MediaCodecInfo info : new MediaCodecList(MediaCodecList.REGULAR_CODECS).getCodecInfos()) {
            if (!info.isEncoder() || !info.isHardwareAccelerated()) continue;
            for (String t : info.getSupportedTypes())
                if (t.equalsIgnoreCase(MediaFormat.MIMETYPE_VIDEO_HEVC)) return true;
        }
        return false;
    }

    public static synchronized boolean begin(String path, int w, int h, int fps, int bitrate, boolean hevc,
                                             int sampleRate, int channels, int audioBitrate) {
        if (state == RECORDING || state == FINISHING) return false;
        try {
            worker = new Worker(path, w, h, fps, bitrate, hevc && hevcSupported(), sampleRate, channels, audioBitrate);
            state = RECORDING;
            worker.start();
            return true;
        } catch (Exception e) {
            Log.e(TAG, "recorder begin failed", e);
            state = FAILED;
            return false;
        }
    }

    public static void pushVideo(ByteBuffer nv12, int length, long ptsMicros) {
        Worker wk = worker;
        if (state != RECORDING || wk == null) return;
        Frame f = wk.freeFrames.poll();
        if (f == null) return; // encoder behind: drop
        nv12.position(0);
        nv12.get(f.data, 0, Math.min(length, f.data.length));
        f.pts = ptsMicros;
        wk.frames.offer(f);
    }

    public static void pushAudio(ByteBuffer samples, int count) {
        Worker wk = worker;
        if (state != RECORDING || wk == null || wk.audioCodec == null) return;
        Chunk c = wk.freeChunks.poll();
        if (c == null) return;
        FloatBuffer fb = samples.order(ByteOrder.nativeOrder()).asFloatBuffer();
        int n = Math.min(count, c.pcm.length);
        for (int i = 0; i < n; i++) {
            float v = fb.get(i);
            v = v > 1f ? 1f : (v < -1f ? -1f : v);
            c.pcm[i] = (short) (v * 32767f);
        }
        c.count = n;
        wk.chunks.offer(c);
    }

    public static void end() {
        if (state != RECORDING) return;
        state = FINISHING;
        Worker wk = worker;
        if (wk != null) wk.interrupt();
    }

    public static int state() {
        return state;
    }

    private static final class Frame {
        final byte[] data;
        long pts;
        Frame(int size) { data = new byte[size]; }
    }

    private static final class Chunk {
        final short[] pcm;
        int count;
        Chunk(int size) { pcm = new short[size]; }
    }

    private static final class Worker extends Thread {
        final ArrayBlockingQueue<Frame> frames = new ArrayBlockingQueue<>(POOL);
        final ArrayBlockingQueue<Frame> freeFrames = new ArrayBlockingQueue<>(POOL);
        final ArrayBlockingQueue<Chunk> chunks = new ArrayBlockingQueue<>(64);
        final ArrayBlockingQueue<Chunk> freeChunks = new ArrayBlockingQueue<>(64);
        final int w, h, sampleRate, channels;
        final MediaCodec videoCodec;
        final MediaCodec audioCodec;
        final MediaMuxer muxer;
        final MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
        int videoTrack = -1, audioTrack = -1;
        boolean muxing;
        boolean videoKeySeen;
        long audioFrames;
        long lastVideoPts = -1;

        Worker(String path, int w, int h, int fps, int bitrate, boolean hevc,
               int sampleRate, int channels, int audioBitrate) throws Exception {
            super("RoomfireRecorder");
            this.w = w; this.h = h; this.sampleRate = sampleRate; this.channels = channels;
            for (int i = 0; i < POOL; i++) freeFrames.add(new Frame(w * h * 3 / 2));
            for (int i = 0; i < 64; i++) freeChunks.add(new Chunk(Math.max(1, sampleRate * Math.max(1, channels) / 2)));

            String mime = hevc ? MediaFormat.MIMETYPE_VIDEO_HEVC : MediaFormat.MIMETYPE_VIDEO_AVC;
            MediaFormat vf = MediaFormat.createVideoFormat(mime, w, h);
            vf.setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible);
            vf.setInteger(MediaFormat.KEY_BIT_RATE, bitrate);
            vf.setInteger(MediaFormat.KEY_FRAME_RATE, fps);
            vf.setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 1);
            vf.setInteger(MediaFormat.KEY_COLOR_STANDARD, MediaFormat.COLOR_STANDARD_BT709);
            vf.setInteger(MediaFormat.KEY_COLOR_RANGE, MediaFormat.COLOR_RANGE_LIMITED);
            vf.setInteger(MediaFormat.KEY_COLOR_TRANSFER, MediaFormat.COLOR_TRANSFER_SDR_VIDEO);
            videoCodec = MediaCodec.createEncoderByType(mime);
            videoCodec.configure(vf, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE);

            if (sampleRate > 0 && channels > 0) {
                MediaFormat af = MediaFormat.createAudioFormat(MediaFormat.MIMETYPE_AUDIO_AAC, sampleRate, channels);
                af.setInteger(MediaFormat.KEY_AAC_PROFILE, MediaCodecInfo.CodecProfileLevel.AACObjectLC);
                af.setInteger(MediaFormat.KEY_BIT_RATE, audioBitrate);
                af.setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, sampleRate * channels);
                audioCodec = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_AUDIO_AAC);
                audioCodec.configure(af, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE);
            } else {
                audioCodec = null;
            }
            muxer = new MediaMuxer(path, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
            videoCodec.start();
            if (audioCodec != null) audioCodec.start();
        }

        @Override
        public void run() {
            boolean ok = false;
            try {
                while (state == RECORDING || !frames.isEmpty() || !chunks.isEmpty()) {
                    Frame f;
                    try {
                        f = frames.poll(10, TimeUnit.MILLISECONDS);
                    } catch (InterruptedException e) {
                        f = frames.poll();
                    }
                    if (f != null) {
                        encodeFrame(f);
                        freeFrames.offer(f);
                    }
                    Chunk c;
                    while ((c = chunks.poll()) != null) {
                        encodeAudio(c);
                        freeChunks.offer(c);
                    }
                    drain(videoCodec, false, true);
                    if (audioCodec != null) drain(audioCodec, false, false);
                }
                signalEnd();
                ok = muxing;
            } catch (Exception e) {
                Log.e(TAG, "recorder failed", e);
            } finally {
                release(ok);
            }
        }

        private void encodeFrame(Frame f) {
            if (f.pts <= lastVideoPts) return;
            int index = videoCodec.dequeueInputBuffer(TIMEOUT_US);
            if (index < 0) return; // drop
            Image img = videoCodec.getInputImage(index);
            if (img == null) {
                videoCodec.queueInputBuffer(index, 0, 0, f.pts, 0);
                return;
            }
            Image.Plane[] p = img.getPlanes();
            ByteBuffer y = p[0].getBuffer();
            int yRow = p[0].getRowStride();
            for (int r = 0; r < h; r++) {
                y.position(r * yRow);
                y.put(f.data, r * w, w);
            }
            ByteBuffer u = p[1].getBuffer(), v = p[2].getBuffer();
            int uRow = p[1].getRowStride(), vRow = p[2].getRowStride();
            int uPix = p[1].getPixelStride(), vPix = p[2].getPixelStride();
            int base = w * h;
            for (int r = 0; r < h / 2; r++) {
                int src = base + r * w;
                for (int c = 0; c < w / 2; c++) {
                    u.put(r * uRow + c * uPix, f.data[src + 2 * c]);
                    v.put(r * vRow + c * vPix, f.data[src + 2 * c + 1]);
                }
            }
            videoCodec.queueInputBuffer(index, 0, w * h * 3 / 2, f.pts, 0);
            lastVideoPts = f.pts;
        }

        private void encodeAudio(Chunk c) {
            int offset = 0;
            while (offset < c.count) {
                int index = audioCodec.dequeueInputBuffer(TIMEOUT_US);
                if (index < 0) return;
                ByteBuffer in = audioCodec.getInputBuffer(index);
                in.clear();
                in.order(ByteOrder.nativeOrder());
                int n = Math.min(c.count - offset, in.remaining() / 2);
                n -= n % channels;
                if (n <= 0) { audioCodec.queueInputBuffer(index, 0, 0, 0, 0); return; }
                in.asShortBuffer().put(c.pcm, offset, n);
                long pts = audioFrames * 1_000_000L / sampleRate;
                audioFrames += n / channels;
                audioCodec.queueInputBuffer(index, 0, n * 2, pts, 0);
                offset += n;
            }
        }

        private void signalEnd() {
            int vi = videoCodec.dequeueInputBuffer(100_000);
            if (vi >= 0) videoCodec.queueInputBuffer(vi, 0, 0, Math.max(0, lastVideoPts + 1), MediaCodec.BUFFER_FLAG_END_OF_STREAM);
            if (audioCodec != null) {
                int ai = audioCodec.dequeueInputBuffer(100_000);
                if (ai >= 0) audioCodec.queueInputBuffer(ai, 0, 0, audioFrames * 1_000_000L / sampleRate, MediaCodec.BUFFER_FLAG_END_OF_STREAM);
            }
            long deadline = System.currentTimeMillis() + 3000;
            boolean vDone = false, aDone = audioCodec == null;
            while ((!vDone || !aDone) && System.currentTimeMillis() < deadline) {
                if (!vDone) vDone = drain(videoCodec, true, true);
                if (!aDone) aDone = drain(audioCodec, true, false);
            }
        }

        /** Returns true once end-of-stream has come out of this codec. */
        private boolean drain(MediaCodec codec, boolean ending, boolean isVideo) {
            while (true) {
                int index = codec.dequeueOutputBuffer(info, ending ? TIMEOUT_US : 0);
                if (index == MediaCodec.INFO_TRY_AGAIN_LATER) return false;
                if (index == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    if (isVideo) videoTrack = muxer.addTrack(codec.getOutputFormat());
                    else audioTrack = muxer.addTrack(codec.getOutputFormat());
                    if (!muxing && videoTrack >= 0 && (audioCodec == null || audioTrack >= 0)) {
                        muxer.start();
                        muxing = true;
                        android.os.Bundle sync = new android.os.Bundle();
                        sync.putInt(MediaCodec.PARAMETER_KEY_REQUEST_SYNC_FRAME, 0);
                        videoCodec.setParameters(sync);
                    }
                    continue;
                }
                if (index < 0) continue;
                ByteBuffer out = codec.getOutputBuffer(index);
                boolean config = (info.flags & MediaCodec.BUFFER_FLAG_CODEC_CONFIG) != 0;
                if (isVideo && muxing && !videoKeySeen && (info.flags & MediaCodec.BUFFER_FLAG_KEY_FRAME) != 0)
                    videoKeySeen = true;
                boolean usable = !isVideo || videoKeySeen;
                if (muxing && usable && !config && info.size > 0 && out != null) {
                    out.position(info.offset);
                    out.limit(info.offset + info.size);
                    muxer.writeSampleData(isVideo ? videoTrack : audioTrack, out, info);
                }
                // Samples produced before the muxer starts (waiting for the other track), and video
                // before the first key frame, are dropped: at most a few frames at the start.
                codec.releaseOutputBuffer(index, false);
                if ((info.flags & MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) return true;
            }
        }

        private void release(boolean ok) {
            try { videoCodec.stop(); } catch (Exception ignored) {}
            videoCodec.release();
            if (audioCodec != null) {
                try { audioCodec.stop(); } catch (Exception ignored) {}
                audioCodec.release();
            }
            try {
                if (muxing) muxer.stop();
            } catch (Exception e) {
                Log.e(TAG, "muxer stop failed", e);
                ok = false;
            }
            muxer.release();
            state = ok ? DONE : FAILED;
        }
    }
}
