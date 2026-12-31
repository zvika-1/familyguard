using FamilyGuard.Core;
using FamilyGuard.Images;
public class ImageTests
{
    /// <summary>מודל מדומה: "מזהה" כל מקום שבו יש נקודה אדומה בוהקת.</summary>
    class Red(int part = Parts.Belly, int size = 40) : IImageModel
    {
        public int Calls; public List<(Box Area, double Scale)> Asked = [];
        public List<Hit> Find(Frame f, Box a, double scale)
        {
            Calls++; Asked.Add((a, scale));
            for (int y = a.Y; y < a.Bottom; y += 2) for (int x = a.X; x < a.Right; x += 2) { int i = (y * f.W + x) * 4; if (f.Px[i + 2] > 250 && f.Px[i] < 5 && f.Px[i + 1] < 5) return [new(part, 0.5f, new Box(x, y, size, size).Clip(f.W, f.H))]; }
            return [];
        }
    }
    static Frame Page(int w = 1920, int h = 1080) { var f = new Frame(w, h); Array.Fill(f.Px, (byte)255); return f; }
    /// <summary>"תמונה": רעש צבעוני, עם או בלי סימן אדום.</summary>
    static void Photo(Frame f, Box b, bool bad)
    {
        var r = new Random(b.X * 7 + b.Y); for (int y = b.Y; y < b.Bottom; y++) for (int x = b.X; x < b.Right; x++) { int i = (y * f.W + x) * 4; f.Px[i] = (byte)r.Next(40, 200); f.Px[i + 1] = (byte)r.Next(40, 200); f.Px[i + 2] = (byte)r.Next(40, 200); }
        if (bad) for (int y = b.Y + b.H / 2; y < b.Y + b.H / 2 + 8; y++) for (int x = b.X + b.W / 2; x < b.X + b.W / 2 + 8; x++) { int i = (y * f.W + x) * 4; (f.Px[i], f.Px[i + 1], f.Px[i + 2]) = (0, 0, 255); }
    }

