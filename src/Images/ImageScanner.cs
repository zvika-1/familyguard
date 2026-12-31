using FamilyGuard.Core;
namespace FamilyGuard.Images;

/// <summary>
/// סורק מסך אחד: בודק רק מה שהשתנה, בכמה גדלים, ומחזיר את המלבנים שצריך לכסות.
/// כיסוי יורד רק אחרי שהאזור נבדק שוב ונמצא נקי פעמיים, כדי שסרטון או גלילה לא יהבהבו.
/// </summary>
public sealed class ImageScanner(IImageModel model)
{
    const int B = 32;
    sealed class Cover { public Box Box; public int Clean; public long Seen; }
    readonly List<Cover> _covers = []; uint[] _last = []; int _w, _h; ImageLevel _level; readonly HashSet<int> _again = [];
    /// <summary>מה נבדק בסריקה האחרונה. ריק = המסך לא השתנה.</summary>
    public IReadOnlyList<Box> Checked { get; private set; } = [];
    public int Hidden { get; private set; }         // כמה תמונות הוסתרו מאז ההתחלה
    public IReadOnlyList<Box> Covers => [.. _covers.Select(c => c.Box)];

    public IReadOnlyList<Box> Scan(Frame f, ImageLevel level, long now)
    {
        if (level == ImageLevel.Off) { _covers.Clear(); _last = []; _level = level; return []; }
        if (f.W != _w || f.H != _h || level != _level) { (_w, _h, _level) = (f.W, f.H, level); _last = []; _covers.Clear(); _again.Clear(); }
        int bw = (f.W + B - 1) / B, bh = (f.H + B - 1) / B; var sig = Signature(f, bw, bh); var dirty = new bool[bw * bh]; bool any = false;
        for (int i = 0; i < sig.Length; i++) if (_last.Length == 0 || sig[i] != _last[i] || _again.Contains(i)) dirty[i] = any = true;
        _last = sig; _again.Clear(); Checked = []; if (!any) return Covers;

        var hits = new List<Box>(); var areas = Areas(dirty, bw, bh, f); Checked = areas;
        foreach (var a in areas)
            foreach (var (scale, last) in Scales(f, a))
                foreach (var hit in model.Find(f, a, scale))
                    // חלק שנראה ענק ייבדק שוב בגודל מוקטן. שם הזיהוי אמין, וכאן הוא בעיקר טעויות (נמדד על תמונות רגילות)
                    if (Parts.Hide(level, hit.Part) && (last || Math.Max(hit.Box.W, hit.Box.H) * scale < 110)) hits.Add(Grow(f, hit.Box));
        var found = Merge(hits);

        int replaced = 0;
        foreach (var c in _covers.ToList())
        {
            if (found.Any(b => b.Hits(c.Box))) { _covers.Remove(c); replaced++; continue; }          // המלבן החדש מחליף את הישן
            if (!areas.Any(a => a.Hits(c.Box))) continue;                                  // לא השתנה שם כלום
            if (++c.Clean >= 2 && now - c.Seen >= 700) { _covers.Remove(c); continue; }
            foreach (int i in Blocks(c.Box, bw, bh)) _again.Add(i);
        }
        foreach (var b in found) _covers.Add(new() { Box = b, Seen = now });
        Hidden += Math.Max(0, found.Count - replaced);
        return Covers;
    }

    static IEnumerable<int> Blocks(Box b, int bw, int bh)
    {
        for (int y = b.Y / B; y <= (b.Bottom - 1) / B && y < bh; y++) for (int x = b.X / B; x <= (b.Right - 1) / B && x < bw; x++) yield return y * bw + x;
    }

    /// <summary>הגודל המקורי לתמונות קטנות, וחצי ורבע לתמונות גדולות. במסך 4K הבסיס הוא 1920.</summary>
    static IEnumerable<(double Scale, bool Last)> Scales(Frame f, Box a)
    {
        double s = Math.Min(1, 1920.0 / Math.Max(f.W, f.H));
        for (int i = 0; ; i++, s /= 2) { bool last = i == 2 || Math.Max(a.W, a.H) * s <= 340; yield return (s, last); if (last) yield break; }
    }

    static unsafe uint[] Signature(Frame f, int bw, int bh)
    {
        var r = new uint[bw * bh];
        Parallel.For(0, bh, new ParallelOptions { MaxDegreeOfParallelism = 4 }, by =>
        {
            fixed (byte* p = f.Px) for (int bx = 0; bx < bw; bx++)
            {
                uint h = 2166136261;
                for (int y = by * B + 1; y < Math.Min(f.H, (by + 1) * B); y += 4) { uint* q = (uint*)p + (long)y * f.W; for (int x = bx * B + 1; x < Math.Min(f.W, (bx + 1) * B); x += 4) h = (h ^ (q[x] & 0xF8F8F8)) * 16777619; }
                r[by * bw + bx] = h;
            }
        });
        return r;
    }

