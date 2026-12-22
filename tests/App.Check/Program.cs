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
Pick(lg, "דן"); Shot(lg, "login-password"); Type(lg, "0000"); Click(lg, "כניסה"); Expect(Has(lg, "שגויה") && S().NeedsLogin, "סיסמת ילד שגויה נדחית");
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
    Shot(ch, "child-" + t.Id);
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
Click(p, "דוחות"); Shot(p, "6-reports");
Click(p, "המשפחה");
var set = All<Button>(p).Where(b => b.Content is "הגדרות").Skip(1).First(); set.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
Shot(p, "7-user");
var hb = All<TextBox>(p).First(x => (x.Watermark ?? "").StartsWith("15:00"));
hb.Text = "18-15"; Click(p, "שמירה"); Expect(Has(p, "שעת הסיום"), "שעות שגויות נדחות");
hb.Text = "15-18"; Click(p, "העתקת יום ראשון"); Click(p, "שמירה");
Expect(c.ByName("דן").Hours[4][0] == new TimeRange(900, 1080), "שעות נשמרו"); p.Close();

var to = new ToastWindow("נשארו 5 דקות. כדאי לשמור את העבודה"); to.Show(); Shot(to, "9-toast");
Environment.Exit(Environment.ExitCode);
