package com.lemonloader;

import android.app.Activity;
import android.os.Bundle;

/** The Quest loading panel. The installer adds it to the game's manifest. */
public class LoadingScreenActivity extends Activity {
    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        LoadingScreen.attachPanel(this);
    }

    @Override
    protected void onDestroy() {
        LoadingScreen.detachPanel(this);
        super.onDestroy();
    }

    @Override
    public void onBackPressed() {
        // Closing it early would leave the game without focus
    }
}
