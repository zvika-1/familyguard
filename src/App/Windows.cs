using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FamilyGuard.Core;
using static FamilyGuard.App.Ui;
namespace FamilyGuard.App;

public abstract class BaseWindow : Window
{
    protected BaseWindow()
    {
        Title = "Family Guard";
        FlowDirection = FlowDirection.RightToLeft;
        this.Res(BackgroundProperty, "Bg").Res(ForegroundProperty, "Text").Res(FontFamilyProperty, "Font").Res(FontSizeProperty, "Size");
        Icon = GuardApp.MakeIcon();
    }
}

/// <summary>המסך הראשי: הגדרה ראשונה, מסך הילד, או מסך ההורים.</summary>
public class MainWindow : BaseWindow
{
    readonly Controller _c;
    string _screen = "";
    Action<Status>? _refresh;
    public string? ParentPassword { get; private set; }

    public MainWindow(Controller c)
    {
        _c = c;
        Width = 460; Height = 640; MinWidth = 380; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Set(Card(Text("מתחבר...")));
    }

    void Set(Control c) => Content = new ScrollViewer { Content = new Border { Padding = new(20), Child = c }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public void OnStatus(Response r)
    {
        if (_screen is "parent" or "wizard" or "login") return;
        if (r.Status is not { } st) { _screen = "error"; Set(Card(Title("אין חיבור"), Text(r.Error ?? "", "Danger"))); return; }
        var want = st.NeedsSetup ? st.IsAdmin ? "wizard" : "nosetup" : st.Managed ? "child" : "free";
        if (want != _screen)
        {
            _screen = want; _refresh = null;
            switch (want)
            {
                case "wizard": Wizard(); break;
                case "nosetup": Set(Card(Title("עוד לא הוגדר"), Text("כדי להתחיל, היכנסו ל-Windows בחשבון שהוא מנהל המחשב ופתחו שם את Family Guard."))); break;
                case "free": Set(Col(Card(Title($"שלום {st.DisplayName}"), Text("נכנסתם כהורים, בלי הגבלות. בסיום לחצו על יציאה, כדי שהילדים ייכנסו עם המשתמש שלהם.")), Row(Button("ניהול המשפחה", ShowLogin, Look.Primary), Button("יציאה", SignOut)))); break;
                case "child": Child(st); break;
            }
        }
        _refresh?.Invoke(st);
    }

    // ---------- הגדרה ראשונה ----------
    void Wizard()
    {
        var p1 = Input("לפחות 6 תווים", 280, true); var p2 = Input("שוב, לבדיקה", 280, true);
        var err = Text("", "Danger");
        Set(Col(Title("ברוכים הבאים ל-Family Guard"),
            Card(Text("בחרו סיסמת הורים. איתה מאשרים חריגים ומשנים הגדרות, אז אל תגלו אותה לילדים."),
                Field("סיסמת הורים", p1), Field("אימות סיסמה", p2), err,
                Button("המשך", async () =>
                {
                    if (p1.Text != p2.Text) { err.Text = "הסיסמאות לא זהות"; return; }
                    var r = await _c.Client.Send(new() { Cmd = "setup", NewPassword = p1.Text });
                    if (!r.Ok) { err.Text = r.Error; return; }
                    ShowCode(r.Text!, async () => { ParentPassword = p1.Text; await OpenParent(); });
                }, Look.Primary))));
    }

    void ShowCode(string code, Func<Task> next) => Set(CodeCard(code, next));

    // ---------- מסך הילד ----------
    void Child(Status first)
    {
        var big = Text("", "Accent", "HugeSize", true); big.HorizontalAlignment = HorizontalAlignment.Center;
        var sub = Text("", "Muted"); sub.HorizontalAlignment = HorizontalAlignment.Center;
        var bar = new ProgressBar { Minimum = 0, Height = 10 }.Res(ForegroundProperty, "Accent");
        var net = Muted("");
        var pending = Text("הבקשה נשלחה וממתינה להורים", "Accent");
        var kind = new ComboBox { ItemsSource = new[] { "עוד זמן מחשב", "אינטרנט", "לפתוח תוכנה חסומה" }, SelectedIndex = 0, Width = 280 };
        var app = Input("שם התוכנה, למשל game.exe", 280); app.IsVisible = false;
        kind.SelectionChanged += (_, _) => app.IsVisible = kind.SelectedIndex == 2;
        var why = Input("למה צריך? (לא חובה)", 280);
        var err = Text("", "Danger");
        var theme = new ComboBox { ItemsSource = Themes.All.Select(t => t.Name).ToList(), SelectedIndex = Array.FindIndex(Themes.All, t => t.Id == first.Theme), Width = 280 };
        theme.SelectionChanged += async (_, _) => { var id = Themes.All[theme.SelectedIndex].Id; Themes.Apply(id); await _c.Client.Send(new() { Cmd = "theme", Value = id }); };

        Set(Col(Title($"{Themes.Current.Icon}שלום {first.DisplayName}"),
            Card(big, sub, bar, net, Button("יציאה והחלפת משתמש", SignOut)),
            Card(Text("בקשה מההורים", bold: true), kind, app, why, err, pending,
                Button("שליחת בקשה", async () =>
                {
                    var r = await _c.Client.Send(new() { Cmd = "request", Kind = (GrantKind)(kind.SelectedIndex switch { 0 => 0, 1 => 2, _ => 1 }), Value = app.IsVisible ? app.Text : "", Text = why.Text });
                    err.Text = r.Error; if (r.Ok) why.Text = "";
                    await _c.Poll();
                }, Look.Primary)),
            Card(Field("ערכת נושא", theme)),
            Muted("ההורים רואים כמה זמן השתמשת, אילו תוכנות הפעלת ומה נחסם."),
            Button("כניסת הורים", ShowLogin)));

        _refresh = st =>
        {
            big.Text = st.Paused || st.MinutesLeft is null ? "∞" : st.MinutesLeft >= 60 ? $"{st.MinutesLeft / 60}:{st.MinutesLeft % 60:00}" : st.MinutesLeft.ToString();
            sub.Text = st.Paused ? "ההגבלות מושהות כרגע" : st.MinutesLeft is null ? "אין היום הגבלת זמן" : st.MinutesLeft >= 60 ? "שעות נשארו" : "דקות נשארו";
            bar.IsVisible = st.MinutesLeft is not null;
            bar.Maximum = Math.Max(1, st.UsedToday + (st.MinutesLeft ?? 0)); bar.Value = st.UsedToday;
            net.Text = $"היום השתמשת {Dur(st.UsedToday)}. " + (st.Internet ? "האינטרנט פתוח." : "האינטרנט חסום.");
            pending.IsVisible = st.RequestPending;
        };
    }

    async Task SignOut() { await _c.Client.Send(new() { Cmd = "logout" }); await _c.Poll(); }

    // ---------- כניסת הורים ----------
    public void ShowLogin()
    {
        _screen = "login";
        var p = Input("סיסמת הורים", 280, true); var err = Text("", "Danger");
        async Task Go()
        {
            var r = await _c.Client.Send(new() { Cmd = "view", Password = p.Text });
            if (!r.Ok) { err.Text = r.Error; p.Text = ""; return; }
            ParentPassword = p.Text; await OpenParent();
        }
        p.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await Go(); };
        Set(Col(Title("כניסת הורים"), Card(Field("סיסמה", p), err, Row(Button("כניסה", Go, Look.Primary), Button("חזרה", Back)), Button("שכחתי את הסיסמה", Forgot))));
        Dispatcher.UIThread.Post(() => p.Focus());
    }

