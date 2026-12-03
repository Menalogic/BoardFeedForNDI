# Takes the website's screenshots of Board Feed on the test-pattern window (run ndi-receive.exe send ... first).
# Uses the test build in bin (it runs beside the published exe). Writes PNGs to -Out and, for each, a .json list of
# text boxes that show this PC's name, so redact.py can paint a neutral name over them (nothing private on the site).
param([string]$Out = (Join-Path $PSScriptRoot "..\..\docs\img"), [string]$Source = "DPF Test pattern")
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class S { [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f); [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l); }'
$ae = [System.Windows.Automation.AutomationElement]; $t = [System.Windows.Automation.TreeScope]
$exe = (Resolve-Path (Join-Path $PSScriptRoot "..\..\src\BoardFeed\bin\Release\net8.0-windows\win-x64\BoardFeed.exe")).Path
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$pcNames = @($env:COMPUTERNAME.ToUpper(), [System.Net.Dns]::GetHostName().ToUpper()) | Select-Object -Unique

function All($root) { $root.FindAll($t::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
function Shot($el, [string]$name) {
    $r = $el.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    [void][S]::PrintWindow([IntPtr]$el.Current.NativeWindowHandle, $dc, 2)
    $g.ReleaseHdc($dc); $bmp.Save((Join-Path $Out "$name.png")); $g.Dispose(); $bmp.Dispose()
    # where this PC's name shows, relative to the picture
    $boxes = @(All $el | Where-Object { $n = $_.Current.Name; $pcNames | Where-Object { $n -like "*$_*" } } | ForEach-Object {
        $b = $_.Current.BoundingRectangle
        [pscustomobject]@{ text = $_.Current.Name; x = [int]($b.X - $r.X); y = [int]($b.Y - $r.Y); w = [int]$b.Width; h = [int]$b.Height }
    })
    ConvertTo-Json -InputObject $boxes -Depth 3 | Set-Content -Encoding UTF8 (Join-Path $Out "$name.json")
    "saved $name.png ($([int]$r.Width) x $([int]$r.Height)), name shown in $($boxes.Count) place(s)"
}
function Child($w, [string]$like) {
    for ($i = 0; $i -lt 30; $i++) {
        $c = $w.FindAll($t::Children, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like $like } | Select-Object -First 1
        if ($c) { return $c }
        Start-Sleep -Milliseconds 200
    }
    throw "no window like $like"
}
function Press($el) { [void][S]::PostMessage([IntPtr]$el.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) }
function ByName($root, [string]$like) { All $root | Where-Object { $_.Current.Name -like $like } | Select-Object -First 1 }

Get-Process BoardFeed -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Process $exe; Start-Sleep 3
$p = Get-Process BoardFeed | Where-Object { $_.Path -eq $exe } | Select-Object -First 1
$w = $ae::FromHandle($p.MainWindowHandle)
$w.SetFocus()

# pick the test pattern
$combo = $w.FindFirst($t::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)))
$combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 400
$pick = $combo.FindAll($t::Descendants, (New-Object System.Windows.Automation.PropertyCondition($ae::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) | Where-Object { $_.Current.Name -like "*$Source*" } | Select-Object -First 1
$pick.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
$combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
Start-Sleep 2
Shot $w "app-main"

# Choose part
Press (ByName $w "Choose part*"); Start-Sleep 2
$picker = Child $w "Choose the part*"
Start-Sleep 1
Shot $picker "app-choose-part"
Press (ByName $picker "Cancel"); Start-Sleep 1

# Board view, board pixels as LED dots
Press (ByName $w "Board view*"); Start-Sleep 2
$bv = Child $w "Board view*"
$cb = ByName $bv "Show board pixels*"
$cb.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 2
Shot $bv "app-board-view"
[void][S]::PostMessage([IntPtr]$bv.Current.NativeWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep 1

# sending
Press (ByName $w "Start feed"); Start-Sleep 7
Shot $w "app-sending"
Press (ByName $w "Stop feed"); Start-Sleep 4
$p | Stop-Process -Force
"done"
