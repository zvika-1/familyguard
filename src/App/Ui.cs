using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
namespace FamilyGuard.App;

/// <summary>אבני בניין קטנות, כולן צבועות לפי ערכת הנושא הנוכחית.</summary>
static class Ui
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
    public static CheckBox Check(string s, bool on) => new() { Content = Text(s), IsChecked = on };

    public static Border CodeCard(string code, Func<Task> next)
    {
        var ok = Check("רשמתי את הקוד במקום שהילדים לא יראו", false);
        var go = Button("סיום", next, Look.Primary); go.IsEnabled = false;
        ok.IsCheckedChanged += (_, _) => go.IsEnabled = ok.IsChecked == true;
        return Card(Title("קוד השחזור שלכם"), Text("אם תשכחו את סיסמת ההורים, רק הקוד הזה יחזיר לכם גישה. הוא מוצג פעם אחת."),
            new SelectableTextBlock { Text = code, FlowDirection = FlowDirection.LeftToRight, FontWeight = FontWeight.Bold, TextAlignment = TextAlignment.Center }.Res(TextBlock.FontSizeProperty, "TitleSize"), ok, go);
    }

    public static string Dur(double minutes)
    {
        int m = (int)Math.Round(minutes);
        return m < 60 ? $"{m} דק׳" : m % 60 == 0 ? $"{m / 60} שע׳" : $"{m / 60} שע׳ ו-{m % 60} דק׳";
    }
}
