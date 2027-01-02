# Takes the pictures for the project page: made-up cameras, drawn scenes and addresses from the range for documentation (192.0.2.0/24).
$src = [IO.File]::ReadAllText((Resolve-Path ci\screens.ps1))
$ast = [Management.Automation.Language.Parser]::ParseInput($src, [ref]$null, [ref]$null)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms, System.Security
$A = [System.Windows.Automation.AutomationElement]; $T = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
Add-Type -Namespace W -Name M -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(uint f,uint x,uint y,uint d,System.UIntPtr e);[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();[DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr h,int x,int y,int w,int b,bool r);[StructLayout(LayoutKind.Sequential)] public struct RC { public int L, Y, R, B; }[DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(System.IntPtr h,int a,out RC r,int s);'
[W.M]::SetProcessDPIAware() | Out-Null
foreach ($f in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)) { . ([scriptblock]::Create($f.Extent.Text)) }
New-Item -ItemType Directory -Force shots | Out-Null; $out = (Resolve-Path shots).Path
Copy-Item build C:\OnvifLens -Recurse; $app = 'C:\OnvifLens'
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "resolution: $_" }
Start-Sleep 3; "SCREEN $([Windows.Forms.Screen]::PrimaryScreen.Bounds)"
Get-NetFirewallProfile | Set-NetFirewallProfile -Enabled False
$script:missing = @()
New-Item -ItemType Directory -Force "$app\config" | Out-Null
$xml = '<?xml version="1.0" encoding="utf-16"?><Credentials><Items><Account><Password>example</Password><Name>operator</Name></Account></Items></Credentials>'
[IO.File]::WriteAllBytes("$app\config\credentials.dat", [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($xml), $null, 'CurrentUser'))
$i = 10; $ips = @{}
$cams = foreach ($c in @('gate', 'Front gate', 'Entrance'), @('drive', 'Driveway', 'House'), @('park', 'Car park', 'North side'), @('dock', 'Loading dock', 'Warehouse')) {
  $i++; $cip = "192.0.2.$i"; $ips[$c[0]] = $cip; $d = (New-Item -ItemType Directory -Force "C:\sim\$($c[0])").FullName
  New-NetIPAddress -InterfaceAlias 'Loopback Pseudo-Interface 1' -IPAddress $cip -PrefixLength 32 -PolicyStore ActiveStore | Out-Null
  $s = [IO.File]::ReadAllText((Resolve-Path ci\fakecam.py))
  $s = $s.Replace('location/Test', "location/$($c[2] -replace ' ', '%20')").Replace("f'name/{name}'", "'name/$($c[1] -replace ' ', '%20')'").Replace('<tds:Model>{name}<', '<tds:Model>Example camera<')
  $s = $s.Replace('<tt:Width>640<', '<tt:Width>1280<').Replace('<tt:Height>480<', '<tt:Height>720<').Replace('width="640" height="480"', 'width="1280" height="720"')
  $s = $s.Replace('<tt:SimpleItemDescription Name="Undescribed" Type="tt:IntList"/>', '') -replace '<tan:Rule Name="Odd one".*?</tan:Rule>', '<tan:Rule Name="Parking line" Type="tt:LineDetector"><tt:Parameters><tt:SimpleItem Name="Direction" Value="Left"/><tt:ElementItem Name="Segments"><tt:Polyline><tt:Point x="-0.2" y="-0.6"/><tt:Point x="0.7" y="-0.4"/></tt:Polyline></tt:ElementItem></tt:Parameters></tan:Rule>'
  $s = $s.Replace('<tan:Rule Name="Front gate"', '<tan:Rule Name="Gate line"')
  $s = $s.Replace("'0.0.0.0', port", "host, port").Replace("'3': ''", "'3': 'Overview'")
  [IO.File]::WriteAllText("$d\fakecam.py", $s)
  [IO.File]::WriteAllText("$d\fakertsp.py", [IO.File]::ReadAllText((Resolve-Path ci\fakertsp.py)).Replace("'0.0.0.0', port", "host, port"))
  Copy-Item "ci\gallery\$($c[0]).h264" "$d\v.h264"; Copy-Item "ci\gallery\$($c[0]).jpg" "$d\snap.jpg"
  Start-Process python -ArgumentList "fakecam.py $($c[0]) 8080 operator example $cip h264" -WorkingDirectory $d -PassThru -NoNewWindow
}
# only the window itself
function Shot($n) {
  $r = New-Object W.M+RC; $script:p.Refresh(); [W.M]::DwmGetWindowAttribute($script:p.MainWindowHandle, 9, [ref]$r, 16) | Out-Null
  $w = $r.R - $r.L; $h = $r.B - $r.Y; if ($w -le 0) { return }
  $bmp = New-Object Drawing.Bitmap $w, $h; $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L, $r.Y, 0, 0, $bmp.Size); $bmp.Save("$out\$n.png"); $g.Dispose(); $bmp.Dispose()
}
function Page($name, $wait = 4) { Click (Find $name { param($c) $c.Name -eq $name -and $c.ControlType -eq $CT::Text } 20 $true); Start-Sleep $wait }
function Park { [Windows.Forms.Cursor]::Position = New-Object Drawing.Point 1900, 1000; Start-Sleep 1 }
function Step($what, $do) { try { & $do } catch { "STEP ${what}: $_"; $script:missing += $what } }
function Round($c) {
  Step "$c live" { Page 'Live video' 8; Park; Shot "$c-live" }
  Step "$c metadata" { Page 'Metadata' 14; Click (Button 'Pause'); Click (Find 'event' { param($x) $x.Name -eq 'Line crossed' -and $x.ControlType -eq $CT::Text }); Park; Shot "$c-metadata" }
  Step "$c events" { Page 'Events' 14; Click (Find 'search box' { param($x) $x.AutomationId -eq 'searchBox' }); [Windows.Forms.SendKeys]::SendWait('gate'); Park; Shot "$c-events" }
  Step "$c rules" { Page 'Rules' 4; Click (Text 'Gate line' 10); Park; Shot "$c-rules"; Click (Button 'Modify'); Start-Sleep 4
    Step 'polyline' { $e = Find 'expander' { param($x) $x.Name -like '*Polyline*' }; $r = $e.Current.BoundingRectangle; [Windows.Forms.Cursor]::Position = New-Object Drawing.Point ([int]($r.X + 8)), ([int]($r.Y + 10)); [W.M]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [W.M]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 2 }
    Park; Shot "$c-rules-modify"; Click (Button 'Cancel' 5); Start-Sleep 2 }
  Step "$c ptz" { Page 'PTZ control' 8; Park; Shot "$c-ptz" }
  Step "$c time" { Page 'Time settings' 4; Park; Shot "$c-time" }
}
try {
  $script:p = Start-Process "$app\OnvifLens.exe" -WorkingDirectory $app -PassThru; Start-Sleep 12; $p.Refresh()
  $sb = [Windows.Forms.Screen]::PrimaryScreen.Bounds; [W.M]::MoveWindow($p.MainWindowHandle, 20, 20, [Math]::Min(1360, $sb.Width - 30), [Math]::Min(860, $sb.Height - 70), $true) | Out-Null; Start-Sleep 1
  foreach ($c in 'gate', 'drive', 'park') { Click (Button 'Add'); Fill "http://$($ips[$c]):8080/onvif/device_service" $null $null 'add'; Start-Sleep 2 }
  Click (Button 'Add'); Fill "http://$($ips['dock']):8080/onvif/device_service" 'operator' 'example' 'add'; Start-Sleep 8
  Step 'light' { Click (Text 'Front gate'); Start-Sleep 4; Round 'light' }
  Step 'colours' { SetColours 'Dark' 'dark' }
  Step 'dark' { Click (Text 'Driveway'); Start-Sleep 5; Round 'dark' }
  Step 'park' { Click (Text 'Car park'); Start-Sleep 5; Page 'Live video' 8; Park; Shot 'dark-park' }
} finally {
  if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force }
  $cams | ForEach-Object { if (-not $_.HasExited) { Stop-Process -Id $_.Id -Force } }
  Get-ChildItem shots\*.png | ForEach-Object { "IMG $($_.BaseName) $([Convert]::ToBase64String([IO.File]::ReadAllBytes($_.FullName)))" }
}
if ($missing) { throw ($missing -join ', ') }
