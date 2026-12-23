namespace FamilyGuard.Core;

/// <summary>השם שההורים רואים במקום שם הקובץ. לתוכנות נפוצות יש שם בעברית; לאחרות, השם שלהן ב-Windows.</summary>
public static class AppNames
{
    static readonly Dictionary<string, string> Hebrew = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows
        ["notepad.exe"] = "פנקס רשימות", ["mspaint.exe"] = "צייר", ["paintstudio.view.exe"] = "צייר תלת-ממד", ["calc.exe"] = "מחשבון", ["calculatorapp.exe"] = "מחשבון", ["calculator.exe"] = "מחשבון",
        ["wordpad.exe"] = "וורדפד (WordPad)", ["snippingtool.exe"] = "כלי החיתוך", ["screensketch.exe"] = "כלי החיתוך", ["wmplayer.exe"] = "נגן המדיה של Windows", ["microsoft.media.player.exe"] = "נגן מדיה",
        ["photos.exe"] = "תמונות", ["microsoft.photos.exe"] = "תמונות", ["windowscamera.exe"] = "מצלמה", ["soundrec.exe"] = "מקליט קול", ["voicerecorder.exe"] = "מקליט קול", ["time.exe"] = "שעון", ["maps.exe"] = "מפות",
        ["hxcalendarappimm.exe"] = "לוח שנה", ["hxoutlook.exe"] = "דואר", ["winstore.app.exe"] = "החנות של Microsoft", ["microsoft.notes.exe"] = "פתקים נדבקים", ["microsoft.msn.weather.exe"] = "מזג אוויר",
        ["video.ui.exe"] = "סרטים וטלוויזיה", ["music.ui.exe"] = "מוזיקה", ["magnify.exe"] = "זכוכית מגדלת", ["osk.exe"] = "מקלדת על המסך", ["narrator.exe"] = "קריין", ["cmd.exe"] = "שורת הפקודה", ["powershell.exe"] = "PowerShell (פקודות)",
        ["win32calc.exe"] = "מחשבון", ["mip.exe"] = "לוח קלט מתמטי", ["regedit.exe"] = "עורך הרישום", ["taskmgr.exe"] = "מנהל המשימות", ["perfmon.exe"] = "צג המשאבים", ["tabtip.exe"] = "מקלדת מגע", ["sapisvr.exe"] = "זיהוי דיבור", ["xpsrchvw.exe"] = "מציג XPS", ["wab.exe"] = "אנשי קשר",
        ["charmap.exe"] = "מפת תווים", ["mstsc.exe"] = "חיבור לשולחן עבודה מרוחק", ["phoneexperiencehost.exe"] = "קישור לטלפון", ["solitaire.exe"] = "סוליטר", ["xboxpcapp.exe"] = "אקסבוקס (Xbox)", ["gamebar.exe"] = "סרגל המשחקים",
        // Office
        ["winword.exe"] = "וורד (Word)", ["excel.exe"] = "אקסל (Excel)", ["powerpnt.exe"] = "פאוורפוינט (PowerPoint)", ["onenote.exe"] = "וואן-נוט (OneNote)", ["outlook.exe"] = "אאוטלוק (Outlook)", ["olk.exe"] = "אאוטלוק (Outlook)",
        ["msaccess.exe"] = "אקסס (Access)", ["mspub.exe"] = "פבלישר (Publisher)", ["ms-teams.exe"] = "טימס (Teams)", ["teams.exe"] = "טימס (Teams)", ["onedrive.exe"] = "וואן-דרייב (OneDrive)",
        // דפדפנים ותקשורת
        ["chrome.exe"] = "כרום (Google Chrome)", ["msedge.exe"] = "אדג׳ (Microsoft Edge)", ["firefox.exe"] = "פיירפוקס (Firefox)", ["opera.exe"] = "אופרה (Opera)", ["brave.exe"] = "ברייב (Brave)", ["iexplore.exe"] = "אינטרנט אקספלורר",
        ["zoom.exe"] = "זום (Zoom)", ["whatsapp.exe"] = "וואטסאפ (WhatsApp)", ["whatsapp.root.exe"] = "וואטסאפ (WhatsApp)", ["telegram.exe"] = "טלגרם (Telegram)", ["discord.exe"] = "דיסקורד (Discord)", ["skype.exe"] = "סקייפ (Skype)", ["tiktok.exe"] = "טיקטוק (TikTok)",
        // משחקים, מוזיקה ולימודים
        ["robloxplayerbeta.exe"] = "רובלוקס (Roblox)", ["robloxstudiobeta.exe"] = "רובלוקס סטודיו (Roblox Studio)", ["minecraft.exe"] = "מיינקראפט (Minecraft)", ["minecraft.windows.exe"] = "מיינקראפט (Minecraft)", ["minecraftlauncher.exe"] = "מיינקראפט, מסך הפתיחה (Minecraft Launcher)",
        ["fortniteclient-win64-shipping.exe"] = "פורטנייט (Fortnite)", ["epicgameslauncher.exe"] = "אפיק גיימס (Epic Games)", ["steam.exe"] = "סטים (Steam)", ["spotify.exe"] = "ספוטיפיי (Spotify)", ["vlc.exe"] = "נגן VLC",
        ["scratch 3.exe"] = "סקראץ׳ (Scratch)", ["acrord32.exe"] = "אקרובט, קורא PDF (Adobe Reader)", ["acrobat.exe"] = "אקרובט, קורא PDF (Adobe Acrobat)", ["utorrent.exe"] = "מיו-טורנט (uTorrent)", ["obs64.exe"] = "או-בי-אס (OBS)"
    };

    public static string Of(FamilyState s, string exe)
    {
        exe = PolicyEngine.NormalizeExe(exe);
        return Hebrew.GetValueOrDefault(exe) ?? s.Apps.GetValueOrDefault(exe) ?? s.OtherApps.GetValueOrDefault(exe) ?? s.SeenApps.GetValueOrDefault(exe) ?? Path.GetFileNameWithoutExtension(exe);
    }

    /// <summary>מה שמותקן במחשב הזה או הופעל בו, עם השם להצגה. זה מה שנשלח לטלפון.</summary>
    public static Dictionary<string, string> Mine(FamilyState s) =>
        s.Apps.Keys.Union(s.SeenApps.Keys).Order(StringComparer.Ordinal).ToDictionary(e => e, e => Of(s, e));

    /// <summary>כל התוכנות שאפשר לבחור: מהמחשב הזה, מהאחרים, ומה שהופעל. ממוין לפי השם.</summary>
    public static List<(string Exe, string Name)> All(FamilyState s) =>
        s.Apps.Keys.Union(s.OtherApps.Keys).Union(s.SeenApps.Keys).Union(s.Usage.Values.Concat(s.OtherUsage.Values).SelectMany(d => d.Values).SelectMany(d => d.Apps.Keys).Select(PolicyEngine.NormalizeExe))
            .Select(e => (e, Of(s, e))).OrderBy(x => x.Item2, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("he-IL"), true)).ToList();
}
