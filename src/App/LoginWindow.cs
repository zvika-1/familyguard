using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FamilyGuard.Core;
using static FamilyGuard.App.Ui;
namespace FamilyGuard.App;

/// <summary>חלון שמכסה מסך שלם ולא נסגר בידי המשתמש.</summary>
public class CoverWindow : BaseWindow
{
    bool _allowClose;
    public CoverWindow()
    {
        Topmost = true; ShowInTaskbar = false; SystemDecorations = SystemDecorations.None; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Closing += (_, e) => e.Cancel = !_allowClose && e.CloseReason != WindowCloseReason.OSShutdown;
    }
    public void Release() { _allowClose = true; Close(); }
}

/// <summary>מסך הכניסה: כל אחד בוחר את השם שלו ומזין סיסמה.</summary>
public class LoginWindow : CoverWindow
{
    static readonly string[] Colors = ["#1F62D0", "#B3365B", "#2F7A4D", "#8A4FBF", "#B85A12", "#0F7A8A", "#6B5B2E", "#A33A3A", "#4456B8", "#566270"];
    readonly Controller _c;
    readonly ContentControl _body = new() { HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly TextBlock _clock = Text("", "Muted");
    string _shown = ""; Status _st = new(); bool _choosing;

    public LoginWindow(Controller c)
    {
        _c = c;
        var off = Button("כיבוי המחשב", ShutDown);
        var bottom = Row(off, _clock); bottom.HorizontalAlignment = HorizontalAlignment.Center; bottom.Margin = new(0, 0, 0, 24);
        DockPanel.SetDock(bottom, Dock.Bottom);
        _body.HorizontalAlignment = HorizontalAlignment.Center; _body.VerticalAlignment = VerticalAlignment.Center;
        Content = new DockPanel { Children = { bottom, new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } };
    }

    public void OnStatus(Status st)
    {
        _st = st;
        _clock.Text = DateTime.Now.ToString("HH:mm · dd/MM/yyyy");
        var key = Json.To(st.LoginUsers) + st.LoginMessage;
        if (key == _shown || (_shown != "" && !_choosing)) return;      // לא מוחקים למישהו באמצע הקלדה
        _shown = key; Choose();
    }

    void Choose()
    {
        _choosing = true;
        var tiles = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 860 };
        int i = 0;
        foreach (var u in _st.LoginUsers) tiles.Children.Add(Tile(u.Name, Colors[i++ % Colors.Length], () => u.NeedsPassword || u.Homework ? Ask(u) : Enter(u, "", Text(""), null)));
        tiles.Children.Add(Tile("הורים", "#33404F", () => Ask(new(Guard.ParentId, "הורים", true))));
        var title = Title("מי נכנס למחשב?"); title.HorizontalAlignment = HorizontalAlignment.Center;
        var col = Col(title); col.Spacing = 24;
        if (_st.LoginMessage is { } m) { var t = Text(m, "Danger", bold: true); t.HorizontalAlignment = HorizontalAlignment.Center; col.Children.Add(t); }
        col.Children.Add(tiles);
        _body.Content = col;
    }

    static Button Tile(string name, string color, Func<Task> click)
    {
        var label = Text(name, bold: true); label.HorizontalAlignment = HorizontalAlignment.Center; label.TextAlignment = TextAlignment.Center; label.MaxWidth = 130;
        var b = Button("", click);
        b.Content = new StackPanel { Spacing = 10, Children = { Avatar(name, color), label } };
        b.Width = 160; b.MinHeight = 160; b.Margin = new(10); b.Tag = name;
        b.HorizontalContentAlignment = HorizontalAlignment.Center; b.VerticalContentAlignment = VerticalAlignment.Center;
        return b.Res(TemplatedControl.CornerRadiusProperty, "Radius");
    }
    static Border Avatar(string name, string color) => new()
    {
        Width = 76, Height = 76, CornerRadius = new(38), Background = new SolidColorBrush(Color.Parse(color)), HorizontalAlignment = HorizontalAlignment.Center,
        Child = new TextBlock { Text = name[..1], FontSize = 36, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
    };

    Task Ask(LoginUser u)
    {
        _choosing = false;
        var p = Input("סיסמה", 300, true); var err = Text("", "Danger"); var extra = Col();
        Task Go() => Enter(u, p.Text ?? "", err, extra);
        var go = Row(Button("כניסה", Go, Look.Primary));
        if (u.Homework) go.Children.Add(Button("כניסה לשיעורי בית", () => Enter(u, p.Text ?? "", err, extra, true)));
        go.Children.Add(Button("חזרה", Choose)); foreach (var b in go.Children) b.Margin = new(0, 3, 8, 3);
        var pass = Field(u.Id == Guard.ParentId ? "סיסמת הורים" : "סיסמה", p); pass.IsVisible = u.NeedsPassword;
        p.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Go(); };
        var card = Card(Title(u.Name), pass, err, go, extra);
        if (u.Id == Guard.ParentId) extra.Children.Add(Button("שכחתי את הסיסמה", Forgot));
        card.Width = 420; _body.Content = card;
        Dispatcher.UIThread.Post(() => p.Focus());
        return Task.CompletedTask;
    }

