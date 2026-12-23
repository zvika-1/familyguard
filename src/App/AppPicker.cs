using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using FamilyGuard.Core;
using static FamilyGuard.App.Ui;
namespace FamilyGuard.App;

/// <summary>רשימת תוכנות: מה שנבחר, וכפתור שפותח את כל התוכנות שבמחשבים, בשם הרגיל שלהן.</summary>
public class AppPicker : StackPanel
{
    class Item { public string Exe = ""; public TextBox? Minutes; }
    readonly FamilyState _state; readonly bool _minutes;
    readonly List<Item> _items = new();
    readonly WrapPanel _chips = new(); readonly StackPanel _rows = new() { Spacing = 4 }, _open = Col();
    readonly TextBlock _empty = Muted("עוד לא נבחרו תוכנות.");
    readonly Button _toggle;

    public AppPicker(FamilyState state, IEnumerable<AppRule> chosen, bool minutes = false)
    {
        (_state, _minutes) = (state, minutes);
        Spacing = 8; _open.IsVisible = false;
        _toggle = Button("בחירת תוכנות", () => { if (_open.IsVisible) Close(); else Open(); });
        Children.AddRange([_empty, _chips, _rows, _toggle, _open]);
        foreach (var a in chosen) Add(a.Exe, a.DailyMinutes?.ToString());
        Draw();
    }
    public AppPicker(FamilyState state, IEnumerable<string> chosen) : this(state, chosen.Select(e => new AppRule { Exe = e })) { }

    public List<string> Exes => _items.Select(i => i.Exe).ToList();
    /// <summary>התוכנה, השם שלה, וכמה דקות נכתבו.</summary>
    public IEnumerable<(string Exe, string Name, string Minutes)> Items => _items.Select(i => (i.Exe, AppNames.Of(_state, i.Exe), i.Minutes?.Text ?? ""));

    void Add(string exe, string? minutes = null)
    {
        exe = PolicyEngine.NormalizeExe(exe);
        if (exe != "" && _items.All(i => i.Exe != exe)) _items.Add(new() { Exe = exe, Minutes = _minutes ? Input("חסום", 90, text: minutes ?? "") : null });
    }
    void Remove(string exe) => _items.RemoveAll(i => i.Exe == exe);

    void Draw()
    {
        _chips.Children.Clear();
        foreach (var r in _rows.Children.OfType<Panel>()) r.Children.Clear();       // תיבות הדקות עוברות לשורה חדשה
        _rows.Children.Clear(); _empty.IsVisible = _items.Count == 0;
        foreach (var i in _items)
        {
            var name = AppNames.Of(_state, i.Exe);
            Button Drop(string text) { var b = Button(text, () => { Remove(i.Exe); Draw(); Check(); }); ToolTip.SetTip(b, i.Exe); Avalonia.Automation.AutomationProperties.SetName(b, "הסרת " + name); return b; }
            if (i.Minutes is null) { var chip = Drop(name + "  ✕"); chip.Margin = new(0, 3, 8, 3); _chips.Children.Add(chip); continue; }
            var label = Text(name, bold: true); label.Width = 260; ToolTip.SetTip(label, i.Exe); i.Minutes.Margin = new(0, 3, 8, 3);
            _rows.Children.Add(Row(label, i.Minutes, Text("דקות ביום"), Drop("הסרה")));
        }
    }

    // ---------- הרשימה המלאה ----------
    readonly List<(CheckBox Box, string Exe, string Search)> _all = new(); bool _drawing;

    void Close() { _open.IsVisible = false; _open.Children.Clear(); _all.Clear(); _toggle.Content = "בחירת תוכנות"; }

    void Open()
    {
        var list = new StackPanel(); var search = Input("חיפוש לפי שם", 300);
        foreach (var (exe, name) in AppNames.All(_state))
        {
            var file = Muted(exe); file.FlowDirection = FlowDirection.LeftToRight; file.Margin = new(10, 0, 10, 0);
            var box = new CheckBox { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { Text(name), file } } };
            box.IsCheckedChanged += (_, _) => { if (_drawing) return; if (box.IsChecked == true) Add(exe); else Remove(exe); Draw(); };
            _all.Add((box, exe, name + " " + exe)); list.Children.Add(box);
        }
        var none = Text(_all.Count == 0 ? "רשימת התוכנות עוד נאספת. נסו שוב בעוד דקה, או כתבו שם קובץ למטה." : "לא נמצאה תוכנה כזאת.", "Muted"); none.IsVisible = _all.Count == 0;
        search.TextChanged += (_, _) =>
        {
            foreach (var x in _all) x.Box.IsVisible = x.Search.Contains((search.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
            none.IsVisible = !_all.Any(x => x.Box.IsVisible);
        };
        var other = Input("game.exe", 200); other.FlowDirection = FlowDirection.LeftToRight;
        var frame = new Border { BorderThickness = new(1), Padding = new(10, 4), Child = new ScrollViewer { Content = list, MaxHeight = 300 } }.Res(Border.BorderBrushProperty, "Line").Res(Border.CornerRadiusProperty, "SmallRadius");
        frame.IsVisible = _all.Count > 0;
        _open.Children.AddRange([search, none, frame, Field("לא ברשימה? כתבו את שם הקובץ", Row(other, Button("הוספה", () => { Add(other.Text ?? ""); other.Text = ""; Draw(); Check(); })))]);
        Check(); _open.IsVisible = true; _toggle.Content = "סגירת הרשימה";
    }

    void Check() { _drawing = true; foreach (var x in _all) x.Box.IsChecked = _items.Any(i => i.Exe == x.Exe); _drawing = false; }
}
