using System.Security.Cryptography;
namespace FamilyGuard.Core;

public static class Passwords
{
    /// <summary>נשמר בתוך כל גיבוב. הבדיקות מורידות אותו כדי לרוץ מהר.</summary>
    internal static int Iterations = 210_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, 32);
        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string? stored)
    {
        var parts = stored?.Split('.');
        if (parts is not { Length: 3 } || !int.TryParse(parts[0], out var it)) return false;
        var expected = Convert.FromBase64String(parts[2]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(parts[1]), it, HashAlgorithmName.SHA512, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>קוד שחזור קריא: 16 תווים בלי אותיות שמתבלבלים בהן.</summary>
    public static string NewRecoveryCode()
    {
        const string abc = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        return string.Join('-', Enumerable.Range(0, 4).Select(_ => RandomNumberGenerator.GetString(abc, 4)));
    }
    public static string NormalizeRecovery(string s) =>
        new(s.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
}

/// <summary>האטת ניחושי סיסמה: אחרי 5 טעויות ממתינים, וכל טעות נוספת מכפילה (עד שעה).</summary>
public class Throttle
{
    readonly Dictionary<string, (int Fails, DateTimeOffset Until)> _d = new(StringComparer.OrdinalIgnoreCase);

    public TimeSpan Wait(string who, DateTimeOffset now) =>
        _d.TryGetValue(who, out var v) && v.Until > now ? v.Until - now : TimeSpan.Zero;

    public void Fail(string who, DateTimeOffset now)
    {
        int n = (_d.TryGetValue(who, out var v) ? v.Fails : 0) + 1;
        var wait = n < 5 ? 0 : Math.Min(3600, 30 * Math.Pow(2, n - 5));
        _d[who] = (n, now.AddSeconds(wait));
    }
    public void Reset(string who) => _d.Remove(who);
}
