using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FamilyGuard.Core;
using FamilyGuard.Images;
namespace FamilyGuard.App;

/// <summary>מקור צילומי המסך. להחלפה בבדיקות.</summary>
public interface IEyes { IReadOnlyList<(Box At, Frame Frame)> Look(); }

/// <summary>
/// הסתרת תמונות: מצלם את המסך לזיכרון כמה פעמים בשנייה, בודק רק מה שהשתנה, ומכסה תמונות לא מתאימות.
/// הכול במחשב עצמו: שום תמונה לא נשמרת ולא נשלחת, גם לא להורים.
/// </summary>
public sealed class ImageGuard(Controller c)
{
    /// <summary>להחלפה בבדיקות.</summary>
    public static Func<IImageModel> LoadModel = () => new ImageModel(Path.Combine(AppContext.BaseDirectory, "model.onnx"));
    public static Func<IEyes> OpenEyes = () => new ScreenEyes();

    public static TimeSpan ReportEvery = TimeSpan.FromSeconds(10);
    volatile ImageLevel _level; Thread? _thread; volatile string? _problem; int _hidden; DateTime _toldAt; bool _ready;
    readonly List<PictureCover> _windows = []; readonly AutoResetEvent _wake = new(false); DateTime _lastReport;
    public IReadOnlyList<PictureCover> Windows => _windows;
    public string? Problem => _problem;

    /// <summary>נקרא אחרי כל תשובה של השירות.</summary>
    public async Task Set(ImageLevel level)
    {
        if (level != _level) { _level = level; _lastReport = default; _wake.Set(); if (level == ImageLevel.Off) Show([]); }
        if (level == ImageLevel.Off) return;
        if (_thread is null) { _thread = new(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "images" }; _thread.Start(); }
        // השירות צריך לדעת שהבדיקה באמת רצה, אחרת הוא מתריע להורים
        if (!_ready && _problem is null) return;
        if (DateTime.UtcNow - _lastReport < ReportEvery) return;
        _lastReport = DateTime.UtcNow; int n = Interlocked.Exchange(ref _hidden, 0);
        var r = await c.Client.Send(new() { Cmd = "images", Minutes = n, Text = _problem });
        if (!r.Ok) Interlocked.Add(ref _hidden, n);
    }

