package com.pocketarcade.roomfire;

import android.media.Image;
import android.media.MediaCodec;
import android.media.MediaCodecInfo;
import android.media.MediaCodecList;
import android.media.MediaExtractor;
import android.media.MediaFormat;
import android.media.MediaMuxer;
import android.util.Log;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.util.ArrayDeque;
import java.util.Locale;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.TimeUnit;

/**
 * ROOMFIRE native clip encoder (Android): NV12 frames + float PCM -> H.264/HEVC + AAC in .mp4 files.
 *
 * Modes (same contract as the iOS encoder):
 *  - single file: segmentSeconds == 0, path is the output file.
 *  - segmented:   segmentSeconds > 0, path is a prefix; files are prefix_00000.mp4, ... A new file starts at
 *                 the first key frame after the current one reaches segmentSeconds (key frames every second).
 *  - offline:     realtime == false; callers poll canAcceptVideo() instead of having frames dropped.
 * Timestamps are microseconds on the recording clock. push* copy the caller's direct buffers into pooled
 * arrays and return; one worker thread feeds the codecs and muxers.
 */
public final class RoomfireRecorder {
    private static final String TAG = "ROOMFIRE";
    private static final int IDLE = 0, RECORDING = 1, FINISHING = 2, DONE = 3, FAILED = -1;
    private static final int POOL = 4;
    private static final int MAX_TRACKS = 2;
    private static final int MAX_SEGMENTS = 1024;
    private static final long TIMEOUT_US = 5_000;

