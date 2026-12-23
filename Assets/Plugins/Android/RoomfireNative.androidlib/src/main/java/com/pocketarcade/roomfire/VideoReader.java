package com.pocketarcade.roomfire;

import android.graphics.Rect;
import android.media.Image;
import android.media.MediaCodec;
import android.media.MediaCodecInfo;
import android.media.MediaCodecList;
import android.media.MediaExtractor;
import android.media.MediaFormat;
import android.util.Log;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Reads a video that the game has recorded, one picture at a time and each with its time, for its other versions and
 * the recap. A request returns at once; a thread of its own works on it until state() is no longer WORKING.
 * The pictures leave the decoder as memory (NV12, top row first), not on a surface that the game has to draw in time.
 */
public final class VideoReader {
    private static final String TAG = "ROOMFIRE";
    private static final int WORKING = 0, READY = 1, END = 2, FAILED = -1;
    /** A decoder that has neither taken nor given anything for so long is stuck (ns). */
    private static final long PATIENCE = 15_000_000_000L;

    private final ExecutorService thread = Executors.newSingleThreadExecutor(work -> new Thread(work, "RoomfireVideo"));
    private volatile int state = WORKING;
    private volatile boolean closed;
    // Of the picture at hand; the game reads them only while the state is READY, the thread writes them only while it is not.
    private long time = -1, length;
    private int width, height;
    private ByteBuffer picture;

    // The rest belongs to the thread.
    private MediaExtractor file;
    private MediaFormat format;
    private MediaCodec decoder;
    private final MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
    private boolean inSoftware, fed, allIn, allOut;
    /** When the file's first picture is: its times count from there, as the recording's do. */
    private long first;
    /** A picture that the decoder has given, and nobody has asked for yet; -1 for none. */
    private int held = -1;
    private long heldTime;
    private byte[] row = new byte[0], sparse = new byte[0];

    public VideoReader(final String path) {
        thread.execute(() -> {
            try {
                open(path);
                state = READY;
            } catch (Exception e) {
                Log.e(TAG, "cannot read " + path, e);
                state = FAILED;
            }
        });
    }

    public int state() { return state; }
    /** How long the video is, and when the picture at hand is due (µs from the first one). */
    public long length() { return length; }
    public long time() { return time; }
    public int width() { return width; }
    public int height() { return height; }
    /** The picture at hand, good until the next request. */
    public ByteBuffer picture() { return picture; }

    /** Asks for the picture after the one at hand. */
    public void next() { ask(false, 0); }

    /** Asks for the picture that a player shows at a time: the last one that is not later, or the first there is. */
    public void seek(long micros) { ask(true, Math.max(0, micros)); }

    public void close() {
        closed = true;
        thread.execute(() -> {
            if (decoder != null) decoder.release();
            if (file != null) file.release();
        });
        thread.shutdown();
    }