    void Loop()
    {
        IImageModel? model = null; IEyes? eyes = null; var scanners = new Dictionary<Box, ImageScanner>(); var bad = DateTime.MinValue; Box[] shown = [];
        while (true)
        {
            var level = _level;
            if (level == ImageLevel.Off) { _ready = false; shown = []; scanners.Clear(); _wake.WaitOne(); continue; }
            var t = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                model ??= LoadModel(); eyes ??= OpenEyes();
                var covers = new List<Box>(); int fresh = 0; var screens = eyes.Look();
                if (screens.Count == 0) throw new IOException("Windows לא מאפשר לראות את המסך");
                foreach (var gone in scanners.Keys.Except(screens.Select(s => s.At)).ToList()) scanners.Remove(gone);
                foreach (var (at, frame) in screens)
                {
                    if (!scanners.TryGetValue(at, out var s)) scanners[at] = s = new(model);
                    int before = s.Hidden; foreach (var b in s.Scan(frame, level, Environment.TickCount64)) covers.Add(new(b.X + at.X, b.Y + at.Y, b.W, b.H)); fresh += s.Hidden - before;
                }
                if (fresh > 0) Interlocked.Add(ref _hidden, fresh);
                var now = covers.ToArray();
                if (!now.SequenceEqual(shown)) { shown = now; Dispatcher.UIThread.Post(() => { if (_level != ImageLevel.Off) Show(now); }); }
                if (fresh > 0) Dispatcher.UIThread.Post(Tell);
                (_ready, _problem, bad) = (true, null, DateTime.MinValue);
            }
            catch (Exception e)
            {
                // רגע של נעילה או החלפת מסך הוא רגיל. מתריעים רק כשזה נמשך, או כשהמודל עצמו לא עולה
                if (bad == DateTime.MinValue) bad = DateTime.UtcNow;
                if (model is null || eyes is null || DateTime.UtcNow - bad > TimeSpan.FromSeconds(20)) (_ready, _problem) = (false, e.Message.Length > 200 ? e.Message[..200] : e.Message);
                _wake.WaitOne(2000); continue;
            }
            // לכל היותר חצי מהזמן בעבודה, כדי שהמחשב יישאר מהיר
            _wake.WaitOne((int)Math.Clamp(t.ElapsedMilliseconds, 120, 1000));
        }
    }

    /// <summary>לאבחון תקלות: מה הבדיקה רואה עכשיו, במספרים בלבד ובלי שום תמונה.</summary>
    public static string Explain()
    {
        try
        {
            using var m = (ImageModel)LoadModel(); var s = new System.Text.StringBuilder();
            foreach (var (at, f) in OpenEyes().Look())
            {
                var t = System.Diagnostics.Stopwatch.StartNew(); var covers = new ImageScanner(m).Scan(f, ImageLevel.Modest, 0); var ms = t.ElapsedMilliseconds;
                s.AppendLine($"screen {at.W}x{at.H} at {at.X},{at.Y}; brightness {f.Px.Where((_, i) => i % 401 == 0).Average(b => (double)b):F0}; {ms} ms; covers {string.Join(" ", covers.Select(b => $"{b.X},{b.Y},{b.W}x{b.H}"))}");
                foreach (var scale in new[] { 1, 0.5, 0.25 }) s.AppendLine($"  {scale}: " + string.Join(" ", m.Find(f, new(0, 0, f.W, f.H), scale).OrderByDescending(h => h.Score).Take(6).Select(h => $"{h.Part}:{h.Score:F2}@{h.Box.X},{h.Box.Y}")));
            }
            // מסך עומד לא אמור להיבדק שוב ושוב
            var eyes = OpenEyes(); var all = new Dictionary<Box, ImageScanner>();
            for (int i = 0; i < 20; i++, Thread.Sleep(200))
                foreach (var (at, f) in eyes.Look())
                {
                    if (!all.TryGetValue(at, out var one)) all[at] = one = new(m);
                    one.Scan(f, ImageLevel.Modest, Environment.TickCount64); if (i > 0 && one.Checked.Count > 0) s.AppendLine($"  look {i} changed: " + string.Join(" ", one.Checked.Select(b => $"{b.X},{b.Y},{b.W}x{b.H}")) + $"; covers {one.Covers.Count}");
                }
            return s.ToString();
        }
        catch (Exception e) { return e.ToString(); }
    }

    void Show(IReadOnlyList<Box> boxes)
    {
        while (_windows.Count < boxes.Count) _windows.Add(new());
        for (int i = 0; i < _windows.Count; i++) if (i < boxes.Count) _windows[i].Place(boxes[i]); else _windows[i].Hide();
    }

    /// <summary>הסבר לילד, לא יותר מפעם ב-10 דקות.</summary>
    void Tell()
    {
        if (_level == ImageLevel.Off || DateTime.UtcNow - _toldAt < TimeSpan.FromMinutes(10)) return;
        _toldAt = DateTime.UtcNow; Toast().Show();
    }
    public ToastWindow Toast()
    {
        var where = Controller.FrontTitle();
        return new("תמונה הוסתרה, כי היא נראית לא מתאימה", "הוסתרה בטעות? לבקש מההורים", async () =>
        {
            var r = await c.Client.Send(new() { Cmd = "request", Kind = GrantKind.Images, Text = where == "" ? "" : "בחלון: " + where, Minutes = 30 });
            return r.Ok ? "הבקשה נשלחה להורים" : r.Error ?? "";
        });
    }
}