    private static volatile int state = IDLE;
    private static volatile int concatState = IDLE;
    private static Worker worker;
    private static final long[] segStart = new long[MAX_SEGMENTS];
    private static final long[] segEnd = new long[MAX_SEGMENTS];
    private static volatile int segCount;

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
                                             int sampleRate, int channels, int audioBitrate,
                                             int audioTracks, float segmentSeconds, boolean realtime) {
        if (state == RECORDING || state == FINISHING) return false;
        try {
            segCount = 0;
            int tracks = (sampleRate > 0 && channels > 0) ? Math.max(0, Math.min(audioTracks, MAX_TRACKS)) : 0;
            worker = new Worker(path, w, h, fps, bitrate, hevc && hevcSupported(), sampleRate, channels, audioBitrate,
                    tracks, segmentSeconds, realtime);
            state = RECORDING;
            worker.start();
            return true;
        } catch (Exception e) {
            Log.e(TAG, "recorder begin failed", e);
            state = FAILED;
            return false;
        }
    }

    public static boolean canAcceptVideo() {
        Worker wk = worker;
        return state == RECORDING && wk != null && !wk.freeFrames.isEmpty();
    }

    public static void pushVideo(ByteBuffer nv12, int length, long ptsMicros) {
        Worker wk = worker;
        if (state != RECORDING || wk == null) return;
        Frame f = wk.freeFrames.poll();
        if (f == null) return; // encoder behind: drop (offline callers check canAcceptVideo first)
        nv12.position(0);
        nv12.get(f.data, 0, Math.min(length, f.data.length));
        f.pts = ptsMicros;
        wk.frames.offer(f);
    }

    public static void pushAudio(int track, ByteBuffer samples, int count) {
        Worker wk = worker;
        if (state != RECORDING || wk == null || track < 0 || track >= wk.audioCodecs.length) return;
        Chunk c = wk.freeChunks.poll();
        if (c == null) { // the encoder is far behind: lost, and the next one says so
            wk.lost[track] += count / wk.channels;
            return;
        }
        c.lostBefore = wk.lost[track];
        wk.lost[track] = 0;
        FloatBuffer fb = samples.order(ByteOrder.nativeOrder()).asFloatBuffer();
        int n = Math.min(count, c.pcm.length);
        for (int i = 0; i < n; i++) {
            float v = fb.get(i);
            v = v > 1f ? 1f : (v < -1f ? -1f : v);
            c.pcm[i] = (short) (v * 32767f);
        }
        c.count = n;
        c.track = track;
        wk.chunks.offer(c);
    }

    public static void end() {
        if (state != RECORDING) return;
        state = FINISHING;
        Worker wk = worker;
        if (wk != null) wk.interrupt();
    }

    public static int state() { return state; }
    public static int segmentCount() { return segCount; }
    public static long segmentStart(int i) { return i >= 0 && i < segCount ? segStart[i] : -1; }
    public static long segmentEnd(int i) { return i >= 0 && i < segCount ? segEnd[i] : -1; }

    // ---- Lossless concatenation of segment files (creator mode).
    public static int concatState() { return concatState; }

    public static void concat(final String newlineSeparatedPaths, final String outPath) {
        concatState = RECORDING;
        new Thread(() -> {
            MediaMuxer muxer = null;
            try {
                String[] paths = newlineSeparatedPaths.split("\n");
                muxer = new MediaMuxer(outPath, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
                int[] outTracks = null;
                ByteBuffer buf = ByteBuffer.allocate(4 << 20);
                MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
                long offset = 0;
                for (String p : paths) {
                    if (p.isEmpty()) continue;
                    MediaExtractor ex = new MediaExtractor();
                    ex.setDataSource(p);
                    int n = ex.getTrackCount();
                    if (outTracks == null) {
                        outTracks = new int[n];
                        for (int t = 0; t < n; t++) outTracks[t] = muxer.addTrack(ex.getTrackFormat(t));
                        muxer.start();
                    }
                    long first = Long.MAX_VALUE, last = 0;
                    for (int t = 0; t < Math.min(n, outTracks.length); t++) ex.selectTrack(t);
                    while (true) {
                        int size = ex.readSampleData(buf, 0);
                        if (size < 0) break;
                        int t = ex.getSampleTrackIndex();
                        long pts = ex.getSampleTime();
                        if (first == Long.MAX_VALUE) first = pts;
                        info.set(0, size, offset + (pts - first), ex.getSampleFlags() & MediaCodec.BUFFER_FLAG_KEY_FRAME);
                        if (t < outTracks.length) muxer.writeSampleData(outTracks[t], buf, info);
                        last = Math.max(last, pts);
                        ex.advance();
                    }
                    ex.release();
                    if (first != Long.MAX_VALUE) offset += (last - first) + 33_333;
                }
                if (outTracks != null) muxer.stop();
                concatState = DONE;
            } catch (Exception e) {
                Log.e(TAG, "concat failed", e);
                concatState = FAILED;
            } finally {
                if (muxer != null) muxer.release();
            }
        }, "RoomfireConcat").start();
    }

    private static final class Frame {
        final byte[] data;
        long pts;
        Frame(int size) { data = new byte[size]; }
    }

    private static final class Chunk {
        final short[] pcm;
        int count;
        int track;
        int lostBefore; // samples of each channel that came before it and were lost
        Chunk(int size) { pcm = new short[size]; }
    }

    /** A piece of finished sound. */
    private static final class Packet {
        final int track;
        final ByteBuffer data;
        final MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
        Packet(int track, ByteBuffer data, MediaCodec.BufferInfo from) {
            this.track = track;
            this.data = ByteBuffer.allocateDirect(from.size).put(data);
            info.set(0, from.size, from.presentationTimeUs, from.flags);
        }
    }

    private static final class Worker extends Thread {
        final ArrayBlockingQueue<Frame> frames = new ArrayBlockingQueue<>(POOL);
        final ArrayBlockingQueue<Frame> freeFrames = new ArrayBlockingQueue<>(POOL);
        final ArrayBlockingQueue<Chunk> chunks = new ArrayBlockingQueue<>(96);
        final ArrayBlockingQueue<Chunk> freeChunks = new ArrayBlockingQueue<>(96);
        final String path;
        final int w, h, sampleRate, channels;
        final boolean realtime;
        final long segmentUs;
        final MediaCodec videoCodec;
        final MediaCodec[] audioCodecs;
        final long[] audioFrames; // so many samples of each channel came before: where the next one belongs in the video
        final int[] lost = new int[MAX_TRACKS]; // on the game's thread alone
        final MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
        MediaFormat videoFormat;
        final MediaFormat[] audioFormats;
        MediaMuxer muxer;
        int videoTrack = -1;
        final int[] audioTrack;
        /**
         * What the sound's encoder finished before the first picture was in the file: a slow phone's video encoder can
         * take seconds for that one, and a recording would be silent for as long. At most some twenty seconds of it.
         */
        final ArrayDeque<Packet> early = new ArrayDeque<>();
        boolean muxing;
        boolean videoKeySeen;
        long lastVideoPts = -1;
        long lastWrittenVideoPts = -1;

        Worker(String path, int w, int h, int fps, int bitrate, boolean hevc, int sampleRate, int channels,
               int audioBitrate, int tracks, float segmentSeconds, boolean realtime) throws Exception {
            super("RoomfireRecorder");
            this.path = path;
            this.w = w; this.h = h; this.sampleRate = sampleRate; this.channels = channels;
            this.realtime = realtime;
            this.segmentUs = segmentSeconds > 0 ? (long) (segmentSeconds * 1_000_000L) : 0;
            for (int i = 0; i < POOL; i++) freeFrames.add(new Frame(w * h * 3 / 2));
            for (int i = 0; i < 96; i++) freeChunks.add(new Chunk(Math.max(1, sampleRate * Math.max(1, channels) / 2)));

            String mime = hevc ? MediaFormat.MIMETYPE_VIDEO_HEVC : MediaFormat.MIMETYPE_VIDEO_AVC;
            MediaFormat vf = MediaFormat.createVideoFormat(mime, w, h);
            vf.setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible);
            vf.setInteger(MediaFormat.KEY_BIT_RATE, bitrate);
            vf.setInteger(MediaFormat.KEY_FRAME_RATE, fps);
            vf.setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 1);
            vf.setInteger(MediaFormat.KEY_COLOR_STANDARD, MediaFormat.COLOR_STANDARD_BT709);
            vf.setInteger(MediaFormat.KEY_COLOR_RANGE, MediaFormat.COLOR_RANGE_LIMITED);
            vf.setInteger(MediaFormat.KEY_COLOR_TRANSFER, MediaFormat.COLOR_TRANSFER_SDR_VIDEO);
            if (!realtime) vf.setInteger(MediaFormat.KEY_PRIORITY, 1); // best effort, not real time
            videoCodec = MediaCodec.createEncoderByType(mime);
            videoCodec.configure(vf, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE);

            audioCodecs = new MediaCodec[tracks];
            audioFormats = new MediaFormat[tracks];
            audioTrack = new int[tracks];
            audioFrames = new long[tracks];
            for (int t = 0; t < tracks; t++) {
                MediaFormat af = MediaFormat.createAudioFormat(MediaFormat.MIMETYPE_AUDIO_AAC, sampleRate, channels);
                af.setInteger(MediaFormat.KEY_AAC_PROFILE, MediaCodecInfo.CodecProfileLevel.AACObjectLC);
                af.setInteger(MediaFormat.KEY_BIT_RATE, audioBitrate);
                af.setInteger(MediaFormat.KEY_MAX_INPUT_SIZE, sampleRate * channels);
                audioCodecs[t] = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_AUDIO_AAC);
                audioCodecs[t].configure(af, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE);
                audioTrack[t] = -1;
            }
            openMuxer();
            videoCodec.start();
            for (MediaCodec c : audioCodecs) c.start();
        }

        private String currentPath() {
            return segmentUs > 0 ? String.format(Locale.ROOT, "%s_%05d.mp4", path, segCount) : path;
        }

        private void openMuxer() throws Exception {
            muxer = new MediaMuxer(currentPath(), MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
            segStart[segCount] = -1;
            segEnd[segCount] = -1;
            segCount++;
            muxing = false;
            videoTrack = -1;
            for (int t = 0; t < audioTrack.length; t++) audioTrack[t] = -1;
            if (videoFormat != null) {
                // Formats are known after the first segment: start straight away.
                videoTrack = muxer.addTrack(videoFormat);
                for (int t = 0; t < audioFormats.length; t++) audioTrack[t] = muxer.addTrack(audioFormats[t]);
                muxer.start();
                muxing = true;
            }
        }

        /** Only a file that closed well gets its end, so callers leave the others out. */
        private void closeMuxer() {
            try {
                if (muxing) {
                    muxer.stop();
                    segEnd[segCount - 1] = lastWrittenVideoPts;
                }
            } catch (Exception e) {
                Log.e(TAG, "muxer stop failed", e);
            }
            muxer.release();
            muxer = null;
            muxing = false;
        }

        private void maybeStart() {
            if (muxing || videoFormat == null) return;
            for (MediaFormat f : audioFormats) if (f == null) return;
            videoTrack = muxer.addTrack(videoFormat);
            for (int t = 0; t < audioFormats.length; t++) audioTrack[t] = muxer.addTrack(audioFormats[t]);
            muxer.start();
            muxing = true;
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
                    drain();
                }
                signalEnd();
                ok = lastWrittenVideoPts >= 0;
            } catch (Exception e) {
                Log.e(TAG, "recorder failed", e);
            } finally {
                release(ok);
            }
        }

        /** Everything but new pictures: sound in, finished sound and pictures out to the file. */
        private void drain() throws Exception {
            Chunk c;
            while ((c = chunks.poll()) != null) {
                encodeAudio(c);
                freeChunks.offer(c);
            }
            drainVideo(false);
            for (int t = 0; t < audioCodecs.length; t++) drainAudio(t, false);
        }

        private void encodeFrame(Frame f) throws Exception {
            if (f.pts <= lastVideoPts) return;
            int index = videoCodec.dequeueInputBuffer(TIMEOUT_US);
            for (int waits = 0; index < 0 && !realtime && waits < 400; waits++) { // no frame of a recap is lost: up to 2 s
                drain();
                index = videoCodec.dequeueInputBuffer(TIMEOUT_US);
            }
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

        private void encodeAudio(Chunk c) throws Exception {
            MediaCodec codec = audioCodecs[c.track];
            audioFrames[c.track] += c.lostBefore;
            int offset = 0;
            while (offset < c.count) {
                int index = codec.dequeueInputBuffer(TIMEOUT_US);
                for (int waits = 0; index < 0 && waits < 20; waits++) { // it may wait for its own finished sound to be taken
                    drainAudio(c.track, false);
                    index = codec.dequeueInputBuffer(TIMEOUT_US);
                }
                if (index < 0) { // lost, but what follows keeps its place in the video
                    audioFrames[c.track] += (c.count - offset) / channels;
                    return;
                }
                ByteBuffer in = codec.getInputBuffer(index);
                in.clear();
                in.order(ByteOrder.nativeOrder());
                int n = Math.min(c.count - offset, in.remaining() / 2);
                n -= n % channels;
                if (n <= 0) { codec.queueInputBuffer(index, 0, 0, 0, 0); return; }
                in.asShortBuffer().put(c.pcm, offset, n);
                long pts = audioFrames[c.track] * 1_000_000L / sampleRate;
                audioFrames[c.track] += n / channels;
                codec.queueInputBuffer(index, 0, n * 2, pts, 0);
                offset += n;
            }
        }

        private void signalEnd() throws Exception {
            int vi = videoCodec.dequeueInputBuffer(100_000);
            if (vi >= 0) videoCodec.queueInputBuffer(vi, 0, 0, Math.max(0, lastVideoPts + 1), MediaCodec.BUFFER_FLAG_END_OF_STREAM);
            for (int t = 0; t < audioCodecs.length; t++) {
                int ai = audioCodecs[t].dequeueInputBuffer(100_000);
                if (ai >= 0) audioCodecs[t].queueInputBuffer(ai, 0, 0, audioFrames[t] * 1_000_000L / sampleRate,
                        MediaCodec.BUFFER_FLAG_END_OF_STREAM);
            }
            long deadline = System.currentTimeMillis() + 3000;
            boolean vDone = false;
            boolean[] aDone = new boolean[audioCodecs.length];
            while (System.currentTimeMillis() < deadline) {
                if (!vDone) vDone = drainVideo(true);
                boolean all = vDone;
                for (int t = 0; t < audioCodecs.length; t++) {
                    if (!aDone[t]) aDone[t] = drainAudio(t, true);
                    all &= aDone[t];
                }
                if (all) break;
            }
        }

        private boolean drainVideo(boolean ending) throws Exception {
            while (true) {
                // The file starts once the sound's format is known, which takes its first samples: until then the
                // encoder keeps the pictures, or the video would lose its beginning.
                if (videoFormat != null && !muxing && !ending) return false;
                int index = videoCodec.dequeueOutputBuffer(info, ending ? TIMEOUT_US : 0);
                if (index == MediaCodec.INFO_TRY_AGAIN_LATER) return false;
                if (index == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    videoFormat = videoCodec.getOutputFormat();
                    maybeStart();
                    continue;
                }
                if (index < 0) continue;
                ByteBuffer out = videoCodec.getOutputBuffer(index);
                boolean config = (info.flags & MediaCodec.BUFFER_FLAG_CODEC_CONFIG) != 0;
                boolean key = (info.flags & MediaCodec.BUFFER_FLAG_KEY_FRAME) != 0;
                if (!config && info.size > 0 && out != null) {
                    // Segment rotation on the first key frame past the boundary.
                    int cur = segCount - 1;
                    if (key && segmentUs > 0 && muxing && segStart[cur] >= 0
                            && info.presentationTimeUs - segStart[cur] >= segmentUs && segCount < MAX_SEGMENTS) {
                        closeMuxer();
                        openMuxer();
                    }
                    if (muxing && !videoKeySeen && key) videoKeySeen = true;
                    if (muxing && videoKeySeen) {
                        out.position(info.offset);
                        out.limit(info.offset + info.size);
                        muxer.writeSampleData(videoTrack, out, info);
                        if (segStart[segCount - 1] < 0) segStart[segCount - 1] = info.presentationTimeUs;
                        lastWrittenVideoPts = info.presentationTimeUs;
                        for (Packet p; (p = early.poll()) != null; )
                            if (p.info.presentationTimeUs >= segStart[0]) muxer.writeSampleData(audioTrack[p.track], p.data, p.info);
                    }
                }
                videoCodec.releaseOutputBuffer(index, false);
                if ((info.flags & MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) return true;
            }
        }

        private boolean drainAudio(int t, boolean ending) throws Exception {
            MediaCodec codec = audioCodecs[t];
            while (true) {
                int index = codec.dequeueOutputBuffer(info, ending ? TIMEOUT_US : 0);
                if (index == MediaCodec.INFO_TRY_AGAIN_LATER) return false;
                if (index == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    audioFormats[t] = codec.getOutputFormat();
                    maybeStart();
                    continue;
                }
                if (index < 0) continue;
                ByteBuffer out = codec.getOutputBuffer(index);
                boolean config = (info.flags & MediaCodec.BUFFER_FLAG_CODEC_CONFIG) != 0;
                if (!config && info.size > 0 && out != null) {
                    out.position(info.offset);
                    out.limit(info.offset + info.size);
                    if (lastWrittenVideoPts >= 0) muxer.writeSampleData(audioTrack[t], out, info);
                    else if (early.size() < 1024) early.add(new Packet(t, out, info)); // every file starts on video
                }
                codec.releaseOutputBuffer(index, false);
                if ((info.flags & MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) return true;
            }
        }

        private void release(boolean ok) {
            try { videoCodec.stop(); } catch (Exception ignored) {}
            videoCodec.release();
            for (MediaCodec c : audioCodecs) {
                try { c.stop(); } catch (Exception ignored) {}
                c.release();
            }
            if (muxer != null) closeMuxer();
            state = ok ? DONE : FAILED;
        }
    }
}