    private void open(String path) throws IOException {
        file = new MediaExtractor();
        file.setDataSource(path);
        for (int t = 0; t < file.getTrackCount() && format == null; t++) {
            MediaFormat f = file.getTrackFormat(t);
            if (!f.getString(MediaFormat.KEY_MIME).startsWith("video/")) continue;
            file.selectTrack(t);
            format = f;
        }
        if (format == null) throw new IOException("there are no pictures in it");
        first = Math.max(0, file.getSampleTime());
        length = format.containsKey(MediaFormat.KEY_DURATION) ? format.getLong(MediaFormat.KEY_DURATION) : 0;
        format.setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible);
    }

    private void ask(final boolean jump, final long target) {
        state = WORKING;
        thread.execute(() -> {
            int answer = FAILED;
            try {
                answer = find(jump, target) ? READY : END;
            } catch (Exception e) {
                Log.w(TAG, (decoder != null ? decoder.getName() : "The decoder") + " has failed; the one in software goes on", e);
                try {
                    if (decoder != null) decoder.release();
                    decoder = null;
                    inSoftware = true;
                    file.seekTo(first + Math.max(0, time), MediaExtractor.SEEK_TO_PREVIOUS_SYNC);
                    answer = find(jump, target) ? READY : END;
                } catch (Exception again) {
                    Log.e(TAG, "the video cannot be decoded", again);
                }
            }
            state = answer;
        });
    }

    /** A decoder that has seen nothing yet. One that starts anew is stopped, not flushed: a flush can cost it the video's format. */
    private void start() throws IOException {
        if (decoder == null) decoder = create();
        else decoder.stop();
        decoder.configure(format, null, null, 0);
        decoder.start();
        held = -1;
        fed = allIn = allOut = false;
    }

    private MediaCodec create() throws IOException {
        String type = format.getString(MediaFormat.KEY_MIME);
        if (inSoftware)
            for (MediaCodecInfo c : new MediaCodecList(MediaCodecList.REGULAR_CODECS).getCodecInfos())
                if (!c.isEncoder() && c.isSoftwareOnly())
                    for (String t : c.getSupportedTypes())
                        if (t.equalsIgnoreCase(type)) return MediaCodec.createByCodecName(c.getName());
        return MediaCodec.createDecoderByType(type);
    }

    /** Has the decoder work until the picture that was asked for is copied; false if the video has none any more. */
    private boolean find(boolean jump, long target) throws IOException {
        if (decoder == null || (jump && fed)) start();
        if (jump) file.seekTo(first + target, MediaExtractor.SEEK_TO_PREVIOUS_SYNC);
        long since = System.nanoTime();
        while (!closed) {
            if (held >= 0 && (!jump || allOut)) {
                int index = held;
                held = -1;
                take(index, heldTime);
                return true;
            }
            if (allOut) return false;

            boolean moved = feed();
            int out = decoder.dequeueOutputBuffer(info, moved ? 0 : 10_000);
            if (moved || out != MediaCodec.INFO_TRY_AGAIN_LATER) since = System.nanoTime();
            else if (System.nanoTime() - since > PATIENCE) throw new IllegalStateException("it stands still");
            if (out < 0) continue;

            allOut = (info.flags & MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0;
            long at = info.presentationTimeUs - first;
            if (info.size == 0 || (!jump && at <= time)) {
                decoder.releaseOutputBuffer(out, false);
            } else if (jump && at <= target) {
                if (held >= 0) decoder.releaseOutputBuffer(held, false);
                held = out;
                heldTime = at;
            } else if (held >= 0) { // this one is later than the target, so the one before it is what was asked for
                int index = held;
                held = out;
                long was = heldTime;
                heldTime = at;
                take(index, was);
                return true;
            } else {
                take(out, at);
                return true;
            }
        }
        return false;
    }

    /** Gives the decoder the next piece of the file; false when it has no room, or has had them all. */
    private boolean feed() {
        if (allIn) return false;
        int in = decoder.dequeueInputBuffer(0);
        if (in < 0) return false;
        fed = true;
        int size = file.readSampleData(decoder.getInputBuffer(in), 0);
        allIn = size < 0;
        if (allIn) {
            decoder.queueInputBuffer(in, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM);
        } else {
            decoder.queueInputBuffer(in, 0, size, file.getSampleTime(), 0);
            file.advance();
        }
        return true;
    }

    /** Copies a picture out of the decoder and gives it back. */
    private void take(int index, long at) {
        Image image = decoder.getOutputImage(index);
        if (image == null) throw new IllegalStateException("its pictures are not in memory");
        Rect part = image.getCropRect(); // the decoder's rows and columns are often more than the video has
        int w = part.width() & ~1, h = part.height() & ~1;
        if (picture == null || w != width || h != height) {
            picture = ByteBuffer.allocateDirect(w * h * 3 / 2);
            row = new byte[w];
            width = w;
            height = h;
        }
        picture.clear();
        Image.Plane[] planes = image.getPlanes();
        ByteBuffer luma = planes[0].getBuffer();
        for (int r = 0; r < h; r++) {
            luma.position((part.top + r) * planes[0].getRowStride() + part.left);
            luma.get(row, 0, w);
            picture.put(row, 0, w);
        }
        for (int r = 0; r < h / 2; r++) {
            gather(planes[1], part.left / 2, part.top / 2 + r, w / 2, 0);
            gather(planes[2], part.left / 2, part.top / 2 + r, w / 2, 1);
            picture.put(row, 0, w);
        }
        time = at;
        decoder.releaseOutputBuffer(index, false);
    }

    /** One row of a colour plane, whose bytes can lie apart, into every second byte of the row. */
    private void gather(Image.Plane plane, int left, int from, int count, int to) {
        int step = plane.getPixelStride(), length = (count - 1) * step + 1;
        if (sparse.length < length) sparse = new byte[length];
        ByteBuffer b = plane.getBuffer();
        b.position(from * plane.getRowStride() + left * step);
        b.get(sparse, 0, length);
        for (int i = 0; i < count; i++) row[2 * i + to] = sparse[i * step];
    }
}
