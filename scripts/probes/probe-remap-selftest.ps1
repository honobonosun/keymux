# KeyMux probe: self-test the remap path by injecting a scan code (no tag) into a textbox.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-remap-selftest.ps1
# ASCII only.

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Windows.Forms,System.Drawing -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

public class KeyMuxRemapSelfTest : Form
{
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    public TextBox Box;
    static StreamWriter _log;

    public KeyMuxRemapSelfTest(string path)
    {
        _log = new StreamWriter(path, false, Encoding.UTF8);
        _log.AutoFlush = true;
        Text = "KeyMux remap self test";
        Width = 500; Height = 160;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        Box = new TextBox();
        Box.Multiline = true;
        Box.Dock = DockStyle.Fill;
        Box.Font = new System.Drawing.Font("Consolas", 14);
        Controls.Add(Box);
    }

    public static void InjectScan(ushort scan)
    {
        INPUT[] a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wScan = scan; a[0].u.ki.dwFlags = 0x0008;
        a[1].type = 1; a[1].u.ki.wScan = scan; a[1].u.ki.dwFlags = 0x0008 | 0x0002;
        SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
    }

    public void Dump(string label)
    {
        var sb = new StringBuilder();
        foreach (char c in Box.Text) sb.Append("U+" + ((int)c).ToString("X4") + " ");
        _log.WriteLine(label + " [" + Box.Text + "] " + sb.ToString());
    }

    public void Finish()
    {
        Dump("FINAL");
        _log.WriteLine("DONE");
        _log.Close();
        Close();
    }
}
'@

$out = "$env:TEMP\keymux-remap-selftest.log"
$p = New-Object KeyMuxRemapSelfTest($out)
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 500
$script:step = 0
$timer.Add_Tick({
    $script:step++
    if ($script:step -eq 1) { $p.Activate(); $p.Box.Focus() }
    elseif ($script:step -eq 2) { [KeyMuxRemapSelfTest]::InjectScan(0x0D) }   # '=' on US
    elseif ($script:step -eq 4) { [KeyMuxRemapSelfTest]::InjectScan(0x1B) }   # ']' on US
    elseif ($script:step -eq 6) { [KeyMuxRemapSelfTest]::InjectScan(0x2B) }   # '\' on US
    elseif ($script:step -eq 8) { [KeyMuxRemapSelfTest]::InjectScan(0x1A) }   # '[' on US
    elseif ($script:step -eq 10) { [KeyMuxRemapSelfTest]::InjectScan(0x29) }  # '`' on US
    elseif ($script:step -eq 14) { $timer.Stop(); $p.Finish(); [System.Windows.Forms.Application]::ExitThread() }
})
$timer.Start()
[System.Windows.Forms.Application]::Run($p)
Write-Output "log: $out"
Get-Content $out