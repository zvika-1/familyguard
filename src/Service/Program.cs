using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using FamilyGuard.Core;
using FamilyGuard.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

if (args.Contains("--cleanup")) { WindowsPlatform.UndoAll(offlineToo: true); return; }

var b = Host.CreateApplicationBuilder(args);
b.Services.AddWindowsService(o => o.ServiceName = "FamilyGuard");
b.Services.AddHostedService<Worker>();
b.Build().Run();

namespace FamilyGuard.Service
{
    class Worker : BackgroundService
    {
        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FamilyGuard");
        static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
        static readonly object LogLock = new();

        static void Log(string text)
        {
            try
            {
                lock (LogLock)
                {
                    var f = Path.Combine(Dir, "service.log");
                    if (new FileInfo(f) is { Exists: true, Length: > 2_000_000 }) File.Move(f, f + ".old", true);
                    File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}\r\n");
                }
            }
            catch (IOException) { }
        }

        /// <summary>רק מנהלים והשירות יכולים לקרוא או לשנות את קבצי ההגדרות.</summary>
        static void SecureFolder()
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            foreach (var sid in new[] { new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), admins })
                acl.AddAccessRule(new(sid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            acl.SetOwner(admins);
            var d = new DirectoryInfo(Dir);
            if (!d.Exists) d.Create(acl); else d.SetAccessControl(acl);
        }

        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            try
            {
                SecureFolder();
                var cs = new JsonStore<FamilyConfig>(Path.Combine(Dir, "config.json"));
                var ss = new JsonStore<FamilyState>(Path.Combine(Dir, "state.json"));
                var config = cs.Load();
                FamilyState state;
                try { state = ss.Load(); }
                catch (InvalidDataException e) { Log(e.Message); state = new(); }     // רק מוני זמן; ההגדרות נשמרות בנפרד
                var os = new WindowsPlatform(Log);
                var guard = new Guard(new Family(config, state), os, () => cs.Save(config), () => ss.Save(state), Log);
                try { WindowsPlatform.UndoAll(offlineToo: false); } catch (Exception e) { Log("ניקוי: " + e); }    // שאריות מהפעלה קודמת
                // בלי זה ילד יכול להגן על תהליך שלו מפני סגירה
                try { System.Diagnostics.Process.EnterDebugMode(); } catch (Exception e) { Log("הרשאת סגירה: " + e.Message); }
                Log("השירות התחיל");

                var link = new JsonStore<CloudLink>(Path.Combine(Dir, "cloud.json"));
                CloudLink linked;
                try { linked = link.Load(); } catch (InvalidDataException e) { Log(e.Message); linked = new(); }
                CloudSync.Version = typeof(Worker).Assembly.GetName().Version?.ToString(3) ?? "";
                guard.Cloud = new CloudSync(guard, CloudConfig.Load(Path.Combine(AppContext.BaseDirectory, "cloud-config.json")), linked, link.Save, Log);
                var cloud = guard.Cloud.Run(stop);

                var net = os.WatchNetwork(stop);
                var apps = ScanApps(guard, stop);
                var pipes = Enumerable.Range(0, 8).Select(i => Serve(guard, i == 0, stop)).ToArray();
                try { Native.WatchDisplay(on => { Log(on ? "המסך דלוק" : "המסך כבוי"); Task.Run(() => guard.DisplayChanged(on, DateTimeOffset.UtcNow)); }); }
                catch (Exception e) { Log("מעקב מסך: " + e); }
                long last = Environment.TickCount64;
                var asleep = Native.TimeAsleep();
                while (!stop.IsCancellationRequested)
                {
                    long t = Environment.TickCount64;
                    // תקרה, כדי שזמן שינה של המחשב לא ייספר
                    var elapsed = TimeSpan.FromMilliseconds(Math.Min(t - last, 15_000));
                    last = t;
                    if (Native.TimeAsleep() is var a && a - asleep > TimeSpan.FromSeconds(2)) { asleep = a; Log("חזרה משינה"); guard.Resumed(DateTimeOffset.UtcNow); }
                    try { guard.Tick(DateTimeOffset.UtcNow, elapsed); } catch (Exception e) { Log(e.ToString()); }
                    try { await Task.Delay(Interval, stop); } catch (OperationCanceledException) { }
                }
                guard.SaveNow();
                // בלי השירות אין מי שיענה, ולכן מחזירים את Windows למצב הרגיל. חסימת האינטרנט של הילד נשארת
                try { SiteGuard.UndoAll(); } catch (Exception e) { Log("ניקוי: " + e); }
                await Task.WhenAll([.. pipes, cloud, apps, net]);
            }
            catch (Exception e) { Log("תקלה חמורה: " + e); Environment.Exit(1); }      // Windows יפעיל מחדש
        }

        /// <summary>התוכנות המותקנות: בהפעלה, פעם בשעה, וכשההורים פותחים את ההגדרות.</summary>
        static async Task ScanApps(Guard guard, CancellationToken stop)
        {
            int last = -1;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var found = await Task.Run(() => InstalledApps.Scan(last < 0 ? Log : _ => { }), stop);
                    guard.SetApps(found);
                    if (found.Count != last) Log($"נמצאו {last = found.Count} תוכנות מותקנות");
                }
                catch (OperationCanceledException) { break; }
                catch (Exception e) { Log("תוכנות מותקנות: " + e); }
                try { await Task.Delay(TimeSpan.FromMinutes(1), stop); await guard.AppsWanted.WaitAsync(TimeSpan.FromHours(1), stop); } catch (OperationCanceledException) { }
            }
        }

        static NamedPipeServerStream NewPipe(bool first)
        {
            var acl = new PipeSecurity();
            acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            // FirstPipeInstance: אם תוכנה אחרת תפסה את השם, ניכשל במקום לשתף איתה
            var opt = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : 0);
            return NamedPipeServerStreamAcl.Create("FamilyGuard", PipeDirection.InOut, 8, PipeTransmissionMode.Byte, opt, 0, 0, acl);
        }

        static async Task Serve(Guard guard, bool first, CancellationToken stop)
        {
            if (!first) await Task.Yield();
            var pipe = NewPipe(first);
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(stop);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    timeout.CancelAfter(TimeSpan.FromSeconds(10));
                    var line = await ReadLine(pipe, timeout.Token);
                    Response res;
                    // הזהות נקבעת לפי Windows, לא לפי מה שהמסך טוען
                    if (!Native.GetNamedPipeClientSessionId(pipe.SafePipeHandle, out var session) || Native.SessionUser(session) is not { Length: > 0 } user)
                        res = Response.Fail("לא זוהה משתמש Windows");
                    else
                    {
                        var r = Json.From<Request>(line);
                        if (r.Cmd.StartsWith("cloud")) timeout.CancelAfter(TimeSpan.FromSeconds(45));      // כמה בקשות רשת
                        res = await guard.HandleAsync(r, session, user, Native.IsAdmin(user) ?? false, DateTimeOffset.UtcNow, timeout.Token);
                    }
                    await pipe.WriteAsync(Encoding.UTF8.GetBytes(Json.To(res) + "\n"), timeout.Token);
                    await pipe.FlushAsync(timeout.Token);
                    await ReadLine(pipe, timeout.Token, eofOk: true);      // ממתינים שהצד השני יסיים לקרוא
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (Exception e) when (e is IOException or OperationCanceledException or System.Text.Json.JsonException) { }
                catch (Exception e) { Log("pipe: " + e); }
                finally { if (pipe.IsConnected) pipe.Disconnect(); else { try { pipe.Disconnect(); } catch (InvalidOperationException) { } catch (IOException) { } } }
            }
            pipe.Dispose();
        }

        static async Task<string> ReadLine(Stream s, CancellationToken ct, bool eofOk = false)
        {
            var ms = new MemoryStream();
            var buf = new byte[4096];
            while (ms.Length < 512_000)
            {
                int n = await s.ReadAsync(buf, ct);
                if (n == 0) { if (eofOk) return ""; throw new IOException("ניתוק"); }
                int nl = Array.IndexOf(buf, (byte)'\n', 0, n);
                ms.Write(buf, 0, nl >= 0 ? nl : n);
                if (nl >= 0) return Encoding.UTF8.GetString(ms.ToArray());
            }
            throw new IOException("הודעה ארוכה מדי");
        }
    }
}