    [Fact] public void CoversTheWholePictureAndNotItsNeighbour()
    {
        var f = Page(); var bad = new Box(300, 300, 320, 240); var good = new Box(640, 300, 320, 240); Photo(f, bad, true); Photo(f, good, false);
        var c = Assert.Single(new ImageScanner(new Red()).Scan(f, ImageLevel.Modest, 0));
        Assert.True(c.X <= bad.X && c.Y <= bad.Y && c.Right >= bad.Right && c.Bottom >= bad.Bottom, c.ToString()); Assert.False(c.Hits(good)); Assert.True(c.Area < bad.Area * 1.2);
    }
    [Fact] public void LevelsDecideWhatIsHidden()
    {
        var f = Page(); Photo(f, new(300, 300, 320, 240), true);
        int N(int part, ImageLevel l) => new ImageScanner(new Red(part)).Scan(f, l, 0).Count;
        Assert.Equal((0, 0, 1, 1), (N(Parts.Belly, ImageLevel.Off), N(Parts.Belly, ImageLevel.Nudity), N(Parts.Belly, ImageLevel.Modest), N(Parts.Belly, ImageLevel.Strict)));
        Assert.Equal((1, 0, 1), (N(Parts.BreastF, ImageLevel.Nudity), N(Parts.BreastFCovered, ImageLevel.Modest), N(Parts.BreastFCovered, ImageLevel.Strict)));
        Assert.Equal(0, N(Parts.FaceF, ImageLevel.Strict));
    }
    [Fact] public void StillScreenCostsNothing()
    {
        var f = Page(); Photo(f, new(300, 300, 320, 240), true); var m = new Red(); var s = new ImageScanner(m);
        s.Scan(f, ImageLevel.Modest, 0); int n = m.Calls; for (int i = 1; i < 5; i++) Assert.Single(s.Scan(f, ImageLevel.Modest, i * 300)); Assert.Equal(n, m.Calls); Assert.Equal(1, s.Hidden);
        // שינוי קטן רחוק מהתמונה: בודקים רק אותו
        f.Px[(900 * f.W + 1700) * 4] = 0; for (int x = 1690; x < 1720; x++) for (int y = 890; y < 920; y++) f.Px[(y * f.W + x) * 4] = 0;
        m.Asked.Clear(); Assert.Single(s.Scan(f, ImageLevel.Modest, 2000)); Assert.All(m.Asked, a => Assert.True(a.Area.Area < 400 * 400));
    }
    [Fact] public void CoverStaysUntilThePictureIsReallyGone()
    {
        var f = Page(); var at = new Box(300, 300, 320, 240); Photo(f, at, true); var s = new ImageScanner(new Red()); Assert.Single(s.Scan(f, ImageLevel.Modest, 0));
        var clean = Page(); Assert.Single(s.Scan(clean, ImageLevel.Modest, 100)); Assert.Single(s.Scan(clean, ImageLevel.Modest, 200)); Assert.Empty(s.Scan(clean, ImageLevel.Modest, 900)); Assert.Empty(s.Scan(clean, ImageLevel.Modest, 1200));
        // גלילה: הכיסוי עובר עם התמונה, ולא נספר שוב
        s.Scan(f, ImageLevel.Modest, 2000); int hidden = s.Hidden; var moved = Page(); Photo(moved, at with { Y = 420 }, true); s.Scan(moved, ImageLevel.Modest, 2200); s.Scan(moved, ImageLevel.Modest, 2600); var c = s.Scan(moved, ImageLevel.Modest, 3200);
        Assert.Contains(c, b => b.Y <= 420 && b.Bottom >= 660); Assert.Equal(hidden, s.Hidden); Assert.Empty(s.Scan(moved, ImageLevel.Off, 3300));
    }
    [Fact] public void HugePartIsCheckedAgainSmaller()
    {
        var f = Page(); Photo(f, new(200, 40, 1500, 1000), true); var m = new Red(size: 600); Assert.Single(new ImageScanner(m).Scan(f, ImageLevel.Modest, 0));
        Assert.Equal([1.0, 0.5, 0.25], m.Asked.Select(a => a.Scale));
        // במסך 4K מתחילים מחצי, כדי שהבדיקה תישאר מהירה
        var big = Page(3840, 2160); Photo(big, new(200, 40, 1500, 1000), true); m = new Red(); new ImageScanner(m).Scan(big, ImageLevel.Modest, 0); Assert.Equal(0.5, m.Asked.Max(a => a.Scale));
    }
    [Fact] public void OddScreensAndEdgesDoNotCrash()
    {
        foreach (var (w, h) in new[] { (1366, 768), (33, 31), (1, 1), (1080, 1920), (3440, 1440) })
        { var f = Page(w, h); Photo(f, new Box(w - 20, h - 20, 20, 20).Clip(w, h), false); f.Px[^4] = f.Px[^3] = 0; f.Px[2] = 255; f.Px[0] = f.Px[1] = 0; foreach (var c in new ImageScanner(new Red()).Scan(f, ImageLevel.Strict, 0)) Assert.True(c.X >= 0 && c.Y >= 0 && c.Right <= w && c.Bottom <= h); }
    }
    /// <summary>המודל האמיתי: נטען, רץ, ולא מסמן דף ריק, טקסט או רעש.</summary>
    [Fact] public void RealModelLeavesPlainPagesAlone()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../images/model.onnx"); if (!File.Exists(path)) return;
        using var m = new ImageModel(path); var f = Page(1280, 720); Assert.Empty(new ImageScanner(m).Scan(f, ImageLevel.Strict, 0));
        for (int y = 60; y < 700; y += 20) for (int x = 60; x < 1200; x++) if (x * 31 % 7 < 3) for (int k = 0; k < 9; k++) { int i = ((y + k) * f.W + x) * 4; f.Px[i] = f.Px[i + 1] = f.Px[i + 2] = 30; }
        Assert.Empty(new ImageScanner(m).Scan(f, ImageLevel.Modest, 0));
        var g = Page(1280, 720); Photo(g, new(200, 200, 320, 240), false); Assert.Empty(new ImageScanner(m).Scan(g, ImageLevel.Modest, 0));
    }
}
