# KeyMux probe: RIDEV_NOLEGACY + SendInput re-injection
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-rawinput-nolegacy.ps1
# ASCII only (PS5.1 reads UTF-8 as ANSI).
# Checks:
#  1) With RIDEV_NOLEGACY registered, does SendInput still deliver legacy WM_KEYDOWN to a textbox?
#  2) Does injected input show up as WM_INPUT (so we must ignore our own injections)?

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxNoLegacyProbe : Form
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE { public ushort usUsagePage; public ushort usUsage; public uint dwFlags; public IntPtr hwndTarget; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTHEADER { public uint dwType; public uint dwSize; public IntPtr hDevice; public IntPtr wParam; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWKEYBOARD { public ushort MakeCode; public ushort Flags; public ushort Reserved; public ushort VKey; public uint Message; public uint ExtraInformation; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUT { public RAWINPUTHEADER header; public RAWKEYBOARD keyboard; }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, StringBuilder pData, ref uint pcbSize);
    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    const uint RID_INPUT = 0x10000003;
    const uint RIDI_DEVICENAME = 0x20000007;
    const uint RIDEV_INPUTSINK = 0x00000100;
    const uint RIDEV_NOLEGACY = 0x00000030;
    const int WM_INPUT = 0x00FF;

    static StreamWriter _log;
    public TextBox Box;

    public KeyMuxNoLegacyProbe(string path, bool noLegacy)
    {
        _log = new StreamWriter(path, false, Encoding.UTF8);
        _log.AutoFlush = true;
        Text = "KeyMux NOLEGACY probe";
        Width = 400; Height = 120;
        Box = new TextBox();
        Box.Dock = DockStyle.Fill;
        Controls.Add(Box);
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;

        RAWINPUTDEVICE[] devs = new RAWINPUTDEVICE[1];
        devs[0].usUsagePage = 0x01;
        devs[0].usUsage = 0x06;
        devs[0].dwFlags = RIDEV_INPUTSINK | (noLegacy ? RIDEV_NOLEGACY : 0);
        devs[0].hwndTarget = Handle;
        bool ok = RegisterRawInputDevices(devs, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        _log.WriteLine("RAWREG " + ok + " err=" + Marshal.GetLastWin32Error() + " noLegacy=" + noLegacy);
    }

    static string DeviceName(IntPtr h)
    {
        uint size = 0;
        GetRawInputDeviceInfo(h, RIDI_DEVICENAME, null, ref size);
        if (size == 0) return "(unknown)";
        StringBuilder sb = new StringBuilder((int)size + 1);
        if (GetRawInputDeviceInfo(h, RIDI_DEVICENAME, sb, ref size) > 0) return sb.ToString();
        return "(unknown)";
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT)
        {
            uint size = 0;
            GetRawInputData(m.LParam, RID_INPUT, IntPtr.Zero, ref size, (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER)));
            if (size > 0)
            {
                IntPtr buf = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (GetRawInputData(m.LParam, RID_INPUT, buf, ref size, (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER))) == size)
                    {
                        RAWINPUT ri = (RAWINPUT)Marshal.PtrToStructure(buf, typeof(RAWINPUT));
                        if (ri.header.dwType == 1)
                        {
                            string dev = DeviceName(ri.header.hDevice);
                            int i = dev.IndexOf("VID_");
                            if (i >= 0) dev = dev.Substring(i, Math.Min(28, dev.Length - i));
                            _log.WriteLine(string.Format("RI vk=0x{0:X2} scan=0x{1:X2} flags=0x{2:X} msg=0x{3:X} dev={4}",
                                ri.keyboard.VKey, ri.keyboard.MakeCode, ri.keyboard.Flags, ri.keyboard.Message, dev));
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        base.WndProc(ref m);
    }

    public static void InjectVk(ushort vk, ushort scan)
    {
        INPUT[] a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wVk = vk; a[0].u.ki.wScan = scan; a[0].u.ki.dwFlags = 0;
        a[1].type = 1; a[1].u.ki.wVk = vk; a[1].u.ki.wScan = scan; a[1].u.ki.dwFlags = 0x0002;
        SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
    }

    public void Stop()
    {
        _log.WriteLine("TEXT=[" + Box.Text + "]");
        _log.WriteLine("DONE");
        _log.Close();
        Close();
    }
}
'@

function Run-Probe([bool]$noLegacy, [string]$out) {
    $p = New-Object KeyMuxNoLegacyProbe($out, $noLegacy)
    $timer = New-Object System.Windows.Forms.Timer
    $timer.Interval = 400
    $script:step = 0
    $timer.Add_Tick({
        $script:step++
        if ($script:step -eq 1) { $p.Activate(); $p.Box.Focus() }
        elseif ($script:step -eq 2) { [KeyMuxNoLegacyProbe]::InjectVk(0x41, 0x1E) }
        elseif ($script:step -eq 5) { $timer.Stop(); $p.Stop(); [System.Windows.Forms.Application]::ExitThread() }
    })
    $timer.Start()
    [System.Windows.Forms.Application]::Run($p)
    Write-Output "--- noLegacy=$noLegacy ---"
    Get-Content $out
}

Run-Probe $false "$env:TEMP\keymux-nolegacy-false.log"
Run-Probe $true "$env:TEMP\keymux-nolegacy-true.log"
