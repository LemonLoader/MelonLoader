package com.lemonloader;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.util.TypedValue;
import android.view.ContextThemeWrapper;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;

import java.io.InputStream;

/**
 * Loading screen shown while MelonLoader blocks Unity's thread. Can be called from any thread.
 * Phones get a view over the game. Quest never shows an immersive app's views, so it gets a separate 2D panel.
 */
public final class LoadingScreen {
    private static final String TAG = "MelonLoader";
    private static final String LOGO_ASSET = "MelonLoader/Dependencies/LoadingScreen/Logo.png";
    private static final int YELLOW = Color.rgb(255, 204, 77);
    private static final Handler UI = new Handler(Looper.getMainLooper());

    private static final Object lock = new Object();
    private static String status = "";
    private static int progress = -1;
    private static boolean updatePosted;

    // Only used on the UI thread
    private static Activity game;
    private static boolean visible;
    private static boolean panelMode;
    private static LoadingScreenActivity panel;
    private static View root;
    private static TextView statusView;
    private static ProgressBar bar;

    private LoadingScreen() {}

    /** @param allowPanel false when Unity can't lose focus yet, so nothing is shown on Quest */
    public static void show(final Activity activity, final boolean allowPanel) {
        UI.post(() -> {
            try {
                if (visible || activity == null) return;
                panelMode = isImmersiveVr(activity);
                if (panelMode && !allowPanel) return;

                game = activity;
                if (panelMode) {
                    activity.startActivity(new Intent(activity, LoadingScreenActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                } else {
                    root = build(activity);
                    activity.addContentView(root, new ViewGroup.LayoutParams(
                            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
                    apply();
                }
                visible = true;
            } catch (Throwable t) {
                Log.e(TAG, "Failed to show the loading screen", t);
                clearViews();
            }
        });
    }

    /** @param percent 0 to 100, or negative when unknown */
    public static void update(String text, int percent) {
        synchronized (lock) {
            status = text;
            progress = percent;
            if (updatePosted) return;
            updatePosted = true;
        }
        UI.post(() -> {
            synchronized (lock) { updatePosted = false; }
            apply();
        });
    }

    public static void hide() {
        UI.post(() -> {
            if (!visible) return;
            visible = false;
            try {
                if (panelMode) {
                    // If the panel hasn't opened yet, attachPanel closes it
                    if (panel != null) closePanel(panel);
                    return;
                }

                final View view = root;
                clearViews();
                view.animate().alpha(0f).setDuration(250).withEndAction(() -> {
                    ViewGroup parent = (ViewGroup) view.getParent();
                    if (parent != null) parent.removeView(view);
                }).start();
            } catch (Throwable t) {
                Log.e(TAG, "Failed to hide the loading screen", t);
            }
        });
    }

    /** System.load gives the library the caller's class loader, and threads Unity made itself have no Java caller. */
    public static void loadLibrary(String path) {
        System.load(path);
    }

    static void attachPanel(LoadingScreenActivity activity) {
        if (!visible) {
            closePanel(activity);
            return;
        }
        panel = activity;
        root = build(activity);
        root.setBackgroundColor(Color.rgb(18, 18, 22));
        activity.setContentView(root);
        apply();
    }

    static void detachPanel(LoadingScreenActivity activity) {
        if (panel != activity) return;
        panel = null;
        clearViews();
    }

    private static void closePanel(LoadingScreenActivity activity) {
        activity.finish();
        detachPanel(activity);
        // The game doesn't get focus back on its own
        if (game != null && !game.isFinishing())
            game.startActivity(new Intent(game, game.getClass()).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    private static boolean isImmersiveVr(Activity activity) {
        Intent vr = new Intent(Intent.ACTION_MAIN).addCategory("com.oculus.intent.category.VR").setPackage(activity.getPackageName());
        return !activity.getPackageManager().queryIntentActivities(vr, 0).isEmpty();
    }

    private static void clearViews() {
        root = null;
        statusView = null;
        bar = null;
    }

    private static void apply() {
        if (root == null) return;
        String text;
        int percent;
        synchronized (lock) {
            text = status;
            percent = progress;
        }
        statusView.setText(text);
        bar.setIndeterminate(percent < 0);
        if (percent >= 0) bar.setProgress(percent);
    }

    private static View build(Activity activity) {
        // Games can use very old themes
        Context a = new ContextThemeWrapper(activity, android.R.style.Theme_DeviceDefault_NoActionBar);
        LinearLayout card = new LinearLayout(a);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setGravity(Gravity.CENTER_HORIZONTAL);
        int padding = dp(a, 24);
        card.setPadding(padding, padding, padding, padding);
        GradientDrawable background = new GradientDrawable();
        background.setColor(Color.rgb(32, 32, 38));
        background.setCornerRadius(dp(a, 16));
        card.setBackground(background);

        Bitmap logo = loadLogo(a);
        if (logo != null) {
            ImageView image = new ImageView(a);
            image.setImageBitmap(logo);
            card.addView(image, new LinearLayout.LayoutParams(dp(a, 140), dp(a, 113)));
        }

        card.addView(text(a, "LemonLoader", 26, YELLOW));

        bar = new ProgressBar(a, null, android.R.attr.progressBarStyleHorizontal);
        bar.setMax(100);
        bar.setProgressTintList(ColorStateList.valueOf(YELLOW));
        bar.setIndeterminateTintList(ColorStateList.valueOf(YELLOW));
        LinearLayout.LayoutParams barParams = new LinearLayout.LayoutParams(dp(a, 270), ViewGroup.LayoutParams.WRAP_CONTENT);
        barParams.topMargin = dp(a, 12);
        card.addView(bar, barParams);

        statusView = text(a, "", 15, Color.rgb(220, 220, 220));
        statusView.setMaxLines(2);
        // Fixed width, so the card doesn't resize with every status
        card.addView(statusView, new LinearLayout.LayoutParams(dp(a, 270), ViewGroup.LayoutParams.WRAP_CONTENT));

        // Shows that it isn't frozen during long steps
        ProgressBar spinner = new ProgressBar(a);
        spinner.setIndeterminateTintList(ColorStateList.valueOf(YELLOW));
        LinearLayout.LayoutParams spinnerParams = new LinearLayout.LayoutParams(dp(a, 24), dp(a, 24));
        spinnerParams.topMargin = dp(a, 12);
        card.addView(spinner, spinnerParams);

        FrameLayout frame = new FrameLayout(a);
        frame.setBackgroundColor(Color.argb(235, 18, 18, 22));
        frame.setClickable(true); // keeps touches from the game
        frame.setKeepScreenOn(true);
        frame.addView(card, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER));
        return frame;
    }

    private static TextView text(Context a, String value, int size, int color) {
        TextView view = new TextView(a);
        view.setText(value);
        view.setTextSize(TypedValue.COMPLEX_UNIT_SP, size);
        view.setTextColor(color);
        view.setGravity(Gravity.CENTER);
        return view;
    }

    private static Bitmap loadLogo(Context a) {
        try (InputStream in = a.getAssets().open(LOGO_ASSET)) {
            return BitmapFactory.decodeStream(in);
        } catch (Throwable t) {
            return null;
        }
    }

    private static int dp(Context a, int value) {
        return Math.round(value * a.getResources().getDisplayMetrics().density);
    }
}
