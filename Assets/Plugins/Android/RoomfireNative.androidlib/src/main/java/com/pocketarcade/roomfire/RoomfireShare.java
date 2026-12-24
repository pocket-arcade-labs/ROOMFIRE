package com.pocketarcade.roomfire;

import android.app.Activity;
import android.content.ClipData;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.net.Uri;
import android.os.Environment;
import android.provider.MediaStore;
import android.util.Log;

import java.io.File;
import java.io.FileInputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.HashMap;
import java.util.Map;

/**
 * Publishes a clip to Movies/ROOMFIRE through MediaStore (no storage permission needed on API 29+)
 * and shares that content:// URI, so no FileProvider is required. Documents (the telemetry export)
 * go to Download/ROOMFIRE the same way.
 */
public final class RoomfireShare {
    private static final String TAG = "ROOMFIRE";
    /** What became of the last video on its way to Movies (Roomfire.Recording.SaveState); adding to Movies asks no permission. */
    private static final int WORKING = 1, SAVED = 2, FAILED = 4;
    private static volatile int saveState;
    /** The videos put there since the game started: one that is saved and sent to three apps is in the gallery once. */
    private static final Map<String, Uri> published = new HashMap<>();

    private RoomfireShare() {}

    public static int saveState() { return saveState; }

    public static void share(final Activity activity, final String path) {
        saveState = WORKING;
        new Thread(() -> {
            final Uri uri = put(activity, path);
            if (uri == null) return;
            activity.runOnUiThread(() -> activity.startActivity(sheet(activity, uri, "video/mp4")));
        }, "RoomfireShare").start();
    }

    /**
     * The phone's share sheet for a file. The sheet itself may look at it only through the clip data, and shows its
     * picture and its name then; without, it has a number to show.
     */
    private static Intent sheet(Activity activity, Uri uri, String mime) {
        Intent send = new Intent(Intent.ACTION_SEND);
        send.setType(mime);
        send.putExtra(Intent.EXTRA_STREAM, uri);
        send.setClipData(ClipData.newUri(activity.getContentResolver(), null, uri));
        send.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        return Intent.createChooser(send, null);
    }

    /**
     * Saves a document (the telemetry JSON) to Download/ROOMFIRE and opens the system chooser for it,
     * so it can be mailed or sent to a computer from the phone (DECISIONS 99).
     */
    public static void shareDocument(final Activity activity, final String path, final String mime) {
        new Thread(() -> {
            final Uri uri = publishDocument(activity, path, mime);
            if (uri == null) return;
            activity.runOnUiThread(() -> {
                try {
                    activity.startActivity(sheet(activity, uri, mime));
                } catch (ActivityNotFoundException e) {
                    Log.w(TAG, "no app to share the document with; it is in Download/ROOMFIRE", e);
                }
            });
        }, "RoomfireShareDocument").start();
    }

