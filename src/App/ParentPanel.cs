using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using FamilyGuard.Core;
using static FamilyGuard.App.Ui;
namespace FamilyGuard.App;

/// <summary>מסך ההורים: משפחה, דוחות, הגדרות.</summary>
public class ParentPanel : DockPanel
{
    readonly IClient _client; string _pw; readonly Action _exit;
    readonly TextBlock _msg = Text("", "Danger");
    
    readonly string[] _tabs = ["המשפחה", "דוחות", "הגדרות"];
    int _tab; UserPolicy? _edit;
    ParentView _v = new();
    static readonly string[] Days = ["ראשון", "שני", "שלישי", "רביעי", "חמישי", "שישי", "שבת"];

    public ParentPanel(IClient client, string pw, Action exit)
    {
        (_client, _pw, _exit) = (client, pw, exit);
        LastChildFill = true; Margin = new(20);
    }

    public async Task Reload() => await Do(new() { Cmd = "view" });

    async Task<bool> Do(Request r, string? done = null)
    {
        r.Password = _pw;
        var res = await _client.Send(r);
        if (res.Parent is not null) _v = res.Parent;
        if (res.Ok) Render();
        _msg.Res(TextBlock.ForegroundProperty, res.Ok ? "Accent" : "Danger");
        _msg.Text = res.Ok ? done ?? "" : res.Error;
        return res.Ok;
    }

    /// <summary>בלי לבנות את המסך מחדש, כדי לא לאבד מה שעוד לא נשמר בעריכה.</summary>
    async Task<bool> Quiet(Request r) { r.Password = _pw; var res = await _client.Send(r); if (res.Parent is not null) _v = res.Parent; if (!res.Ok) { _msg.Res(TextBlock.ForegroundProperty, "Danger"); _msg.Text = res.Error; } return res.Ok; }

    public void Show(int tab, UserPolicy? edit = null) { (_tab, _edit) = (tab, edit is null ? null : Json.From<UserPolicy>(Json.To(edit))); _msg.Text = ""; Render(); }

