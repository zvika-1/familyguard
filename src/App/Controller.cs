using Avalonia.Threading;
using FamilyGuard.Core;
namespace FamilyGuard.App;

/// <summary>שואל את השירות כל 2 שניות ומעדכן את החלונות.</summary>
public class Controller
{
    public IClient Client { get; }
    public Controller(IClient client) { Client = client; _shield = new(this); Images = new(this); }
    public ImageGuard Images { get; }
    MainWindow? _main;
    WidgetWindow? _widget;
    readonly LoginShield _shield;

    public void Start(bool show)
    {
        if (show) ShowMain();
        DispatcherTimer.Run(() => { _ = Poll(); return true; }, TimeSpan.FromSeconds(2));
        _ = Poll();
        if (Program.ShowSignal is { } s)
            new Thread(() => { while (true) { s.WaitOne(); Dispatcher.UIThread.Post(ShowMain); } }) { IsBackground = true }.Start();
    }

    public void ShowMain()
    {
        if (_shield.Active) return;
        if (_main is null) { _main = new(this); _main.Closed += (_, _) => _main = null; }
        _main.Show(); _main.Activate();
    }

    bool _busy;
    public async Task Poll()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var r = await Client.Send(new() { Cmd = "status" });
            _main?.OnStatus(r);
            if (r.Status is not { } st) return;
            if (st.Theme != Themes.Current.Id) Themes.Apply(st.Theme);
            if (!st.NeedsLogin) foreach (var n in st.Notices) new ToastWindow(n).Show();
            BlockedSite(st);
            if (st.NeedsLogin) { _main?.Close(); _shield.Show(st); }     // סוגר גם מסך הורים שנשאר פתוח
            else _shield.Hide();
            Widget(st);
            await Images.Set(st.NeedsLogin ? ImageLevel.Off : st.Images);
        }
        finally { _busy = false; }
    }

    /// <summary>הכותרת של החלון שהילד רואה עכשיו. להחלפה בבדיקות.</summary>
    public static Func<string> FrontTitle = Front.Title;
    readonly Dictionary<string, DateTime> _told = new();
    /// <summary>
    /// אתרים נחסמים גם כשדף אחר טוען אותם ברקע, ועל זה לא מודיעים. כשהילד עצמו פתח אתר חסום,
    /// הדפדפן כותב את הכתובת שלו בכותרת החלון, ואז מסבירים למה ומציעים לבקש.
    /// </summary>
    public ToastWindow? BlockedSite(Status st)
    {
        if (st.NeedsLogin || st.BlockedSites.Count == 0) return null;
        var title = FrontTitle();
        if (st.BlockedSites.FirstOrDefault(b => title.Contains(b.Site, StringComparison.OrdinalIgnoreCase)) is not { } hit) return null;
        if (_told.TryGetValue(hit.Site, out var t) && DateTime.UtcNow - t < TimeSpan.FromMinutes(2)) return null;
        _told[hit.Site] = DateTime.UtcNow;
        var w = new ToastWindow($"האתר {hit.Site} חסום: {hit.Reason}", "נחסם בטעות? לבקש מההורים", async () =>
        {
            var r = await Client.Send(new() { Cmd = "request", Kind = GrantKind.Site, Value = hit.Site, Minutes = 30 });
            return r.Ok ? "הבקשה נשלחה להורים" : r.Error ?? "";
        });
        w.Show(); return w;
    }

    /// <summary>הריבוע מוצג רק כשילד או אורח מחוברים.</summary>
    void Widget(Status st)
    {
        var want = !st.NeedsLogin && !st.NeedsSetup && st.Managed ? st.DisplayName : null;
        if (_widget is not null && _widget.User != want) { _widget.Release(); _widget = null; }
        if (want is null) return;
        if (_widget is null) { _widget = new(this, st); _widget.Show(); } else _widget.OnStatus(st);
    }
}

static class Front
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int max);
    public static string Title()
    {
        if (!OperatingSystem.IsWindows()) return "";
        var s = new System.Text.StringBuilder(300); GetWindowText(GetForegroundWindow(), s, s.Capacity); return s.ToString();
    }
}
