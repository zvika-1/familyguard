package com.zvika1.familyguard;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.Iterator;
import java.util.List;
import java.util.Set;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** בודק בענן אם יש בקשה או התראה שההורה עוד לא ראה. בלי תלות באנדרואיד, כדי שאפשר יהיה לבדוק אותו לבד. */
public class Inbox {
    public static class Item {
        public final String key, title, text;
        Item(String key, String title, String text) { this.key = key; this.title = title; this.text = text; }
    }

    /** הכניסה בוטלה או שההורה הוסר מהמשפחה: אין טעם להמשיך לבדוק. */
    public static class SignedOut extends Exception {}

    static final String TOKENS = "https://securetoken.googleapis.com/v1/token";
    final String tokens, db, apiKey, refresh, family;

    /** db: כתובת המסד. יכולה לכלול ?ns=... בסביבת הדמה. */
    public Inbox(String tokens, String db, String apiKey, String refresh, String family) {
        this.tokens = tokens; this.db = db; this.apiKey = apiKey; this.refresh = refresh; this.family = family;
    }

    /** כל מה שיש עכשיו: בקשות, ואחריהן התראות. */
    public List<Item> all() throws IOException, JSONException, SignedOut {
        String token = token();
        List<Item> out = new ArrayList<>();
        JSONObject requests = object(read("live/requests", token)), alerts = object(read("live/alerts", token));
        for (Iterator<String> i = requests.keys(); i.hasNext(); ) {
            String id = i.next(); JSONObject q = object(requests.optString(id));
            if (q.has("At")) out.add(new Item("r|" + id + "|" + q.optString("At"), "בקשה מ" + q.optString("UserName"), describe(q)));
        }
        for (Iterator<String> i = alerts.keys(); i.hasNext(); ) {
            String dev = i.next(); JSONArray list;
            try { list = new JSONArray(alerts.optString(dev)); } catch (JSONException e) { continue; }
            for (int n = 0; n < list.length(); n++) {
                JSONObject a = list.optJSONObject(n);
                if (a != null) out.add(new Item("a|" + dev + "|" + a.optString("At") + "|" + a.optString("Text"), a.optString("User"), a.optString("Text")));
            }
        }
        return out;
    }

    public static List<Item> fresh(List<Item> all, Set<String> known) {
        List<Item> out = new ArrayList<>();
        for (Item i : all) if (!known.contains(i.key)) out.add(i);
        return out;
    }
    public static Set<String> keys(List<Item> all) { Set<String> s = new HashSet<>(); for (Item i : all) s.add(i.key); return s; }

    static String describe(JSONObject q) {
        if (!q.optString("Task").isEmpty()) return "סיים/ה משימה: " + q.optString("Reason");
        String kind = q.optString("Kind"), what, value = q.optString("Value");
        switch (kind) {
            case "App": what = "תוכנה " + value.replaceAll("(?i)\\.exe$", ""); break;
            case "Site": what = "אתר " + value; break;
            case "Internet": what = "אינטרנט"; break;
            case "Images": what = "הצגת תמונות"; break;
            default: what = "עוד זמן";
        }
        int minutes = q.optInt("Minutes"); String reason = q.optString("Reason");
        return what + (minutes > 0 ? ", " + minutes + " דקות" : "") + (reason.isEmpty() ? "" : ". " + reason);
    }

    /** null, "null" או טקסט לא תקין = ריק. */
    static JSONObject object(String s) { try { return new JSONObject(s); } catch (JSONException e) { return new JSONObject(); } }

    String token() throws IOException, JSONException, SignedOut {
        HttpURLConnection c = open(tokens + "?key=" + apiKey);
        try {
            c.setRequestMethod("POST"); c.setDoOutput(true); c.setRequestProperty("Content-Type", "application/x-www-form-urlencoded");
            c.getOutputStream().write(("grant_type=refresh_token&refresh_token=" + URLEncoder.encode(refresh, "UTF-8")).getBytes("UTF-8"));
            if (c.getResponseCode() == 200) return new JSONObject(text(c.getInputStream())).getString("id_token");
            String error = text(c.getErrorStream());
            if (error.matches("(?s).*(TOKEN_EXPIRED|USER_DISABLED|USER_NOT_FOUND|INVALID_REFRESH_TOKEN).*")) throw new SignedOut();
            throw new IOException("token " + c.getResponseCode());
        } finally { c.disconnect(); }
    }

    String read(String path, String token) throws IOException, SignedOut {
        int q = db.indexOf('?'); String base = (q < 0 ? db : db.substring(0, q)).replaceAll("/+$", ""), more = q < 0 ? "" : "&" + db.substring(q + 1);
        HttpURLConnection c = open(base + "/families/" + family + "/" + path + ".json?auth=" + token + more);
        try {
            int code = c.getResponseCode();
            if (code == 200) return text(c.getInputStream());
            if (code == 401 || code == 403) throw new SignedOut();
            throw new IOException("db " + code);
        } finally { c.disconnect(); }
    }

    static HttpURLConnection open(String url) throws IOException {
        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection(); c.setConnectTimeout(15000); c.setReadTimeout(20000); return c;
    }
    static String text(InputStream in) throws IOException {
        if (in == null) return "";
        ByteArrayOutputStream b = new ByteArrayOutputStream(); byte[] buf = new byte[8192]; int n;
        while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        return b.toString("UTF-8");
    }
}
