# KeyMux probe: 現在のキーボード配列の実態を読む(読み取り専用)
# 使い方: powershell -ExecutionPolicy Bypass -File .\scripts\probe-layouts.ps1

Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class KeyMuxProbe
{
    [DllImport("user32.dll")]
    public static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[] lpList);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint Flags);

    [DllImport("user32.dll")]
    public static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public const uint KLF_ACTIVATE = 0x00000001;
    public const uint KLF_NOTELLSHELL = 0x00000080;
    public const uint KLF_SUBSTITUTE_OK = 0x00000002;

    public static string[] List()
    {
        int n = GetKeyboardLayoutList(0, null);
        if (n <= 0) return new string[0];
        IntPtr[] buf = new IntPtr[n];
        n = GetKeyboardLayoutList(n, buf);
        List<string> outList = new List<string>();
        for (int i = 0; i < n; i++)
            outList.Add(((uint)(long)buf[i]).ToString("X8"));
        return outList.ToArray();
    }

    public static string Foreground()
    {
        uint pid;
        uint tid = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        return ((uint)(long)GetKeyboardLayout(tid)).ToString("X8");
    }
}
'@

Write-Output "=== loaded layouts (GetKeyboardLayoutList) ==="
$list = [KeyMuxProbe]::List()
if ($list.Count -eq 0) { Write-Output "(none)" }
foreach ($l in $list) { Write-Output ("  " + $l) }

Write-Output ""
Write-Output "=== foreground thread layout ==="
Write-Output ("  " + [KeyMuxProbe]::Foreground())

Write-Output ""
Write-Output "=== HKCU Preload ==="
$p = Get-ItemProperty 'HKCU:\Keyboard Layout\Preload' -ErrorAction SilentlyContinue
if ($p) {
    $p.PSObject.Properties |
        Where-Object { $_.Name -match '^\d+$' } |
        Sort-Object { [int]$_.Name } |
        ForEach-Object { Write-Output ("  " + $_.Name + " = " + $_.Value) }
} else { Write-Output "  (missing)" }

Write-Output ""
Write-Output "=== HKCU Substitutes ==="
$s = Get-ItemProperty 'HKCU:\Keyboard Layout\Substitutes' -ErrorAction SilentlyContinue
if ($s) {
    $props = $s.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' }
    if ($props) { $props | ForEach-Object { Write-Output ("  " + $_.Name + " -> " + $_.Value) } }
    else { Write-Output "  (empty)" }
} else { Write-Output "  (missing)" }
