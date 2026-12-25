package com.pocketarcade.roomfire;

import android.app.Activity;
import android.view.View;
import android.view.inputmethod.InputMethodManager;

/** The phone's keyboard, for a text field that has the focus already. Called from C# (RfField). */
public final class RoomfireKeyboard {
    private RoomfireKeyboard() {}

    /** Asks for it as each press on one of Android's own text fields does. While it is there, that changes nothing. */
    public static void ask(Activity activity) {
        activity.runOnUiThread(() -> {
            View typing = activity.getCurrentFocus();
            InputMethodManager keyboards = activity.getSystemService(InputMethodManager.class);
            if (typing != null && keyboards != null) keyboards.showSoftInput(typing, 0);
        });
    }
}
