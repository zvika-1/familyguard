using Avalonia.Threading;
using FamilyGuard.Core;
namespace FamilyGuard.App;

/// <summary>שואל את השירות כל 2 שניות ומעדכן את החלונות.</summary>
public class Controller
{
    public IClient Client { get; }
    public Controller(IClient client) { Client = client; _shield = new(this); }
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
            if (st.NeedsLogin) { _main?.Close(); _shield.Show(st); }     // סוגר גם מסך הורים שנשאר פתוח
            else _shield.Hide();
            Widget(st);
        }
        finally { _busy = false; }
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
