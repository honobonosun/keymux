# Check whether Alt (VK_MENU/LMENU/RMENU) is stuck down, and release it via keyup injection.
param([switch]$Release)

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class AltFix
{
    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    public static bool IsDown(int vKey)
    {
        return (GetAsyncKeyState(vKey) & 0x8000) != 0;
    }

    public static void ReleaseAlt()
    {
        // Alt key-up for LMENU and RMENU, extended.
        keybd_event(0xA4, 0x38, 0x0002 | 0x0001, UIntPtr.Zero); // KEYUP | KEYEVENTF_EXTENDEDKEY
        keybd_event(0xA5, 0x4D, 0x0002 | 0x0001, UIntPtr.Zero);
    }
}
'@

$down = [AltFix]::IsDown(0x11) -or [AltFix]::IsDown(0xA4) -or [AltFix]::IsDown(0xA5)
Write-Output ("Alt down state: " + $down)
if ($down) {
    if ($Release) {
        [AltFix]::ReleaseAlt()
        Start-Sleep -Milliseconds 300
        Write-Output ("After release: " + ([AltFix]::IsDown(0x11) -or [AltFix]::IsDown(0xA4) -or [AltFix]::IsDown(0xA5)))
    } else {
        Write-Output "stuck (use -Release to inject keyup)"
    }
}