    void Render()
    {
        Children.Clear();
        var nav = Row(_tabs.Select((t, i) => (Control)Button(t, () => Show(i), i == _tab ? Look.Primary : Look.Plain)).Append(Button("רענון", Reload)).Append(Button("יציאה", _exit)).ToArray());
        nav.Margin = new(0, 0, 0, 8); _msg.Margin = new(0, 0, 0, 8);
        SetDock(nav, Dock.Top); SetDock(_msg, _edit is null ? Dock.Top : Dock.Bottom);
        Children.Add(nav);
        Control? page = null;
        if (_edit is not null)
        {
            // פס השמירה צף למטה, וההודעות מופיעות ממש מעליו
            (page, var buttons) = Editor(_edit);
            var bar = new Border { Child = buttons, Padding = new(0, 8, 0, 0), BorderThickness = new(0, 1, 0, 0) }.Res(Border.BorderBrushProperty, "Line");
            SetDock(bar, Dock.Bottom); Children.Add(bar);
        }
        Children.Add(_msg);
        Children.Add(new ScrollViewer { Content = page ?? _tab switch { 0 => Home(), 1 => Reports(), _ => Settings() }, Padding = new(0, 0, 12, 0), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
    }

    // ---------- המשפחה ----------
    Control Home()
    {
        var now = DateTimeOffset.UtcNow;
        var col = Col();
        foreach (var q in _v.State.Requests)
        {
            if (q.Task != "")
            {
                var done = Card(Text($"{q.UserName} סיים/ה משימה: {q.Reason}", bold: true), Row(Button($"אישור הפרס, {q.Minutes} דקות", () => Do(new() { Cmd = "reward", Value = q.Id }, "הפרס נשלח"), Look.Primary), Button("דחייה", () => Do(new() { Cmd = "deny", Value = q.Id }, "נדחה"), Look.Danger)));
                done.Res(Border.BorderBrushProperty, "Accent"); done.BorderThickness = new(2); col.Children.Add(done); continue;
            }
            Button Yes(int m) => Button($"{m} דקות", () => Do(new() { Cmd = "grant", UserId = q.UserId, Kind = q.Kind, Value = q.Value, Minutes = m }, "אושר"), Look.Primary);
            var card = Card(Text($"{q.UserName} מבקש/ת: {Core.Family.KindName(q.Kind)} {(q.Kind == GrantKind.App ? AppNames.Of(_v.State, q.Value) : q.Value)}{(q.Minutes > 0 ? $", {q.Minutes} דקות" : "")}", bold: true),
                Text(q.Reason == "" ? "בלי הסבר" : q.Reason, "Muted"), Row(Yes(15), Yes(30), Yes(60), Button("לתמיד", () => Do(new() { Cmd = "allowsite", UserId = q.UserId, Value = q.Value }, "האתר אושר לתמיד")), Button("דחייה", () => Do(new() { Cmd = "deny", Value = q.Id }, "נדחה"), Look.Danger)));
            var parts = ((StackPanel)card.Child!).Children;
            if (q.Kind != GrantKind.Site) { var row = (WrapPanel)parts[2]; row.Children.RemoveAt(3); }     // "לתמיד" רק לאתרים
            if (q.Kind == GrantKind.Internet && q.Value != "") parts.Insert(2, Muted("הבקשה הגיעה ממחשב עם גרסה ישנה: אישור פותח את כל האינטרנט לזמן הזה."));
            if (q.Link != "") parts.Insert(2, new SelectableTextBlock { Text = q.Link, TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight });
            card.Res(Border.BorderBrushProperty, "Accent"); card.BorderThickness = new(2);
            col.Children.Add(card);
        }

        if (_v.SiteProblem is { } bad) col.Children.Add(Card(Text("סינון האתרים לא פועל במחשב הזה", "Danger", bold: true), Text(bad)));
        if (_v.ImageProblem is { } bi) col.Children.Add(Card(Text("הסתרת התמונות לא פועלת במחשב הזה", "Danger", bold: true), Text(bi)));
        var news = _v.State.Audit.Where(a => a.Alert && a.At > _v.State.AlertsSeen && now - a.At < TimeSpan.FromDays(7)).Reverse().ToList();
        if (news.Count > 0)
        {
            var card = Card(Text("התראות חדשות", bold: true)); var list = ((StackPanel)card.Child!).Children;
            foreach (var a in news.Take(6)) list.Add(Text($"{a.At.ToLocalTime():dd/MM HH:mm}  {a.User}: {a.Text}"));
            if (news.Count > 6) list.Add(Muted($"ועוד {news.Count - 6}, ביומן שבדוחות"));
            list.Add(Button("ראיתי", () => Do(new() { Cmd = "alertsseen" }, "סומן")));
            card.Res(Border.BorderBrushProperty, "Accent"); card.BorderThickness = new(2); col.Children.Add(card);
        }
        col.Children.Add(Card(Text("לכל המשפחה", bold: true), Override("*", now)));

        foreach (var u in _v.Users)
        {
            var used = PolicyEngine.Usage(_v.State, u.Id, PolicyEngine.DayKey(DateTime.Now)).Minutes;
            var limit = u.DailyMinutes.TryGetValue(HebrewDays.Index(u, DateTime.Now), out var m) ? $" מתוך {Dur(m + PolicyEngine.Bonus(_v.State, u.Id, PolicyEngine.DayKey(DateTime.Now)))}" : "";
            var role = u.Role switch { Role.Guest => " (אורח)", Role.Parent => " (הורה)", _ => "" };
            var card = Card(Text(u.DisplayName + role, bold: true),
                Muted($"היום: {Dur(used)}{limit}" + (u.WeeklyMinutes is { } wk ? $" · השבוע: {Dur(PolicyEngine.WeekMinutes(_v.State, u.Id, DateTime.Now))} מתוך {Dur(wk)}" : "") + (u.InternetEnabled ? u.Sites switch { SiteMode.Off => u.Role == Role.Parent ? "" : " · אתרים: בלי סינון", SiteMode.Only => " · רק אתרים מהרשימה", _ => " · אתרים מסוננים" } : " · בלי אינטרנט") + (u.HomeworkMode ? " · מצב שיעורי בית" : "") + (u.Enabled ? "" : " · ההגבלות כבויות")));
            var inner = (StackPanel)card.Child!;
            if (_v.State.Rewards.Where(r => r.UserId == u.Id && r.UsedDay == "").Sum(r => r.Minutes) is > 0 and var saved) inner.Children.Add(Muted($"פרסים שעוד לא נוצלו: {Dur(saved)}"));
            if (u.Role != Role.Guest && !_v.WithPassword.Contains(u.Id)) inner.Children.Add(Text("עוד לא נקבעה סיסמה. קבעו אותה בהגדרות.", "Danger", "SmallSize"));
            if (u.Role != Role.Parent)
            {
                Button Plus(int x) => Button($"+{x} דק׳", () => Do(new() { Cmd = "grant", UserId = u.Id, Minutes = x }, $"ל{u.DisplayName} נוספו {x} דקות"));
                inner.Children.Add(Row(Plus(15), Plus(30), Plus(60), Button("הגדרות", () => Show(0, u), Look.Primary)));
                inner.Children.Add(Override(u.Id, now));
            }
            else inner.Children.Add(Button("הגדרות", () => Show(0, u)));
            col.Children.Add(card);
        }
        col.Children.Add(AddUser());
        return col;
    }

    Control Override(string id, DateTimeOffset now)
    {
        var mins = new ComboBox { ItemsSource = new[] { "לחצי שעה", "לשעה", "לשעתיים", "ל-24 שעות" }, SelectedIndex = 1 };
        int M() => new[] { 30, 60, 120, 1440 }[mins.SelectedIndex];
        Control One(string cmd, List<Override> list, string on, string active, Look look)
        {
            var cur = list.FirstOrDefault(o => o.UserId == id && o.Until > now);
            return cur is null ? Button(on, () => Do(new() { Cmd = cmd, UserId = id, Minutes = M() }, "בוצע"), look)
                : Button($"{active} עד {cur.Until.ToLocalTime():HH:mm} · ביטול", () => Do(new() { Cmd = cmd, UserId = id, Minutes = 0 }, "בוטל"), Look.Primary);
        }
        return Row(One("pause", _v.State.Pauses, "השהיית חסימות", "מושהה", Look.Plain), One("nonet", _v.State.NoInternet, "ניתוק אינטרנט", "מנותק", Look.Plain),
            One("lock", _v.State.Locks, "נעילה עכשיו", "נעול", Look.Danger), mins);
    }

    Control AddUser()
    {
        var name = Input("למשל: דן"); var pw = Input("לפחות 4 תווים", password: true);
        var guest = Check("אורח, בלי סיסמה", false);
        guest.IsCheckedChanged += (_, _) => pw.IsEnabled = guest.IsChecked != true;
        return Card(Text("הוספת משתמש", bold: true), Row(Field("שם", name), Field("סיסמה", pw)), guest,
            Button("הוספה", async () =>
            {
                var u = new UserPolicy { DisplayName = name.Text ?? "", Role = guest.IsChecked == true ? Role.Guest : Role.Child }.WithSites();
                if (!await Do(new() { Cmd = "saveuser", NewPassword = guest.IsChecked == true ? null : pw.Text, User = u })) return;
                Show(0, _v.Users.First(x => x.Id == u.Id));     // ישר לבחירת הזמנים
                _msg.Text = "נוסף, ומופיע במסך הכניסה. עכשיו אפשר לקבוע זמנים";
            }, Look.Primary));
    }

    // ---------- הגדרות משתמש ----------
    /// <summary>מחזיר את ההגדרות, ואת פס השמירה שנשאר תמיד למטה.</summary>
    (Control Body, Control Bar) Editor(UserPolicy u)
    {
        var name = Input("", text: u.DisplayName);
        var role = new ComboBox { ItemsSource = new[] { "ילד/ה", "אורח", "הורה (בלי הגבלות)" }, SelectedIndex = (int)u.Role };
        var enabled = Check("ההגבלות פעילות", u.Enabled); var net = Check("אינטרנט מותר", u.InternetEnabled);
        var theme = new ComboBox { ItemsSource = Themes.All.Select(t => t.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(Themes.All, t => t.Id == u.Theme)) };

        // זמן שימוש: יומי, שבועי או שניהם
        var quota = new ComboBox { ItemsSource = new[] { "בלי הגבלת זמן", "זמן יומי", "זמן שבועי", "גם יומי וגם שבועי" }, SelectedIndex = (u.DailyMinutes.Count > 0 ? 1 : 0) + (u.WeeklyMinutes is null ? 0 : 2) };
        var weekly = Input("למשל 600", 180, text: u.WeeklyMinutes?.ToString() ?? ""); var weekBox = Field("דקות בשבוע (מיום ראשון עד שבת)", weekly);
        // ימים: שלוש קבוצות, או כל יום בנפרד. בקבוצות, השורה של יום ראשון היא כל ימי החול
        string Of(int d) => (u.Hours.TryGetValue(d, out var x) ? "h" + HoursText.Format(x) : "") + "|" + (u.DailyMinutes.TryGetValue(d, out var y) ? y : "");
        var by = new ComboBox { ItemsSource = new[] { "ימי חול, שישי, שבת", "כל יום בנפרד" }, SelectedIndex = Enumerable.Range(1, 4).All(d => Of(d) == Of(0)) ? 0 : 1 };
        var holy = Check("ערב חג כמו שישי, וחג כמו שבת", u.HolidaysLikeShabbat);
        var grid = new Grid { ColumnDefinitions = new("Auto,Auto,Auto,Auto"), RowDefinitions = new(string.Join(",", Enumerable.Repeat("Auto", 8))) };
        var cells = new List<(Control C, int Row, int Col)>();
        void Put(Control c, int row, int col) { c.Margin = new(0, 3, 12, 3); Grid.SetRow(c, row); Grid.SetColumn(c, col); grid.Children.Add(c); cells.Add((c, row, col)); }
        Put(Muted("יום"), 0, 0); Put(Muted("מותר"), 0, 1); Put(Muted("שעות פעילות (ריק = כל היום)"), 0, 2); Put(Muted("דקות ביום"), 0, 3);
        var allow = new CheckBox[7]; var hours = new TextBox[7]; var daily = new TextBox[7]; var names = new TextBlock[7];
        for (int d = 0; d < 7; d++)
        {
            var has = u.Hours.TryGetValue(d, out var r);
            var (a, h, m) = (allow[d] = new() { IsChecked = !has || r!.Count > 0 }, hours[d] = Input("09:00-19:00", 230, text: has ? HoursText.Format(r!) : ""), daily[d] = Input("בלי הגבלה", 110, text: u.DailyMinutes.TryGetValue(d, out var dm) ? dm.ToString() : ""));
            h.FlowDirection = FlowDirection.LeftToRight;
            h.IsEnabled = m.IsEnabled = a.IsChecked == true;
            a.IsCheckedChanged += (_, _) => h.IsEnabled = m.IsEnabled = a.IsChecked == true;
            Put(names[d] = Text(""), d + 1, 0); Put(a, d + 1, 1); Put(h, d + 1, 2); Put(m, d + 1, 3);
        }
        bool Groups() => by.SelectedIndex == 0; bool Daily() => quota.SelectedIndex is 1 or 3; bool Weekly() => quota.SelectedIndex is 2 or 3;
        void CopyWeek() { for (int d = 1; d < 5; d++) { allow[d].IsChecked = allow[0].IsChecked; hours[d].Text = hours[0].Text; daily[d].Text = daily[0].Text; } }
        void Layout()
        {
            foreach (var (c, row, col) in cells) c.IsVisible = !(Groups() && row is >= 2 and <= 5) && (col != 3 || Daily());
            bool hd = holy.IsChecked == true;
            for (int d = 0; d < 7; d++) names[d].Text = d == 0 && Groups() ? "ימי חול (ראשון עד חמישי)" : d == 5 && hd ? "שישי וערב חג" : d == 6 && hd ? "שבת וחג" : Days[d];
            weekBox.IsVisible = Weekly();
        }
        by.SelectionChanged += (_, _) => { if (!Groups()) CopyWeek(); Layout(); };
        quota.SelectionChanged += (_, _) => Layout(); holy.IsCheckedChanged += (_, _) => Layout(); Layout();

        // כשנגמר הזמן
        var end = new ComboBox { ItemsSource = new[] { "המחשב ננעל, וחוזרים למסך הכניסה", "נשארים מחוברים, עם הגבלות" }, SelectedIndex = (int)u.TimeUp };
        var endNet = Check("האינטרנט מתנתק", u.TimeUpNoInternet);
        var endApps = new ComboBox { ItemsSource = new[] { "כל התוכנות נפתחות", "רק התוכנות שברשימה (רשימה לבנה)", "הכול חוץ מהתוכנות שברשימה (רשימה שחורה)" }, SelectedIndex = (int)u.TimeUpApps };
        var endList = new AppPicker(_v.State, u.TimeUpList);
        var endBox = Col(endNet, Field("תוכנות אחרי שנגמר הזמן", endApps), endList);
        void EndLayout() { endBox.IsVisible = end.SelectedIndex == 1; endList.IsVisible = endApps.SelectedIndex > 0; }
        end.SelectionChanged += (_, _) => EndLayout(); endApps.SelectionChanged += (_, _) => EndLayout(); EndLayout();

        // אתרים
        var sites = new ComboBox { ItemsSource = new[] { "בלי סינון ובלי רישום", "חסימה לפי נושאים ורשימות", "רק אתרים שברשימת המותרים" }, SelectedIndex = (int)u.Sites };
        var topics = Topics.All.Select(t => (t.Id, Box: Check(t.Name, u.BlockedTopics.Contains(t.Id)))).ToList();
        var topicRow = new WrapPanel { ItemWidth = 200 }; foreach (var t in topics) topicRow.Children.Add(t.Box);
        var safe = Check("חיפוש בטוח בגוגל, בבינג וב-DuckDuckGo", u.SafeSearch); var tube = Check("יוטיוב במצב מוגבל", u.SafeYoutube);
        var no = SiteBox(u.BlockedSites); var yes = SiteBox(u.AllowedSites);
        var topicBox = Col(Text("לחסום את הנושאים:", size: "SmallSize", bold: true), topicRow); var noBox = Field("אתרים חסומים, אחד בכל שורה", no);
        var siteBox = Col(topicBox, safe, tube, Row(Field("אתרים מותרים תמיד, אחד בכל שורה", yes), noBox), Muted("כל אתר כולל את כל הדפים שלו. אתר מותר נפתח גם אם הנושא שלו חסום. האתרים נרשמים בדוח, ושינוי מתחיל לפעול בתוך דקה."));
        void SiteLayout() { siteBox.IsVisible = sites.SelectedIndex > 0; topicBox.IsVisible = noBox.IsVisible = sites.SelectedIndex == 1; }
        sites.SelectionChanged += (_, _) =>
        {
            // הדלקה ראשונה: מתחילים מהנושאים המומלצים
            if (sites.SelectedIndex == 1 && u.Sites == SiteMode.Off && topics.All(t => t.Box.IsChecked != true)) foreach (var t in topics) t.Box.IsChecked = Topics.Default.Contains(t.Id);
            SiteLayout();
        };
        SiteLayout();

        // תמונות
        var images = new ComboBox { ItemsSource = new[] { "לא להסתיר", "עירום בלבד", "גם לבוש חושף, כמו בגדי ים (מומלץ)", "גם לבוש צמוד. מסתיר הרבה תמונות רגילות" }, SelectedIndex = (int)u.Images };

        var apps = new AppPicker(_v.State, u.Apps, minutes: true);
        var hw = Check("מצב שיעורי בית דלוק תמיד", u.HomeworkMode); var hwNet = Check("האינטרנט מנותק", u.HomeworkNoInternet); var hwCount = Check("הזמן נספר בזמן השימוש היומי והשבועי", u.HomeworkCounts);
        var hwApps = new AppPicker(_v.State, u.HomeworkApps);
        // משימות ופרסים
        var tasks = new List<(Chore T, TextBox Name, TextBox Min, CheckBox Once)>(); var taskRows = Col(); taskRows.Spacing = 4;
        void AddTask(Chore t)
        {
            var x = (T: t, Name: Input("למשל: סידור החדר", 230, text: t.Name), Min: Input("15", 60, text: t.Minutes.ToString()), Once: Check("פעם אחת", t.Once)); tasks.Add(x);
            Control row = null!; row = Row(x.Name, x.Min, Text("דקות"), x.Once, Button("✕", () => { tasks.Remove(x); taskRows.Children.Remove(row); })); taskRows.Children.Add(row);
        }
        foreach (var t in u.Tasks) AddTask(t);
        var prizes = Col(); foreach (var r in _v.State.Rewards.Where(r => r.UserId == u.Id && r.UsedDay == "")) { Control row = null!; row = Row(Text($"{r.Text}: {r.Minutes} דק׳"), Button("ביטול הפרס", async () => { if (await Quiet(new() { Cmd = "unreward", Value = r.Id })) prizes.Children.Remove(row); })); prizes.Children.Add(row); }
        // כניסת שבת וצאת שבת
        var before = Check("ביום שישי, סוף השימוש לפני כניסת שבת:", u.ShabbatBefore is not null); var beforeMin = Input("30", 80, text: (u.ShabbatBefore ?? 30).ToString());
        var after = Check("במוצאי שבת, תחילת השימוש אחרי צאת שבת:", u.ShabbatAfter is not null); var afterMin = Input("30", 80, text: (u.ShabbatAfter ?? 30).ToString());
        void Tie(CheckBox c, TextBox t) { t.IsEnabled = c.IsChecked == true; c.IsCheckedChanged += (_, _) => t.IsEnabled = c.IsChecked == true; }
        Tie(before, beforeMin); Tie(after, afterMin);
        var pw = Input("לפחות 4 תווים", password: true);

        int? Num(string? t, string what)
        {
            if (string.IsNullOrWhiteSpace(t)) return null;
            return int.TryParse(t, out var n) && n is >= 0 and <= 10080 ? n : throw new UserError($"{what}: צריך לכתוב מספר דקות");
        }
        async Task Save()
        {
            try
            {
                u.DisplayName = name.Text ?? ""; u.Role = (Role)role.SelectedIndex; u.Enabled = enabled.IsChecked == true; u.InternetEnabled = net.IsChecked == true;
                u.Theme = Themes.All[theme.SelectedIndex].Id; u.HolidaysLikeShabbat = holy.IsChecked == true;
                u.WeeklyMinutes = Weekly() ? Num(weekly.Text, "זמן שבועי") ?? throw new UserError("צריך לכתוב כמה דקות בשבוע") : null;
                if (Groups()) CopyWeek();
                u.Hours.Clear(); u.DailyMinutes.Clear();
                for (int d = 0; d < 7; d++)
                {
                    if (allow[d].IsChecked != true) { u.Hours[d] = []; continue; }
                    if (HoursText.Parse(hours[d].Text ?? "") is { Count: > 0 } r) u.Hours[d] = r;
                    if (Daily() && Num(daily[d].Text, "יום " + Days[d]) is { } n) u.DailyMinutes[d] = n;
                }
                if (Daily() && u.DailyMinutes.Count == 0) throw new UserError("צריך לכתוב כמה דקות ביום");
                (u.TimeUp, u.TimeUpNoInternet, u.TimeUpApps, u.TimeUpList) = ((TimeUp)end.SelectedIndex, endNet.IsChecked == true, (TimeUpApps)endApps.SelectedIndex, endList.Exes);
                if (u.TimeUp == TimeUp.Limit && u.TimeUpApps != TimeUpApps.All && u.TimeUpList.Count == 0) throw new UserError("כשנגמר הזמן: צריך לבחור לפחות תוכנה אחת ברשימה");
                u.Apps = apps.Items.Select(x => new AppRule { Exe = x.Exe, DailyMinutes = Num(x.Minutes, x.Name) }).ToList();
                (u.Sites, u.SafeSearch, u.SafeYoutube, u.BlockedTopics) = ((SiteMode)sites.SelectedIndex, safe.IsChecked == true, tube.IsChecked == true, topics.Where(t => t.Box.IsChecked == true).Select(t => t.Id).ToList());
                List<string> Lines(TextBox t) => (t.Text ?? "").Split(['\n', '\r', ',', ' '], StringSplitOptions.RemoveEmptyEntries).ToList();
                (u.AllowedSites, u.BlockedSites) = (Lines(yes), Lines(no));
                u.Images = (ImageLevel)images.SelectedIndex;
                foreach (var x in tasks) (x.T.Name, x.T.Minutes, x.T.Once) = ((x.Name.Text ?? "").Trim(), Num(x.Min.Text, "משימות") ?? throw new UserError("משימות: צריך לכתוב כמה דקות"), x.Once.IsChecked == true);
                u.Tasks = tasks.Select(x => x.T).Where(t => t.Name != "").ToList();
                u.HomeworkMode = hw.IsChecked == true;
                (u.HomeworkApps, u.HomeworkNoInternet, u.HomeworkCounts) = (hwApps.Exes, hwNet.IsChecked == true, hwCount.IsChecked == true);
                if (u.HomeworkMode && u.HomeworkApps.Count == 0) throw new UserError("שיעורי בית: צריך לבחור לפחות תוכנה אחת");
                int? Minutes(CheckBox c, TextBox t) => c.IsChecked != true ? null : Num(t.Text, "זמני שבת") is { } n and <= 1440 ? n : throw new UserError("זמני שבת: צריך מספר דקות בין 0 ל-1440");
                (u.ShabbatBefore, u.ShabbatAfter) = (Minutes(before, beforeMin), Minutes(after, afterMin));
            }
            catch (UserError e) { _msg.Res(TextBlock.ForegroundProperty, "Danger"); _msg.Text = e.Message; return; }
            var keep = _edit; _edit = null;
            if (!await Do(new() { Cmd = "saveuser", User = u, NewPassword = pw.Text }, "נשמר")) _edit = keep;
        }
        bool sure = false; Button del = null!;
        del = Button("מחיקת המשתמש", async () =>
        {
            if (!sure) { sure = true; del.Content = "בטוחים? לחיצה נוספת תמחק את ההגדרות והדוחות שלו"; return; }
            _edit = null; await Do(new() { Cmd = "removeuser", UserId = u.Id }, "המשתמש הוסר");
        }, Look.Danger);

        var res = Col(Card(Text("פרטים", bold: true), Row(Field("שם לתצוגה", name), Field("סוג", role), Field("ערכת נושא", theme)), Field(_v.WithPassword.Contains(u.Id) ? "סיסמה חדשה (ריק = בלי שינוי)" : "סיסמה", pw), Row(enabled, net)),
            Card(Text("זמן שימוש", bold: true), quota, weekBox),
            Card(Text("שעות וימים", bold: true), by, grid, holy, Row(before, beforeMin, Text("דקות")), Row(after, afterMin, Text("דקות")),
                Muted(Shabbat.Coming(DateTime.Now, _v.City, TimeZoneInfo.Local) + ". את העיר משנים בהגדרות הכלליות. אחרי צאת שבת נפתח גם אם \"שבת\" לא מסומנת כמותרת, ועד אז סגור."), Muted("מותר לכתוב כמה טווחים עם פסיק. החגים מחושבים לפי הלוח העברי, והיום מתחלף בחצות.")),
            Card(Text("מה קורה כשנגמר הזמן", bold: true), Muted("גם מחוץ לשעות הפעילות. \"נעילה עכשיו\" של ההורים נועלת תמיד לגמרי."), end, endBox),
            Card(Text("אתרים", bold: true), sites, siteBox),
            Card(Text("תמונות", bold: true), images, Muted("בודק את מה שמוצג על המסך, בכל דפדפן ובכל תוכנה, ומכסה תמונות שנראות לא מתאימות. הבדיקה במחשב עצמו: שום תמונה לא נשמרת ולא נשלחת. הבדיקה לא מושלמת: לפעמים תמונה רגילה תוסתר, לפעמים תמונה תחמוק, ותמונה חדשה עלולה להיראות לרגע לפני שהיא מוסתרת.")),
            Card(Text("תוכנות", bold: true), Muted("בלי מספר דקות התוכנה חסומה לגמרי."), apps),
            Card(Text("שיעורי בית", bold: true), Muted("רק התוכנות שתבחרו כאן נפתחות. אחרי שתבחרו, הילד יוכל להיכנס לשיעורי בית בעצמו ולחזור. אם הזמן לא נספר, אפשר להמשיך בשיעורי בית גם כשזמן השימוש נגמר, בתוך שעות הפעילות."), hwApps, hwNet, hwCount, hw),
            Card(Text("משימות ופרסים", bold: true), Muted("הילד מסמן \"עשיתי\", אתם מאשרים, והדקות נשמרות לו עד שיבחר להשתמש בהן. הן נוספות למכסה היומית והשבועית של אותו יום, ולא פותחות שעות סגורות, שבת או נעילה."), taskRows, Button("הוספת משימה", () => AddTask(new())), prizes),
            del);
        return (res, Row(Button("שמירה", Save, Look.Primary), Button("ביטול", () => Show(0))));
    }

    // ---------- דוחות ----------
    int _days = 7;
    Control Reports()
    {
        // מהמחשבים האחרים מגיע לכאן רק השבוע האחרון, ולכן לתקופה ארוכה יותר הנתונים היו חלקיים
        bool linked = _v.Cloud is { Linked: true }; if (linked && _days > 7) _days = 7;
        var col = Col(Row(Report.Periods.Where(x => !linked || x.Days <= 7).Select(x => (Control)Button(x.Name, () => { _days = x.Days; Show(1); }, x.Days == _days ? Look.Primary : Look.Plain)).ToArray()),
            Muted(linked ? "הזמנים כוללים את כל המחשבים המחוברים; האתרים והיומן הם של המחשב הזה. תקופות ארוכות יותר: באפליקציה בטלפון." : "המידע נשמר 60 יום."));
        foreach (var u in _v.Users.Where(u => u.Role != Role.Parent))
        {
            var r = Report.Of(_v.State, u.Id, DateTime.Today, _days);
            var c = Card(Text(u.DisplayName, bold: true), Text($"סה״כ {Dur(r.Total)}" + (_days > 1 && r.ActiveDays > 0 ? $", בממוצע {Dur(r.Total / r.ActiveDays)} ליום שימוש" : "") + (r.Homework > 0 ? $", ועוד {Dur(r.Homework)} שיעורי בית שלא נספרו" : "")));
            var p = (StackPanel)c.Child!;
            if ((linked && _days > 1 ? null : Report.Compare(r.Total, r.Before, _days, Dur)) is { } diff) p.Children.Add(Muted(diff));
            if (r.Total > 0 && r.Bars.Count > 0) p.Children.Add(Bars(r.Bars));
            foreach (var (exe, sum) in r.Apps.Take(12)) p.Children.Add(Row(Text(AppNames.Of(_v.State, exe)), Muted(Dur(sum))));
            if (r.Sites.Count > 0) p.Children.Add(Field("אתרים שנפתחו", Ltr(string.Join("  ·  ", r.Sites.Take(40)))));
            if (r.Images > 0) p.Children.Add(Row(Text("תמונות שהוסתרו"), Muted(r.Images.ToString())));
            if (r.Blocked.Count > 0) p.Children.Add(Field("אתרים שנחסמו", Muted("גם אתרים שדף אחר ניסה לטעון ברקע, בלי שהילד פתח אותם.")));
            foreach (var x in r.Blocked.Take(20))
                p.Children.Add(Row(Ltr(x.Site), Muted(x.Why), u.AllowedSites.Contains(x.Site) ? Text("מותר מעכשיו", "Accent", "SmallSize") : Button("לאשר לתמיד", async () => { await Do(new() { Cmd = "allowsite", UserId = u.Id, Value = x.Site }, x.Site + " אושר"); })));
            col.Children.Add(c);
        }
        var log = Card(Text("יומן", bold: true));
        foreach (var a in _v.State.Audit.AsEnumerable().Reverse().Take(80))
            ((StackPanel)log.Child!).Children.Add(Text($"{a.At.ToLocalTime():dd/MM HH:mm}  {a.User}: {a.Text}", a.Alert ? "Danger" : "Muted", "SmallSize"));
        col.Children.Add(log);
        return col;
    }

    static Control Bars(List<(string Label, double Minutes)> bars)
    {
        double top = Math.Max(60, bars.Max(b => b.Minutes)); var g = new UniformGrid { Rows = 1, MaxWidth = 90 * bars.Count, HorizontalAlignment = HorizontalAlignment.Left, Height = 110 };
        foreach (var (label, m) in bars)
        {
            TextBlock Mid(string s) { var t = Muted(s); t.HorizontalAlignment = HorizontalAlignment.Center; return t; }
            var x = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new(4, 0), MinWidth = 44 };
            x.Children.AddRange([Mid(m < 1 ? "" : m < 60 ? $"{m:0}" : $"{(int)Math.Round(m) / 60}:{(int)Math.Round(m) % 60:00}"), new Border { Height = Math.Max(2, m / top * 60), CornerRadius = new(4, 4, 0, 0) }.Res(Border.BackgroundProperty, "Accent"), Mid(label)]);
            g.Children.Add(x);
        }
        return g;
    }

    static TextBlock Ltr(string s) { var t = Text(s); t.FlowDirection = FlowDirection.LeftToRight; return t; }

    // ---------- רשת עם נטפרי, רימון וכדומה ----------
    Control Network()
    {
        var title = Text("רשת עם נטפרי, רימון או סינון אחר", bold: true);
        var why = Muted("ברשת מסומנת Family Guard משאיר לספק הסינון את מה שהוא חוסם ממילא (תוכן למבוגרים, הימורים, סמים, היכרויות, הורדות פיראטיות וחיפוש בטוח), וכך השניים לא מתנגשים. שאר הנושאים, הרשימות שלכם, הזמנים והדוחות ממשיכים כרגיל. ברשת אחרת, למשל נקודה חמה של טלפון, הסינון המלא חוזר לבד.");
        var others = _v.Networks.Where(n => n.Id != _v.Network?.Id).ToList();
        string Kind(NetworkMark m) => m.Provider == "" ? "בלי סינון" : Providers.Name(m.Provider) + (m.FilterToo ? ", וגם סינון מלא" : "");
        var list = Col(others.Select(n => (Control)Row(Text($"{n.Name}: {Kind(n)}"), Button("הסרה", async () => { await Do(new() { Cmd = "network", UserId = n.Id, Text = n.Name }, "הסימון הוסר"); }))).ToArray());
        if (_v.Network is not { } net) return Card(title, why, Text("המחשב לא מחובר עכשיו לרשת. התחברו, ואז אפשר לסמן אותה."), list);
        var mark = _v.Networks.FirstOrDefault(n => n.Id == net.Id);
        var found = net.Detected == "" ? "לא זוהה סינון" : "זוהה " + Providers.Name(net.Detected);
        string?[] ids = [null, "", .. Providers.All.Select(p => p.Id)];
        var pick = new ComboBox { ItemsSource = new[] { $"אוטומטי ({found})", "אין סינון ברשת הזאת" }.Concat(Providers.All.Select(p => p.Name)).ToList(), SelectedIndex = Array.IndexOf(ids, mark?.Provider) };
        var too = Check("לסנן גם כאן את כל הנושאים, בנוסף לספק", mark?.FilterToo == true);
        void Show() => too.IsVisible = pick.SelectedIndex > 1; pick.SelectionChanged += (_, _) => Show(); Show();
        return Card(title, why, Field($"הרשת עכשיו: {net.Name}", pick), too,
            Button("שמירת הסימון", async () => { await Do(new() { Cmd = "network", UserId = net.Id, Text = net.Name, Value = ids[pick.SelectedIndex], On = too.IsChecked == true }, "הרשת סומנה"); }, Look.Primary), list);
    }

    // ---------- הגדרות כלליות ----------
    Control Settings()
    {
        var warn = Input("5, 1", text: string.Join(", ", _v.WarnMinutes)); var p1 = Input("לפחות 6 תווים", password: true); var p2 = Input("שוב", password: true);
        var away = new ComboBox { ItemsSource = new[] { "יוצאים מהמשתמש וחוזרים למסך הכניסה", "ממשיכים עם המשתמש האחרון" }, SelectedIndex = _v.SignOutOnAway ? 0 : 1 };
        away.SelectionChanged += async (_, _) => await Do(new() { Cmd = "away", On = away.SelectedIndex == 0 }, "נשמר");
        var city = new ComboBox { ItemsSource = Shabbat.Cities.Select(c => c.Name).ToList(), SelectedIndex = Array.IndexOf(Shabbat.Cities, Shabbat.Find(_v.City)) };
        city.SelectionChanged += async (_, _) => await Do(new() { Cmd = "city", Value = Shabbat.Cities[city.SelectedIndex].Name }, "נשמר");
        return Col(Card(Text("אזהרות לפני סיום הזמן", bold: true), Muted("כמה דקות לפני הסוף תקפוץ הודעה. אפשר כמה מספרים, עם פסיק ביניהם."), warn,
                Button("שמירה", async () =>
                {
                    var parts = (warn.Text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Any(x => !int.TryParse(x, out var n) || n is < 1 or > 120)) { _msg.Res(TextBlock.ForegroundProperty, "Danger"); _msg.Text = "צריך לכתוב מספרים בין 1 ל-120"; return; }
                    await Do(new() { Cmd = "warn", Warn = parts.Select(int.Parse).ToList() }, "נשמר");
                }, Look.Primary)),
            Card(Text("זמני שבת", bold: true), Field("העיר שלפיה מחשבים כניסת שבת וצאת שבת", city), Muted(Shabbat.Coming(DateTime.Now, _v.City, TimeZoneInfo.Local) + $". הכניסה היא {Shabbat.Find(_v.City).Candles} דקות לפני השקיעה.")),
            Card(Text("אחרי מצב שינה, מסך כבוי או נעילה", bold: true), Muted("כשהמסך כבוי הזמן לא נספר."), away),
            Network(), Update(), Cloud(), Windows(),
            Card(Text("החלפת סיסמת ההורים", bold: true), Row(p1, p2),
                Button("החלפה", async () =>
                {
                    if (p1.Text != p2.Text) { _msg.Res(TextBlock.ForegroundProperty, "Danger"); _msg.Text = "הסיסמאות לא זהות"; return; }
                    var n = p1.Text ?? "";
                    if (await Do(new() { Cmd = "parentpassword", NewPassword = n }, "הסיסמה הוחלפה")) _pw = n;
                }, Look.Primary)));
    }

    Control Update()
    {
        var note = Muted("");
        return Card(Text("עדכון התוכנה", bold: true), Text($"הגרסה במחשב הזה: {Updater.Current}"), note,
            Button("הורדת עדכון", async () =>
            {
                try
                {
                    note.Text = "בודק...";
                    if (await Updater.Check() is not { } r) { note.Text = "זו הגרסה האחרונה."; return; }
                    await Updater.Install(r, p => note.Text = $"מוריד גרסה {r.Version}: {p}%");
                    note.Text = $"גרסה {r.Version} ירדה לתיקיית ההורדות, וההתקנה נפתחת. ההגדרות נשמרות.";
                }
                catch (InvalidDataException e) { note.Text = e.Message; }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception)
                { note.Text = "ההורדה לא הצליחה. בדקו את האינטרנט ונסו שוב."; }
            }, Look.Primary));
    }