    /// <summary>אזורים שהשתנו, עם שוליים, כדי לראות את התמונה כולה ולא רק את החלק שזז.</summary>
    static List<Box> Areas(bool[] dirty, int bw, int bh, Frame f)
    {
        var list = new List<Box>(); var seen = new bool[dirty.Length]; var q = new Queue<int>();
        for (int s = 0; s < dirty.Length; s++)
        {
            if (!dirty[s] || seen[s]) continue;
            int l = s % bw, r = l, t = s / bw, b = t; seen[s] = true; q.Enqueue(s);
            while (q.TryDequeue(out var c))
            {
                int cx = c % bw, cy = c / bw; (l, r, t, b) = (Math.Min(l, cx), Math.Max(r, cx), Math.Min(t, cy), Math.Max(b, cy));
                for (int y = Math.Max(0, cy - 2); y <= Math.Min(bh - 1, cy + 2); y++) for (int x = Math.Max(0, cx - 2); x <= Math.Min(bw - 1, cx + 2); x++) { int n = y * bw + x; if (dirty[n] && !seen[n]) { seen[n] = true; q.Enqueue(n); } }
            }
            if (r == l && b == t) { list.Add(new Box(l * B, t * B, B, B).Pad(48).Clip(f.W, f.H)); continue; }     // סמן מהבהב, שעון
            list.Add(Box.Of(l * B, t * B, (r + 1) * B, (b + 1) * B).Pad(160).Clip(f.W, f.H));
        }
        list = Merge(list);
        // הרבה אזורים קטנים יקרים יותר מאזור אחד גדול
        if (list.Count > 6 || list.Sum(a => a.Area) > (long)f.W * f.H) list = [list.Aggregate((a, b) => a.Union(b))];
        return list;
    }

    static List<Box> Merge(List<Box> l)
    {
        l = [.. l];
        for (int i = 0; i < l.Count; i++) for (int j = i + 1; j < l.Count; j++) if (l[i].Hits(l[j])) { l[i] = l[i].Union(l[j]); l.RemoveAt(j); i = -1; break; }
        return l;
    }

    /// <summary>
    /// הזיהוי הוא של חלק מהתמונה, ומכסים את כולה: מרחיבים כל צד עד פס אחיד, כמו הרווח שבין התמונה לבין שאר הדף.
    /// </summary>
    public static Box Grow(Frame f, Box hit)
    {
        var b = hit.Clip(f.W, f.H); int most = Math.Max(240, 3 * Math.Max(b.W, b.H)); var limit = b.Pad(most).Clip(f.W, f.H); const int step = 4;
        for (bool moved = true; moved;)
        {
            moved = false;
            while (b.X - step >= limit.X && !Flat(f, new(b.X - step, b.Y, step, b.H))) { b = Box.Of(b.X - step, b.Y, b.Right, b.Bottom); moved = true; }
            while (b.Right + step <= limit.Right && !Flat(f, new(b.Right, b.Y, step, b.H))) { b = b with { W = b.W + step }; moved = true; }
            while (b.Y - step >= limit.Y && !Flat(f, new(b.X, b.Y - step, b.W, step))) { b = Box.Of(b.X, b.Y - step, b.Right, b.Bottom); moved = true; }
            while (b.Bottom + step <= limit.Bottom && !Flat(f, new(b.X, b.Bottom, b.W, step))) { b = b with { H = b.H + step }; moved = true; }
        }
        return b.Pad(step).Clip(f.W, f.H);
    }

    static unsafe bool Flat(Frame f, Box s)
    {
        int total = 0, off = 0; fixed (byte* p = f.Px)
        {
            byte* m = p + (((long)s.Y + s.H / 2) * f.W + s.X + s.W / 2) * 4; int sx = s.W > s.H ? 4 : 2, sy = s.W > s.H ? 2 : 4;
            for (int y = s.Y; y < s.Bottom; y += sy) for (int x = s.X; x < s.Right; x += sx) { byte* q = p + ((long)y * f.W + x) * 4; total++; if (Math.Abs(q[0] - m[0]) > 10 || Math.Abs(q[1] - m[1]) > 10 || Math.Abs(q[2] - m[2]) > 10) off++; }
        }
        return off * 50 <= total;       // עד 2% חריגות
    }
}
