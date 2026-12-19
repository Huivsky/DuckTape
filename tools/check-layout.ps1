param(
  [string]$Exe = "",
  [string]$OutDir = "",
  [string]$Tag = "fixed-ru",
  [ValidateSet('', 'ru', 'en')][string]$Lang = "",
  [switch]$TextOnly
)
# Проверка вёрстки на обрезание: ищет элементы, выходящие за правый/левый край окна,
# и видимые элементы с нулевой шириной/высотой. Исключает содержимое QuickPanel,
# когда она закрыта (сдвинута за правый край), и другие оверлеи вне окна.
# Окно фиксированного размера (порог считается при запуске), поэтому скрипт не меняет
# его размер: проверяет фактическую ширину/высоту, запрет разворачивания и отсутствие
# прокрутки на «Ленте». Остальные вкладки прокручиваются сверху вниз: UIA не отдаёт
# размеры элементов за пределами видимой области.
# Код выхода: 0 означает отсутствие проблем, 4 означает найденные проблемы, 1/2/3 означают ошибку окна, exe или скрипта.
# Окно на время проверки появляется на экране; фокус скрипт сам не перехватывает.
$ErrorActionPreference = 'Stop'
if (-not $Exe) { $Exe = Join-Path (Split-Path $PSScriptRoot -Parent) 'dist\DuckTape-win-x64\DuckTape.exe' }
if (-not $OutDir) { $OutDir = Join-Path $env:TEMP 'ducktape-layout' }
# Измеряем TextBlock в настоящем дереве WPF из Release-сборки решения, не из произвольного -Exe.
# -TextOnly не открывает окно и не требует завершения рабочего DuckTape.
$probe = Join-Path (Split-Path $PSScriptRoot -Parent) 'tests\DuckTape.LayoutTest\bin\Release\net10.0-windows\DuckTape.LayoutTest.dll'
if (-not (Test-Path -LiteralPath $probe)) { Write-Output 'Build DuckTape.slnx -c Release first'; exit 2 }
if (-not $Lang) { $Lang = if ($Tag -match '-en($|-)') { 'en' } else { 'ru' } }
& dotnet $probe $Lang
$textExit = $LASTEXITCODE
if ($TextOnly -or $textExit -notin @(0, 4)) { exit $textExit }
$script:Problems = 0
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class L {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RR r);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RR { public int L, T, R, B; }
}
'@

$Walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker

function Get-Root([int]$procId) {
  $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
  for ($i = 0; $i -lt 60; $i++) {
    $els = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    foreach ($e in $els) { if ($e.Current.BoundingRectangle.Width -gt 400) { return $e } }
    Start-Sleep -Milliseconds 400
  }
  return $null
}

function Find-ById($root, [string]$id) {
  $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
  return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
}