    void Forgot()
    {
        var code = Input("XXXX-XXXX-XXXX-XXXX", 280); code.FlowDirection = FlowDirection.LeftToRight;
        var p = Input("לפחות 6 תווים", 280, true); var err = Text("", "Danger");
        Set(Col(Title("שחזור סיסמה"), Card(Field("קוד השחזור שרשמתם בהתקנה", code), Field("סיסמה חדשה", p), err,
            Row(Button("איפוס", async () =>
            {
                var r = await _c.Client.Send(new() { Cmd = "recover", Value = code.Text, NewPassword = p.Text });
                if (!r.Ok) { err.Text = r.Error; return; }
                ShowCode(r.Text!, async () => { ParentPassword = p.Text; await OpenParent(); });
            }, Look.Primary), Button("חזרה", Back)))));
    }

    public async Task OpenParent()
    {
        _screen = "parent";
        var view = new ParentPanel(_c.Client, ParentPassword!, Back);
        Width = Math.Max(Width, 900); Height = Math.Max(Height, 700);
        Content = view;
        await view.Reload();
    }

    void Back() { ParentPassword = null; _screen = ""; Set(Card(Text("רגע..."))); _ = _c.Poll(); }
}

public class ToastWindow : BaseWindow
{
    public ToastWindow(string text)
    {
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; SystemDecorations = SystemDecorations.None;
        SizeToContent = SizeToContent.WidthAndHeight; MaxWidth = 420;
        var b = Card(Text("Family Guard", "Muted", "SmallSize"), Text(text, bold: true), Button("הבנתי", Close));
        b.Res(Border.BorderBrushProperty, "Accent"); b.BorderThickness = new(3);
        Content = b;
        Opened += (_, _) =>
        {
            if (Screens.Primary is not { } s) return;
            var size = PixelSize.FromSize(ClientSize, s.Scaling);
            Position = new(s.WorkingArea.Right - size.Width - 20, s.WorkingArea.Bottom - size.Height - 20);
        };
        DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(20));
    }
}