    async Task Enter(LoginUser u, string pw, TextBlock err, StackPanel? extra, bool homework = false)
    {
        var r = await _c.Client.Send(new() { Cmd = "login", UserId = u.Id, Password = pw, On = homework });
        if (r.Ok) { await _c.Poll(); return; }
        if (r.Denied) { NoTime(u, pw, r.Error!, homework, r.Rewards); return; }
        if (extra is null) { _st.LoginMessage = r.Error; Choose(); }
        err.Text = r.Error;
    }

    /// <summary>הסיסמה נכונה אבל אסור להיכנס עכשיו: מבקשים עוד זמן, או שהורה מאשר במקום.</summary>
    void NoTime(LoginUser u, string pw, string reason, bool homework, List<RewardInfo> rewards)
    {
        _choosing = false;
        var why = Input("למה צריך עוד זמן? (לא חובה)", 300); var sent = Text("", "Accent");
        var pp = Input("סיסמת הורים", 300, true); var err = Text("", "Danger");
        Button Add(int m) => Button($"עוד {m} דקות", async () =>
        {
            var g = await _c.Client.Send(new() { Cmd = "grant", UserId = u.Id, Password = pp.Text, Minutes = m });
            if (!g.Ok) { err.Text = g.Error; pp.Text = ""; return; }
            await Enter(u, pw, err, null, homework);
        }, Look.Primary);
        var col = Col(Card(Title($"{u.Name}, {reason}"), Text("אפשר לבקש מההורים עוד זמן:"), why, sent,
                Button("שליחת בקשה", async () =>
                {
                    var r = await _c.Client.Send(new() { Cmd = "request", UserId = u.Id, Password = pw, Text = why.Text });
                    sent.Text = r.Ok ? "הבקשה נשלחה להורים" : r.Error;
                })),
            Card(Text("הורה ליד המחשב?", bold: true), pp, err, Row(Add(15), Add(30), Add(60))),
            Button("חזרה", Choose));
        if (rewards.Count > 0)
        {
            var note = Text("", "Danger"); var row = Row();
            foreach (var w in rewards.Take(4)) row.Children.Add(Button($"{w.Minutes} דק׳ · {w.Text}", async () =>
            {
                var g = await _c.Client.Send(new() { Cmd = "usereward", UserId = u.Id, Password = pw, Value = w.Id });
                if (!g.Ok) { note.Text = g.Error; return; }
                await Enter(u, pw, note, null, homework);
            }, Look.Primary));
            foreach (var b in row.Children) b.Margin = new(0, 3, 8, 3);
            col.Children.Insert(1, Card(Text("יש לך פרסים. להשתמש באחד מהם?", bold: true), row, note));
        }
        if (u.Homework && !homework) col.Children.Insert(1, Button("כניסה לשיעורי בית", () => Enter(u, pw, err, null, true), Look.Primary));
        col.Width = 460; _body.Content = col;
    }

    void Forgot()
    {
        var code = Input("XXXX-XXXX-XXXX-XXXX", 300); code.FlowDirection = FlowDirection.LeftToRight;
        var p = Input("לפחות 6 תווים", 300, true); var err = Text("", "Danger");
        var card = Card(Title("שחזור סיסמת הורים"), Field("קוד השחזור שרשמתם בהתקנה", code), Field("סיסמה חדשה", p), err,
            Row(Button("איפוס", async () =>
            {
                var r = await _c.Client.Send(new() { Cmd = "recover", Value = code.Text, NewPassword = p.Text });
                if (!r.Ok) { err.Text = r.Error; return; }
                var c = CodeCard(r.Text!, () => { Choose(); return Task.CompletedTask; }); c.Width = 440; _body.Content = c;
            }, Look.Primary), Button("חזרה", Choose)));
        card.Width = 440; _body.Content = card;
    }
}