    private static Uri publishDocument(Activity activity, String path, String mime) {
        File file = new File(path);
        ContentResolver resolver = activity.getContentResolver();
        ContentValues values = new ContentValues();
        values.put(MediaStore.Downloads.DISPLAY_NAME, file.getName());
        values.put(MediaStore.Downloads.MIME_TYPE, mime);
        values.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/ROOMFIRE");
        values.put(MediaStore.Downloads.IS_PENDING, 1);
        Uri uri = resolver.insert(MediaStore.Downloads.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY), values);
        if (uri == null) return null;
        try (InputStream in = new FileInputStream(file); OutputStream out = resolver.openOutputStream(uri)) {
            byte[] buf = new byte[1 << 16];
            int n;
            while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
        } catch (Exception e) {
            Log.e(TAG, "publishing document failed", e);
            resolver.delete(uri, null, null);
            return null;
        }
        values.clear();
        values.put(MediaStore.Downloads.IS_PENDING, 0);
        resolver.update(uri, values, null, null);
        return uri;
    }

    /** Package names for the direct share targets. TikTok ships under two ids depending on region. */
    private static String[] packagesFor(String target) {
        switch (target) {
            case "tiktok": return new String[] {"com.zhiliaoapp.musically", "com.ss.android.ugc.trill"};
            case "instagram_reels":
            case "instagram_stories": return new String[] {"com.instagram.android"};
            case "whatsapp": return new String[] {"com.whatsapp"};
            default: return new String[0];
        }
    }

    private static String installed(Activity activity, String target) {
        PackageManager pm = activity.getPackageManager();
        for (String p : packagesFor(target)) {
            try {
                pm.getPackageInfo(p, 0);
                return p;
            } catch (PackageManager.NameNotFoundException ignored) {
            }
        }
        return null;
    }

    public static boolean isAvailable(Activity activity, String target) {
        return installed(activity, target) != null;
    }

    /**
     * Shares straight into one app. Instagram Stories uses Instagram's documented ADD_TO_STORY intent
     * (background video + the Meta app id as source_application); everything else is ACTION_SEND aimed at
     * the app's package. Falls back to the system chooser when the app is missing.
     */
    public static void shareTo(final Activity activity, final String path, final String target, final String metaAppId) {
        saveState = WORKING;
        new Thread(() -> {
            final Uri uri = put(activity, path);
            if (uri == null) return;
            activity.runOnUiThread(() -> {
                String pkg = installed(activity, target);
                Intent intent;
                if ("instagram_stories".equals(target)) {
                    intent = new Intent("com.instagram.share.ADD_TO_STORY");
                    intent.setDataAndType(uri, "video/mp4");
                    if (metaAppId != null && !metaAppId.isEmpty()) intent.putExtra("source_application", metaAppId);
                } else {
                    intent = new Intent(Intent.ACTION_SEND);
                    intent.setType("video/mp4");
                    intent.putExtra(Intent.EXTRA_STREAM, uri);
                }
                intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                if (pkg != null) intent.setPackage(pkg);
                try {
                    if (pkg == null) throw new ActivityNotFoundException();
                    activity.grantUriPermission(pkg, uri, Intent.FLAG_GRANT_READ_URI_PERMISSION);
                    activity.startActivity(intent);
                } catch (ActivityNotFoundException e) {
                    activity.startActivity(sheet(activity, uri, "video/mp4"));
                }
            });
        }, "RoomfireShareTo").start();
    }

    public static void saveToGallery(final Activity activity, final String path) {
        saveState = WORKING;
        new Thread(() -> put(activity, path), "RoomfireSave").start();
    }

    /** The video in Movies/ROOMFIRE, copied there unless it is there already; one at a time. */
    private static synchronized Uri put(Activity activity, String path) {
        String key = path + ":" + new File(path).length();
        Uri uri = published.get(key);
        if (uri == null || !isThere(activity, uri)) {
            uri = publish(activity, path);
            published.put(key, uri);
        }
        saveState = uri != null ? SAVED : FAILED;
        return uri;
    }

    /** False once the player has deleted it; what lies in the bin is not found either. */
    private static boolean isThere(Activity activity, Uri uri) {
        try (Cursor found = activity.getContentResolver().query(uri, new String[] {MediaStore.Video.Media._ID}, null, null, null)) {
            return found != null && found.getCount() > 0;
        } catch (Exception e) {
            return false;
        }
    }

    /**
     * The name in the gallery. A match's videos are called the same every time and lie in a folder with its time: that goes
     * into the name, as the phone numbers files of one name only up to 32 and refuses every further one (DECISIONS 183).
     */
    static String nameOf(File file) {
        String name = file.getName(), folder = file.getParentFile() == null ? "" : file.getParentFile().getName();
        int dot = name.lastIndexOf('.');
        return dot > 0 && folder.startsWith("match_") ? name.substring(0, dot) + folder.substring("match".length()) + name.substring(dot) : name;
    }

    private static Uri publish(Activity activity, String path) {
        File file = new File(path);
        ContentResolver resolver = activity.getContentResolver();
        ContentValues values = new ContentValues();
        values.put(MediaStore.Video.Media.DISPLAY_NAME, nameOf(file));
        values.put(MediaStore.Video.Media.MIME_TYPE, "video/mp4");
        values.put(MediaStore.Video.Media.RELATIVE_PATH, Environment.DIRECTORY_MOVIES + "/ROOMFIRE");
        values.put(MediaStore.Video.Media.IS_PENDING, 1);
        Uri uri = null;
        try {
            uri = resolver.insert(MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY), values);
            if (uri == null) return null;
            try (InputStream in = new FileInputStream(file); OutputStream out = resolver.openOutputStream(uri)) {
                byte[] buf = new byte[1 << 16];
                int n;
                while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
            }
            values.clear();
            values.put(MediaStore.Video.Media.IS_PENDING, 0);
            resolver.update(uri, values, null, null);
            return uri;
        } catch (Exception e) {
            Log.e(TAG, "publishing clip failed", e);
            if (uri != null) resolver.delete(uri, null, null);
            return null;
        }
    }
}
