using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
namespace FamilyGuard.App;

public static class Program
{
    public static bool Demo, Hidden;

    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--check-images", var file]) { File.WriteAllText(file, ImageGuard.Explain()); return; }
        Demo = args.Contains("--demo");
        Hidden = args.Contains("--tray");
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, OperatingSystem.IsWindows() ? "Local\\FamilyGuardShow" : null, out var first);
        if (!first) { if (!Hidden) show.Set(); return; }          // כבר פתוח: מבקשים ממנו להופיע
        ShowSignal = show;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
    public static EventWaitHandle? ShowSignal;
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<GuardApp>().UsePlatformDetect();
}

public class GuardApp : Application
{
    public override void Initialize()
    {
        Name = "Family Guard";
        Styles.Add(new FluentTheme());
        Themes.Apply("clean");
        Styles.Add(new Style(x => x.OfType<Button>()) { Setters = {
            new Setter(TemplatedControl.BackgroundProperty, new DynamicResourceExtension("Card")),
            new Setter(TemplatedControl.ForegroundProperty, new DynamicResourceExtension("Text")),
            new Setter(TemplatedControl.BorderBrushProperty, new DynamicResourceExtension("Muted")) } });
        Styles.Add(new Style(x => x.OfType<CheckBox>()) { Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(4)) } });
        foreach (var (cls, bg, fg) in new[] { ("primary", "Accent", "OnAccent"), ("danger", "Card", "Danger") })
        {
            Styles.Add(new Style(x => x.OfType<Button>().Class(cls)) { Setters = {
                new Setter(TemplatedControl.BackgroundProperty, new DynamicResourceExtension(bg)),
                new Setter(TemplatedControl.ForegroundProperty, new DynamicResourceExtension(fg)),
                new Setter(TemplatedControl.BorderBrushProperty, new DynamicResourceExtension(cls == "danger" ? "Danger" : "Accent")) } });
            Styles.Add(new Style(x => x.OfType<Button>().Class(cls).Class(":pointerover").Template().OfType<ContentPresenter>()) { Setters = {
                new Setter(ContentPresenter.BackgroundProperty, new DynamicResourceExtension(bg)),
                new Setter(ContentPresenter.ForegroundProperty, new DynamicResourceExtension(fg)),
                new Setter(Visual.OpacityProperty, 0.88) } });
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
        {
            var c = new Controller(Program.Demo ? new DemoClient() : new PipeClient());
            var item = new NativeMenuItem("פתיחת Family Guard");
            item.Click += (_, _) => c.ShowMain();
            var tray = new TrayIcon { ToolTipText = "Family Guard", Icon = MakeIcon(), Menu = new NativeMenu { Items = { item } } };
            tray.Clicked += (_, _) => c.ShowMain();
            TrayIcon.SetIcons(this, new TrayIcons { tray });
            c.Start(!Program.Hidden);
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static WindowIcon MakeIcon()
    {
        var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(32, 32));
        using (var g = bmp.CreateDrawingContext())
        {
            // מגן עם מחוגי שעון
            g.DrawGeometry(new SolidColorBrush(Color.Parse("#1F62D0")), null, Geometry.Parse("M16,1 L29,5 L29,15 C29,23 23,29 16,31 C9,29 3,23 3,15 L3,5 Z"));
            g.DrawGeometry(null, new Pen(Brushes.White, 3.2, lineCap: PenLineCap.Round), Geometry.Parse("M16,8 L16,16 L22,19"));
        }
        var ms = new MemoryStream(); bmp.Save(ms); ms.Position = 0;
        return new WindowIcon(ms);
    }
}
