# KeyMux probe: under RIDEV_NOLEGACY, does SendInput reach a textbox?
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-nolegacy-inject.ps1 -NoLegacy 1 -ScanOnly 0
# ASCII only.

param(
    [int]$NoLegacy = 0,
    [int]$ScanOnly = 0,
    [string]$Out = "$env:TEMP\keymux-nolegacy-inject.log"
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class NoLegacyInject3 : Form
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE { public ushort usUsagePage; public ushort usUsage; public uint dwFlags; public IntPtr hwndTarget; }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError=true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll", SetLastError=true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    public TextBox Box;
    public static string LogPath;

    public NoLegacyInject3(bool noLegacy)
    {
        Text = "probe"; Width = 300; Height = 100;
        Box = new TextBox(); Box.Dock = DockStyle.Fill; Controls.Add(Box);
        TopMost = true;
        RAWINPUTDEVICE[] devs = new RAWINPUTDEVICE[1];
        devs[0].usUsagePage = 0x01; devs[0].usUsage = 0x06;
        devs[0].dwFlags = 0x00000100 | (noLegacy ? 0x00000030u : 0u);
        devs[0].hwndTarget = Handle;
        RegisterRawInputDevices(devs, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
    }

    public static void Inject(ushort vk, ushort scan, bool scanOnly)
    {
        INPUT[] a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wVk = scanOnly ? (ushort)0 : vk; a[0].u.ki.wScan = scan;
        a[0].u.ki.dwFlags = scanOnly ? 0x0008u : 0u;
        a[1].type = 1; a[1].u.ki.wVk = scanOnly ? (ushort)0 : vk; a[1].u.ki.wScan = scan;
        a[1].u.ki.dwFlags = (scanOnly ? 0x0008u : 0u) | 0x0002u;
        SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
    }

    public static void Append(string s) { File.AppendAllText(LogPath, s + "\n"); }
}
'@

[NoLegacyInject3]::LogPath = $Out
$p = New-Object NoLegacyInject3($NoLegacy -ne 0)
$t = New-Object System.Windows.Forms.Timer
$t.Interval = 400
$script:s = 0
$t.Add_Tick({
    $script:s++
    if ($script:s -eq 1) { $p.Activate(); $p.Box.Focus() }
    elseif ($script:s -eq 2) { [NoLegacyInject3]::Inject(0x41, 0x1E, $ScanOnly -ne 0) }
    elseif ($script:s -eq 4) {
        $t.Stop()
        [NoLegacyInject3]::Append("noLegacy=$NoLegacy scanOnly=$ScanOnly text=[" + $p.Box.Text + "]")
        $p.Close()
        [System.Windows.Forms.Application]::ExitThread()
    }
})
$t.Start()
[System.Windows.Forms.Application]::Run($p)