function Shot($hwnd, [string]$path) {
  $r = New-Object L+RR
  [void][L]::GetWindowRect($hwnd, [ref]$r)
  $w = $r.R - $r.L; $h = $r.B - $r.T
  if ($w -le 0 -or $h -le 0) { return }
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $dc = $g.GetHdc(); [void][L]::PrintWindow($hwnd, $dc, 2); $g.ReleaseHdc($dc); $g.Dispose()
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

function Is-DescendantOf($element, $ancestor) {
  if ($null -eq $ancestor) { return $false }
  $cur = $Walker.GetParent($element)
  while ($null -ne $cur) {
    if ([object]::ReferenceEquals($cur, $ancestor)) { return $true }
    $cur = $Walker.GetParent($cur)
  }
  return $false
}

function Scan($root, $hwnd, [string]$page) {
  $r = New-Object L+RR
  [void][L]::GetWindowRect($hwnd, [ref]$r)
  $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
  $bad = 0; $checked = 0
  foreach ($e in $all) {
    $c = $e.Current
    if ($c.IsOffscreen) { continue }
    $b = $c.BoundingRectangle
    if ($b.Width -le 0 -and $b.Height -le 0) { continue }
    # Закрытая выезжающая Quick-панель стоит целиком за правым краем окна
    # (X=330) и UIA не помечает её IsOffscreen. Такие элементы не считаются обрезкой.
    if ($b.Left -ge ($r.R - 2) -or $b.Right -le ($r.L + 2) -or $b.Top -ge ($r.B - 2) -or $b.Bottom -le ($r.T + 2)) { continue }
    $checked++
    $name = $c.Name; if ([string]::IsNullOrWhiteSpace($name)) { $name = '<' + $c.ControlType.ProgrammaticName + '>' }
    if ($name.Length -gt 48) { $name = $name.Substring(0, 48) + '…' }
    if ($b.Left -lt ($r.L - 1) -or $b.Right -gt ($r.R + 1)) {
      Write-Output ("CLIP-H  [$page] $name  L=$([int]$b.Left) R=$([int]$b.Right) win=$($r.L)..$($r.R)")
      $bad++
    }
    elseif (($b.Width -lt 2 -or $b.Height -lt 2) -and $c.ControlType.ProgrammaticName -notmatch 'Separator|Thumb') {
      Write-Output ("ZERO    [$page] $name  w=$([int]$b.Width) h=$([int]$b.Height)")
      $bad++
    }
  }
  $script:Problems += $bad
  Write-Output ("SCAN [$page] elements=$checked problems=$bad")
}

# Снимок и скан вкладки с прокруткой: шаг чуть меньше высоты видимой области.
function Scan-Pane($root, $hwnd, [string]$page, [string]$paneId) {
  $sp = $null
  $pane = Find-ById $root $paneId
  if ($pane) { try { $sp = $pane.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern) } catch { $sp = $null } }
  if ($paneId -eq 'PaneTape' -and $null -ne $sp -and
      ($sp.Current.VerticallyScrollable -or $sp.Current.HorizontallyScrollable)) {
    Write-Output ("SCROLL  [tape] vertical=" + $sp.Current.VerticallyScrollable + " horizontal=" + $sp.Current.HorizontallyScrollable)
    $script:Problems++
  }
  if ($null -eq $sp -or -not $sp.Current.VerticallyScrollable) {
    Shot $hwnd (Join-Path $OutDir "$Tag-$page.png")
    Scan $root $hwnd $page
    return
  }
  $view = [Math]::Max(5.0, $sp.Current.VerticalViewSize)
  $steps = [int][Math]::Min(14, [Math]::Ceiling((100.0 - $view) / ($view * 0.85)) + 1)
  if ($steps -lt 2) { $steps = 2 }
  $noScroll = [System.Windows.Automation.ScrollPattern]::NoScroll
  for ($i = 0; $i -lt $steps; $i++) {
    $sp.SetScrollPercent($noScroll, [Math]::Round(100.0 * $i / ($steps - 1), 2))
    Start-Sleep -Milliseconds 450
    Shot $hwnd (Join-Path $OutDir ("$Tag-$page-" + ($i + 1) + '.png'))
    Scan $root $hwnd ("$page " + ($i + 1) + "/$steps")
  }
  $sp.SetScrollPercent($noScroll, 0)
}

