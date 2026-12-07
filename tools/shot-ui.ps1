param(
  [string]$Exe,
  [string]$OutDir
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rr, B; }
}
'@

function Get-Root([int]$procId) {
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
  for ($i = 0; $i -lt 60; $i++) {
    $els = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    foreach ($e in $els) {
      if ($e.Current.BoundingRectangle.Width -gt 400) { return $e }
    }
    Start-Sleep -Milliseconds 400
  }
  return $null
}

function Find-ById($root, [string]$id) {
  $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
  return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
}

function Shot($hwnd, [string]$path) {
  $r = New-Object W+R
  [void][W]::GetWindowRect($hwnd, [ref]$r)
  $w = $r.Rr - $r.L; $h = $r.B - $r.T
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $dc = $g.GetHdc()
  [void][W]::PrintWindow($hwnd, $dc, 2)
  $g.ReleaseHdc($dc); $g.Dispose()
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Output ("saved " + $path + " " + $w + "x" + $h)
}

Get-Process DuckTape -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600
$p = Start-Process $Exe -PassThru
Start-Sleep -Seconds 4
$root = Get-Root $p.Id
if (-not $root) { Write-Output 'NO_WINDOW'; exit 1 }
$hwnd = [IntPtr]$root.Current.NativeWindowHandle
[void][W]::SetForegroundWindow($hwnd)
Start-Sleep -Milliseconds 800
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

Shot $hwnd (Join-Path $OutDir 'v5-tape.png')

$qs = Find-ById $root 'QuickToggleButton'
if ($qs) {
  $qs.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Start-Sleep -Milliseconds 900
  Shot $hwnd (Join-Path $OutDir 'v5-quick.png')
  $qs.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Start-Sleep -Milliseconds 900
} else { Write-Output 'QuickToggleButton NOT FOUND' }

foreach ($pair in @(@('NavApps', 'v5-apps.png'), @('NavSettings', 'v5-settings.png'))) {
  $el = Find-ById $root $pair[0]
  if ($el) {
    $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 900
    Shot $hwnd (Join-Path $OutDir $pair[1])
  } else { Write-Output ($pair[0] + ' NOT FOUND') }
}

$log = Join-Path $env:APPDATA 'DuckTape\crash.log'
if (Test-Path $log) { Write-Output '--- crash.log'; Get-Content $log -Tail 20 }
Write-Output ('PID=' + $p.Id)