/// <summary>כיסוי של תמונה אחת. לחיצות וגלילה עוברות דרכו לדף, והוא לא נראה בצילום המסך שלנו.</summary>
public class PictureCover : Window
{
    readonly TextBlock _text = new() { Text = "התמונה הוסתרה", Foreground = Brushes.White, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    public Box At { get; private set; }
    public PictureCover()
    {
        Title = "Family Guard - תמונה מוסתרת"; FlowDirection = FlowDirection.RightToLeft;
        SystemDecorations = SystemDecorations.None; CanResize = false; ShowActivated = false; ShowInTaskbar = false; Topmost = true; Focusable = false;
        this.Res(FontFamilyProperty, "Font"); MinWidth = MinHeight = 0; WindowStartupLocation = WindowStartupLocation.Manual; Background = new SolidColorBrush(Color.Parse("#4A5568")); Content = _text;
        Closing += (_, e) => e.Cancel = e.CloseReason != WindowCloseReason.OSShutdown;
    }

    public void Place(Box b)
    {
        if (IsVisible && At == b) return;
        At = b; Position = new(b.X, b.Y); if (!IsVisible) { Style(); Show(); Style(); }
        Position = new(b.X, b.Y); double s = DesktopScaling > 0 ? DesktopScaling : 1; Width = b.W / s; Height = b.H / s; _text.IsVisible = b.W / s >= 110 && b.H / s >= 40;
        if (OperatingSystem.IsWindows() && TryGetPlatformHandle() is { } h) SetWindowPos(h.Handle, -1, b.X, b.Y, b.W, b.H, 0x0010);     // SWP_NOACTIVATE, במידות המדויקות של המסך
    }

    void Style()
    {
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle() is not { } h) return;
        // TRANSPARENT | TOOLWINDOW | LAYERED | NOACTIVATE
        SetWindowLongPtrW(h.Handle, -20, GetWindowLongPtrW(h.Handle, -20) | 0x20 | 0x80 | 0x80000 | 0x08000000); SetLayeredWindowAttributes(h.Handle, 0, 255, 2);
        SetWindowDisplayAffinity(h.Handle, 0x11);       // WDA_EXCLUDEFROMCAPTURE
    }
    [DllImport("user32")] static extern nint GetWindowLongPtrW(nint h, int i);
    [DllImport("user32")] static extern nint SetWindowLongPtrW(nint h, int i, nint v);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [DllImport("user32")] static extern bool SetWindowDisplayAffinity(nint h, uint a);
    [DllImport("user32")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int t, uint f);
}

/// <summary>צילום כל הצגים לזיכרון.</summary>
public sealed class ScreenEyes : IEyes
{
    readonly Dictionary<(int, int), Frame> _frames = [];
    public ScreenEyes()
    {
        // לפני הגרסה הזאת Windows היה מצלם את הכיסוי עצמו, והתמונה הייתה מהבהבת
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) throw new PlatformNotSupportedException("הסתרת תמונות דורשת Windows 10 בגרסה 2004 ומעלה. כדאי לעדכן את Windows");
    }

    public IReadOnlyList<(Box At, Frame Frame)> Look()
    {
        var old = SetThreadDpiAwarenessContext(-4);     // מידות אמיתיות גם בצג עם הגדלה
        try
        {
            var at = new List<Box>(); EnumDisplayMonitors(0, 0, (nint _, nint _, ref Rect r, nint _) => { at.Add(Box.Of(r.L, r.T, r.R, r.B)); return true; }, 0);
            var res = new List<(Box, Frame)>(); foreach (var (b, i) in at.Select((b, i) => (b, i))) if (Grab(b, i) is { } f) res.Add((b, f));
            return res;
        }
        finally { SetThreadDpiAwarenessContext(old); }
    }

    Frame? Grab(Box b, int i)
    {
        nint screen = GetDC(0); if (screen == 0) return null; nint dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, b.W, b.H), was = SelectObject(dc, bmp);
        try
        {
            if (!BitBlt(dc, 0, 0, b.W, b.H, screen, b.X, b.Y, 0x40CC0020)) return null;      // SRCCOPY | CAPTUREBLT
            if (!_frames.TryGetValue((i, 0), out var f) || f.W != b.W || f.H != b.H) _frames[(i, 0)] = f = new(b.W, b.H);
            SelectObject(dc, was); var h = new Header { Size = 40, W = b.W, H = -b.H, Planes = 1, Bits = 32 };
            return GetDIBits(dc, bmp, 0, (uint)b.H, f.Px, ref h, 0) == b.H ? f : null;
        }
        finally { SelectObject(dc, was); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(0, screen); }
    }

    struct Rect { public int L, T, R, B; }
    struct Header { public int Size, W, H; public short Planes, Bits; public int Compression, Image, Xp, Yp, Used, Important, Extra; }
    delegate bool EachMonitor(nint m, nint dc, ref Rect r, nint data);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc, nint clip, EachMonitor each, nint data);
    [DllImport("user32")] static extern nint SetThreadDpiAwarenessContext(nint c);
    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint op);
    [DllImport("gdi32")] static extern int GetDIBits(nint dc, nint bmp, uint start, uint lines, byte[] px, ref Header h, uint use);
}
