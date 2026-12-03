# Checks "close to the notification area" on a separate test copy of Board Feed (default: the build in bin, which
# runs on its own beside the published exe, because "one copy at a time" is per exe file). No mouse is used.
#   tray-check.ps1 probe        start it, press X, list what the close question offers, then pick Close
#   tray-check.ps1 idle         X → Keep (hidden, still running) → second start (window back) → X → Close (exits)
#   tray-check.ps1 sending <source text>
#                               start a feed from <source text> (e.g. a test-pattern window), X → Keep while sending,
#                               check the feed keeps going, second start brings it back, then X → Close (stops, exits)
param([string]$Mode = "probe", [string]$Source = "",
      [string]$Exe = (Join-Path $PSScriptRoot "..\..\src\BoardFeed\bin\Release\net8.0-windows\win-x64\BoardFeed.exe"))
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ae = [System.Windows.Automation.AutomationElement]
$tree = [System.Windows.Automation.TreeScope]
$exe = (Resolve-Path $Exe).Path

function Proc { Get-Process BoardFeed -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Select-Object -First 1 }
function Main($p) {
    for ($i = 0; $i -lt 40; $i++) {
        $p.Refresh()
        if ($p.MainWindowHandle -ne 0) { return $ae::FromHandle($p.MainWindowHandle) }
        Start-Sleep -Milliseconds 250
    }
    return $null
}
$script:hwnd = [IntPtr]::Zero
# asks Windows whether the main window is shown (Process.MainWindowHandle can still return a hidden window)
function Visible($p) { return [W]::IsWindowVisible($script:hwnd) }
function All($root) { $root.FindAll($tree::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
# the close question: a window of this process other than the main one (top level, or a child of the main window)
function Question($p, $main) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($ae::ProcessIdProperty, [int]$p.Id)
    $tops = $ae::RootElement.FindAll($tree::Children, $cond) | Where-Object { $_.Current.NativeWindowHandle -ne $main.Current.NativeWindowHandle }
    $kids = $main.FindAll($tree::Children, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ClassName -eq "#32770" }
    return @($tops) + @($kids) | Where-Object { $_ } | Select-Object -First 1
}
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }'
# the close question's buttons are real Windows buttons (CCCommandLink, CCPushButton) that don't offer UI Automation's
# Invoke, so send them BM_CLICK, which is what a mouse click does
function Press($dialog, [string]$like) {
    $b = All $dialog | Where-Object { $_.Current.Name -like $like -and $_.Current.NativeWindowHandle -ne 0 } | Select-Object -First 1
    if (-not $b) { throw "no button like '$like'" }
    [void][W]::PostMessage([IntPtr]$b.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
}
function PressX($p) {
    $m = Main $p
    $m.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Start-Sleep -Milliseconds 900
    $q = Question $p $m
    if (-not $q) { throw "pressing X asked nothing" }
    return $q
}
function Text($dialog) { ((All $dialog | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join " | ") }

Get-Process BoardFeed -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Process $exe
Start-Sleep -Seconds 3
$p = Proc
if (-not $p) { throw "test copy didn't start" }
$main = Main $p
$script:hwnd = [IntPtr]$main.Current.NativeWindowHandle
"started test copy (pid $($p.Id))"

if ($Mode -eq "probe") {
    $q = PressX $p
    "question: " + (Text $q)
    All $q | Where-Object { $_.Current.ControlType.ProgrammaticName -eq "ControlType.Button" } | ForEach-Object { "  button: " + $_.Current.Name }
    Press $q "Close Board Feed*"
    Start-Sleep -Seconds 3
    "exited: $($p.HasExited)"
    return
}

if ($Mode -eq "sending") {
    # pick the source and start, the same way gui-check.ps1 does
    $combo = $main.FindFirst($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)))
    $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 400
    $pick = $combo.FindAll($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | Where-Object { $_.Current.Name -like "*$Source*" } | Select-Object -First 1
    $pick.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
    $start = All $main | Where-Object { $_.Current.Name -eq "Start feed" } | Select-Object -First 1
    $start.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 5
    $p.Refresh(); "title: " + $p.MainWindowTitle
}

$q = PressX $p
"X asked: " + (Text $q)
Press $q "Keep it running*"
Start-Sleep -Seconds 2
"after Keep: running=$(-not $p.HasExited) window visible=$(Visible $p)"
if ($Mode -eq "sending") { "PAUSE_FOR_RECEIVER"; Start-Sleep -Seconds 8 }

Start-Process $exe   # a second start: should hand over and bring the window back
Start-Sleep -Seconds 3
$copies = @(Get-Process BoardFeed -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }).Count
"after second start: copies running=$copies window visible=$(Visible $p)"

$q = PressX $p
"X asked: " + (Text $q)
Press $q "Close Board Feed*"
for ($i = 0; $i -lt 40 -and -not $p.HasExited; $i++) { Start-Sleep -Milliseconds 250 }
"after Close: exited=$($p.HasExited)"
