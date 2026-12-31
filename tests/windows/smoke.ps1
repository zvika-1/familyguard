# בדיקה על Windows אמיתי (מכונת GitHub בלבד!): התקנה, מסך כניסה, אכיפה על ילד שנכנס, הסרה.
if (-not $env:GITHUB_ACTIONS) { throw 'הבדיקה משנה חשבונות וחומת אש. מריצים אותה רק ב-GitHub Actions' }
$ErrorActionPreference = 'Stop'
$script:bad = 0
function Check($ok, $what) { if ($ok) { "ok   $what" } else { "FAIL $what"; $script:bad++ } }
function WaitFor($sec, [scriptblock]$c) { for ($i = 0; $i -lt $sec; $i++) { if (& $c) { return $true }; Start-Sleep 1 }; $false }
$sendCode = @'
function Send($o) {
  $p = [IO.Pipes.NamedPipeClientStream]::new('.', 'FamilyGuard', 'InOut'); $p.Connect(8000)
  $b = [Text.Encoding]::UTF8.GetBytes(($o | ConvertTo-Json -Depth 9 -Compress) + "`n"); $p.Write($b, 0, $b.Length)
  $r = [IO.StreamReader]::new($p, [Text.Encoding]::UTF8).ReadLine(); $p.Dispose(); $r | ConvertFrom-Json
}
'@
Invoke-Expression $sendCode
function Parent($h) { $h.Password = 'secret1'; Send $h }

$i = Start-Process dist\FamilyGuard-Setup.exe '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=install.log' -Wait -PassThru
Check ($i.ExitCode -eq 0) 'installer'
Check (WaitFor 15 { (Get-Service FamilyGuard).Status -eq 'Running' }) 'service running'
Start-Sleep 3
Check (-not ("$(icacls "$env:ProgramData\FamilyGuard")" -match 'Users')) 'data folder closed to children'
$s = (Send @{ Cmd = 'status' }).Status
Check ($s.NeedsSetup -and $s.IsAdmin -and -not $s.NeedsLogin) 'fresh install waits for setup, locks nothing'
$r = Send @{ Cmd = 'setup'; NewPassword = 'secret1' }; Check ($r.Ok) "setup $($r.Error)"
Check (-not (Send @{ Cmd = 'status' }).Status.NeedsLogin) 'parent stays signed in after setup'
# בלי זה מסך כבוי במכונת הבדיקה היה מוציא אותנו באמצע
Check (Parent @{ Cmd = 'away'; On = $false }).Ok 'sleep setting saved'
Check (-not (Send @{ Cmd = 'view'; Password = 'wrong' }).Ok) 'wrong parent password refused'
$rules = @{ DisplayName = 'Dan'; Id = 'dan'; Apps = @(@{ Exe = 'notepad.exe' }, @{ Exe = 'fgtest.exe'; DailyMinutes = 0 }) }
$r = Parent @{ Cmd = 'saveuser'; NewPassword = '1111'; User = $rules }; Check ($r.Ok) "add child $($r.Error)"
$r = Parent @{ Cmd = 'saveuser'; NewPassword = '2222'; User = @{ DisplayName = 'Noa'; Id = 'noa'; InternetEnabled = $false } }; Check ($r.Ok) "add second child $($r.Error)"
$r = Parent @{ Cmd = 'saveuser'; User = @{ DisplayName = 'Guest'; Id = 'guest'; Role = 'Guest' } }; Check ($r.Ok) "add guest $($r.Error)"
$r = Parent @{ Cmd = 'familyaccount'; Value = 'fgfam' }; Check ($r.Ok) "create family Windows account $($r.Error)"
Check (-not ((net localgroup Administrators) -match 'fgfam')) 'family account is not admin'