# Меняет одно скалярное значение верхнего уровня прямо в тексте JSON. ConvertTo-Json
# не используется: он переформатирует пользовательский файл (docs/WORK_RULES.md, раздел 5).
function Set-JsonScalar([string]$text, [string]$name, [string]$value) {
  $rx = [regex]('"' + [regex]::Escape($name) + '"\s*:\s*("(?:[^"\\]|\\.)*"|true|false|null|-?\d+(?:\.\d+)?)')
  $m = $rx.Match($text)
  if ($m.Success) {
    $g = $m.Groups[1]
    return $text.Substring(0, $g.Index) + $value + $text.Substring($g.Index + $g.Length)
  }
  $i = $text.IndexOf('{')
  if ($i -lt 0) { return $text }
  $comma = ','
  if ($text.Substring($i + 1).TrimStart().StartsWith('}')) { $comma = '' }
  return $text.Insert($i + 1, "`r`n  `"$name`": $value$comma")
}

$script:QuickOpen = $false

function Toggle-Quick($root) {
  $btn = Find-ById $root 'QuickToggleButton'
  if ($null -eq $btn) { return $false }
  try {
    $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $script:QuickOpen = -not $script:QuickOpen
    Start-Sleep -Milliseconds 900
    return $true
  } catch { return $false }
}

function Close-Quick($root) {
  if ($script:QuickOpen) { [void](Toggle-Quick $root) }
}

# WPF отдаёт IsOffscreen для выехавшей панели только после того, как она хотя бы раз
# была показана и спрятана. Без этого "прогрева" закрытая QuickPanel попадает в скан
# как обрезанные элементы. Поэтому в начале открываем и закрываем её один раз.
function Warmup-Quick($root) {
  if (Toggle-Quick $root) { [void](Toggle-Quick $root); Start-Sleep -Milliseconds 400 }
}

if (Get-Process DuckTape -ErrorAction SilentlyContinue) { Write-Output 'Close DuckTape from the tray first or use -TextOnly'; exit 3 }
if (Test-Path (Join-Path $env:APPDATA 'DuckTape\pending-restore.json')) { Write-Output 'Pending audio restore; skipping UIA'; exit 3 }
# Настройки временно меняются ради проверки, поэтому резервная копия восстанавливается
# в finally: раньше при NO_WINDOW скрипт выходил и оставлял чужие значения на диске.
# Запись только UTF-8 без BOM: Set-Content -Encoding UTF8 добавляет BOM и ломает чтение.
$settingsPath = Join-Path $env:APPDATA 'DuckTape\settings.json'
$settingsBackup = Join-Path $env:TEMP ("ducktape-layout-settings-{0}.json" -f [guid]::NewGuid().ToString('N'))
$settingsBackedUp = $false
$utf8NoBom = [Text.UTF8Encoding]::new($false, $false)
$script:ExitCode = 0
$p = $null
try {
if (-not (Test-Path $Exe)) { Write-Output "NO_EXE $Exe"; $script:ExitCode = 2; throw 'layout-stop' }
if (Test-Path $settingsPath) {
  Copy-Item $settingsPath $settingsBackup -Force
  $settingsBackedUp = $true
  $raw = [IO.File]::ReadAllText($settingsPath)
  $raw = Set-JsonScalar $raw 'StartMinimized' 'false'
  $raw = Set-JsonScalar $raw 'CloseToTray' 'false'
  $langValue = 'ru'
  if ($Lang) { $langValue = $Lang } elseif ($Tag -match '-en($|-)') { $langValue = 'en' }
  $raw = Set-JsonScalar $raw 'Language' ('"' + $langValue + '"')
  [IO.File]::WriteAllText($settingsPath, $raw, $utf8NoBom)
}
$p = Start-Process $Exe -PassThru
Start-Sleep -Seconds 4
$root = Get-Root $p.Id
if (-not $root) { Write-Output 'NO_WINDOW'; $script:ExitCode = 1; throw 'layout-stop' }
$hwnd = [IntPtr]$root.Current.NativeWindowHandle
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$r = New-Object L+RR; [void][L]::GetWindowRect($hwnd, [ref]$r)
$actualW = $r.R - $r.L; $actualH = $r.B - $r.T
$fixedOk = $true
$wp = $null
try { $wp = $root.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern) } catch { $wp = $null }
if ($null -ne $wp) {
  Write-Output ("WINDOW_PATTERN $Tag canMaximize=" + $wp.Current.CanMaximize + " canMinimize=" + $wp.Current.CanMinimize)
  if ($wp.Current.CanMaximize) { Write-Output 'MAXIMIZE FAIL: CanMaximize=true'; $script:Problems++; $fixedOk = $false }
} else { Write-Output 'WindowPattern NOT FOUND' }
# Клавиатура/меню шлют WM_SYSCOMMAND SC_MAXIMIZE, Win32 ShowWindow использует SW_MAXIMIZE.
# UIA SetWindowVisualState на нефокусируемом окне без ResizeMode ведёт себя нестабильно,
# поэтому разворачивание проверяем теми же путями, что и пользователь.
foreach ($mode in @('syscommand', 'showwindow')) {
  if ($mode -eq 'syscommand') {
    [void][L]::SendMessage($hwnd, 0x0112, [IntPtr]0xF030, [IntPtr]::Zero)
  } else {
    [void][L]::ShowWindow($hwnd, 3)
  }
  Start-Sleep -Milliseconds 450
  $rr = New-Object L+RR; [void][L]::GetWindowRect($hwnd, [ref]$rr)
  $rw = $rr.R - $rr.L; $rh = $rr.B - $rr.T
  if ([L]::IsZoomed($hwnd) -or [L]::IsIconic($hwnd) -or $rw -ne $actualW -or $rh -ne $actualH) {
    Write-Output ("MAXIMIZE FAIL ($mode): ${actualW}x${actualH} -> ${rw}x${rh} zoomed=" + [L]::IsZoomed($hwnd) + " iconic=" + [L]::IsIconic($hwnd))
    $script:Problems++; $fixedOk = $false
    if ([L]::IsIconic($hwnd)) { [void][L]::ShowWindow($hwnd, 9) }
    try { [void]$wp.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal) } catch {}
  } else { Write-Output ("MAXIMIZE blocked ($mode)") }
}
$tp = $null
try { $tp = $root.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern) } catch { $tp = $null }
if ($null -ne $tp) {
  Write-Output ("TRANSFORM $Tag canResize=" + $tp.Current.CanResize + " canMove=" + $tp.Current.CanMove)
  if ($tp.Current.CanResize) {
    try { $tp.Resize($actualW + 120, $actualH + 80); Start-Sleep -Milliseconds 500 } catch { Write-Output 'RESIZE blocked' }
    $rr = New-Object L+RR; [void][L]::GetWindowRect($hwnd, [ref]$rr)
    $rw = $rr.R - $rr.L; $rh = $rr.B - $rr.T
    if ($rw -ne $actualW -or $rh -ne $actualH) {
      Write-Output "RESIZE FAIL: ${actualW}x${actualH} -> ${rw}x${rh}"; $script:Problems++; $fixedOk = $false
      try { $tp.Resize($actualW, $actualH) } catch {}
    } else { Write-Output 'RESIZE blocked' }
  } else { Write-Output 'RESIZE blocked: not resizable' }
} else { Write-Output 'TransformPattern NOT FOUND' }
$rf = New-Object L+RR; [void][L]::GetWindowRect($hwnd, [ref]$rf)
if (($rf.R - $rf.L) -ne $actualW -or ($rf.B - $rf.T) -ne $actualH) {
  Write-Output ("SIZE FAIL: ${actualW}x${actualH} -> " + ($rf.R - $rf.L) + "x" + ($rf.B - $rf.T))
  $script:Problems++; $fixedOk = $false
}
Write-Output ("WINDOW $Tag actual=${actualW}x${actualH} fixed=" + $fixedOk.ToString().ToLowerInvariant())

Warmup-Quick $root
Scan-Pane $root $hwnd 'tape' 'PaneTape'

if (Toggle-Quick $root) {
  Shot $hwnd (Join-Path $OutDir "$Tag-quick.png"); Scan $root $hwnd "quick"
  Close-Quick $root
} else { Write-Output 'QuickToggleButton NOT FOUND' }

foreach ($pair in @(@('NavApps', 'apps', 'PaneApps'), @('NavSettings', 'settings', 'PaneSettings'))) {
  $el = Find-ById $root $pair[0]
  if ($el) {
    $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 1100
    Close-Quick $root
    Scan-Pane $root $hwnd $pair[1] $pair[2]
  } else { Write-Output ($pair[0] + ' NOT FOUND') }
}
Write-Output ('PID=' + $p.Id)
}
catch {
  if ($_.Exception.Message -ne 'layout-stop') { Write-Output ("ERROR " + $_.Exception.Message); $script:ExitCode = 3 }
}
finally {
  if ($null -ne $p) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
  Start-Sleep -Milliseconds 500
  if ($settingsBackedUp -and (Test-Path $settingsBackup)) {
    Copy-Item $settingsBackup $settingsPath -Force
    Remove-Item $settingsBackup -Force
    Write-Output 'SETTINGS restored'
  }
}
Write-Output ("TOTAL $Tag geometry=" + $script:Problems + " textExit=$textExit")
if ($script:ExitCode -eq 0 -and ($script:Problems -gt 0 -or $textExit -eq 4)) { $script:ExitCode = 4 }
exit $script:ExitCode
