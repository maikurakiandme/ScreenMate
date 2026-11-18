Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class Win {
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
"@

$found = [IntPtr]::Zero
$cb = [Win+EnumProc]{
  param($h, $l)
  $sb = New-Object System.Text.StringBuilder 512
  [Win]::GetWindowTextW($h, $sb, 512) | Out-Null
  $t = $sb.ToString()
  if ($t -like "*ScreenMate*" -and $t -notlike "*Hotkey*" -and [Win]::IsWindowVisible($h)) {
    $script:found = $h
    return $false
  }
  return $true
}
[Win]::EnumWindows($cb, [IntPtr]::Zero) | Out-Null

if ($found -eq [IntPtr]::Zero) { Write-Host "not found"; exit 1 }

[Win]::ShowWindow($found, 9) | Out-Null   # SW_RESTORE
[Win]::SetForegroundWindow($found) | Out-Null
Start-Sleep -Milliseconds 800

$r = New-Object Win+RECT
[Win]::GetWindowRect($found, [ref]$r) | Out-Null
Write-Host ("rect: {0},{1} {2}x{3}" -f $r.Left, $r.Top, ($r.Right-$r.Left), ($r.Bottom-$r.Top))
$r | Export-Clixml "$env:TEMP\sm-window.xml"
