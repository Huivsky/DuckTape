# Проверяет, что главное окно DuckTape отдаёт иконку тем способом, которым её берут сторонние доки:
# WM_GETICON (ICON_BIG / ICON_SMALL / ICON_SMALL2) и иконка класса окна (GCLP_HICON / GCLP_HICONSM).
# Окно может быть скрыто в трее: DuckTape создаёт HWND при старте.
# Запуск: powershell -ExecutionPolicy Bypass -File tools\check-window-icon.ps1
param([int]$ProcessId = 0)

$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class DuckIconProbe
{
    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, int msg, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] private static extern IntPtr GetClassLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    public static IntPtr FindDuckTape(uint pid)
    {
        var found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            var title = new StringBuilder(256); GetWindowText(h, title, 256);
            var cls = new StringBuilder(256); GetClassName(h, cls, 256);
            if (title.ToString() == "DuckTape" && cls.ToString().StartsWith("HwndWrapper")) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr GetIcon(IntPtr hwnd, int kind)
    {
        IntPtr r; SendMessageTimeout(hwnd, 0x007F, new IntPtr(kind), IntPtr.Zero, 0x0002, 2000, out r); return r;
    }

    public static IntPtr ClassIcon(IntPtr hwnd, int index) { return GetClassLongPtr(hwnd, index); }
    public static long ExStyle(IntPtr hwnd) { return GetWindowLongPtr(hwnd, -20).ToInt64(); }
}
'@

if ($ProcessId -eq 0) {
    $proc = Get-Process DuckTape -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $proc) { Write-Output 'FAIL: DuckTape не запущен'; exit 1 }
    $ProcessId = $proc.Id
}

$hwnd = [DuckIconProbe]::FindDuckTape([uint32]$ProcessId)
if ($hwnd -eq [IntPtr]::Zero) { Write-Output "FAIL: окно DuckTape процесса $ProcessId не найдено"; exit 1 }

$checks = [ordered]@{
    'WM_GETICON ICON_BIG'    = [DuckIconProbe]::GetIcon($hwnd, 1)
    'WM_GETICON ICON_SMALL'  = [DuckIconProbe]::GetIcon($hwnd, 0)
    'WM_GETICON ICON_SMALL2' = [DuckIconProbe]::GetIcon($hwnd, 2)
    'GCLP_HICON'             = [DuckIconProbe]::ClassIcon($hwnd, -14)
    'GCLP_HICONSM'           = [DuckIconProbe]::ClassIcon($hwnd, -34)
}

$fail = 0
foreach ($k in $checks.Keys) {
    $v = $checks[$k]
    $ok = $v -ne [IntPtr]::Zero
    if (-not $ok) { $fail++ }
    Write-Output (('{0} {1} -> 0x{2:X}' -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $k, $v.ToInt64()))
}

$ex = [DuckIconProbe]::ExStyle($hwnd)
$tool = ($ex -band 0x80) -ne 0
$app = ($ex -band 0x40000) -ne 0
if ($tool) { $fail++ }
Write-Output ('{0} WS_EX_TOOLWINDOW отсутствует, WS_EX_APPWINDOW={1} (exstyle 0x{2:X})' -f ($(if (-not $tool) { 'PASS' } else { 'FAIL' })), $app, $ex)
Write-Output ('HWND 0x{0:X}, PID {1}' -f $hwnd.ToInt64(), $ProcessId)
if ($fail -eq 0) { Write-Output 'RESULT: OK'; exit 0 } else { Write-Output "RESULT: FAILED ($fail)"; exit 1 }