    Control Cloud()
    {
        var title = Text("אפליקציית ההורים בטלפון", bold: true);
        if (_v.Cloud is not { Available: true } c) return Card(title, Text("הסנכרון עוד לא הופעל בגרסה הזאת.", "Muted"));
        if (c.Linked) return Card(title, Text($"המחשב מחובר בשם \"{c.Computer}\". מצב: {c.Status}"),
            Button("ניתוק המחשב מהמשפחה", async () => { await Do(new() { Cmd = "cloudunlink" }, "המחשב נותק. ההגדרות שבו נשארו"); }, Look.Danger));
        var code = Input("8 תווים", text: ""); code.FlowDirection = FlowDirection.LeftToRight; var pc = Input("למשל: המחשב בסלון");
        return Card(title, Text("באפליקציה בטלפון: הגדרות, ואז \"הוספת מחשב\". הקלידו כאן את הקוד שמופיע שם."),
            Row(Field("קוד מהטלפון", code), Field("שם למחשב הזה", pc)),
            Button("חיבור", async () => { await Do(new() { Cmd = "cloudlink", Value = code.Text, Text = pc.Text }, "המחשב חובר. מעכשיו שינויים בטלפון מתעדכנים כאן"); }, Look.Primary));
    }

    /// <summary>ילד שמשתמש בחשבון Windows של מנהל יכול להסיר את התוכנה, ולכן מציעים חשבון רגיל אחד לכל המשפחה.</summary>
    Control Windows()
    {
        if (!_v.WindowsIsAdmin) return Card(Text("הגנה מפני עקיפה", bold: true), Text("חשבון ה-Windows הזה אינו מנהל. מצוין."));
        var name = Input("", text: "Family");
        return Card(Text("הגנה מפני עקיפה", bold: true),
            Text("חשבון ה-Windows הזה הוא מנהל המחשב. מי שמשתמש בו יכול להסיר את התוכנה. מומלץ ליצור חשבון Windows רגיל אחד לכל המשפחה, ולשמור את חשבון המנהל עם סיסמה להורים בלבד."),
            Row(Field("שם החשבון המשפחתי", name)),
            Button("יצירת חשבון משפחתי", async () => { await Do(new() { Cmd = "familyaccount", Value = name.Text }, "נוצר. צאו מ-Windows ובחרו בו במסך של Windows. מסך הכניסה של Family Guard יופיע שם."); }, Look.Primary));
    }
}
