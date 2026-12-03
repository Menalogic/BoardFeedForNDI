# Drives the published BoardFeed.exe through UI Automation: names the feed, clicks Start feed, takes a screenshot of
# the window, and leaves it running. "stop" clicks Stop feed, takes a screenshot and closes the window.
# "look" only takes a screenshot; "close" only closes the window.
# Add -NoStart to set things up without clicking Start feed (e.g. to check the preview before sending).
param([string]$Action = "start", [string]$Name = "DPF Test", [string]$Shot = "gui.png", [string]$Source = "", [switch]$NoStart)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$ae = [System.Windows.Automation.AutomationElement]
$tree = [System.Windows.Automation.TreeScope]

function Find-Window {
    # by process, since the title changes while a feed is sent
    for ($i = 0; $i -lt 40; $i++) {
        $p = Get-Process BoardFeed -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
        if ($p) { return $ae::FromHandle($p.MainWindowHandle) }
        Start-Sleep -Milliseconds 250
    }
    throw "window not found"
}
function Find-ByName($root, $name) {
    $root.FindFirst($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::NameProperty, $name)))
}
function Click($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class PW { [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f); [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); }'
function Shot($w, $file) {
    # only the app's own window (PrintWindow), never whatever else is on the screen
    Start-Sleep -Milliseconds 1200
    $r = $w.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc()
    [void][PW]::PrintWindow([IntPtr]$w.Current.NativeWindowHandle, $dc, 2)
    $g.ReleaseHdc($dc)
    $bmp.Save($file); $g.Dispose(); $bmp.Dispose()
}

if ($Action -eq "start") {
    Start-Process (Join-Path $PSScriptRoot "..\..\publish\BoardFeed.exe")
    $w = Find-Window
    $w.SetFocus()
    Start-Sleep -Milliseconds 500
    $edits = $w.FindAll($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
    foreach ($e in $edits) {
        $v = $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        "edit: '$($v.Current.Value)'"
        if ($v.Current.Value -notmatch '^\d+$') { $v.SetValue($Name) }
    }
    if ($Source) {
        # pick the first source whose label contains $Source (e.g. a test-pattern window), so screenshots show no desktop
        $combo = $w.FindFirst($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)))
        $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        Start-Sleep -Milliseconds 400
        $items = $combo.FindAll($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
        $pick = $items | Where-Object { $_.Current.Name -like "*$Source*" } | Select-Object -First 1
        if (-not $pick) { throw "source '$Source' not in the list" }
        $pick.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
        "source: $($pick.Current.Name)"
    }
    if (-not $NoStart) { Click (Find-ByName $w "Start feed") }
    Start-Sleep -Seconds 6
    Shot $w $Shot
    "status: " + ($w.FindAll($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match 'Sending|Saved|Couldn' }) -join ' | '
} elseif ($Action -eq "look") {
    $w = Find-Window
    Shot $w $Shot
} elseif ($Action -eq "closeyes") {
    # close while sending: answer the "Stop the feed and close?" question with Yes
    $w = Find-Window
    $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    Start-Sleep -Milliseconds 800
    $w = Find-Window
    $dialog = $w.FindAll($tree::Children, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like "Board Feed*" -and $_.Current.ClassName -eq "#32770" } | Select-Object -First 1
    if (-not $dialog) { "no question was asked"; return }
    "question: " + (($dialog.FindAll($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name }) -join " ")
    # message-box buttons don't support Invoke: send the dialog "Yes" (WM_COMMAND, IDYES = 6) like a click would
    [void][PW]::PostMessage([IntPtr]$dialog.Current.NativeWindowHandle, 0x0111, [IntPtr]6, [IntPtr]::Zero)
} elseif ($Action -eq "yes") {
    $w = Find-Window
    $dialog = $w.FindAll($tree::Children, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ClassName -eq "#32770" } | Select-Object -First 1
    "question: " + (($dialog.FindAll($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name }) -join " ")
    # message-box buttons don't support Invoke: send the dialog "Yes" (WM_COMMAND, IDYES = 6) like a click would
    [void][PW]::PostMessage([IntPtr]$dialog.Current.NativeWindowHandle, 0x0111, [IntPtr]6, [IntPtr]::Zero)
} elseif ($Action -eq "stopclose") {
    # Stop, then close straight away while Stop is still cleaning up (the race the second Codex review found)
    $w = Find-Window
    $proc = Get-Process BoardFeed | Select-Object -First 1
    Click (Find-ByName $w "Stop feed")
    Start-Sleep -Milliseconds 150
    $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 250
        if ($proc.HasExited) { "exited cleanly after Stop + close (code $($proc.ExitCode))"; return }
        $kids = $w.FindAll($tree::Children, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ClassName -eq "#32770" }
        foreach ($d in $kids) {
            $text = ($d.FindAll($tree::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join " "
            if ($text -match "went wrong") { "CRASH MESSAGE: $text"; return }
            if ($text -match "Stop the feed and close") { "question asked: answering Yes"; [void][PW]::PostMessage([IntPtr]$d.Current.NativeWindowHandle, 0x0111, [IntPtr]6, [IntPtr]::Zero) }
        }
    }
    "STILL RUNNING after 15 s"
} elseif ($Action -eq "close") {
    $w = Find-Window
    $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
} else {
    $w = Find-Window
    Click (Find-ByName $w "Stop feed")
    Shot $w $Shot
    "status: " + ($w.FindAll($tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match 'stopped' }) -join ' | '
    $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
}
