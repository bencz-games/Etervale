package org.libsdl.app;

import android.os.Build;
import android.os.Bundle;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;

public final class EtervaleSDLActivity extends SDLActivity {
    private static final ManagedSession session = new ManagedSession();
    private String token;
    private Runnable stopManagedGame;

    // Called by the managed launcher and lifecycle callbacks on the main looper only.
    public static boolean reserveSession(String value) {
        return session.reserve(value);
    }

    public static boolean sessionOpen(String value) {
        return session.matches(value);
    }

    @Override protected boolean acceptNativeActivity() {
        token = getIntent().getStringExtra("etervale.session");
        return session.attach(token, this);
    }

    @Override protected boolean hasExternalGameThread() {
        return session.canPause(this);
    }

    public static boolean surfaceReady(String value) {
        if (!(session.owner() instanceof EtervaleSDLActivity)) return false;
        EtervaleSDLActivity activity = (EtervaleSDLActivity) session.owner();
        return session.canStart(value, activity) && mSingleton == activity && !activity.isFinishing() && !mBrokenLibraries
            && mCurrentNativeState == NativeState.RESUMED && mSurface != null && mSurface.mIsSurfaceReady
            && mSurface.getWidth() > 0 && mSurface.getHeight() > 0
            && mSurface.getHolder() != null && mSurface.getHolder().getSurface() != null
            && mSurface.getHolder().getSurface().isValid();
    }

    public static boolean beginManagedSession(String value, Runnable stop) {
        if (stop == null || !surfaceReady(value)) return false;
        EtervaleSDLActivity activity = (EtervaleSDLActivity) session.owner();
        if (!session.begin(value, activity)) return false;
        activity.stopManagedGame = stop;
        return true;
    }

    private void requestStop() {
        if (!session.stop(this)) return;
        try {
            stopManagedGame.run();
        } finally {
            // Wake a paused SDL pump as well as asking the managed game to stop at its frame boundary.
            nativeSendQuit();
        }
    }

    @Override public void onBackPressed() {
        if (session.owns(this)) {
            if (session.running()) requestStop();
            else finish();
            return;
        }
        super.onBackPressed();
    }

    @Override protected boolean deferNativeDestroy() {
        if (!session.owns(this) || !session.running()) return false;
        requestStop();
        return true;
    }

    @Override protected void onDestroy() {
        session.markDestroyed(this);
        super.onDestroy();
        if (session.owns(this) && !session.running()) {
            session.release(token);
        }
    }

    public static void completeSession(String value) {
        if (!session.complete(value)) return;
        EtervaleSDLActivity activity = (EtervaleSDLActivity) session.owner();
        if (activity == null) {
            session.release(value);
            return;
        }
        activity.stopManagedGame = null;
        if (session.destroyed()) {
            activity.releaseNativeActivity();
            session.release(value);
        } else if (!activity.isFinishing()) {
            activity.finish();
        }
    }

    @Override protected String[] getLibraries() {
        return new String[] { "mgruntime" };
    }

    @Override public void setOrientationBis(int width, int height, boolean resizable, String hint) {
        // The Android host owns orientation; SDL window size requests must not rotate it.
    }

    private void applyGameDisplay() {
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN);
        if (Build.VERSION.SDK_INT >= 28) {
            WindowManager.LayoutParams attributes = getWindow().getAttributes();
            attributes.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
            getWindow().setAttributes(attributes);
        }
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            WindowInsetsController controller = getWindow().getInsetsController();
            if (controller != null) {
                controller.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
                controller.hide(WindowInsets.Type.systemBars());
            }
        } else {
            getWindow().getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION |
                View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN |
                View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_LAYOUT_STABLE);
        }
    }

    @Override protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        if (session.owns(this)) applyGameDisplay();
    }

    @Override protected void onResume() {
        super.onResume();
        if (session.owns(this)) applyGameDisplay();
    }

    @Override public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus && session.owns(this)) {
            applyGameDisplay();
        }
    }
}
