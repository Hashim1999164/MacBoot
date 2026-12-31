# Operates MacBoot's real window on a real Windows, the way a screen reader does, and downloads a part of an installer from
# Apple, with a pause in between. With -Complete, it downloads all of it, about 12 GB. It chooses no drive and erases nothing.
#   powershell -File tools/window-test.ps1 <MacBoot.exe> <folder for pictures> [name of the installer] [-Complete]
param([string]$Program, [string]$Pictures, [string]$Installer = 'macOS Ventura', [switch]$Complete)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[void][W.U]::SetProcessDPIAware()
$Pictures = (New-Item -ItemType Directory -Force $Pictures).FullName
$app = Start-Process $Program -PassThru
$clock = [Diagnostics.Stopwatch]::StartNew()

function Get-Everything { $script:window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { try { $_.Current } catch [Windows.Automation.ElementNotAvailableException] { Write-Verbose 'gone' } } }
function Get-Text { (Get-Everything | Where-Object { -not $_.IsOffscreen -or $_.Name } | ForEach-Object Name) -join "`n" }
function Wait-Until([string]$What, [int]$Seconds, [scriptblock]$Condition) {
  $end = (Get-Date).AddSeconds($Seconds)
  while (-not (& $Condition)) {
    if ((Get-Date) -gt $end) { Save-Picture 'failed'; throw "This didn't happen in $Seconds s: $What`n$(Get-Text)" }
    Start-Sleep -Milliseconds 300
  }
  "{0,6:0.0} s  {1}" -f $clock.Elapsed.TotalSeconds, $What
}
function Invoke-Button([string]$Name) {
  $found = $script:window.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Button))) | Where-Object { $_.Current.Name -like $Name } | Select-Object -First 1
  if (-not $found) { Save-Picture 'failed'; throw "There's no button '$Name':`n$(Get-Text)" }
  $found.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Save-Picture([string]$Name) {
  [void][W.U]::SetForegroundWindow($app.MainWindowHandle); [Windows.Forms.Cursor]::Position = New-Object Drawing.Point 2, 2; Start-Sleep -Milliseconds 500
  $r = $script:window.Current.BoundingRectangle; $picture = New-Object Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
  $graphics = [Drawing.Graphics]::FromImage($picture); $graphics.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $picture.Size)
  $picture.Save((Join-Path $Pictures "$Name.png")); $graphics.Dispose(); $picture.Dispose()
}

try {
  while (-not $app.MainWindowHandle -or $app.MainWindowHandle -eq 0) { if ($app.HasExited -or $clock.Elapsed.TotalSeconds -gt 60) { throw 'MacBoot opened no window.' }; Start-Sleep -Milliseconds 200; $app.Refresh() }
  $window = [Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
  Wait-Until 'the first page is there' 30 { (Get-Text) -match 'Select \.pkg file' }
  Save-Picture '1-first-page'
  Invoke-Button 'Download from Apple'
  Wait-Until "Apple's list is there" 60 { (Get-Text) -match 'Show older versions' }
  Save-Picture '2-list'
  Invoke-Button 'Show older versions'
  Wait-Until 'the older versions are there' 10 { (Get-Text) -match 'Show only the newest' }
  $offers = @(Get-Everything | Where-Object { $_.Name -like 'Download macOS *,*' -and $_.ControlType -eq [Windows.Automation.ControlType]::Button } | ForEach-Object Name)
  $offers
  Invoke-Button "Download $Installer*"
  Wait-Until 'the time that is left is known' 120 { (Get-Text) -match ' left' }
  Save-Picture '3-downloading'
  (Get-Text) -split "`n" | Select-String 'GB of|MB of|elapsed'
  Invoke-Button 'Pause'
  Wait-Until 'the download is paused' 30 { (Get-Text) -match 'Paused' }
  Save-Picture '4-paused'
  Invoke-Button 'Continue'
  Wait-Until 'the download goes on' 300 { (Get-Text) -match 'Downloading from Apple' }
  if ($Complete) {
    Wait-Until 'the installer is complete and chosen' 1200 { (Get-Text) -match 'Needs a USB drive that holds' }
    Save-Picture '5-chosen'
    (Get-Text) -split "`n" | Select-String "$Installer|Build|Experimental"
  }
  else {
    Invoke-Button 'Back'
    Wait-Until 'the list shows what is there already' 30 { (Get-Text) -match 'Partly downloaded' }
    Save-Picture '5-partly-downloaded'
    (Get-Text) -split "`n" | Select-String 'Partly downloaded'
  }
}
finally {
  if (-not $app.HasExited) { $app.CloseMainWindow() | Out-Null; if (-not $app.WaitForExit(10000)) { $app.Kill() } }
  Get-ChildItem "$env:LOCALAPPDATA\MacBoot\logs\*.txt" | Sort-Object LastWriteTime | Select-Object -Last 1 | Get-Content
}
