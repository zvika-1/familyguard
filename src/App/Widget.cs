using System.Text.Json;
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

/// <summary>הריבוע הקטן של הילד: כמה השתמש, כמה נשאר, ובקשות מההורים. נגרר, מתקפל וננעץ מעל התוכנות.</summary>
public class WidgetWindow : BaseWindow
{
    public class Place { public int X { get; set; } public int Y { get; set; } public bool Placed { get; set; } public bool Pinned { get; set; } = true; public bool Small { get; set; } }

    readonly Controller _c; readonly string _file; bool _asking, _allowClose, _ready; Status? _st;
    readonly TextBlock _left = Text("", "Accent", "TitleSize", true), _label = Muted(""), _used = Text("", "Text", "SmallSize"), _limited = Text("", "Danger", "SmallSize", true), _pending = Text("הבקשה נשלחה וממתינה להורים", "Accent", "SmallSize");
    readonly ProgressBar _bar = new ProgressBar { Minimum = 0, Height = 6, MinWidth = 0 }.Res(ForegroundProperty, "Accent");
    readonly StackPanel _details, _form; readonly HomeworkSwitch _hw; readonly TasksBox _tasks; readonly Button _pin, _fold, _ask;
    public Place State { get; }
    public string User { get; }

    public WidgetWindow(Controller c, Status first, string? folder = null)
    {
        (_c, User) = (c, first.DisplayName);
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FamilyGuard");
        // כל ילד והמקום שלו, גם כשכולם באותו חשבון Windows
        _file = Path.Combine(folder, "widget-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(User)))[..12] + ".json");
        State = Load();

        SystemDecorations = SystemDecorations.None; CanResize = false; ShowActivated = false; ShowInTaskbar = true;
        SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
        Closing += (_, e) => e.Cancel = !_allowClose && e.CloseReason != WindowCloseReason.OSShutdown;

        _pin = Tool(() => { State.Pinned = !State.Pinned; Apply(); });
        _fold = Tool(() => { State.Small = !State.Small; _asking = false; Apply(); });
        _ask = Button("בקשה מההורים", () => { _asking = !_asking; if (_asking) { _form.Children.Clear(); _form.Children.AddRange(RequestForm(c, 220, () => { _asking = false; Apply(); }, _st)); } Apply(); }, Look.Primary); _ask.HorizontalAlignment = HorizontalAlignment.Stretch; _ask.HorizontalContentAlignment = HorizontalAlignment.Center;
        var head = new DockPanel { Background = Brushes.Transparent, Cursor = new(StandardCursorType.SizeAll) };       // גוררים מכאן
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _pin, _fold } };
        DockPanel.SetDock(tools, Dock.Right);           // בכיוון עברית: הקצה השמאלי
        var time = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _left, _label } }; time.Margin = new(0, 0, 14, 0);
        head.Children.Add(tools); head.Children.Add(time);
        head.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };

        _form = Col();
        _hw = new(c); _tasks = new(c, 220) { Changed = Apply };
        _details = Col(_bar, _used, _limited, _hw.View, _tasks.View, _pending, _ask, _form, ExitButtons(c)); _details.Spacing = 6; _details.Width = 236;
        var card = Card(head, _details); card.Padding = new(12, 8); card.Res(Border.BorderBrushProperty, "Accent"); card.BorderThickness = new(2);
        Content = card;

        Opened += (_, _) => { Dispatcher.UIThread.Post(() => { Fit(); _ready = true; }, DispatcherPriority.Background); };
        SizeChanged += (_, _) => { if (_ready) Fit(); };
        PositionChanged += (_, e) => { if (!_ready) return; (State.X, State.Y, State.Placed) = (e.Point.X, e.Point.Y, true); SaveSoon(); };
        OnStatus(first); Apply();
    }

    static Button Tool(Action click)
    {
        var b = Button("", click); b.Padding = new(6, 1); b.MinWidth = 30; b.HorizontalContentAlignment = HorizontalAlignment.Center;
        return b.Res(FontSizeProperty, "SmallSize");
    }
    static void Label(Button b, string text, string tip) { b.Content = text; ToolTip.SetTip(b, tip); Avalonia.Automation.AutomationProperties.SetName(b, tip); }

    void Apply()
    {
        Topmost = State.Pinned;
        Label(_pin, State.Pinned ? "נעוץ" : "נעיצה", State.Pinned ? "נעוץ מעל התוכנות. לחיצה משחררת" : "לנעוץ מעל כל התוכנות");
        Label(_fold, State.Small ? "+" : "−", State.Small ? "להגדיל" : "להקטין");
        _details.IsVisible = !State.Small; _form.IsVisible = _asking; _ask.Content = _asking ? "ביטול הבקשה" : "בקשה מההורים";
        SaveSoon();
    }

    public void OnStatus(Status st)
    {
        _st = st;
        bool free = st.Paused || st.MinutesLeft is null;
        _left.Text = free ? "∞" : Clock(st.MinutesLeft!.Value); _label.Text = free ? "בלי הגבלה" : "נשאר";
        _used.Text = $"היום השתמשת {Clock(st.UsedToday)}" + (st.Internet ? "" : st.SitesOnly ? " · האינטרנט חסום, חוץ מאתר שאושר" : " · האינטרנט חסום");
        _bar.IsVisible = !free; _bar.Maximum = Math.Max(1, st.UsedToday + (st.MinutesLeft ?? 0)); _bar.Value = st.UsedToday;
        _limited.Text = st.Limited; _limited.IsVisible = st.Limited is not null;
        _pending.IsVisible = st.RequestPending; _hw.OnStatus(st); _tasks.OnStatus(st);
    }
    static string Clock(double minutes) { int m = (int)minutes; return $"{m / 60}:{m % 60:00}"; }

    /// <summary>שומר את הריבוע בתוך המסך, גם אחרי שניתקו צג או שהוא גדל.</summary>
    void Fit()
    {
        var all = Screens.All; if (all.Count == 0) return;
        var at = new PixelPoint(State.X, State.Y);
        var s = (State.Placed ? all.FirstOrDefault(x => x.Bounds.Contains(at)) : null) ?? Screens.Primary ?? all[0];
        var size = PixelSize.FromSize(ClientSize, s.Scaling); var a = s.WorkingArea;
        if (!State.Placed || !s.Bounds.Contains(at)) at = new(a.Right - size.Width - 20, a.Y + 20);
        var to = new PixelPoint(Math.Clamp(at.X, a.X, Math.Max(a.X, a.Right - size.Width)), Math.Clamp(at.Y, a.Y, Math.Max(a.Y, a.Bottom - size.Height)));
        if (Position != to) Position = to;
    }

    Place Load()
    {
        try { return JsonSerializer.Deserialize<Place>(File.ReadAllText(_file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
    DispatcherTimer? _timer;
    void SaveSoon()                                     // בזמן גרירה יש עשרות שינויים בשנייה
    {
        if (_timer is null) { _timer = new() { Interval = TimeSpan.FromSeconds(1) }; _timer.Tick += (_, _) => { _timer.Stop(); Save(); }; }
        _timer.Stop(); _timer.Start();
    }
    void Save()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(_file)!); File.WriteAllText(_file, JsonSerializer.Serialize(State)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }       // לא נורא: פשוט לא ייזכר
    }
    public void Release() { _timer?.Stop(); Save(); _allowClose = true; Close(); }
}
