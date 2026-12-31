using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using FamilyGuard.Core;
namespace FamilyGuard.App;

/// <summary>אבני בניין קטנות, כולן צבועות לפי ערכת הנושא הנוכחית.</summary>
public static class Ui
{
    public static T Res<T>(this T c, AvaloniaProperty p, string key) where T : StyledElement
    { c[!p] = new DynamicResourceExtension(key); return c; }

    public static TextBlock Text(string s, string color = "Text", string size = "Size", bool bold = false) =>
        new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center }
            .Res(TextBlock.ForegroundProperty, color).Res(TextBlock.FontSizeProperty, size);
    public static TextBlock Title(string s) => Text(s, size: "TitleSize", bold: true);
    public static TextBlock Muted(string s) => Text(s, "Muted", "SmallSize");

    public static StackPanel Col(params Control[] c) { var p = new StackPanel { Spacing = 10 }; p.Children.AddRange(c); return p; }
    public static WrapPanel Row(params Control[] c)
    {
        var p = new WrapPanel();
        foreach (var x in c) { if (x.Margin == default) x.Margin = new(0, 3, 8, 3); p.Children.Add(x); }
        return p;
    }
    public static Border Card(params Control[] c) =>
        new Border { Padding = new(18), BorderThickness = new(1), Child = Col(c) }
            .Res(Border.BackgroundProperty, "Card").Res(Border.BorderBrushProperty, "Line").Res(Border.CornerRadiusProperty, "Radius");

    public enum Look { Plain, Primary, Danger }
    public static Button Button(string s, Func<Task> click, Look look = Look.Plain)
    {
        var b = new Button { Content = s, Padding = new(14, 7), BorderThickness = new(1) }.Res(TemplatedControl.CornerRadiusProperty, "SmallRadius");
        if (look != Look.Plain) b.Classes.Add(look == Look.Primary ? "primary" : "danger");
        b.Click += async (_, _) => { b.IsEnabled = false; try { await click(); } finally { b.IsEnabled = true; } };
        return b;
    }
    public static Button Button(string s, Action click, Look look = Look.Plain) => Button(s, () => { click(); return Task.CompletedTask; }, look);

    public static TextBox Input(string hint, double width = 220, bool password = false, string text = "") =>
        new() { Watermark = hint, Width = width, Text = text, PasswordChar = password ? '•' : '\0', HorizontalAlignment = HorizontalAlignment.Left };
    public static Control Field(string label, Control c) { var p = Col(Text(label, size: "SmallSize", bold: true), c); p.Spacing = 4; return p; }
    /// <summary>רשימת אתרים, אחד בכל שורה.</summary>
    public static TextBox SiteBox(IEnumerable<string> sites) => new() { Watermark = "example.com", Text = string.Join("\n", sites), AcceptsReturn = true, FlowDirection = FlowDirection.LeftToRight, Width = 380, MinHeight = 90, MaxHeight = 220, HorizontalAlignment = HorizontalAlignment.Left };
    public static CheckBox Check(string s, bool on) => new() { Content = Text(s), IsChecked = on };

    public static Border CodeCard(string code, Func<Task> next)
    {
        var ok = Check("רשמתי את הקוד במקום שהילדים לא יראו", false);
        var go = Button("סיום", next, Look.Primary); go.IsEnabled = false;
        ok.IsCheckedChanged += (_, _) => go.IsEnabled = ok.IsChecked == true;
        return Card(Title("קוד השחזור שלכם"), Text("אם תשכחו את סיסמת ההורים, רק הקוד הזה יחזיר לכם גישה. הוא מוצג פעם אחת."),
            new SelectableTextBlock { Text = code, FlowDirection = FlowDirection.LeftToRight, FontWeight = FontWeight.Bold, TextAlignment = TextAlignment.Center }.Res(TextBlock.FontSizeProperty, "TitleSize"), ok, go);
    }

    /// <summary>להחלפה בבדיקות. בלי כפייה: Windows נותן לשמור עבודה פתוחה.</summary>
    public static Action ShutDown = () => { if (OperatingSystem.IsWindows() && !Program.Demo) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true }); };

    /// <summary>יציאה מהמשתמש וכיבוי המחשב. הכיבוי דורש לחיצה שנייה, כדי שלא יקרה בטעות.</summary>
    public static WrapPanel ExitButtons(Controller c)
    {
        Button off = null!; bool sure = false;
        off = Button("כיבוי המחשב", () =>
        {
            if (sure) { ShutDown(); return; }
            sure = true; off.Content = "לכבות? ללחוץ שוב";
            Avalonia.Threading.DispatcherTimer.RunOnce(() => { sure = false; off.Content = "כיבוי המחשב"; }, TimeSpan.FromSeconds(5));
        });
        return Row(Button("יציאה", async () => { await c.Client.Send(new() { Cmd = "logout" }); await c.Poll(); }), off);
    }

    /// <summary>מעבר לשיעורי בית ובחזרה. מוצג רק אם ההורים בחרו לזה תוכנות, או כשהמצב דלוק.</summary>
    public class HomeworkSwitch
    {
        readonly TextBlock _on = Text("", "Accent", "SmallSize", true), _err = Text("", "Danger", "SmallSize"); readonly Button _go; bool _chosen;
        public StackPanel View { get; }
        public HomeworkSwitch(Controller c)
        {
            _go = Button("", async () => { var r = await c.Client.Send(new() { Cmd = "homework", On = !_chosen }); _err.Text = r.Error; await c.Poll(); });
            View = Col(_on, _go, _err); View.Spacing = 6;
        }
        public void OnStatus(Status st)
        {
            _chosen = st.HomeworkChosen; _on.Text = st.Homework; _on.IsVisible = st.Homework is not null;
            _go.IsVisible = st.HomeworkChosen || st.HomeworkOffer; _go.Content = _chosen ? "סיום שיעורי בית" : "מעבר לשיעורי בית";
            _err.IsVisible = !string.IsNullOrEmpty(_err.Text) && _go.IsVisible; View.IsVisible = _on.IsVisible || _go.IsVisible;
        }
    }

    /// <summary>המשימות של הילד והפרסים שהרוויח. מוצג רק אם יש כאלה.</summary>
    public class TasksBox
    {
        readonly Controller _c; readonly Button _open; readonly StackPanel _list; readonly TextBlock _msg = Text("", "Accent", "SmallSize"); bool _on, _own; string _key = "";
        public StackPanel View { get; }
        public Action Changed = () => { };
        public TasksBox(Controller c, double width)
        {
            _c = c; _msg.MaxWidth = width; _list = Col(); _list.Spacing = 6; _list.IsVisible = false;
            _open = Button("", () => { _on = !_on; _list.IsVisible = _on; Changed(); }); _open.HorizontalAlignment = HorizontalAlignment.Stretch; _open.HorizontalContentAlignment = HorizontalAlignment.Center;
            View = Col(_open, _list); View.Spacing = 6; View.IsVisible = false;
        }
        public void OnStatus(Status st)
        {
            View.IsVisible = st.Tasks.Count + st.Rewards.Count > 0;
            var key = string.Join("|", st.Tasks) + "#" + string.Join("|", st.Rewards); if (key == _key) return; _key = key; if (!_own) _msg.Text = "";
            _open.Content = st.Rewards.Count > 0 ? $"משימות ופרסים ({st.Rewards.Count})" : "משימות ופרסים";
            _list.Children.Clear();
            Button Act(string text, string cmd, string id, string ok, Look look) => Button(text, async () => { var r = await _c.Client.Send(new() { Cmd = cmd, Value = id }); _msg.Text = r.Ok ? ok : r.Error; _msg.Res(TextBlock.ForegroundProperty, r.Ok ? "Accent" : "Danger"); _own = true; try { await _c.Poll(); } finally { _own = false; } }, look);
            foreach (var r in st.Rewards) _list.Children.Add(Col(Text(r.Text, size: "SmallSize"), Act($"להשתמש ב-{r.Minutes} דק׳", "usereward", r.Id, "הזמן נוסף", Look.Primary)));
            foreach (var t in st.Tasks)
                _list.Children.Add(Col(Text($"{t.Name} · {t.Minutes} דק׳", size: "SmallSize"), t.State switch { "pending" => Muted("ממתין לאישור ההורים"), "done" => Muted("אושר היום"), _ => Act("עשיתי", "taskdone", t.Id, "נשלח להורים", Look.Plain) }));
            foreach (var x in _list.Children.OfType<StackPanel>()) x.Spacing = 2;
            _list.Children.Add(_msg);
        }
    }

    /// <summary>טופס הבקשה של הילד. משותף למסך הראשי ולריבוע הקטן.</summary>
    public static Control[] RequestForm(Controller c, double width, Action sent, Status? st = null)
    {
        // אתרים שנחסמו בדקות האחרונות: לחיצה ממלאת את הבקשה
        var recent = new WrapPanel { MaxWidth = width, IsVisible = false };
        var kind = new ComboBox { ItemsSource = new[] { "עוד זמן מחשב", "אתר", "תוכנה", "אינטרנט" }.Concat(st?.HidesImages == true ? ["הצגת תמונות"] : []).ToList(), SelectedIndex = 0, Width = width };
        var mins = new ComboBox { ItemsSource = new[] { "15 דקות", "30 דקות", "שעה" }, SelectedIndex = 1, Width = width };
        var what = Input("", width); what.FlowDirection = FlowDirection.LeftToRight; what.IsVisible = false;
        foreach (var b in st?.BlockedSites ?? []) { var x = Button(b.Site, () => what.Text = b.Site); x.Margin = new(0, 2, 6, 2); ToolTip.SetTip(x, b.Reason); recent.Children.Add(x); }
        kind.SelectionChanged += (_, _) => { recent.IsVisible = kind.SelectedIndex == 1 && recent.Children.Count > 0; what.IsVisible = kind.SelectedIndex is 1 or 2 or 4; what.Watermark = kind.SelectedIndex switch { 1 => "www.example.com", 2 => "game.exe", _ => "קישור לתמונה (לא חובה)" }; };
        var why = Input("למה צריך? (לא חובה)", width); var err = Text("", "Danger", "SmallSize"); err.MaxWidth = width;
        return [kind, recent, what, mins, why, err, Button("שליחת בקשה", async () =>
        {
            if (kind.SelectedIndex is 1 or 2 && string.IsNullOrWhiteSpace(what.Text)) { err.Text = kind.SelectedIndex == 1 ? "צריך לכתוב איזה אתר" : "צריך לכתוב איזו תוכנה"; return; }
            var r = await c.Client.Send(new() { Cmd = "request", Text = why.Text, Minutes = new[] { 15, 30, 60 }[mins.SelectedIndex], Value = what.IsVisible ? (what.Text ?? "").Trim() : "",
                Kind = kind.SelectedIndex switch { 0 => GrantKind.Time, 1 => GrantKind.Site, 2 => GrantKind.App, 4 => GrantKind.Images, _ => GrantKind.Internet } });
            err.Text = r.Error; if (!r.Ok) return;
            why.Text = what.Text = ""; sent(); await c.Poll();
        }, Look.Primary)];
    }

    public static string Dur(double minutes)
    {
        int m = (int)Math.Round(minutes);
        return m < 60 ? $"{m} דק׳" : m % 60 == 0 ? $"{m / 60} שע׳" : $"{m / 60} שע׳ ו-{m % 60} דק׳";
    }
}
