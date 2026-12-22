package com.pocketarcade.roomfire;

import android.graphics.Bitmap;
import android.graphics.Rect;
import android.util.Log;

import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.face.Face;
import com.google.mlkit.vision.face.FaceDetection;
import com.google.mlkit.vision.face.FaceDetector;
import com.google.mlkit.vision.face.FaceDetectorOptions;

import java.nio.ByteBuffer;
import java.util.List;

/**
 * Finds faces in pictures of a video that is about to be shared, when the player asked to blur them (spec 8).
 * Detection only, on the phone: where a face is, never whose. One picture at a time.
 */
public final class FaceFinder {
    private static final int WORKING = -1, FAILED = -2;
    /** The narrowest head looked for, as a part of the picture's width: someone about five metres away. */
    private static final float SMALLEST = 0.025f;

    private static FaceDetector detector;
    private static Bitmap picture;
    private static float[] boxes = new float[0];
    private static volatile int state;
    /** Counts pictures, so that one still in work when close() came cannot answer for a later one. */
    private static volatile int turn;

    private FaceFinder() {}

    public static boolean available() {
        try {
            Class.forName("com.google.mlkit.vision.face.FaceDetection");
            return true;
        } catch (Throwable t) {
            return false;
        }
    }

    /** Starts on a picture (RGBA, top row first). False while the last one is not done, or if it cannot be read. */
    public static boolean start(ByteBuffer rgba, int width, int height) {
        if (state == WORKING) return false;
        state = WORKING;
        final int mine = ++turn;
        try {
            if (detector == null) {
                detector = FaceDetection.getClient(new FaceDetectorOptions.Builder()
                        .setPerformanceMode(FaceDetectorOptions.PERFORMANCE_MODE_ACCURATE)
                        .setMinFaceSize(SMALLEST)
                        .build());
            }
            if (picture == null || picture.getWidth() != width || picture.getHeight() != height)
                picture = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
            rgba.rewind();
            picture.copyPixelsFromBuffer(rgba);
            detector.process(InputImage.fromBitmap(picture, 0))
                    .addOnSuccessListener(faces -> { if (mine == turn) store(faces, width, height); })
                    .addOnFailureListener(e -> { if (mine == turn) fail(e); });
            return true;
        } catch (Throwable t) {
            fail(t);
            return false;
        }
    }

    private static void store(List<Face> faces, int width, int height) {
        float[] out = new float[faces.size() * 4];
        for (int i = 0; i < faces.size(); i++) {
            Rect r = faces.get(i).getBoundingBox();
            out[i * 4] = r.left / (float) width;
            out[i * 4 + 1] = r.top / (float) height;
            out[i * 4 + 2] = r.width() / (float) width;
            out[i * 4 + 3] = r.height() / (float) height;
        }
        boxes = out;
        state = faces.size();
    }

    private static void fail(Throwable t) {
        Log.w("ROOMFIRE", "Face detection failed", t);
        state = FAILED;
    }

    /** -1 while it works, -2 if it failed, otherwise how many faces boxes() holds. */
    public static int poll() { return state; }

    /** x, y, width and height of each face, as fractions of the picture from its top left corner. */
    public static float[] boxes() { return boxes; }

    /** Lets go of the model and the picture; the next start loads them again. */
    public static void close() {
        if (detector != null) detector.close();
        detector = null;
        picture = null;
        turn++;
        if (state == WORKING) state = FAILED;
    }
}