# חשבון המשפחה נכנס בהתחברות נפרדת (RDP מקומי, שדורש סיסמה, ולכן קובעים אחת לבדיקה בלבד)
$pw = 'Kid-Pass-2931!'; net user fgfam $pw | Out-Null; net localgroup 'Remote Desktop Users' fgfam /add | Out-Null
$ts = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
Set-ItemProperty $ts fDenyTSConnections 0; Set-ItemProperty "$ts\WinStations\RDP-Tcp" UserAuthentication 0
New-Item 'HKCU:\Software\Microsoft\Terminal Server Client' -Force | Out-Null
Set-ItemProperty 'HKCU:\Software\Microsoft\Terminal Server Client' AuthenticationLevelOverride 0 -Type DWord
cmdkey /generic:TERMSRV/127.0.0.2 /user:fgfam "/pass:$pw" | Out-Null
New-Item C:\fgtmp -ItemType Directory -Force | Out-Null; icacls C:\fgtmp /grant 'fgfam:(OI)(CI)M' | Out-Null
# תמונות לבדיקה מאוחרת. מורידים עכשיו, לפני שהאינטרנט נחסם
$pic = 'https://s3.amazonaws.com/images.cocodataset.org'
curl.exe -s -m 20 --retry 3 -o C:\fgtmp\man.jpg "$pic/train2017/000000056550.jpg"; curl.exe -s -m 20 --retry 3 -o C:\fgtmp\plain.jpg "$pic/val2017/000000397639.jpg"
Check ((Get-Item C:\fgtmp\man.jpg).Length -gt 9000 -and (Get-Item C:\fgtmp\plain.jpg).Length -gt 9000) 'test pictures downloaded'
'fgtest', 'fgfree' | ForEach-Object { Copy-Item "$env:SystemRoot\System32\PING.EXE" "C:\fgtmp\$_.exe" }
$rdp = Start-Process mstsc '/v:127.0.0.2 /w:1280 /h:800' -PassThru
function KidActive { [bool]((query user 2>$null) -match 'fgfam.*\sActive\s') }
function KidProc($n) { [bool](Get-Process $n -IncludeUserName -ErrorAction SilentlyContinue | Where-Object UserName -like '*\fgfam') }
Check (WaitFor 60 { KidActive }) 'family account in Windows'
Check (WaitFor 45 { KidProc 'FamilyGuard.App' }) 'app starts by itself'

