using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
namespace FamilyGuard.App;

public record Theme(string Id, string Name, bool Dark, string Bg, string Card, string Text, string Muted, string Accent,
    string OnAccent, string Line, string Danger, double Size = 15, double Radius = 10, string Font = "Segoe UI, Arial, FreeSans", string Icon = "");

public static class Themes
{
    public static readonly Theme[] All =
    [
        new("clean",    "נקי",            false, "#F3F6FB", "#FFFFFF", "#1B2430", "#5B6878", "#1F62D0", "#FFFFFF", "#DCE3EC", "#B3261E"),
        new("night",    "לילה",           true,  "#14181F", "#1E242E", "#E8ECF2", "#9FABBB", "#6CA8FF", "#0D1420", "#323B48", "#FF8A80"),
        new("nature",   "טבע",            false, "#EEF2E6", "#FBFCF6", "#26301F", "#5C6750", "#3F6B2E", "#FFFFFF", "#D3DBC4", "#9C3B1B", Radius: 16),
        new("kids",     "ילדים",          false, "#FFF4D6", "#FFFFFF", "#33235A", "#6A5B8C", "#D42A74", "#FFFFFF", "#FFD98A", "#B3261E", Size: 18, Radius: 24, Icon: "★ "),
        new("space",    "חלל",            true,  "#130B2B", "#22164A", "#F1ECFF", "#B6A8DD", "#C39BFF", "#1A0F38", "#3D2C78", "#FF92A8", Radius: 18, Icon: "✦ "),
        new("classic",  "קלאסי",          false, "#F6EFDF", "#FFFBF0", "#33261A", "#6E5C48", "#7A1F2B", "#FFFFFF", "#E0D2B4", "#9A2413", Size: 17, Radius: 3, Font: "David, Frank Ruehl, Times New Roman, FreeSerif"),
        new("contrast", "ניגודיות גבוהה", true,  "#000000", "#000000", "#FFFFFF", "#FFFFFF", "#FFE600", "#000000", "#FFFFFF", "#FF9D9D", Size: 20, Radius: 4),
    ];
    public static Theme Current { get; private set; } = All[0];

    public static void Apply(string id)
    {
        var t = Current = All.FirstOrDefault(x => x.Id == id) ?? All[0];
        var app = Application.Current!;
        app.RequestedThemeVariant = t.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var r = app.Resources;
        void B(string k, string c) => r[k] = new SolidColorBrush(Color.Parse(c));
        B("Bg", t.Bg); B("Card", t.Card); B("Text", t.Text); B("Muted", t.Muted); B("Accent", t.Accent);
        B("OnAccent", t.OnAccent); B("Line", t.Line); B("Danger", t.Danger);
        r["Size"] = t.Size; r["SmallSize"] = t.Size * 0.87; r["TitleSize"] = t.Size * 1.45; r["HugeSize"] = t.Size * 3.4;
        r["Radius"] = new CornerRadius(t.Radius); r["SmallRadius"] = new CornerRadius(Math.Min(t.Radius, 14));
        r["Font"] = new FontFamily(t.Font);
        r["ControlContentThemeFontSize"] = t.Size;
        r["ControlCornerRadius"] = new CornerRadius(Math.Min(t.Radius, 14));
        r["SystemAccentColor"] = Color.Parse(t.Accent);
    }
}
