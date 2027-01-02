# Runs the built app against simulated devices, sets logins through its own screens,
# takes pictures and checks which login each device was sent.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms, System.Security
$A = [System.Windows.Automation.AutomationElement]; $T = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
New-Item -ItemType Directory -Force shots | Out-Null
$app = (Resolve-Path build).Path; $out = (Resolve-Path shots).Path
$u = New-Object Net.Sockets.UdpClient '8.8.8.8', 53; $ip = $u.Client.LocalEndPoint.Address.ToString(); $u.Close()  # (sends nothing)
Get-NetFirewallProfile | Set-NetFirewallProfile -Enabled False

# the app's own log, with what goes wrong in its bindings; printed if a check fails
$env:ONVIFLENS_TRACE = $app

# the shared list, in the format ODM had before per-device logins
New-Item -ItemType Directory -Force "$app\config" | Out-Null
$xml = '<?xml version="1.0" encoding="utf-16"?><Credentials><Items><Account><Password>shared-pw</Password><Name>shared</Name></Account></Items></Credentials>'
[IO.File]::WriteAllBytes("$app\config\credentials.dat", [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($xml), $null, 'CurrentUser'))

Push-Location shots
$cams = @('CamOwn 8101 ownuser own-pw', 'CamShared 8102 shared shared-pw', "CamFound 8103 founduser found-pw") | ForEach-Object {
  $extra = if ($_ -like 'CamFound*') { ' h265 discover' } else { ' h264' }
  Start-Process python -ArgumentList "..\ci\fakecam.py $_ $ip$extra" -PassThru -NoNewWindow
}
Pop-Location
function Shot($n) {
  if ($n -eq 'failed') {  # why the app stopped, if it did
    Write-Host "app exited: $($script:p.HasExited) $(if ($script:p.HasExited) { $script:p.ExitCode })"
    foreach ($f in 'trace.log', 'binding.log') { Get-ChildItem $app -Filter "*$f" | ForEach-Object { $fs = [IO.File]::Open($_.FullName, 'Open', 'Read', 'ReadWrite'); $r = New-Object IO.StreamReader $fs; $t = $r.ReadToEnd(); $r.Close(); Write-Host "LOGFILE $($_.Name)"; Write-Host $t.Substring([Math]::Max(0, $t.Length - 40000)) } }
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-5); Level = 2 } -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "CRASH $($_.ProviderName): $($_.Message)" }
  }
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
  $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $bmp.Save("$out\$n.png"); $g.Dispose(); $bmp.Dispose()
}
function All($root, $type) { $root.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $type))) }
function Windows() { $A::RootElement.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $script:p.Id))) }
function Button($name, $wait = 20) {
  $end = (Get-Date).AddSeconds($wait)
  do {
    try { foreach ($w in Windows) { foreach ($b in (All $w $CT::Button)) { if ($b.Current.Name -eq $name -and -not $b.Current.IsOffscreen) { return $b } } } } catch { }  # (something closed meanwhile: look again)
    Start-Sleep -Milliseconds 300
  } while ((Get-Date) -lt $end)
  $seen = foreach ($w in Windows) { "[$($w.Current.Name)] " + ((All $w $CT::Button | ForEach-Object { $_.Current.Name }) -join '|') }
  Shot 'failed'; throw "no button '$name'; saw: $($seen -join ' ; ')"
}
# The click opens a modal window, so it is sent as a mouse click rather than a blocking Invoke.
Add-Type -Namespace W -Name M -MemberDefinition '[DllImport("user32.dll")] public static extern void mouse_event(uint f,uint x,uint y,uint d,System.UIntPtr e);[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[W.M]::SetProcessDPIAware() | Out-Null
function Click($e) {
  # a page low in the device menu may need scrolling to
  $i = $e; $walk = [System.Windows.Automation.TreeWalker]::RawViewWalker; $sp = $null
  for ($n = 0; $n -lt 5 -and $i; $n++) { if ($i.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$sp)) { $sp.ScrollIntoView(); Start-Sleep -Milliseconds 300; break }; $i = $walk.GetParent($i) }
  $r = $e.Current.BoundingRectangle
  [Windows.Forms.Cursor]::Position = New-Object Drawing.Point ([int]($r.X + $r.Width / 2)), ([int]($r.Y + $r.Height / 2))
  Start-Sleep -Milliseconds 150; [W.M]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [W.M]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 700
}
function Find($what, $test, $wait = 20, $hidden = $false) {
  $end = (Get-Date).AddSeconds($wait)
  do {
    try { foreach ($w in Windows) { foreach ($e in $w.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) { if (($hidden -or -not $e.Current.IsOffscreen) -and (& $test $e.Current)) { return $e } } } } catch { }
    Start-Sleep -Milliseconds 300
  } while ((Get-Date) -lt $end)
  Shot 'failed'; throw "not found: $what; texts: $((Windows | ForEach-Object { All $_ $CT::Text } | ForEach-Object { $_.Current.Name }) -join '|')"
}
function Text($name, $wait = 20) { Find $name { param($c) $c.Name -eq $name -and $c.ControlType -eq $CT::Text } $wait }
function SetColours($choice, $shot) {
  Click (Find 'settings button' { param($c) $c.Name -eq 'Application settings' -and $c.ControlType -eq $CT::Button })
  $c = Find 'colours choice' { param($c) $c.AutomationId -eq 'themeValue' }
  Start-Sleep 1; Shot "$shot-settings"
  Click $c; [Windows.Forms.SendKeys]::SendWait("$choice{ENTER}"); Start-Sleep -Milliseconds 500
  # (the runner's screen is too low to show the button, so no mouse click)
  $b = Find 'settings Apply' { param($c) $c.AutomationId -eq 'applyButton' } 20 $true
  $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2
}
$pages = 'Events', 'Metadata', 'Identification', 'Time settings', 'Maintenance', 'Network settings', 'User management', 'Video streaming', 'Imaging settings', 'PTZ control', 'Profiles', 'Rules'
function Live($cam, $shot) {
  Click (Text $cam); Start-Sleep 3; Shot "$shot-camera"; CopyAddresses $shot
  Click (Find 'Live video' { param($c) $c.Name -eq 'Live video' -and $c.ControlType -eq $CT::Text } 20 $true); Start-Sleep 9; Shot "$shot-live"
  foreach ($page in $pages) { Click (Find $page { param($c) $c.Name -eq $page -and $c.ControlType -eq $CT::Text } 20 $true); Start-Sleep $(if ($page -in 'Video streaming', 'Imaging settings', 'Metadata') { 5 } else { 2 }); Shot "$shot-$($page -replace " ", "-")"; if ($page -eq 'PTZ control') { PtzPage $shot }; if ($page -eq 'Events') { EventsPage $shot }; if ($page -eq 'Metadata') { MetadataPage $shot }; if ($page -eq 'Maintenance') { Refuse 'Reboot' "$shot-confirm"; Try1 'restore' { RefuseFile 'restoreBtn' 'zip' "$shot-confirm-restore" }; Try1 'upgrade' { RefuseFile 'upgradeBtn' 'bin' "$shot-confirm-upgrade" } }; if ($page -eq 'Time settings') { Try1 'ClockPage' { ClockPage $shot } }; if ($page -eq 'Rules') { Try1 'RulesPage' { RulesPage $shot } }; if ($page -eq 'User management') { UserPages $shot } }
}
function Top($name) { (Text $name).Current.BoundingRectangle.Y }
function PinCamShared {
  $y = Top 'CamShared'; $pin = $null
  foreach ($w in Windows) { foreach ($b in (All $w $CT::Button)) { if ($b.Current.Name -eq 'Pin' -and [Math]::Abs($b.Current.BoundingRectangle.Y - $y) -lt 30) { $pin = $b } } }
  if (-not $pin) { $script:missing += 'no pin button for CamShared'; return }
  Click $pin; Start-Sleep 1; Shot '61-pinned'
  foreach ($o in 'CamOwn', 'CamFound') { if ((Top 'CamShared') -gt (Top $o)) { $script:missing += "pinned device is below $o" } }
}
function Wheel($d) { [W.M]::mouse_event(0x800, 0, 0, [uint32]([int64]4294967296 + $d -band 4294967295), [UIntPtr]::Zero); Start-Sleep 1 }
function CopyAddresses($shot) {
  # they are at the bottom of the device menu
  $r = (Text 'Identification').Current.BoundingRectangle; $at = New-Object Drawing.Point ([int]($r.X + 20)), ([int]($r.Y + 60))
  [Windows.Forms.Cursor]::Position = $at; Start-Sleep 1; Wheel -3000; Shot "$shot-wheel"
  $i = Find 'copy button' { param($c) $c.Name -eq 'Copy stream address' -and $c.ControlType -eq $CT::Button } 10 $true
  "COPY BUTTON AT $($i.Current.BoundingRectangle) offscreen $($i.Current.IsOffscreen)"
  $walk = [System.Windows.Automation.TreeWalker]::RawViewWalker; $sp = $null
  while ($i -and -not $i.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp)) { $i = $walk.GetParent($i) }
  if ($sp) { "SCROLLED TO $($sp.Current.VerticalScrollPercent)"; if ($sp.Current.VerticallyScrollable) { $sp.SetScrollPercent(-1, 100) }; Start-Sleep 1 }
  foreach ($c in @('Copy stream address', '^rtsp://[\d.]+:\d+/live$'), @('Copy snapshot address', '^http://[\d.]+:\d+/snap.jpg$')) {
    [Windows.Forms.Clipboard]::Clear(); Click (Button $c[0]); Start-Sleep 1; Shot "$shot-$($c[0] -replace ' ', '-')"
    $copied = [Windows.Forms.Clipboard]::GetText(); "COPIED $copied"; $none = $shot -like '9*' -and $c[0] -like '*snapshot*'  # (CamFound has no snapshot)
    if ($none) { if ($copied) { $script:missing += "copied '$copied' from a camera without a snapshot" } } elseif ($copied -notmatch $c[1]) { $script:missing += "$($c[0]): got '$copied'" }
  }
  if ($sp -and $sp.Current.VerticallyScrollable) { $sp.SetScrollPercent(-1, 0) }; Start-Sleep 1
}
function Export($ext, $shot) {
  Remove-Item "$out\export.$ext" -ErrorAction SilentlyContinue
  Click (Button 'Export'); Start-Sleep 3; Shot "$shot-export-$ext"
  if ($ext -eq 'txt') { [Windows.Forms.SendKeys]::SendWait('%t'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('{END}{TAB}'); [Windows.Forms.SendKeys]::SendWait('%n'); Start-Sleep 1 }
  [Windows.Forms.SendKeys]::SendWait('^a'); [Windows.Forms.SendKeys]::SendWait("$out\export.$ext{ENTER}"); Start-Sleep 3
  if (-not (Test-Path "$out\export.$ext")) { Shot 'failed'; $script:missing += "no exported $ext"; [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; return }
  "EXPORTED $ext"; Get-Content "$out\export.$ext" | Select-Object -First 12
  if (-not ((Get-Content "$out\export.$ext" -Raw) -match 'Line crossed')) { $script:missing += "exported $ext lacks an event" }
}
function Refuse($button, $shot) {
  Click (Button $button); Start-Sleep 1; Shot $shot; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 1
}
function Hold($e, $ms, $leave) {
  $r = $e.Current.BoundingRectangle; $x = [int]($r.X + $r.Width / 2); $y = [int]($r.Y + $r.Height / 2)
  [Windows.Forms.Cursor]::Position = New-Object Drawing.Point $x, $y; Start-Sleep -Milliseconds 150
  [W.M]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds $ms
  if ($leave) { [Windows.Forms.Cursor]::Position = New-Object Drawing.Point $x, ($y - 150); [W.M]::mouse_event(1, 1, 1, 0, [UIntPtr]::Zero); Start-Sleep 3 }
  [W.M]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 3
}
function PtzPage($shot) {
  Text 'Driveway' | Out-Null; Start-Sleep 4; Shot "$shot-Ptz"
  Hold (Button 'Move up') 50 $false; Hold (Button 'Move left') 2500 $true; Hold (Button 'Zoom in') 50 $false
  Click (Text 'Front gate'); Click (Button 'Go to'); Refuse 'Delete' "$shot-Ptz-delete"; Refuse 'Set as home' "$shot-Ptz-home"
  Click (Find 'the preset name' { param($c) $c.AutomationId -eq 'valuePresetName' }); [Windows.Forms.SendKeys]::SendWait('Back door'); Click (Button 'Save'); Text 'Back door' | Out-Null
  Click (Find 'steps' { param($c) $c.Name -eq 'Move in steps' -and $c.ControlType -eq $CT::RadioButton }); Click (Button 'Move right'); Shot "$shot-Ptz-steps"
  Click (Find 'position' { param($c) $c.Name -eq 'Go to a position' -and $c.ControlType -eq $CT::RadioButton }); Start-Sleep 1; Shot "$shot-Ptz-position"
  if ($shot -like '9*') { Click (Button 'Collapse'); Start-Sleep 2; Shot "$shot-Ptz-wide" }
  $b = Find 'Move' { param($c) $c.AutomationId -eq 'btnAbsMove' } 5 $true; $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
}
function Try1($what, $do) { try { & $do } catch { Write-Host "FAILED ${what}: $_"; $script:missing += "$what failed"; Shot "failed-$($what -replace ' ', '-')" } }
function HasText($what, $like, $wait = 5) { try { Find $what { param($c) $c.Name -like $like -and $c.ControlType -eq $CT::Text } $wait | Out-Null; "SEEN $what" } catch { $script:missing += "not shown: $what" } }
function RefuseFile($id, $ext, $shot) {
  'x' | Set-Content "$out\fake.$ext"
  $b = Find $id { param($c) $c.AutomationId -eq $id } 10 $true; if (-not $b.Current.IsEnabled) { "NOT ENABLED $id"; $script:missing += "$id is not enabled"; return }
  Click $b; Start-Sleep 3
  if ($ext -eq 'zip') { [Windows.Forms.SendKeys]::SendWait('%n'); Start-Sleep 1 }
  [Windows.Forms.SendKeys]::SendWait('^a'); [Windows.Forms.SendKeys]::SendWait("$out\fake.$ext{ENTER}"); Start-Sleep 2; Shot $shot
  try { Find 'question' { param($c) $c.Name -like "*`"fake.$ext`"*" } 5 | Out-Null } catch { $script:missing += "no question after $id" }; [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 1
}
function ClockPage($shot) {
  # (CamFound's clock is 200 seconds ahead)
  if ($shot -like '9*') { HasText 'clock difference' '3 minutes ?? seconds ahead of this PC*' } else { HasText 'same clock' "The same as this PC's clock*" }
}
function RulesPage($shot) {
  Click (Text 'Front gate' 10); Start-Sleep 1; Refuse 'Delete' "$shot-Rules-delete"
  Click (Button 'Modify'); Start-Sleep 4; Shot "$shot-Rules-modify"; HasText 'rule settings' 'Direction'; HasText 'shape' '*Polyline*'
  Click (Button 'Cancel' 5); Start-Sleep 2; Shot "$shot-Rules-modify-left"
  # a rule of a type that the camera doesn't list
  Click (Text 'Odd one' 10); Click (Button 'Modify'); Start-Sleep 4; Shot "$shot-Rules-modify-odd"; HasText 'settings of the odd rule' 'Level'; Click (Button 'Cancel' 5); Start-Sleep 2
  # a new rule, with a setting and a line whose types the camera doesn't describe; it is not sent
  Click (Button 'Create'); Start-Sleep 2; Click (Find 'name' { param($c) $c.AutomationId -eq 'nameValue' }); [Windows.Forms.SendKeys]::SendWait('New one'); Start-Sleep 1
  Click (Find 'continue' { param($c) $c.AutomationId -eq 'btnConfirm' }); Start-Sleep 4; Shot "$shot-Rules-create"; HasText 'setting without a type' 'Undescribed'; Click (Button 'Cancel' 5); Start-Sleep 2
  Remove-Item "$out\rules.json" -ErrorAction SilentlyContinue
  Click (Button 'Export'); Start-Sleep 3; [Windows.Forms.SendKeys]::SendWait('^a'); [Windows.Forms.SendKeys]::SendWait("$out\rules.json{ENTER}"); Start-Sleep 2; Shot "$shot-Rules-exported"
  if (-not (Test-Path "$out\rules.json")) { $script:missing += 'no exported rules'; return }
  'RULES'; Get-Content "$out\rules.json"; 'RULES END'
  $j = Get-Content "$out\rules.json" -Raw | ConvertFrom-Json
  if ($j.rules[0].name -ne 'Front gate' -or $j.rules[0].settings[0].value -ne 'Any' -or $j.supportedRules[0].settings[0].allowed -join ' ' -ne 'Left Right Any' -or $j.supportedRules[0].events[0].topic -notlike '*Crossed' -or $j.modules.Count -ne 1) { $script:missing += 'the exported rules are not as expected' }
}
function Search($shot) {
  Click (Find 'search box' { param($c) $c.AutomationId -eq 'searchBox' }); [Windows.Forms.SendKeys]::SendWait('GATE line'); Start-Sleep 1; Shot "$shot-Events-search"
  $list = Find 'event list' { param($c) $c.AutomationId -eq 'eventList' }
  $names = @(All $list $CT::Text | ForEach-Object { $_.Current.Name }); "SEARCH: $($names -join '|')"
  if ($names -notcontains 'Line crossed' -or ($names -match 'otion')) { $script:missing += "search shows $($names -join '|')" }
  [Windows.Forms.SendKeys]::SendWait('zzz'); HasText 'nothing matches' 'None of the * events in the list matches the search.'; Shot "$shot-Events-search-none"
  Click (Button 'Clear search'); Start-Sleep 1
}
function EmptyPort {
  # an error that the settings page doesn't expect: no port. The app must survive it. Also turns on saving events.
  Click (Find 'settings button' { param($c) $c.Name -eq 'Application settings' -and $c.ControlType -eq $CT::Button })
  $c = Find 'saving events' { param($c) $c.AutomationId -eq 'collectEventsValue' } 20 $true
  $c.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
  $port = $null; foreach ($w in Windows) { foreach ($e in (All $w $CT::Edit)) { $v = $null; if ($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$v)) { "EDIT $($e.Current.AutomationId) $($v.Current.Value)"; if ($v.Current.Value -eq '8085') { $port = $e } } } }
  if (-not $port) { throw 'no port box' }
  $box = $port
  $box.SetFocus(); [Windows.Forms.SendKeys]::SendWait('^a{DEL}{TAB}'); Start-Sleep 1; Shot '62-empty-port'
  $b = Find 'settings Apply' { param($c) $c.AutomationId -eq 'applyButton' } 20 $true; $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2; Shot '63-unexpected-error'
  try { Find 'unexpected error' { param($c) $c.Name -like 'Something went wrong*Keep OnvifLens open*' } 5 | Out-Null; 'SEEN unexpected error' } catch { foreach ($w in Windows) { foreach ($e in $w.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) { if ($e.Current.Name -like 'Something*') { "MESSAGE [$($e.Current.Name)] $($e.Current.IsOffscreen)" } } }; $script:missing += 'not shown: unexpected error' }
  [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 1
  if ($script:p.HasExited) { throw 'the app closed after an unexpected error' }
  $box.SetFocus(); [Windows.Forms.SendKeys]::SendWait('^a8085{TAB}'); Start-Sleep 1
  $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2; Shot '64-after-error'
}
function UserPages($shot) {
  Click (Text 'operator'); Refuse 'Delete' "$shot-confirm-delete"; Refuse 'Remove' "$shot-confirm-remove"
  Click (Button 'Modify'); Start-Sleep 1; Shot "$shot-user-modify"; Click (Button 'Cancel'); Start-Sleep 1
  Click (Button 'Create'); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('{TAB}'); Shot "$shot-user-create"; Click (Button 'Cancel'); Start-Sleep 1
}
function EventsPage($shot) {
  Text 'Receiving events' | Out-Null; Start-Sleep 7
  Shot "$shot-Events-list"; Click (Button 'Pause'); Start-Sleep 3
  Click (Find 'an event' { param($c) $c.Name -eq 'Line crossed' -and $c.ControlType -eq $CT::Text } 20); Start-Sleep 1; Shot "$shot-Events-paused"
  Export 'csv' $shot; Export 'txt' $shot; Try1 'search' { Search $shot }
  # (the search has closed the event details)
  Click (Find 'Resume' { param($c) $c.Name -like 'Resume*' -and $c.ControlType -eq $CT::Button } 5)
  Click (Text 'Topics'); Start-Sleep 1; Shot "$shot-Events-topics"
  Click (Text 'Filters'); Start-Sleep 1; Shot "$shot-Events-filters"
  Click (Find 'the expression' { param($c) $c.AutomationId -eq 'valueExpression' }); [Windows.Forms.SendKeys]::SendWait('tns1:RuleEngine/LineDetector/Crossed'); Start-Sleep 1
  Click (Button 'Add filter'); Start-Sleep 1; Shot "$shot-Events-filter-added"
  Click (Button 'Apply'); Text 'Filters (1)' | Out-Null; Start-Sleep 9; Shot "$shot-Events-filtered"
}
function EventsRefused($shot) {
  Click (Text 'CamShared'); Start-Sleep 5; Click (Text 'Events'); Text 'Could not subscribe to events' | Out-Null; Start-Sleep 1; Shot "$shot-Events-refused"
  Click (Button 'Try again'); Text 'Receiving events' | Out-Null; Start-Sleep 1; Shot "$shot-Events-again"
}
function MetadataPage($shot) {
  Text 'Receiving metadata' | Out-Null; Start-Sleep 6
  Shot "$shot-Metadata-events"; Click (Button 'Pause'); Start-Sleep 3
  Click (Find 'an event' { param($c) $c.Name -eq 'Line crossed' -and $c.ControlType -eq $CT::Text } 20); Start-Sleep 1; Shot "$shot-Metadata-paused"
  Click (Button 'Close event details')
  Click (Find 'Resume' { param($c) $c.Name -like 'Resume*' -and $c.ControlType -eq $CT::Button } 5)
  Click (Text 'Topics'); Start-Sleep 1; Shot "$shot-Metadata-topics"
  Click (Text 'Stream settings'); Start-Sleep 2; Shot "$shot-Metadata-settings"
}
function Fill($uri, $user, $pass, $shot) {
  $apply = Button 'Apply'
  $dlg = $null; foreach ($w in Windows) { if (@(All $w $CT::Button | Where-Object { $_.Current.Name -eq 'Apply' }).Count) { $dlg = $w; foreach ($c in (All $w $CT::Window)) { if (@(All $c $CT::Button | Where-Object { $_.Current.Name -eq 'Apply' }).Count) { $dlg = $c } } } }
  $edits = @(All $dlg $CT::Edit | Where-Object { -not $_.Current.IsOffscreen } | Sort-Object { $_.Current.BoundingRectangle.Y })
  if ($edits.Count -ne 3) { Shot 'failed'; throw "expected 3 fields, saw: $(($edits | ForEach-Object { "$($_.Current.AutomationId)@$($_.Current.BoundingRectangle)" }) -join ' ')" }
  $i = 0; foreach ($v in $uri, $user, $pass) {
    if ($null -ne $v) { $edits[$i].GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($v) }; $i++ }
  Start-Sleep -Milliseconds 300; Shot $shot; Click (Button 'Apply')
}
$missing = @()
try {
  $script:p = Start-Process "$app\OnvifLens.exe" -WorkingDirectory $app -PassThru
  Start-Sleep 12; Shot '1-start'
  if ($p.HasExited) { throw "OnvifLens.exe exited with $($p.ExitCode)" }
  $p.Refresh(); "TITLE: $($p.MainWindowTitle)"; Get-Item "$app\OnvifLens.exe" | ForEach-Object { "PRODUCT: $($_.VersionInfo.ProductName) / $($_.VersionInfo.FileDescription)" }
  if ($p.MainWindowTitle -notlike 'OnvifLens v*') { throw 'wrong window title' }
  if (Test-Path "$app\odm.exe") { throw 'odm.exe still in the build' }
  Click (Button 'About'); Start-Sleep 1; Shot '11-about'
  [Windows.Forms.SendKeys]::SendWait('%{F4}'); Start-Sleep 1
  Click (Button 'Add'); Fill "http://${ip}:8101/onvif/device_service" 'ownuser' 'own-pw' '2-add-dialog'
  Click (Button 'Add'); Fill "http://${ip}:8102/onvif/device_service" $null $null '3-add-shared'
  Click (Button 'Add'); Fill "http://${ip}:8199/onvif/device_service" $null $null '31-add-unreachable'
  Start-Sleep 5; Shot '4-devices'
  foreach ($want in 'Online, own login', 'Online, shared login', 'Login refused', "Can$([char]0x2019)t be reached") { try { Text $want 25 | Out-Null; "STATE shown: $want" } catch { $script:missing += "state not shown: $want" } }
  Shot '41-states'
  try { Click (Button 'Login' 25); Fill $null 'founduser' 'found-pw' '5-login-dialog'; $found = $true } catch { Write-Host "LOGIN BUTTON: $_"; $found = $false }
  Start-Sleep 12; Shot '6-after-login'
  PinCamShared
  Try1 'empty port' { EmptyPort }
  Live 'CamOwn' '7-light'
  EventsRefused '7-light'
  SetColours 'Dark' '8-dark'
  Live 'CamFound' '9-dark'
  Click (Find 'System log' { param($c) $c.Name -eq 'System log' -and $c.ControlType -eq $CT::Text } 20 $true); Start-Sleep 3; Shot '92-dark-System-log'
  Click (Find 'Web page' { param($c) $c.Name -eq 'Web page' -and $c.ControlType -eq $CT::Text } 20 $true); Start-Sleep 10; Shot '921-dark-Web-page'
  Click (Button 'Background tasks'); Start-Sleep 2; Shot '93-dark-Background-tasks'
  [Windows.Forms.SendKeys]::SendWait('%{F4}'); Start-Sleep 1
  $m = Find 'Manage Credentials' { param($c) $c.Name -eq 'Manage Credentials' -and $c.ControlType -eq $CT::Hyperlink }
  Click $m; Start-Sleep 2
  Click (Button 'Add credential'); Start-Sleep 2; Shot '94-dark-Credentials'
  foreach ($f in Get-ChildItem $app -Recurse -Filter '*.jsonl') { "SAVED $($f.Name) $($f.Length)" }
  $saved = @(Get-ChildItem $app -Recurse -Filter 'events-*.jsonl'); if (-not $saved) { $script:missing += 'no saved events' } else {
    $first = Get-Content $saved[0].FullName -TotalCount 1; Write-Host $first; if (($first | ConvertFrom-Json).xml -notmatch 'NotificationMessage') { $script:missing += 'saved events are not as expected' } }
  Stop-Process -Id $p.Id -Force; Start-Sleep 2
  $log = Get-Content shots\CamOwn.log; $log | Set-Content shots\CamOwn-first-run.log
  $mark = $log.Count
  $script:p = Start-Process "$app\OnvifLens.exe" -WorkingDirectory $app -PassThru
  Start-Sleep 15; Shot '91-restarted'
  foreach ($o in 'CamOwn', 'CamFound') { if ((Top 'CamShared') -gt (Top $o)) { $script:missing += "after a restart the pinned device is below $o" } }
  Copy-Item "$app\config\manuallist.xml" shots\
} finally {
  if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force }
  $cams | ForEach-Object { if (-not $_.HasExited) { Stop-Process -Id $_.Id -Force } }
  # pictures also go to the log, scaled to fit
  $enc = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
  $q = New-Object Drawing.Imaging.EncoderParameters 1; $q.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality), 70L
  Get-ChildItem shots\*.png | ForEach-Object {
    $img = [Drawing.Image]::FromFile($_.FullName); $ms = New-Object IO.MemoryStream; $img.Save($ms, $enc, $q); $img.Dispose()
    "IMG $($_.BaseName) $([Convert]::ToBase64String($ms.ToArray()))"
  }
  Get-ChildItem shots\*.log | ForEach-Object { "== $($_.Name)"; Get-Content $_ | Group-Object | ForEach-Object { "$($_.Count) x $($_.Name)" } }
}
$own = Get-Content shots\CamOwn.log; $shared = Get-Content shots\CamShared.log
$bad = @($missing)
if (-not ($own -match 'user=ownuser ok')) { $bad += 'own login not used' }
if ($own -match 'user=shared') { $bad += 'shared login was sent to the device with its own login' }
if (-not (($own | Select-Object -Skip $mark) -match 'user=ownuser ok')) { $bad += 'own login not used after restart' }
if (-not ($shared -match 'user=shared ok')) { $bad += 'shared login not used' }
if ($shared -match 'user=ownuser') { $bad += 'own login leaked to another device' }
if ((Get-Content shots\manuallist.xml -Raw) -match 'own-pw|ownuser') { $bad += 'login in plain-text list' }
if ($found -and -not ((Get-Content shots\CamFound.log) -match 'user=founduser ok')) { $bad += 'login set on discovered device not used' }
if (-not $found) { $bad += 'Login button of discovered device not reached' }
foreach ($c in @(@('CamOwn', 'ownuser'), @('CamFound', 'founduser'))) {
  $l = Get-Content "shots\$($c[0])$(if ($c[0] -eq 'CamOwn') { '-first-run' }).log"
  if (-not ($l -match "RTSP PLAY user=$($c[1]) ok")) { $bad += "$($c[0]): no video with its own login" }
  if ($l -match 'RTSP .*user=shared') { $bad += "$($c[0]): shared login sent to its video" }
}
if (($own + $shared + (Get-Content shots\CamFound.log)) -match '^(SystemReboot|DeleteUsers|SetSystemFactoryDefault|Set(?!Preset )\w+|RemovePreset|CreateUsers|DeleteRules|CreateRules|ModifyRules|RestoreSystem|UpgradeSystemFirmware|StartFirmwareUpgrade|StartSystemRestore) ') { $bad += 'a device was changed without confirmation' }
if (-not ($own -match 'SUBSCRIBED filter=tns1:RuleEngine/LineDetector/Crossed') -and -not ((Get-Content shots\CamOwn-first-run.log) -match 'SUBSCRIBED filter=tns1:RuleEngine/LineDetector/Crossed')) { $bad += 'the event filter was not sent' }
if (-not ((Get-Content shots\CamFound.log) -match 'GET /script-ran Edg')) { $bad += 'the web page did not run in the app' }
if ((Get-Content shots\CamFound.log) -match 'IPV6') { $bad += 'the IPv6 address was used although IPv4 works' }
if (-not ((Get-Content shots\CamFound.log) -match 'PullMessages user=founduser ok')) { $bad += 'no events from the camera that does not report pull points' }
'TIMES'; Get-Content shots\CamFound-times.log | Where-Object { $_ -match 'PROBE|IPv6 |SystemDate' } | Select-Object -First 200; 'TIMES END'
foreach ($c in 'CamOwn-first-run', 'CamFound') {
  $m = @((Get-Content "shots\$c.log") -match '^PTZ '); "$c"; $m
  $ops = ($m | ForEach-Object { ($_ -split ' ')[1] }) -join ' '
  if ($ops -ne 'ContinuousMove Stop ContinuousMove Stop ContinuousMove Stop GotoPreset RelativeMove AbsoluteMove') { $bad += "${c}: PTZ commands not as expected: $ops" }
  if ($m[-1] -notmatch 'x="0.25" y="-0.5"') { $bad += "${c}: the sliders did not start at the camera's position" }
}
if ($bad) { throw ($bad -join '; ') }
'All login checks passed.'