/// <summary>מנהל את מסך הכניסה על כל הצגים, וחוסם קיצורי מקלדת שעוקפים אותו.</summary>
public class LoginShield(Controller c)
{
    LoginWindow? _login; readonly List<CoverWindow> _covers = new(); string _layout = "";
    public bool Active => _login is not null;

    public void Show(Status st)
    {
        if (_login is null) { _login = new(c); _login.Show(); KeyBlock.On(); }
        var screens = _login.Screens.All.OrderByDescending(s => s.IsPrimary).ToList();
        var layout = string.Join("|", screens.Select(s => s.Bounds + "x" + s.Scaling));
        if (layout != _layout && screens.Count > 0)        // חיברו או ניתקו צג
        {
            _layout = layout;
            _covers.ForEach(w => w.Release()); _covers.Clear();
            foreach (var s in screens.Skip(1)) { var w = new CoverWindow { ShowActivated = false }; w.Show(); Fit(w, s); _covers.Add(w); }
            Fit(_login, screens[0]);
        }
        FullScreen.Ensure(_login); _covers.ForEach(FullScreen.Ensure);
        _login.OnStatus(st);
        if (!_login.IsActive) { _login.Topmost = false; _login.Topmost = true; _login.Activate(); }
    }

    static void Fit(Window w, Avalonia.Platform.Screen s)
    { w.Position = s.Bounds.Position; w.Width = s.Bounds.Width / s.Scaling; w.Height = s.Bounds.Height / s.Scaling; }

    public void Hide()
    {
        if (_login is null) return;
        KeyBlock.Off(); _login.Release(); _login = null;
        _covers.ForEach(w => w.Release()); _covers.Clear(); _layout = "";
    }
}

/// <summary>
/// שואל את Windows עצמו אם החלון באמת מכסה את כל הצג, ומתקן אם לא: גודל המסך יכול להשתנות
/// תוך כדי הכניסה, ותוכנה אחרת יכולה להקטין את החלון.
/// </summary>
static class FullScreen
{
    [StructLayout(LayoutKind.Sequential)] record struct Rect(int L, int T, int R, int B);
    [StructLayout(LayoutKind.Sequential)] struct Monitor { public int Size; public Rect All, Work; public uint Flags; }
    [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32")] static extern bool GetMonitorInfoW(IntPtr m, ref Monitor info);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);

    public static void Ensure(Window w)
    {
        if (!OperatingSystem.IsWindows() || w.TryGetPlatformHandle()?.Handle is not { } h || h == IntPtr.Zero) return;
        if (IsIconic(h)) ShowWindow(h, 9);
        var m = new Monitor { Size = Marshal.SizeOf<Monitor>() };
        if (!GetMonitorInfoW(MonitorFromWindow(h, 2), ref m) || !GetWindowRect(h, out var now) || now == m.All) return;
        SetWindowPos(h, -1, m.All.L, m.All.T, m.All.R - m.All.L, m.All.B - m.All.T, 0x10);     // -1 = מעל הכול, 0x10 = בלי לחטוף מיקוד
    }
}

/// <summary>בזמן מסך הכניסה: Alt+Tab, מקש Windows, Alt+F4 ודומיהם לא פועלים. החלפת שפה (Alt+Shift) כן.</summary>
static class KeyBlock
{
    delegate IntPtr Hook(int code, IntPtr w, IntPtr l);
    [DllImport("user32", SetLastError = true)] static extern IntPtr SetWindowsHookExW(int id, Hook h, IntPtr mod, int thread);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? n);
    static IntPtr _h; static readonly Hook Proc = OnKey;

    public static void On() { if (OperatingSystem.IsWindows() && _h == IntPtr.Zero) _h = SetWindowsHookExW(13, Proc, GetModuleHandleW(null), 0); }
    public static void Off() { if (_h != IntPtr.Zero) { UnhookWindowsHookEx(_h); _h = IntPtr.Zero; } }

    static IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code == 0)
        {
            int vk = Marshal.ReadInt32(l); bool alt = (Marshal.ReadInt32(l, 8) & 0x20) != 0, ctrl = GetAsyncKeyState(0x11) < 0;
            const int tab = 9, esc = 0x1B, f4 = 0x73, lwin = 0x5B, rwin = 0x5C;
            if (vk is lwin or rwin || (alt && vk is tab or esc or f4) || (ctrl && vk == esc)) return 1;
        }
        return CallNextHookEx(_h, code, w, l);
    }
}
