using FamilyGuard.Core;
using Microsoft.ML.OnnxRuntime;
namespace FamilyGuard.Images;

public readonly record struct Box(int X, int Y, int W, int H)
{
    public int Right => X + W; public int Bottom => Y + H; public long Area => (long)W * H;
    public static Box Of(int l, int t, int r, int b) => new(l, t, r - l, b - t);
    public bool Hits(Box o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public Box Union(Box o) => Of(Math.Min(X, o.X), Math.Min(Y, o.Y), Math.Max(Right, o.Right), Math.Max(Bottom, o.Bottom));
    public Box Clip(int w, int h) => Of(Math.Clamp(X, 0, w), Math.Clamp(Y, 0, h), Math.Clamp(Right, 0, w), Math.Clamp(Bottom, 0, h));
    public Box Pad(int n) => new(X - n, Y - n, W + 2 * n, H + 2 * n);
}

/// <summary>צילום מסך בזיכרון בלבד: 4 בתים לנקודה, כחול-ירוק-אדום. לא נשמר ולא נשלח.</summary>
public sealed class Frame(int w, int h) { public readonly int W = w, H = h; public readonly byte[] Px = new byte[w * h * 4]; }

public readonly record struct Hit(int Part, float Score, Box Box);

public interface IImageModel { List<Hit> Find(Frame f, Box area, double scale); }

/// <summary>מה מסתירים בכל רמה. סף הזיהוי נמוך בכוונה: עדיף להסתיר תמונה מיותרת.</summary>
public static class Parts
{
    // הסדר לפי המודל (NudeNet 320n)
    public const int GenitalsCoveredF = 0, FaceF = 1, Buttocks = 2, BreastF = 3, GenitalsF = 4, ChestM = 5, Anus = 6, BellyCovered = 8, ArmpitsCovered = 10, Armpits = 11, FaceM = 12, Belly = 13, GenitalsM = 14, AnusCovered = 15, BreastFCovered = 16, ButtocksCovered = 17;
    static readonly int[] Nudity = [Buttocks, BreastF, GenitalsF, Anus, GenitalsM], Modest = [.. Nudity, ChestM, Belly, GenitalsCoveredF, ButtocksCovered, AnusCovered], Strict = [.. Modest, BreastFCovered, Armpits, BellyCovered];
    public static bool Hide(ImageLevel level, int part) => (level switch { ImageLevel.Nudity => Nudity, ImageLevel.Modest => Modest, ImageLevel.Strict => Strict, _ => [] }).Contains(part);
}

public sealed class ImageModel : IImageModel, IDisposable
{
    readonly InferenceSession _s; readonly string _in; const float Min = 0.2f;
    public ImageModel(string path, int threads = 0)
    {
        using var o = new SessionOptions { IntraOpNumThreads = threads > 0 ? threads : Math.Clamp(Environment.ProcessorCount / 2, 1, 4), InterOpNumThreads = 1, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        o.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");    // לא מחממים את המעבד בין סריקה לסריקה
        _s = new(path, o); _in = _s.InputMetadata.Keys.First();
    }
    public void Dispose() => _s.Dispose();

    /// <summary>מחפש באזור אחד מהמסך, אחרי הקטנה פי scale.</summary>
    public List<Hit> Find(Frame f, Box a, double scale)
    {
        int w = Math.Max(32, (int)Math.Ceiling(a.W * scale / 32) * 32), h = Math.Max(32, (int)Math.Ceiling(a.H * scale / 32) * 32), n = w * h;
        var x = new float[3 * n]; Array.Fill(x, 1f); Shrink(f, a, scale, x, w, h);
        using var t = OrtValue.CreateTensorValueFromMemory(x, [1, 3, h, w]); using var ro = new RunOptions();
        using var r = _s.Run(ro, [_in], [t], _s.OutputNames); var o = r[0].GetTensorDataAsSpan<float>();
        int count = o.Length / 22; var hits = new List<Hit>();
        for (int i = 0; i < count; i++)
        {
            int best = -1; float score = Min;
            for (int c = 0; c < 18; c++) { var v = o[(4 + c) * count + i]; if (v >= score) (score, best) = (v, c); }
            if (best < 0) continue;
            float cx = o[i], cy = o[count + i], bw = o[2 * count + i], bh = o[3 * count + i];
            var b = Box.Of(a.X + (int)((cx - bw / 2) / scale), a.Y + (int)((cy - bh / 2) / scale), a.X + (int)((cx + bw / 2) / scale), a.Y + (int)((cy + bh / 2) / scale));
            b = Box.Of(Math.Max(b.X, a.X), Math.Max(b.Y, a.Y), Math.Min(b.Right, a.Right), Math.Min(b.Bottom, a.Bottom));
            if (b.W > 0 && b.H > 0) hits.Add(new(best, score, b));
        }
        return hits;
    }

    // ממוצע של כל הנקודות שנופלות לאותו מקום, כדי שתמונה מוקטנת לא תהיה מרוסקת
    static unsafe void Shrink(Frame f, Box a, double scale, float[] x, int w, int h)
    {
        int n = w * h, ow = Math.Min(w, (int)(a.W * scale)), oh = Math.Min(h, (int)(a.H * scale));
        Parallel.For(0, oh, new ParallelOptions { MaxDegreeOfParallelism = 4 }, y =>
        {
            int y0 = a.Y + (int)(y / scale), y1 = Math.Min(a.Bottom, Math.Max(y0 + 1, a.Y + (int)((y + 1) / scale)));
            fixed (byte* p = f.Px) for (int i = 0; i < ow; i++)
            {
                int x0 = a.X + (int)(i / scale), x1 = Math.Min(a.Right, Math.Max(x0 + 1, a.X + (int)((i + 1) / scale))), r = 0, g = 0, b = 0, c = 0;
                for (int yy = y0; yy < y1; yy++) { byte* q = p + ((long)yy * f.W + x0) * 4; for (int xx = x0; xx < x1; xx++, q += 4) { b += q[0]; g += q[1]; r += q[2]; c++; } }
                if (c == 0) continue; float k = 1f / (255f * c); int at = y * w + i; x[at] = r * k; x[n + at] = g * k; x[2 * n + at] = b * k;
            }
        });
    }
}
