package com.zvika1.familyguard;

import static org.junit.Assert.*;

import android.Manifest;
import android.app.Notification;
import android.app.NotificationManager;
import android.content.Context;
import android.os.Build;
import android.service.notification.StatusBarNotification;
import androidx.lifecycle.Lifecycle;
import androidx.test.core.app.ActivityScenario;
import androidx.test.ext.junit.runners.AndroidJUnit4;
import androidx.test.platform.app.InstrumentationRegistry;
import androidx.test.rule.GrantPermissionRule;
import androidx.work.WorkInfo;
import androidx.work.WorkManager;
import androidx.work.testing.TestListenableWorkerBuilder;
import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.net.ServerSocket;
import java.net.Socket;
import java.util.List;
import java.util.Set;
import java.util.TreeSet;
import org.junit.*;
import org.junit.runner.RunWith;

/** על אנדרואיד אמיתי (אמולטור): האפליקציה נפתחת, וההודעות באמת מופיעות. */
@RunWith(AndroidJUnit4.class)
public class InboxTest {
    @Rule public GrantPermissionRule rule = Build.VERSION.SDK_INT >= 33 ? GrantPermissionRule.grant(Manifest.permission.POST_NOTIFICATIONS) : GrantPermissionRule.grant();
    final Context c = InstrumentationRegistry.getInstrumentation().getTargetContext();
    final NotificationManager m = c.getSystemService(NotificationManager.class);
    ServerSocket server; volatile String requests = "null", alerts = "null"; volatile int tokenCode = 200;

    @Before public void start() throws Exception {
        m.cancelAll(); server = new ServerSocket(0);
        new Thread(() -> { while (true) try (Socket s = server.accept()) { serve(s); } catch (Exception e) { if (server.isClosed()) return; } }).start();
        String at = "http://127.0.0.1:" + server.getLocalPort();
        InboxWorker.prefs(c).edit().clear().putString("tokens", at + "/token").putString("db", at).putString("key", "k").putString("token", "t").putString("fid", "f").commit();
    }
    @After public void stop() throws Exception { server.close(); InboxWorker.stop(c); m.cancelAll(); }

    void serve(Socket s) throws Exception {
        BufferedReader in = new BufferedReader(new InputStreamReader(s.getInputStream())); String first = in.readLine(), line; int length = 0;
        while (!(line = in.readLine()).isEmpty()) if (line.toLowerCase().startsWith("content-length:")) length = Integer.parseInt(line.substring(15).trim());
        for (int i = 0; i < length; i++) in.read();
        boolean token = first.startsWith("POST"); int code = token ? tokenCode : 200;
        byte[] body = (token ? code == 200 ? "{\"id_token\":\"x\"}" : "{\"error\":{\"message\":\"TOKEN_EXPIRED\"}}" : first.contains("/requests") ? requests : alerts).getBytes("UTF-8");
        s.getOutputStream().write(("HTTP/1.1 " + code + " x\r\nContent-Length: " + body.length + "\r\nConnection: close\r\n\r\n").getBytes()); s.getOutputStream().write(body); s.getOutputStream().flush();
    }
    void run() throws Exception { TestListenableWorkerBuilder.from(c, InboxWorker.class).build().startWork().get(); Thread.sleep(700); }
    Set<String> shown() {
        Set<String> out = new TreeSet<>();
        for (StatusBarNotification n : m.getActiveNotifications()) if ((n.getNotification().flags & Notification.FLAG_GROUP_SUMMARY) == 0) out.add(n.getNotification().extras.getString(Notification.EXTRA_TITLE) + ": " + n.getNotification().extras.get(Notification.EXTRA_TEXT));
        return out;
    }

    @Test public void newThingsAreShownOnce() throws Exception {
        requests = "{\"q1\":\"{\\\"UserName\\\":\\\"דן\\\",\\\"Kind\\\":\\\"Time\\\",\\\"Minutes\\\":30,\\\"Reason\\\":\\\"\\\",\\\"At\\\":\\\"1\\\"}\"}";
        run(); assertEquals("[בקשה מדן: עוד זמן, 30 דקות]", shown().toString());
        m.cancelAll(); Thread.sleep(300); run(); assertEquals("[]", shown().toString());
        alerts = "{\"pc\":\"[{\\\"At\\\":\\\"2\\\",\\\"User\\\":\\\"דן\\\",\\\"Text\\\":\\\"תוכנה חדשה: Steam\\\"}]\"}";
        run(); assertEquals("[דן: תוכנה חדשה: Steam]", shown().toString());
    }

    @Test public void signedOutStopsAndTells() throws Exception {
        tokenCode = 400; run(); assertEquals(1, shown().size()); assertTrue(shown().toString().contains("להיכנס שוב")); assertEquals("", InboxWorker.prefs(c).getString("token", ""));
    }

    @Test public void noNetworkIsQuiet() throws Exception { server.close(); run(); assertEquals("[]", shown().toString()); assertEquals("t", InboxWorker.prefs(c).getString("token", "")); }

    @Test public void scheduledWhenOnAndGoneWhenOff() throws Exception {
        InboxWorker.start(c); List<WorkInfo> w = WorkManager.getInstance(c).getWorkInfosForUniqueWork(InboxWorker.NAME).get();
        assertEquals(1, w.size()); assertEquals(WorkInfo.State.ENQUEUED, w.get(0).getState());
        InboxWorker.stop(c); Thread.sleep(1000); assertEquals(WorkInfo.State.CANCELLED, WorkManager.getInstance(c).getWorkInfosForUniqueWork(InboxWorker.NAME).get().get(0).getState());
    }

    @Test public void appOpensAndTheScreenReachesTheInbox() throws Exception {
        requests = "{\"q1\":\"{\\\"UserName\\\":\\\"דן\\\",\\\"Kind\\\":\\\"Time\\\",\\\"At\\\":\\\"1\\\"}\"}";
        try (ActivityScenario<MainActivity> a = ActivityScenario.launch(MainActivity.class)) {
            String[] got = { "" };
            for (int i = 0; i < 60 && !got[0].contains("Google"); i++) { Thread.sleep(1000); a.onActivity(x -> x.getBridge().getWebView().evaluateJavascript("document.body.innerText", v -> got[0] = String.valueOf(v))); }
            assertTrue(got[0], got[0].contains("Google"));                                         // מסך הכניסה עלה
            run(); assertEquals("[]", shown().toString());                                          // פתוחה מול ההורה: בלי הודעות
            a.onActivity(x -> x.getBridge().getWebView().evaluateJavascript("window.r='';Capacitor.Plugins.Inbox.test().then(()=>window.r='ok',e=>window.r=String(e))", null));
            for (int i = 0; i < 20 && shown().isEmpty(); i++) Thread.sleep(500);
            assertTrue(shown().toString().contains("כך ייראו"));
            assertEquals(Lifecycle.State.RESUMED, a.getState());
        }
    }
}
