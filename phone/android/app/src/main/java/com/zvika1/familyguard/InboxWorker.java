package com.zvika1.familyguard;

import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.Build;
import android.util.Log;
import androidx.annotation.NonNull;
import androidx.core.app.NotificationCompat;
import androidx.core.app.NotificationManagerCompat;
import androidx.work.Constraints;
import androidx.work.ExistingPeriodicWorkPolicy;
import androidx.work.NetworkType;
import androidx.work.PeriodicWorkRequest;
import androidx.work.WorkManager;
import androidx.work.Worker;
import androidx.work.WorkerParameters;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.TimeUnit;

/** רץ בערך כל רבע שעה, גם כשהאפליקציה סגורה, ומציג הודעה על כל דבר חדש. */
public class InboxWorker extends Worker {
    static final String NAME = "inbox", CHANNEL = "family";
    /** האפליקציה פתוחה מול ההורה, ולכן הוא רואה הכול בעצמו. */
    static volatile boolean visible;

    public InboxWorker(@NonNull Context c, @NonNull WorkerParameters p) { super(c, p); }

    /** נשמר בתיקייה הפרטית של האפליקציה, שלא נכללת בגיבוי. */
    static SharedPreferences prefs(Context c) { return c.getSharedPreferences(NAME, Context.MODE_PRIVATE); }

    static void start(Context c) {
        PeriodicWorkRequest r = new PeriodicWorkRequest.Builder(InboxWorker.class, 15, TimeUnit.MINUTES).setInitialDelay(15, TimeUnit.MINUTES)
            .setConstraints(new Constraints.Builder().setRequiredNetworkType(NetworkType.CONNECTED).build()).build();
        WorkManager.getInstance(c).enqueueUniquePeriodicWork(NAME, ExistingPeriodicWorkPolicy.UPDATE, r);
    }
    static void stop(Context c) { WorkManager.getInstance(c).cancelUniqueWork(NAME); prefs(c).edit().clear().apply(); }

    @NonNull @Override public Result doWork() {
        Context c = getApplicationContext(); SharedPreferences p = prefs(c); String token = p.getString("token", "");
        if (visible || token.isEmpty()) return Result.success();
        try {
            List<Inbox.Item> all = new Inbox(p.getString("tokens", Inbox.TOKENS), p.getString("db", ""), p.getString("key", ""), token, p.getString("fid", "")).all();
            if (isStopped() || !token.equals(p.getString("token", ""))) return Result.success();      // כיבו או יצאו בינתיים
            List<Inbox.Item> fresh = Inbox.fresh(all, p.getStringSet("known", new HashSet<>()));
            p.edit().putStringSet("known", Inbox.keys(all)).apply();
            for (Inbox.Item i : fresh.subList(0, Math.min(5, fresh.size()))) show(c, i.key.hashCode(), i.title, i.text);
            if (fresh.size() > 5) show(c, 1, "Family Guard", "ועוד " + (fresh.size() - 5) + " הודעות חדשות");
        } catch (Inbox.SignedOut e) {
            stop(c); show(c, 2, "ההודעות הופסקו", "צריך לפתוח את Family Guard ולהיכנס שוב");
        } catch (Exception e) { Log.w("FamilyGuard", "inbox: " + e.getClass().getSimpleName()); }     // אין רשת? ננסה בפעם הבאה
        return Result.success();
    }

    static void show(Context c, int id, String title, String text) {
        NotificationManagerCompat m = NotificationManagerCompat.from(c);
        if (Build.VERSION.SDK_INT >= 26) c.getSystemService(NotificationManager.class).createNotificationChannel(new NotificationChannel(CHANNEL, "בקשות והתראות", NotificationManager.IMPORTANCE_HIGH));
        PendingIntent open = PendingIntent.getActivity(c, 0, new Intent(c, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        try {
            m.notify(id, new NotificationCompat.Builder(c, CHANNEL).setSmallIcon(R.drawable.ic_shield).setContentTitle(title).setContentText(text)
                .setStyle(new NotificationCompat.BigTextStyle().bigText(text)).setContentIntent(open).setAutoCancel(true)
                .setPriority(NotificationCompat.PRIORITY_HIGH).setVisibility(NotificationCompat.VISIBILITY_PRIVATE).build());
        } catch (SecurityException e) { Log.w("FamilyGuard", "no notification permission"); }
    }
}
