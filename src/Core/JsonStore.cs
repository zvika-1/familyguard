using System.Text.Json;
using System.Text.Json.Serialization;
namespace FamilyGuard.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };
    public static string To<T>(T v) => JsonSerializer.Serialize(v, Options);
    public static T From<T>(string s) => JsonSerializer.Deserialize<T>(s, Options) ?? throw new JsonException("null");
}

/// <summary>שמירה בטוחה: כותבים לקובץ זמני ומחליפים, עם עותק גיבוי למקרה של הפסקת חשמל.</summary>
public class JsonStore<T>(string path) where T : new()
{
    public T Load()
    {
        bool any = false;
        foreach (var f in new[] { path, path + ".bak" })
        {
            if (!File.Exists(f)) continue;
            any = true;
            try { return Json.From<T>(File.ReadAllText(f)); } catch (JsonException) { }
        }
        if (any) throw new InvalidDataException($"הקובץ {path} וגם הגיבוי שלו פגומים");
        return new T();
    }

    public void Save(T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        {
            fs.Write(System.Text.Encoding.UTF8.GetBytes(Json.To(value)));
            fs.Flush(true);
        }
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
        else File.Move(tmp, path);
    }
}
