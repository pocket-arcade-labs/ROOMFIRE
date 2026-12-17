package com.pocketarcade.roomfire;

import android.app.Activity;
import android.content.Context;
import android.os.Build;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.os.VibratorManager;

/** One-shot haptic pulses for weapon fire. Called from C# through cached JNI method IDs. */
public final class RoomfireHaptics {
    private static Vibrator sVibrator;
    private static boolean sAmplitudeControl;

    private RoomfireHaptics() {}

    public static void init(Activity activity) {
        if (Build.VERSION.SDK_INT >= 31) {
            VibratorManager vm = (VibratorManager) activity.getSystemService(Context.VIBRATOR_MANAGER_SERVICE);
            sVibrator = vm != null ? vm.getDefaultVibrator() : null;
        } else {
            sVibrator = (Vibrator) activity.getSystemService(Context.VIBRATOR_SERVICE);
        }
        sAmplitudeControl = sVibrator != null && sVibrator.hasAmplitudeControl();
    }

    /** @param millis 1..100 ms  @param amplitude 1..255 */
    public static void pulse(int millis, int amplitude) {
        Vibrator v = sVibrator;
        if (v == null) return;
        int amp = sAmplitudeControl ? Math.max(1, Math.min(255, amplitude)) : VibrationEffect.DEFAULT_AMPLITUDE;
        v.vibrate(VibrationEffect.createOneShot(Math.max(1, millis), amp));
    }
}
