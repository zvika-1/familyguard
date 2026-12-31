// מפעיל את המסכים האמיתיים בלי תצוגה, לוחץ על כפתורים ומצלם. שימוש: App.Check <תיקיית פלט>
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FamilyGuard.App;
using FamilyGuard.Core;

var dir = args.Length > 0 ? args[0] : "shots"; Directory.CreateDirectory(dir);
AppBuilder.Configure<GuardApp>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false }).SetupWithoutStarting();

void Pump() { for (int i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
void Shot(Window w, string n) { Pump(); w.CaptureRenderedFrame()!.Save(Path.Combine(dir, n + ".png")); Console.WriteLine("shot " + n); }
void ShutDownTest(Action a) => Ui.ShutDown = a;
IEnumerable<T> All<T>(Window w) where T : Visual { Pump(); return w.GetVisualDescendants().OfType<T>(); }
void Click(Window w, string text)
{
    var b = All<Button>(w).FirstOrDefault(b => b.Content is string s && s.Contains(text)) ?? throw new Exception($"אין כפתור '{text}'");
    if (!b.IsEffectivelyEnabled) throw new Exception($"הכפתור '{text}' כבוי");
    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
}
void Type(Window w, params string[] t) { var b = All<TextBox>(w).ToList(); for (int i = 0; i < t.Length; i++) b[i].Text = t[i]; Pump(); }
void Expect(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
bool Has(Window w, string t) => All<TextBlock>(w).Any(x => x.IsEffectivelyVisible && (x.Text ?? "").Contains(t));

// מסך ומודל מדומים להסתרת תמונות, מההתחלה: הם נטענים פעם אחת
var eyes = new FakeEyes { Clean = true }; ImageGuard.OpenEyes = () => eyes; ImageGuard.LoadModel = () => new FakeModel();

// הגדרה ראשונה
var c0 = new DemoClient("Aba", true, false); var k0 = new Controller(c0); var w = new MainWindow(k0); w.Show();
w.OnStatus(c0.Send(new() { Cmd = "status" }).Result);
Type(w, "secret1", "other11"); Click(w, "המשך"); Expect(Has(w, "לא זהות"), "סיסמאות שונות נדחות");
Shot(w, "1-setup");
Type(w, "secret1", "secret1"); Click(w, "המשך"); Expect(Has(w, "קוד השחזור"), "קוד שחזור מוצג");
Shot(w, "2-code");
All<CheckBox>(w).First().IsChecked = true; Click(w, "סיום"); Expect(Has(w, "הוספת משתמש"), "מסך ההורים נפתח");
Click(w, "הגדרות"); Shot(w, "5-settings"); Expect(Has(w, "הוא מנהל המחשב"), "אזהרה על חשבון מנהל");
Expect(Has(w, "הסנכרון עוד לא הופעל"), "בלי הגדרות ענן: הסבר"); w.Close();

// חיבור לאפליקציה בטלפון
void CloudShot(CloudLink link, string shot, Action<MainWindow> then)
{
    var cc = new DemoClient("Aba", true, false); cc.FakeCloud(link); var x = new MainWindow(new Controller(cc)) { Height = 1000 }; x.Show(); x.OnStatus(cc.Send(new() { Cmd = "status" }).Result);
    Type(x, "secret1", "secret1"); Click(x, "המשך"); All<CheckBox>(x).First().IsChecked = true; Click(x, "סיום"); Click(x, "הגדרות"); Shot(x, shot); then(x); x.Close();
}
CloudShot(new(), "5-cloud", x =>
{
    var b = All<TextBox>(x).ToList(); b.First(t => t.Watermark == "8 תווים").Text = "ABCD-EFGH"; b.First(t => (t.Watermark ?? "").Contains("בסלון")).Text = "סלון";
    All<Button>(x).First(t => t.Content is "חיבור").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    for (int i = 0; i < 50 && !Has(x, "אין חיבור לענן"); i++) Thread.Sleep(100);
    Expect(Has(x, "אין חיבור לענן"), "ענן לא זמין: הודעה ברורה"); Shot(x, "5-cloud-error");
});
CloudShot(new() { FamilyId = "f", ComputerName = "סלון" }, "5-cloud-linked", x => Expect(Has(x, "המחשב מחובר בשם"), "מצב מחובר מוצג"));

// מסך הכניסה
var c = new DemoClient(); var k = new Controller(c); Status S() => c.Send(new() { Cmd = "status" }).Result.Status!;
LoginWindow Login() { var x = new LoginWindow(k) { Width = 1100, Height = 700 }; x.Show(); x.OnStatus(S()); return x; }
void Pick(Window x, string name) { All<Button>(x).First(b => b.Tag is string t && t == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
var lg = Login(); Shot(lg, "login-choose");
Pick(lg, "דן"); Expect(All<Button>(lg).Any(b => b.Content is "כניסה לשיעורי בית"), "כניסה לשיעורי בית מוצעת"); Shot(lg, "login-password"); Type(lg, "0000"); Click(lg, "כניסה"); Expect(Has(lg, "שגויה") && S().NeedsLogin, "סיסמת ילד שגויה נדחית");
Type(lg, "1234"); Click(lg, "כניסה"); Expect(!S().NeedsLogin && S().DisplayName == "דן", "ילד נכנס"); lg.Release();
var dan = c.ByName("דן"); var today = (int)DateTime.Now.DayOfWeek; dan.DailyMinutes[today] = 10; _ = c.Send(new() { Cmd = "logout" });
lg = Login(); Pick(lg, "דן"); Type(lg, "1234"); Click(lg, "כניסה"); Expect(Has(lg, "הזמן היומי נגמר") && S().NeedsLogin, "אין זמן: לא נכנסים"); Shot(lg, "login-notime");
Click(lg, "שליחת בקשה"); Expect(c.Family.State.Requests.Any(r => r.UserName == "דן"), "בקשה ממסך הכניסה");
Type(lg, "", "123456"); Click(lg, "עוד 15"); Expect(!S().NeedsLogin, "הורה מאשר במקום והילד נכנס"); lg.Release();
dan.DailyMinutes[today] = 120; c.Family.State.Grants.Clear(); c.Family.State.Requests.RemoveAll(r => r.UserName == "דן");
_ = c.Send(new() { Cmd = "logout" }); lg = Login(); Pick(lg, "אורח"); Expect(S().DisplayName == "אורח", "אורח נכנס בלי סיסמה"); lg.Release();
Themes.Apply("kids"); _ = c.Send(new() { Cmd = "logout" }); lg = Login(); Shot(lg, "login-kids"); Pick(lg, "הורים"); Type(lg, "123456"); Click(lg, "כניסה"); Expect(!S().NeedsLogin && !S().Managed, "הורה נכנס"); lg.Release();
_ = c.Send(new() { Cmd = "login", UserId = dan.Id, Password = "1234" });

// ילד, בכל ערכות הנושא
foreach (var t in Themes.All)
{
    Themes.Apply(t.Id); c.ByName("דן").Theme = t.Id;
    var ch = new MainWindow(k) { Height = 820 }; ch.Show(); ch.OnStatus(c.Send(new() { Cmd = "status" }).Result);
    Shot(ch, "child-" + t.Id); Expect(!Has(ch, "ערכת נושא"), "ערכת הנושא רק אצל ההורים");
    if (t.Id == "clean") { Click(ch, "שליחת בקשה"); Expect(c.Family.State.Requests.Any(r => r.UserName == "דן"), "בקשה נשלחה"); }
    ch.Close();
}
Themes.Apply("clean");

// הורים
var p = new MainWindow(k) { Width = 940, Height = 1500 }; p.Show(); p.ShowLogin();
Type(p, "wrong"); Click(p, "כניסה"); Expect(Has(p, "שגויה"), "סיסמה שגויה נדחית");
Shot(p, "3-login");
Type(p, "123456"); Click(p, "כניסה"); Expect(Has(p, "לכל המשפחה"), "כניסת הורה");
Shot(p, "4-family");
Click(p, "30 דקות"); Expect(c.Family.State.Requests.Count == 1 && c.Family.State.Grants.Count == 1, "אישור בקשה");
Click(p, "נעילה עכשיו"); Expect(c.Family.State.Locks.Count == 1, "נעילה"); Click(p, "ביטול"); Expect(c.Family.State.Locks.Count == 0, "ביטול נעילה");
Expect(Has(p, "התראות חדשות") == false, "בלי התראות אין כרטיס"); c.Family.Alert("דן", "תוכנה חדשה: Steam", DateTimeOffset.Now); Click(p, "רענון"); Shot(p, "4-alerts"); Expect(Has(p, "תוכנה חדשה: Steam"), "התראה מוצגת"); Click(p, "ראיתי"); Expect(!Has(p, "התראות חדשות"), "ראיתי מסיר את ההתראה");
for (int i = 1; i < 58; i++) c.Family.State.Usage[c.ByName("דן").Id][PolicyEngine.DayKey(DateTime.Today.AddDays(-i))] = new() { Minutes = 30 + i * 37 % 90, Apps = { ["roblox.exe"] = 20 } }; Click(p, "רענון");
Click(p, "דוחות"); Expect(Has(p, "מ-7 הימים שלפני"), "השוואה לשבוע קודם"); Shot(p, "6-reports"); Click(p, "8 שבועות"); Shot(p, "6-reports-long"); Click(p, "היום"); Expect(Has(p, "מהממוצע"), "השוואה ליום"); Click(p, "7 ימים");
Click(p, "המשפחה");
var set = All<Button>(p).Where(b => b.Content is "הגדרות").Skip(1).First(); set.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
Shot(p, "7-user");
var hb = All<TextBox>(p).First(x => (x.Watermark ?? "").StartsWith("09:00"));
hb.Text = "18-15"; Click(p, "שמירה"); Expect(Has(p, "שעת הסיום"), "שעות שגויות נדחות");
hb.Text = "9-19";
Choose("גם לבוש צמוד. מסתיר הרבה תמונות רגילות"); Choose("חסימה לפי נושאים ורשימות"); CheckBox Tick(string s) => All<CheckBox>(p).First(x => x.IsEffectivelyVisible && x.Content is TextBlock t && t.Text == s);
Expect(Tick("הימורים").IsChecked == true && Tick("משחקים").IsChecked == false, "הדלקה ראשונה מסמנת את המומלצים"); Tick("משחקים").IsChecked = true; var lists = All<TextBox>(p).Where(x => x.AcceptsReturn && x.IsEffectivelyVisible).ToList(); lists[0].Text = "chess.com\nhttps://www.poki.com/he"; lists[1].Text = "bla"; Click(p, "שמירה"); Expect(Has(p, "לא נראה כמו כתובת"), "אתר שגוי נדחה"); p.Height = 2300; Shot(p, "7-sites"); p.Height = 1500;
lists = All<TextBox>(p).Where(x => x.AcceptsReturn && x.IsEffectivelyVisible).ToList(); lists[1].Text = "bad.com";
void Choose(string option) { var x = All<ComboBox>(p).First(b => b.ItemsSource!.Cast<string>().Contains(option)); x.SelectedIndex = x.ItemsSource!.Cast<string>().ToList().IndexOf(option); Pump(); }
Choose("גם יומי וגם שבועי"); Choose("ימי חול, שישי, שבת"); Choose("נשארים מחוברים, עם הגבלות"); Choose("רק התוכנות שברשימה (רשימה לבנה)");
Shot(p, "7-user-groups");
AppPicker List(int i) { Pump(); return All<AppPicker>(p).Where(x => x.IsEffectivelyVisible).ElementAt(i); }
void Press(Control box, string text) { box.GetVisualDescendants().OfType<Button>().First(b => b.Content is string s && s.Contains(text)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
void Pick2(AppPicker l, string name) { if (l.GetVisualDescendants().OfType<CheckBox>().All(b => !b.IsVisible)) Press(l, "בחירת תוכנות"); l.GetVisualDescendants().OfType<CheckBox>().First(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == name)).IsChecked = true; Pump(); }
Click(p, "שמירה"); Expect(Has(p, "לפחות תוכנה אחת"), "רשימה ריקה נדחית"); Pick2(List(0), "וורד (Word)"); Pick2(List(0), "מחשבון"); Shot(p, "7-picker"); Press(List(0), "סגירת הרשימה"); Pick2(List(1), "Super Game"); Press(List(1), "סגירת הרשימה");
All<CheckBox>(p).First(x => x.Content is TextBlock t && t.Text!.Contains("לפני כניסת שבת")).IsChecked = true; All<CheckBox>(p).First(x => x.Content is TextBlock t && t.Text!.Contains("הזמן נספר")).IsChecked = false;
p.Height = 700; Pump(); var bar = All<Button>(p).First(b => b.Content is "שמירה"); Expect(bar.TranslatePoint(new(0, bar.Bounds.Height), p) is { Y: > 500 and <= 700 }, "כפתור השמירה צף למטה"); Shot(p, "7-savebar"); p.Height = 2300; Pump(); Shot(p, "7-user-full"); p.Height = 1500; Click(p, "שמירה");
var sv = c.ByName("דן"); Expect(sv.TimeUp == TimeUp.Limit && sv.TimeUpList.SequenceEqual(["winword.exe", "calculatorapp.exe"]) && sv.Apps.Any(a => a.Exe == "game.exe") && sv.Apps.First(a => a.Exe == "roblox.exe").DailyMinutes == 45 && sv is { ShabbatBefore: 30, ShabbatAfter: null, HomeworkCounts: false } && sv.Images == ImageLevel.Strict && sv.Sites == SiteMode.Filter && sv.BlockedTopics.Contains("games") && sv.AllowedSites.SequenceEqual(["chess.com", "poki.com"]) && sv.BlockedSites.SequenceEqual(["bad.com"]) && sv.WeeklyMinutes == 720 && sv.DailyMinutes.Count >= 6, "זמן וסיום נשמרו");
Expect(c.ByName("דן").Hours[4][0] == new TimeRange(540, 1140), "שעות נשמרו");

// משימות ופרסים: הגדרה, סימון בריבוע, אישור, ושימוש
All<Button>(p).Where(b => b.Content is "הגדרות").Skip(1).First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); Click(p, "הוספת משימה"); All<TextBox>(p).First(x => (x.Watermark ?? "").Contains("סידור החדר")).Text = "סידור החדר"; p.Height = 2900; Pump(); Shot(p, "7-tasks"); p.Height = 1500; Click(p, "שמירה");
Expect(c.ByName("דן").Tasks is [{ Name: "סידור החדר", Minutes: 15 }], "משימה נשמרה");
_ = c.Send(new() { Cmd = "logout" }); c.ByName("דן").Hours.Clear(); foreach (var d in Enumerable.Range(0, 7)) c.ByName("דן").DailyMinutes[d] = 500; c.ByName("דן").WeeklyMinutes = null; c.Family.State.Requests.RemoveAll(r => r.UserName == "דן"); c.Family.State.Grants.Clear(); _ = c.Send(new() { Cmd = "login", UserId = c.ByName("דן").Id, Password = "1234" });
var tw = new WidgetWindow(k, S(), Path.Combine(Path.GetTempPath(), "fg-" + Guid.NewGuid())); tw.Show(); Pump(); Click(tw, "משימות ופרסים"); Click(tw, "עשיתי"); tw.OnStatus(S()); Pump(); Expect(Has(tw, "ממתין לאישור"), "המשימה ממתינה"); Expect(!Has(tw, "הבקשה נשלחה וממתינה"), "משימה היא לא בקשת זמן");
Click(p, "המשפחה"); Click(p, "רענון"); Shot(p, "4-task"); Expect(Has(p, "סיים/ה משימה: סידור החדר"), "ההורה רואה את המשימה"); Click(p, "אישור הפרס"); Expect(Has(p, "פרסים שעוד לא נוצלו: 15"), "הפרס נשמר לילד");
tw.OnStatus(S()); Pump(); Shot(tw, "10-widget-reward"); int leftWas = S().MinutesLeft!.Value; Click(tw, "להשתמש ב"); tw.OnStatus(S()); Expect(S().MinutesLeft == leftWas + 15 && S().Rewards.Count == 0, "הפרס הוסיף זמן"); tw.Release();
var endWas = c.ByName("דן").TimeUp; c.ByName("דן").TimeUp = TimeUp.Lock; c.Family.State.Rewards.Add(new() { UserId = c.ByName("דן").Id, Text = "כלים", Minutes = 20, Day = c.Family.DayOf(DateTimeOffset.Now) }); foreach (var d in Enumerable.Range(0, 7)) c.ByName("דן").DailyMinutes[d] = (int)PolicyEngine.Usage(c.Family.State, c.ByName("דן").Id, PolicyEngine.DayKey(DateTime.Now)).Minutes - 15;
_ = c.Send(new() { Cmd = "logout" }); lg = Login(); Pick(lg, "דן"); Type(lg, "1234"); Click(lg, "כניסה"); Expect(Has(lg, "יש לך פרסים"), "פרס מוצע כשנגמר הזמן"); Shot(lg, "login-reward"); Click(lg, "כלים"); Expect(!S().NeedsLogin, "נכנסים עם הפרס"); lg.Release();
c.ByName("דן").TimeUp = endWas; foreach (var d in Enumerable.Range(0, 7)) c.ByName("דן").DailyMinutes[d] = 500; Click(p, "רענון");

// אתרים בדוח, ורשת עם נטפרי
c.Family.AddImages(c.ByName("דן"), 7, DateTimeOffset.Now); Click(p, "דוחות"); Click(p, "רענון"); Expect(Has(p, "תמונות שהוסתרו") && Has(p, "7"), "תמונות בדוח");
c.Family.AddRequest(c.ByName("דן"), GrantKind.Images, "https://example.com/pic/1", "בחלון: טבע", DateTimeOffset.Now); Click(p, "המשפחה"); Click(p, "רענון"); Shot(p, "4-image-request"); Expect(Has(p, "הצגת תמונות") && Has(p, "example.com/pic/1") && Has(p, "בחלון: טבע"), "בקשה להציג תמונה, עם הקישור"); c.Family.State.Requests.RemoveAll(r => r.Kind == GrantKind.Images);
c.Family.AddSite(new(sv.Id, "ynet.co.il", null), DateTimeOffset.Now); c.Family.AddSite(new(sv.Id, "roblox.com", "משחקים"), DateTimeOffset.Now); Click(p, "דוחות"); Click(p, "רענון"); Shot(p, "6-reports-sites");
Expect(Has(p, "ynet.co.il") && Has(p, "roblox.com"), "אתרים בדוח"); Click(p, "לאשר לתמיד"); Expect(c.ByName("דן").AllowedSites.Contains("roblox.com") && Has(p, "מותר מעכשיו"), "אישור מהדוח");
c.Family.AddRequest(c.ByName("דן"), GrantKind.Site, "https://www.coolgame.io/play?x=1", "", DateTimeOffset.Now); c.Problem = "יציאה 53 תפוסה"; Click(p, "המשפחה"); Click(p, "רענון"); Shot(p, "4-site-request"); Expect(Has(p, "יציאה 53") && Has(p, "coolgame.io"), "בקשת אתר ותקלת סינון מוצגות"); Click(p, "לתמיד"); Expect(c.ByName("דן").AllowedSites.Contains("coolgame.io") && c.Family.State.Requests.All(r => r.Kind != GrantKind.Site), "אתר אושר לתמיד"); c.Problem = null;
c.Net = new("home1", "הרשת בבית", "rimon"); Click(p, "הגדרות"); Click(p, "רענון"); Choose("נטפרי"); Expect(Has(p, "זוהה רימון") || All<ComboBox>(p).Any(b => b.ItemsSource!.Cast<string>().Any(s => s.Contains("זוהה רימון"))), "זיהוי רימון מוצג"); Shot(p, "5-network"); Click(p, "שמירת הסימון"); Expect(c.Family.Config.Networks.Single() is { Id: "home1", Provider: "netfree", FilterToo: false }, "רשת סומנה כנטפרי");

// עדכון: אין חדש, קובץ פגום, וקובץ תקין
Click(p, "הגדרות"); var exe = new byte[] { 1, 2, 3 }; string ver = "0.0.1", sha = "00"; string? opened = null;
Updater.Folder = Path.Combine(Path.GetTempPath(), "fg-" + Guid.NewGuid().ToString("N")); Updater.Open = f => opened = f;
Updater.Http = new(new FakeNet(u => u.StartsWith(Updater.Info) ? System.Text.Encoding.UTF8.GetBytes($$"""{"version":"{{ver}}","exe":"{{Updater.Trusted}}v9.0.0/FamilyGuard-Setup.exe","sha256":"{{sha}}"}""") : exe));
void Update(string wait) { Click(p, "הורדת עדכון"); for (int i = 0; i < 50 && !Has(p, wait); i++) Thread.Sleep(50); Expect(Has(p, wait), "עדכון: " + wait); }
Update("זו הגרסה האחרונה"); ver = "9.0.0"; Update("לא תקין"); Expect(opened is null && Directory.GetFiles(Updater.Folder).Length == 0, "קובץ פגום לא נפתח");
sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(exe)); Update("ירדה לתיקיית"); Expect(opened?.EndsWith("Setup-9.0.0.exe") == true, "ההתקנה נפתחת"); Shot(p, "5-update"); p.Close();

// הריבוע הקטן
var dir2 = Path.Combine(Path.GetTempPath(), "fg-" + Guid.NewGuid().ToString("N"));
WidgetWindow Widget() { var x = new WidgetWindow(k, S(), dir2); x.Show(); Pump(); return x; }
c.Family.State.Grants.Clear(); c.Family.State.Requests.Clear(); c.ByName("דן").Hours.Clear(); c.ByName("דן").TimeUp = TimeUp.Lock; _ = c.Send(new() { Cmd = "login", UserId = c.ByName("דן").Id, Password = "1234" });
var wd = Widget(); Expect(wd.ShowInTaskbar, "ריבוע: מופיע בשורת המשימות"); Click(wd, "מעבר לשיעורי בית"); Expect(S().HomeworkChosen, "מעבר לשיעורי בית"); for (int i = 0; i < 5; i++) Pump(); wd.OnStatus(S()); Shot(wd, "10-widget-homework"); Click(wd, "סיום שיעורי בית"); wd.OnStatus(S()); Expect(!S().HomeworkChosen, "חזרה משיעורי בית"); Expect(wd.Topmost && Has(wd, "נשאר") && Has(wd, "היום השתמשת 0:55"), "ריבוע: זמן שנשאר ושעבר"); Shot(wd, "10-widget");
int offs = 0; ShutDownTest(() => offs++); Click(wd, "כיבוי המחשב"); Expect(offs == 0 && All<Button>(wd).Any(b => b.Content is "לכבות? ללחוץ שוב"), "כיבוי: דורש אישור"); Click(wd, "לכבות?"); Expect(offs == 1, "כיבוי אחרי אישור");
Click(wd, "יציאה"); Expect(S().NeedsLogin, "ריבוע: יציאה מהמשתמש"); _ = c.Send(new() { Cmd = "login", UserId = c.ByName("דן").Id, Password = "1234" });
Click(wd, "בקשה מההורים"); var kc = All<ComboBox>(wd).First(); kc.SelectedIndex = 1; Pump(); Click(wd, "שליחת בקשה"); Expect(Has(wd, "איזה אתר"), "ריבוע: אתר חובה");
All<TextBox>(wd).First(x => x.Watermark == "www.example.com").Text = "wikipedia.org"; Shot(wd, "10-widget-request"); Click(wd, "שליחת בקשה");
Expect(c.Family.State.Requests.Single() is { Kind: GrantKind.Site, Value: "wikipedia.org", Minutes: 30 }, "ריבוע: בקשת אתר נשלחה");
Click(wd, "נעוץ"); Expect(!wd.Topmost, "ריבוע: שחרור נעיצה"); Click(wd, "−"); Expect(!Has(wd, "היום השתמשת"), "ריבוע: הקטנה"); Shot(wd, "10-widget-small");
wd.Close(); Expect(wd.IsVisible, "ריבוע: לא נסגר"); wd.Release(); wd = Widget(); Expect(wd.State is { Small: true, Pinned: false }, "ריבוע: זוכר את המצב"); wd.Release();
var dn = c.ByName("דן"); dn.TimeUp = TimeUp.Limit; dn.TimeUpApps = TimeUpApps.Only; dn.TimeUpList = ["winword.exe"]; for (int d = 0; d < 7; d++) dn.DailyMinutes[d] = 10;
Expect(S() is { NeedsLogin: false, Internet: false } && S().Limited!.Contains("וורד"), "אחרי הזמן נשארים עם הגבלות"); dir2 += "b"; wd = Widget(); Shot(wd, "10-widget-timeup"); wd.Release();

// אתר שנחסם: מודיעים רק כשהוא זה שבחלון, והבקשה נשלחת בלחיצה
Status Hit() => new() { BlockedSites = [new("roblox.com", "משחקים")] }; Controller.FrontTitle = () => "חדשות - Chrome"; Expect(k.BlockedSite(Hit()) is null, "חסימה ברקע: בלי הודעה");
c.Family.State.Requests.Clear(); Controller.FrontTitle = () => "www.roblox.com - Google Chrome"; var bt = k.BlockedSite(Hit())!; Shot(bt, "9-blocked"); Click(bt, "נחסם בטעות?"); Expect(Has(bt, "הבקשה נשלחה") && c.Family.State.Requests.Single() is { Kind: GrantKind.Site, Value: "roblox.com" }, "בקשה מהודעת החסימה"); Expect(k.BlockedSite(Hit()) is null, "לא מודיעים שוב ושוב"); bt.Close();

// הסתרת תמונות: מסך מדומה, מודל מדומה, והחלונות האמיתיים
eyes.Clean = false; c.Family.State.Requests.Clear();
void Until(Func<bool> ok) { for (int i = 0; i < 100 && !ok(); i++) { Thread.Sleep(50); Pump(); } }
var ig = k.Images; await ig.Set(ImageLevel.Modest); Until(() => ig.Windows.Any(x => x.IsVisible)); var pc = ig.Windows.FirstOrDefault(x => x.IsVisible);
Expect(pc is not null && pc.At is { X: <= 200, Y: <= 100, Right: >= 520, Bottom: >= 340 } && pc.At.W < 360, $"התמונה כוסתה כולה {ig.Problem}"); Shot(pc!, "9-picture-hidden");
ImageGuard.ReportEvery = default; int was = c.ByName("דן") is var dd ? c.Family.State.Usage[dd.Id].Values.Sum(x => x.Images) : 0; await ig.Set(ImageLevel.Modest); Expect(c.Family.State.Usage[dd.Id].Values.Sum(x => x.Images) == was + 1, "התמונה נספרה בדוח");
var it = ig.Toast(); it.Show(); Shot(it, "9-picture-toast"); Click(it, "הוסתרה בטעות?"); Expect(Has(it, "הבקשה נשלחה") && c.Family.State.Requests.Single().Kind == GrantKind.Images, "בקשה מהודעת ההסתרה"); it.Close(); c.Family.State.Requests.Clear();
eyes.Clean = true; Until(() => ig.Windows.All(x => !x.IsVisible)); Expect(ig.Windows.All(x => !x.IsVisible), "הכיסוי ירד כשהתמונה נעלמה"); eyes.Clean = false; Until(() => ig.Windows.Any(x => x.IsVisible)); await ig.Set(ImageLevel.Off); Pump(); Expect(ig.Windows.All(x => !x.IsVisible), "כשהסינון כבוי אין כיסויים");

var to = new ToastWindow("נשארו 5 דקות. כדאי לשמור את העבודה"); to.Show(); Shot(to, "9-toast");
Environment.Exit(Environment.ExitCode);

class FakeNet(Func<string, byte[]> reply) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(reply(r.RequestUri!.ToString())) });
}

class FakeModel : FamilyGuard.Images.IImageModel
{
    public List<FamilyGuard.Images.Hit> Find(FamilyGuard.Images.Frame f, FamilyGuard.Images.Box a, double scale) => f.Px[(200 * f.W + 300) * 4] == 255 ? [] : [new(FamilyGuard.Images.Parts.Belly, 0.9f, new(300, 200, 40, 40))];
}
class FakeEyes : IEyes
{
    public volatile bool Clean;
    public IReadOnlyList<(FamilyGuard.Images.Box At, FamilyGuard.Images.Frame Frame)> Look()
    {
        var f = new FamilyGuard.Images.Frame(1280, 720); Array.Fill(f.Px, (byte)255);
        if (!Clean) for (int y = 100; y < 340; y++) for (int x = 200; x < 520; x++) f.Px[(y * f.W + x) * 4] = (byte)((x * 7 + y * 13) % 200);
        return [(new(0, 0, 1280, 720), f)];
    }
}
