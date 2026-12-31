package com.zvika1.familyguard;

import android.Manifest;
import android.content.SharedPreferences;
import android.os.Build;
import androidx.core.app.NotificationManagerCompat;
import com.getcapacitor.JSArray;
import com.getcapacitor.JSObject;
import com.getcapacitor.PermissionState;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import com.getcapacitor.annotation.Permission;
import com.getcapacitor.annotation.PermissionCallback;
import java.util.HashSet;
import java.util.Set;
import org.json.JSONException;

/** הגשר מהמסך (app.js) להודעות שמגיעות כשהאפליקציה סגורה. */
@CapacitorPlugin(name = "Inbox", permissions = @Permission(alias = "notify", strings = { Manifest.permission.POST_NOTIFICATIONS }))
public class InboxPlugin extends Plugin {
    @PluginMethod public void status(PluginCall call) { answer(call); }

    @PluginMethod public void enable(PluginCall call) {
        if (Build.VERSION.SDK_INT >= 33 && getPermissionState("notify") != PermissionState.GRANTED) requestPermissionForAlias("notify", call, "allowed");
        else allowed(call);
    }

    @PermissionCallback private void allowed(PluginCall call) {
        if (NotificationManagerCompat.from(getContext()).areNotificationsEnabled()) { save(call); InboxWorker.start(getContext()); }
        answer(call);
    }

    /** מה שההורה כבר ראה על המסך, והכניסה הנוכחית. */
    @PluginMethod public void update(PluginCall call) { if (on()) save(call); answer(call); }
    @PluginMethod public void disable(PluginCall call) { InboxWorker.stop(getContext()); answer(call); }
    @PluginMethod public void test(PluginCall call) { InboxWorker.show(getContext(), 3, "Family Guard", "כך ייראו ההודעות על בקשות והתראות"); call.resolve(); }

    private boolean on() { return !InboxWorker.prefs(getContext()).getString("token", "").isEmpty() && NotificationManagerCompat.from(getContext()).areNotificationsEnabled(); }
    private void answer(PluginCall call) { JSObject r = new JSObject(); r.put("on", on()); call.resolve(r); }

    private void save(PluginCall call) {
        SharedPreferences.Editor e = InboxWorker.prefs(getContext()).edit();
        for (String k : new String[] { "db", "key", "token", "fid" }) e.putString(k, call.getString(k, ""));
        Set<String> known = new HashSet<>();
        try { for (Object x : call.getArray("known", new JSArray()).toList()) known.add(String.valueOf(x)); } catch (JSONException ignored) { }
        e.putStringSet("known", known).apply();
    }
}