function KidRun($name, $exe, $arg) {
  $act = if ($arg) { New-ScheduledTaskAction -Execute $exe -Argument $arg } else { New-ScheduledTaskAction -Execute $exe }
  Register-ScheduledTask $name -Action $act -Principal (New-ScheduledTaskPrincipal -UserId fgfam -LogonType Interactive) -Force | Out-Null
  Start-ScheduledTask $name
}
# מריץ קוד בתוך ההתחברות של הילד. השירות מזהה את המסך לפי Windows, ולכן אי אפשר להתחזות אליו מכאן
function KidDo([string]$code) {
  $out = "C:\fgtmp\out-$([guid]::NewGuid().ToString('N')).json"
  Set-Content C:\fgtmp\do.ps1 -Encoding UTF8 ($sendCode + "`n" + '$r = & { ' + $code + ' }' + "`n" + '($r | ConvertTo-Json -Depth 9) | Set-Content "' + $out + '.tmp" -Encoding UTF8; Move-Item "' + $out + '.tmp" "' + $out + '"')
  KidRun 'fgdo' 'powershell.exe' '-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\fgtmp\do.ps1'
  if (-not (WaitFor 40 { Test-Path $out })) { "note: no answer for $code" | Out-Host; return }
  Get-Content $out -Raw -Encoding UTF8 | ConvertFrom-Json
}
function KidStatus { (KidDo 'Send @{ Cmd = "status" }').Status }
function Shot($n) {
  KidDo ('Add-Type -A System.Windows.Forms,System.Drawing; $b = [Windows.Forms.SystemInformation]::VirtualScreen; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($b.X, $b.Y, 0, 0, $m.Size); $m.Save("C:\fgtmp\' + $n + '.png"); 1') | Out-Null
  Copy-Item "C:\fgtmp\$n.png" shots\ -ErrorAction SilentlyContinue
}
# כמה מתוך 9 נקודות על המסך מכוסות בחלון של Family Guard (פינות, קצוות, מרכז, שורת המשימות)
function Covered {
  (KidDo 'Add-Type -A System.Windows.Forms; Add-Type -Name U -Namespace W -MemberDefinition ''[DllImport("user32")] public static extern IntPtr WindowFromPoint(long p); [DllImport("user32")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid); [DllImport("user32")] public static extern bool SetProcessDPIAware(); [DllImport("user32")] public static extern IntPtr GetAncestor(IntPtr h, int f); [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr h, int c); [DllImport("user32")] public static extern int GetWindowLong(IntPtr h, int i);''; [void][W.U]::SetProcessDPIAware(); $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $n = 0; $open = ""; foreach ($x in 3, [int]($b.Width/2), ($b.Width-4)) { foreach ($y in 3, [int]($b.Height/2), ($b.Height-4)) { $id = 0; [void][W.U]::GetWindowThreadProcessId([W.U]::WindowFromPoint(([long]$y -shl 32) -bor $x), [ref]$id); $who = (Get-Process -Id $id).ProcessName; if ($who -eq "FamilyGuard.App") { $n++ } else { $open += "$x,$y=$who " } } }; $id = 0; [void][W.U]::GetWindowThreadProcessId([W.U]::WindowFromPoint(([long]45 -shl 32) -bor ($b.Width - 100)), [ref]$id); $h = [W.U]::GetAncestor([W.U]::WindowFromPoint(([long]45 -shl 32) -bor ($b.Width - 100)), 2); @{ bar = [W.U]::GetWindow($h, 4) -eq [IntPtr]::Zero -and -not ([W.U]::GetWindowLong($h, -20) -band 0x80); widget = (Get-Process -Id $id).ProcessName -eq "FamilyGuard.App"; n = $n; open = $open; size = "$($b.Width)x$($b.Height)" }')
}
$cred = [pscredential]::new('fgfam', (ConvertTo-SecureString $pw -AsPlainText -Force))
function KidWeb($url = 'https://www.microsoft.com') { (Start-Process "$env:SystemRoot\System32\curl.exe" ('-s -m 10 --retry 2 --retry-all-errors -o NUL ' + $url) -Credential $cred -WorkingDirectory C:\ -Wait -PassThru).ExitCode -eq 0 }
$sid = (Get-LocalUser fgfam).SID.Value
function TaskMgrOff { (Get-ItemProperty "Registry::HKEY_USERS\$sid\Software\Microsoft\Windows\CurrentVersion\Policies\System" -ErrorAction SilentlyContinue).DisableTaskMgr -eq 1 }

$st = KidStatus; Check ($st.NeedsLogin) 'login screen shown'; Check ("$($st.LoginUsers.Name)" -eq 'Dan Noa Guest') "users to choose: $($st.LoginUsers.Name)"
Start-Sleep 5; Shot 'windows-login'
$v = Covered; Check ($v.n -eq 9) "login screen covers everything ($($v.n)/9, $($v.size)) $(if ($v.n -ne 9) { $v.open })"
# מקטינים וממזערים את מסך הכניסה בכוח, כמו תוכנה זדונית או שינוי גודל מסך: הוא חייב לחזור לכסות הכול
$hit = 'Add-Type -Name M -Namespace W -MemberDefinition ''[DllImport("user32")] public static extern IntPtr WindowFromPoint(long p); [DllImport("user32")] public static extern IntPtr GetAncestor(IntPtr h, int f); [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f); [DllImport("user32")] public static extern bool ShowWindow(IntPtr h, int c); [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, int[] r);''; $h = [W.M]::GetAncestor([W.M]::WindowFromPoint(([long]200 -shl 32) -bor 200), 2); '
$z = KidDo ($hit + '[void][W.M]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, 700, 500, 0x14); $q = New-Object int[] 4; [void][W.M]::GetWindowRect($h, $q); "$($q[2])x$($q[3])"')
Check ($z -eq '700x500') "login screen was really shrunk ($z)"; Start-Sleep 4; $v = Covered; Check ($v.n -eq 9) "shrunk login screen grows back ($($v.n)/9) $($v.open)"
KidDo ($hit + '[W.M]::ShowWindow($h, 6)') | Out-Null; Start-Sleep 4; $v = Covered; Check ($v.n -eq 9) "minimized login screen comes back ($($v.n)/9) $($v.open)"
Check (-not (KidWeb)) 'no internet before login'; Check (TaskMgrOff) 'task manager blocked'
Get-Process FamilyGuard.App -IncludeUserName | Where-Object UserName -like '*\fgfam' | Stop-Process -Force
Check (WaitFor 25 { KidProc 'FamilyGuard.App' }) 'login screen comes back after being killed'
$rs = Get-NetFirewallRule -DisplayName 'FamilyGuard-*'; $users = ($rs | Get-NetFirewallSecurityFilter).LocalUser
Check ("$users" -match $sid -and @($rs).Count -eq 1) 'block rule names only the family account'
$codes = 'www.microsoft.com', 'github.com', 'www.bing.com', 'github.com' | ForEach-Object { curl.exe -s -m 10 -o NUL "https://$_"; $LASTEXITCODE }
Check (@($codes | Where-Object { $_ -eq 0 }).Count -ge 3) "parent stays online ($codes)"

Check (-not (KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "0000" }').Ok) 'wrong child password refused'
Check (KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "1111" }').Ok 'child signs in'
Check (WaitFor 6 { KidWeb }) 'child online'; Shot 'windows-child'
$v = Covered; Check ($null -ne $v -and $v.n -eq 0) "desktop is free for the child ($($v.n)/9)"
Check ($v.widget) 'timer square is shown on top'; Check ($v.bar) 'timer square has a taskbar button'
KidRun 'fg1' 'notepad.exe'; KidRun 'fg2' 'C:\fgtmp\fgtest.exe' '-n 600 127.0.0.1'; KidRun 'fg3' 'C:\fgtmp\fgfree.exe' '-n 600 127.0.0.1'
Check (WaitFor 10 { KidProc 'fgfree' }) 'allowed program opens'; Start-Sleep 8
Check (-not (KidProc 'notepad')) 'blocked program closed'; Check (-not (KidProc 'fgtest')) 'program over its limit closed'; Check (KidProc 'fgfree') 'other program left alone'
Start-Sleep 5
$state = (Parent @{ Cmd = 'view' }).Parent.State
$state.Audit | ForEach-Object { "audit: $($_.User) $($_.Text)" }
Check ([bool]($state.Audit | Where-Object Text -match 'notepad') -and [bool]($state.Audit | Where-Object Text -match 'fgtest')) 'both programs were really caught'
$day = $state.Usage.dan.PSObject.Properties.Value
Check ($day.Minutes -gt 0 -and $day.Apps.'fgfree.exe' -gt 0) "time and programs recorded ($($day.Minutes))"

Parent @{ Cmd = 'lock'; UserId = 'dan'; Minutes = 10 } | Out-Null; Start-Sleep 5
$st = KidStatus; Check ($st.NeedsLogin -and $st.LoginMessage) 'time up: back to login screen'; Start-Sleep 3; Shot 'windows-timeup'
$v = Covered; Check ($v.n -eq 9) "covered again over open programs ($($v.n)/9)"
Check (KidActive) 'Windows itself stays signed in'; Check (KidProc 'fgfree') 'open programs survive'; Check (-not (KidWeb)) 'offline again'
Check ((KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "1111" }').Denied) 'locked child cannot return'
Check (KidDo 'Send @{ Cmd = "login"; UserId = "noa"; Password = "2222" }').Ok 'other child signs in on the same Windows account'
Check (-not (KidWeb)) 'her own rule applies: no internet'
KidDo 'Send @{ Cmd = "logout" }' | Out-Null
# נגמר הזמן, והילד נשאר מחובר עם רשימה לבנה ובלי אינטרנט
Parent @{ Cmd = 'lock'; UserId = 'dan'; Minutes = 0 } | Out-Null; $zero = @{}; 0..6 | ForEach-Object { $zero["$_"] = 0 }
$r = Parent @{ Cmd = 'saveuser'; User = @{ DisplayName = 'Dan'; Id = 'dan'; DailyMinutes = $zero; TimeUp = 'Limit'; TimeUpApps = 'Only'; TimeUpList = @('fgfree.exe') } }; Check ($r.Ok) "limits after time is up saved $($r.Error)"
Check (KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "1111" }').Ok 'child signs in after time is up'
KidRun 'fg4' 'C:\fgtmp\fgtest.exe' '-n 600 127.0.0.1'; Start-Sleep 8; $st = KidStatus; Shot 'windows-limited'
Check (-not $st.NeedsLogin -and [bool]$st.Limited) 'stays signed in with limits'; Check (KidProc 'fgfree') 'white list program stays open'; Check (-not (KidProc 'fgtest')) 'other program closed'; Check (-not (KidWeb)) 'offline after time is up'
# שיעורי בית: הילד נכנס בעצמו, גם כשהזמן הרגיל נגמר
KidDo 'Send @{ Cmd = "logout" }' | Out-Null
$r = Parent @{ Cmd = 'saveuser'; User = @{ DisplayName = 'Dan'; Id = 'dan'; DailyMinutes = $zero; HomeworkApps = @('fgfree.exe'); HomeworkNoInternet = $true; HomeworkCounts = $false } }; Check ($r.Ok) "homework saved $($r.Error)"
Check ((KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "1111" }').Denied) 'no regular time left'
Check (KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "1111"; On = $true }').Ok 'child enters homework'
KidRun 'fg5' 'C:\fgtmp\fgtest.exe' '-n 600 127.0.0.1'; Start-Sleep 8; $st = KidStatus; Shot 'windows-homework'
Check ([bool]$st.HomeworkChosen -and -not $st.NeedsLogin) 'homework stays open'; Check (KidProc 'fgfree') 'homework program stays'; Check (-not (KidProc 'fgtest')) 'other program closed in homework'; Check (-not (KidWeb)) 'homework is offline'
$apps = (Parent @{ Cmd = 'view' }).Parent.State.Apps; $names = @($apps.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" })
"note: $($names.Count) programs: $($names -join '; ')"
Check ($names.Count -gt 5 -and [bool]$apps.'chrome.exe') 'installed programs listed by name'
KidDo 'Send @{ Cmd = "logout" }' | Out-Null; Check (KidDo 'Send @{ Cmd = "login"; UserId = "guest" }').Ok 'guest signs in without password'
Check (-not (KidDo 'Send @{ Cmd = "view"; Password = "1111" }').Ok) 'child cannot open parent settings'

# סינון אתרים: ילד עם נושאים, רשימה וחיפוש בטוח
KidDo 'Send @{ Cmd = "logout" }' | Out-Null
$nrpt = 'HKLM:\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig\*'
# שאלת DNS ישירה, בלי לעבור דרך Windows: מה שתוכנה עוקפת עושה
$rawDns = '$u = [Net.Sockets.UdpClient]::new(); $u.Client.ReceiveTimeout = 3000; $raw = try { $u.Connect("8.8.8.8", 53); $q = [byte[]](1,2,1,0,0,1,0,0,0,0,0,0,7) + [Text.Encoding]::ASCII.GetBytes("example") + [byte[]](3) + [Text.Encoding]::ASCII.GetBytes("com") + [byte[]](0,0,1,0,1); [void]$u.Send($q, $q.Length); $e = [Net.IPEndPoint]::new(0, 0); $u.Receive([ref]$e).Length -gt 12 } catch { $false }; $tcp = @(foreach ($x in @(@("9.9.9.9", 53), @("1.1.1.1", 853), @("1.1.1.1", 443))) { $c = [Net.Sockets.TcpClient]::new(); try { if ($c.ConnectAsync($x[0], $x[1]).Wait(3000)) { "$($x[0]):$($x[1])" } } catch { }; $c.Dispose() }); '
function Online($why) {
  curl.exe -s -S -m 10 --retry 2 --retry-all-errors -o NUL https://example.com 2>&1 | ForEach-Object { "note: $why curl $_" | Out-Host }; $ok = $LASTEXITCODE -eq 0
  if (-not $ok) { "note: $why exit $LASTEXITCODE; example.com=$((Resolve-DnsName example.com -Type A -ErrorAction SilentlyContinue).IPAddress) example.org=$((Resolve-DnsName example.org -Type A -ErrorAction SilentlyContinue).IPAddress); effective rules: $((Get-DnsClientNrptPolicy -Effective | ForEach-Object { "$($_.Namespace)>$($_.NameServers)" }) -join ' '); adapters: $((Get-DnsClientServerAddress -AddressFamily IPv4).ServerAddresses)" | Out-Host }
  $ok
}
function Filtering { [bool](Get-ItemProperty $nrpt -ErrorAction SilentlyContinue | Where-Object Comment -eq 'Family Guard') }
Check (-not (Filtering)) 'no site filter for those who have none'
$net = (Parent @{ Cmd = 'view' }).Parent.Network; "note: network $($net.Name) id=$($net.Id) detected='$($net.Detected)'"; Check ([bool]$net.Id -and -not $net.Detected) 'network recognised, no provider detected'
$r = Parent @{ Cmd = 'saveuser'; User = @{ DisplayName = 'Dan'; Id = 'dan'; Sites = 'Filter'; BlockedTopics = @('adult', 'games'); BlockedSites = @('example.com') } }; Check ($r.Ok) "site rules saved $($r.Error)"
Check (KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "1111" }').Ok 'child with site rules signs in'; Start-Sleep 8
Check (Filtering) 'filter is on'; $p = (Parent @{ Cmd = 'view' }).Parent.SiteProblem; Check (-not $p) "Windows sends every question to the filter $p"
Check (KidWeb) 'ordinary site opens'; Check (KidWeb 'https://example.org') 'another ordinary site opens'
Check (-not (KidWeb 'https://example.com')) 'site from the list is blocked'; Check (-not (KidWeb 'https://poki.com')) 'site by topic is blocked'; Check (-not (KidWeb 'https://www.pornhub.com')) 'adult site is blocked'
$d = KidDo ($rawDns + '$ErrorActionPreference = "SilentlyContinue"; $g = @((Resolve-DnsName www.google.com -Type A).IPAddress); $f = @((Resolve-DnsName forcesafesearch.google.com -Type A).IPAddress); $y = @((Resolve-DnsName www.youtube.com -Type A).IPAddress); $z = @((Resolve-DnsName restrict.youtube.com -Type A).IPAddress); @{ safe = [bool]($g | Where-Object { $_ -in $f }); tube = [bool]($y | Where-Object { $_ -in $z }); raw = $raw; tcp = "$tcp"; other = "$((Resolve-DnsName example.com -Server 8.8.8.8 -Type A -DnsOnly -QuickTimeout).IPAddress)"; other2 = "$((Resolve-DnsName example.com -Server 9.9.9.9 -Type A -TcpOnly -QuickTimeout).IPAddress)" }')
$free = & ([scriptblock]::Create($rawDns + '@{ raw = $raw; tcp = "$tcp" }')); "note: direct DNS: admin raw=$($free.raw) tcp=$($free.tcp) | child raw=$($d.raw) tcp=$($d.tcp) resolve=$($d.other) / $($d.other2)"
Check ($free.raw -and $free.tcp) 'direct DNS works for others on this computer'
Check ($d.safe) 'Google is forced to safe search'; Check ($d.tube) 'YouTube is restricted'; Check ($null -ne $d -and -not $d.raw -and -not $d.tcp) 'child cannot reach another DNS server'; Check ($null -ne $d -and $d.other -in '', '0.0.0.0' -and $d.other2 -in '', '0.0.0.0') 'Windows does not ask another server for the child'
Check (-not (KidWeb '--doh-url https://1.1.1.1/dns-query https://example.com')) 'child cannot use encrypted DNS'
$chrome = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
KidRun 'fg6' $chrome '--no-first-run --no-default-browser-check --user-data-dir=C:\fgtmp\chrome https://poki.com'
$t = ''; WaitFor 25 { $script:t = KidDo '"$((Get-Process chrome | Where-Object MainWindowTitle).MainWindowTitle)"'; $script:t -match 'poki' } | Out-Null; "note: chrome title '$t'"; Check ($t -match 'poki\.com') 'Chrome shows the blocked address in its title'
Start-Sleep 3; Shot 'windows-blocked-site'
$say = KidDo 'Add-Type -A UIAutomationClient, UIAutomationTypes; $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ProcessIdProperty), ((Get-Process FamilyGuard.App | Where-Object SessionId -eq (Get-Process -Id $PID).SessionId | Select-Object -First 1).Id); $n = @([Windows.Automation.AutomationElement]::RootElement.FindAll("Children", $c)).Count; @{ windows = $n }'; "note: app windows $($say.windows)"; Check ($say.windows -ge 2) 'blocked-site message appears'
Get-Process chrome -IncludeUserName -ErrorAction SilentlyContinue | Where-Object UserName -like '*\fgfam' | Stop-Process -Force -ErrorAction SilentlyContinue
$use = (Parent @{ Cmd = 'view' }).Parent.State.Usage.dan.PSObject.Properties.Value; "note: opened $($use.Sites.PSObject.Properties.Name) | blocked $($use.Blocked.PSObject.Properties.Name)"
Check ([bool]$use.Sites.'example.org' -and [bool]$use.Blocked.'example.com' -and [bool]$use.Blocked.'poki.com') 'sites and blocks are in the report'
Check (KidDo 'Send @{ Cmd = "request"; Kind = "Site"; Value = "https://example.com/page"; Minutes = 15 }').Ok 'child asks for one site'
Check (Parent @{ Cmd = 'grant'; UserId = 'dan'; Kind = 'Site'; Value = 'example.com'; Minutes = 15 }).Ok 'parent approves it'; Start-Sleep 5
Check (KidWeb 'https://example.com') 'approved site opens'; Check (-not (KidWeb 'https://poki.com')) 'the rest stays blocked'
# השירות נהרג: Windows מפעיל אותו שוב, והמחשב לא נשאר בלי אינטרנט
Stop-Process -Name FamilyGuard.Service -Force; Check (WaitFor 40 { try { (Send @{ Cmd = 'status' }).Status.NeedsLogin -ne $null } catch { $false } }) 'service comes back after being killed'; Start-Sleep 4
Check (-not (Filtering)) 'filter was cleaned after the crash'; $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
# אחרי הפעלה מחדש אף אחד לא מחובר, ולכן האינטרנט חסום לכולם עד הכניסה
Check ([bool](Get-NetFirewallRule -DisplayName "FamilyGuard-NoInternet-$me" -ErrorAction SilentlyContinue)) 'after the crash nobody is signed in, so the internet is closed'
Check (Send @{ Cmd = 'login'; UserId = 'parent'; Password = 'secret1' }).Ok 'parent signs in after the crash'; Start-Sleep 3
Check (Online 'crash') 'parent is online after the crash'
Check (KidDo 'Send @{ Cmd = "login"; UserId = "noa"; Password = "2222" }').Ok 'child without internet signs in'; Check (-not (KidWeb 'https://example.org')) 'she is offline'
Parent @{ Cmd = 'grant'; UserId = 'noa'; Kind = 'Site'; Value = 'example.org'; Minutes = 15 } | Out-Null; Start-Sleep 5
Check (KidWeb 'https://example.org') 'one approved site opens for her'; Check (-not (KidWeb 'https://example.com')) 'and nothing else does'
# הסתרת תמונות: גבר בלי חולצה במטבח, ממאגר COCO הציבורי, ולידו תמונה בלי אנשים
Set-Content C:\fgtmp\pics.html '<title>pics</title><body style="margin:40px;background:#fff"><img id=a src=man.jpg style="height:360px"><div style="height:60px"></div><img src=plain.jpg style="height:200px">'
KidDo 'Send @{ Cmd = "logout" }' | Out-Null
$r = Parent @{ Cmd = 'saveuser'; User = @{ DisplayName = 'Dan'; Id = 'dan'; Images = 'Modest' } }; Check ($r.Ok) "picture level saved $($r.Error)"
Check (KidDo 'Send @{ Cmd = "login"; UserId = "dan"; Password = "1111" }').Ok 'child with picture filter signs in'
$covers = 'Add-Type -Name C -Namespace W -MemberDefinition ''public delegate bool E(IntPtr h, IntPtr p); [DllImport("user32")] public static extern bool EnumWindows(E e, IntPtr p); [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h); [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n); [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h, int[] r); [DllImport("user32")] public static extern bool GetWindowDisplayAffinity(IntPtr h, out uint a); [DllImport("user32")] public static extern IntPtr WindowFromPoint(long p); [DllImport("user32")] public static extern IntPtr GetAncestor(IntPtr h, int f); [DllImport("user32")] public static extern bool SetProcessDPIAware();''; [void][W.C]::SetProcessDPIAware(); $script:l = @(); $cb = [W.C+E]{ param($h, $p) $s = New-Object Text.StringBuilder 200; [void][W.C]::GetWindowText($h, $s, 200); if ([W.C]::IsWindowVisible($h) -and $s.ToString() -like "Family Guard - *") { $q = New-Object int[] 4; [void][W.C]::GetWindowRect($h, $q); $a = [uint32]0; [void][W.C]::GetWindowDisplayAffinity($h, [ref]$a); $x = [int](($q[0] + $q[2]) / 2); $y = [int](($q[1] + $q[3]) / 2); $u = [W.C]::GetAncestor([W.C]::WindowFromPoint(([long]$y -shl 32) -bor $x), 2); $script:l += "$($q[0]),$($q[1]),$($q[2] - $q[0])x$($q[3] - $q[1]) aff=$a through=$($u -ne $h)" }; $true }; [void][W.C]::EnumWindows($cb, 0); @{ list = $script:l }'
KidRun 'fg7' $chrome '--no-first-run --no-default-browser-check --start-maximized --user-data-dir=C:\fgtmp\chrome file:///C:/fgtmp/pics.html'
$k = $null; Check (WaitFor 25 { $script:k = KidDo $covers; @($script:k.list).Count -gt 0 }) 'unsuitable picture is hidden'; "note: covers $($k.list -join ' | ')"
Shot 'windows-pictures'
function Look { Remove-Item C:\fgtmp\look.txt -ErrorAction SilentlyContinue; KidRun 'fg8' "$env:ProgramFiles\FamilyGuard\FamilyGuard.App.exe" '--check-images C:\fgtmp\look.txt'; WaitFor 30 { Test-Path C:\fgtmp\look.txt } | Out-Null; Start-Sleep 1; Get-Content C:\fgtmp\look.txt -ErrorAction SilentlyContinue | ForEach-Object { "note: look $_" | Out-Host } }
if (@($k.list).Count -eq 0) {
  "note: files $((Get-Item C:\fgtmp\man.jpg, C:\fgtmp\plain.jpg -ErrorAction SilentlyContinue).Length -join ' '); chrome '$(KidDo '"$((Get-Process chrome | Where-Object MainWindowTitle).MainWindowTitle)"')'"
  Look
  Add-Type -A System.Drawing; $i = [Drawing.Image]::FromFile('C:\fgtmp\windows-pictures.png'); $j = New-Object Drawing.Bitmap $i, 480, ([int](480 * $i.Height / $i.Width)); $ms = New-Object IO.MemoryStream; $j.Save($ms, [Drawing.Imaging.ImageFormat]::Jpeg); "note: shot64 $([Convert]::ToBase64String($ms.ToArray()))"
}
Start-Sleep 4; $k2 = KidDo $covers; "note: covers later $($k2.list -join ' | ')"; Look
$steady = KidDo ($covers + '; $n = 0; for ($i = 0; $i -lt 40; $i++) { $script:l = @(); [void][W.C]::EnumWindows($cb, 0); if ($script:l.Count -eq 1) { $n++ }; Start-Sleep -Milliseconds 150 }; $n'); $n = @($steady)[-1]; Check ($n -eq 40) "the cover never blinks ($n of 40 looks)"
Check (@($k2.list).Count -eq 1 -and "$($k2.list)" -eq "$($k.list)") 'one steady cover, the other picture stays visible'
Check ("$($k2.list)" -match 'aff=17') 'cover is invisible to our own capture'; Check ("$($k2.list)" -match 'through=True') 'clicks and scrolling pass through the cover'
Check ("$($k2.list)" -match ',(\d+)x(\d+) ' -and [int]$Matches[2] -ge 355 -and [int]$Matches[2] -le 480) 'cover fits the picture'
$p = (Parent @{ Cmd = 'view' }).Parent; Check (-not $p.ImageProblem) "picture filter reports it works $($p.ImageProblem)"
Check (WaitFor 15 { (Parent @{ Cmd = 'view' }).Parent.State.Usage.dan.PSObject.Properties.Value.Images -ge 1 }) 'hidden pictures are counted'
$app = Get-Process FamilyGuard.App -IncludeUserName | Where-Object UserName -like '*\fgfam' | Select-Object -First 1; $c1 = $app.TotalProcessorTime.TotalSeconds; Start-Sleep 6; $app.Refresh(); $load = [Math]::Round(($app.TotalProcessorTime.TotalSeconds - $c1) / 6 * 100); "note: app cpu on a still page $load% of one core, memory $([Math]::Round($app.WorkingSet64 / 1MB)) MB"; Check ($load -lt 15) 'a still page costs little'
Check (Parent @{ Cmd = 'grant'; UserId = 'dan'; Kind = 'Images'; Minutes = 15 }).Ok 'parent allows pictures for a while'
Check (WaitFor 15 { @((KidDo $covers).list).Count -eq 0 }) 'the cover is gone'
Get-Process chrome -IncludeUserName -ErrorAction SilentlyContinue | Where-Object UserName -like '*\fgfam' | Stop-Process -Force -ErrorAction SilentlyContinue

KidDo 'Send @{ Cmd = "logout" }' | Out-Null; Start-Sleep 4; Check (-not (Filtering)) 'filter is off when nobody needs it'; Check (Online 'logout') 'parent stays online after the child signs out'
Check (@(Get-NetFirewallRule -DisplayName 'FamilyGuard-Dns-*' -ErrorAction SilentlyContinue).Count -eq 0) 'DNS rules removed on sign out'
$pol = 'HKLM:\SOFTWARE\Policies\Google\Chrome'; Check ((Get-ItemProperty $pol).DnsOverHttpsMode -eq 'off') 'Chrome uses the computer DNS'

Restart-Service FamilyGuard
Check (WaitFor 10 { try { (Send @{ Cmd = 'login'; UserId = 'parent'; Password = 'secret1' }).Ok } catch { $false } }) 'settings survive restart, parent signs in'
Check ((KidStatus).NeedsLogin) 'after restart everyone signs in again'
$log = "$env:ProgramData\FamilyGuard\service.log"; $lines = Get-Content $log -Encoding UTF8; $lines
Check (-not ($lines -match 'Exception')) 'no errors in service log'; Check (-not ($lines -match 'הרשאת סגירה')) 'service may close any program'

$rdp | Stop-Process -ErrorAction SilentlyContinue; logoff ((query user 2>$null) -match 'fgfam' -replace '.*fgfam\s+(\S+\s+)??(\d+)\s.*', '$2') 2>$null; Start-Sleep 8
Start-Process "$env:ProgramFiles\FamilyGuard\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES' -Wait; Start-Sleep 5
Check (-not (Get-Service FamilyGuard -ErrorAction SilentlyContinue)) 'service removed'
Check (-not (Get-NetFirewallRule -DisplayName 'FamilyGuard-*' -ErrorAction SilentlyContinue)) 'firewall rules removed'
Check (-not (Filtering) -and -not (Get-ItemProperty $pol -ErrorAction SilentlyContinue).DnsOverHttpsMode -and -not (Test-Path HKLM:\SOFTWARE\FamilyGuard)) 'site filter and browser settings removed'
if (-not (Test-Path "Registry::HKEY_USERS\$sid")) { reg load "HKU\$sid" C:\Users\fgfam\NTUSER.DAT | Out-Null; 'note: checked while signed off' }
Check (-not (TaskMgrOff)) 'task manager restored'
if ($script:bad) { throw "$script:bad checks failed" }
'all checks passed'
exit 0
