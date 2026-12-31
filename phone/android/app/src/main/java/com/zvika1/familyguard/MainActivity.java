package com.zvika1.familyguard;

import android.os.Bundle;
import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    @Override public void onCreate(Bundle state) { registerPlugin(InboxPlugin.class); super.onCreate(state); }
    @Override public void onResume() { super.onResume(); InboxWorker.visible = true; }
    @Override public void onPause() { InboxWorker.visible = false; super.onPause(); }
}
