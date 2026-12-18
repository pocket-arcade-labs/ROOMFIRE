package com.pocketarcade.roomfire;

import android.content.Context;
import android.hardware.camera2.CameraCharacteristics;
import android.hardware.camera2.CameraManager;

import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.segmentation.Segmentation;
import com.google.mlkit.vision.segmentation.SegmentationMask;
import com.google.mlkit.vision.segmentation.Segmenter;
import com.google.mlkit.vision.segmentation.selfie.SelfieSegmenterOptions;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.Arrays;

/**
 * On-device people segmentation for hit confirmation (spec 5.3.2). Unity sends a quarter-size
 * luminance frame a few times a second; the latest mask (0..255 per pixel, upright) is kept
 * for the next shot. Body shape only: nothing identifies a person, nothing leaves the phone.
 */
public final class BodySegmenter {
    private static Segmenter segmenter;
    private static volatile boolean busy;
    private static byte[] mask;
    private static int maskWidth, maskHeight;
    private static long stamp;

    private BodySegmenter() {}

    public static boolean available() {
        try {
            Class.forName("com.google.mlkit.vision.segmentation.selfie.SelfieSegmenterOptions");
            return true;
        } catch (Throwable t) {
            return false;
        }
    }

    /**
     * How the first back camera is mounted, in degrees clockwise from the natural orientation
     * (Camera2 SENSOR_ORIENTATION): 90 on nearly every phone, 270 on a few. 90 if it cannot be read.
     */
    public static int backSensorOrientation(Context context) {
        try {
            CameraManager cameras = (CameraManager) context.getSystemService(Context.CAMERA_SERVICE);
            for (String id : cameras.getCameraIdList()) {
                CameraCharacteristics c = cameras.getCameraCharacteristics(id);
                Integer facing = c.get(CameraCharacteristics.LENS_FACING);
                Integer orientation = c.get(CameraCharacteristics.SENSOR_ORIENTATION);
                if (facing != null && facing == CameraCharacteristics.LENS_FACING_BACK && orientation != null)
                    return orientation;
            }
        } catch (Throwable t) {
            // fall through to the common mounting
        }
        return 90;
    }

    /** Starts segmenting a frame unless one is still running. Returns false if skipped. */
    public static boolean submit(byte[] luma, int width, int height, int rotationDegrees) {
        if (busy || luma == null || luma.length < width * height) return false;
        busy = true;
        try {
            if (segmenter == null) {
                segmenter = Segmentation.getClient(new SelfieSegmenterOptions.Builder()
                        .setDetectorMode(SelfieSegmenterOptions.STREAM_MODE)
                        .build());
            }
            // NV21 with neutral chroma: the model only needs shape and contrast.
            byte[] nv21 = new byte[width * height * 3 / 2];
            System.arraycopy(luma, 0, nv21, 0, width * height);
            Arrays.fill(nv21, width * height, nv21.length, (byte) 128);
            InputImage image = InputImage.fromByteArray(nv21, width, height, rotationDegrees, InputImage.IMAGE_FORMAT_NV21);
            segmenter.process(image)
                    .addOnSuccessListener(BodySegmenter::store)
                    .addOnFailureListener(e -> busy = false);
            return true;
        } catch (Throwable t) {
            busy = false;
            return false;
        }
    }

    private static void store(SegmentationMask result) {
        try {
            int w = result.getWidth(), h = result.getHeight();
            ByteBuffer buffer = result.getBuffer();
            buffer.order(ByteOrder.nativeOrder());
            buffer.rewind();
            byte[] out = new byte[w * h];
            for (int i = 0; i < out.length; i++) {
                float confidence = buffer.getFloat();
                out[i] = (byte) Math.max(0, Math.min(255, Math.round(confidence * 255f)));
            }
            synchronized (BodySegmenter.class) {
                mask = out;
                maskWidth = w;
                maskHeight = h;
                stamp++;
            }
        } finally {
            busy = false;
        }
    }

    public static synchronized long stamp() { return stamp; }

    /** (width << 16) | height of the latest mask, 0 if none. */
    public static synchronized int dims() { return mask == null ? 0 : (maskWidth << 16) | maskHeight; }

    public static synchronized byte[] latest() { return mask; }
}
