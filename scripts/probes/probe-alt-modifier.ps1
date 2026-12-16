# KeyMux probe: use Alt as a device-specific modifier without swallowing Alt.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-alt-modifier.ps1
# ASCII only (PS5.1 reads UTF-8 as ANSI).

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxAltProbe : Form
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
    public struct KBDLLHOOKSTRUCT { public uint vkCode; public uint scanCode; public uint flags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, StringBuilder pData, ref uint pcbSize);
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);
    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    const int WH_KEYBOARD_LL = 13;
    const uint RID_INPUT = 0x10000003;
    const uint RIDI_DEVICENAME = 0x20000007;
    const uint RIDEV_INPUTSINK = 0x00000100;
    const int WM_INPUT = 0x00FF;
    const ushort VK_MENU = 0x12;
    const ushort VK_LMENU = 0xA4;
    const ushort VK_RMENU = 0xA5;
    const ushort VK_Q = 0x51;
    const ushort VK_VOLUME_DOWN = 0xAE;
    const long InjectTag = 0x4B4D0005;

    // Target keyboard (the e-YOOSO CK611, US).
    public static string TargetDevice = "vid_352d&pid_2380";

    static StreamWriter _log;
    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;
    static string _altDevice = "";
    public static int AltDowns;
    public static int Chords;

    public KeyMuxAltProbe(string path)
    {
        _log = new StreamWriter(path, false, Encoding.UTF8);
        _log.AutoFlush = true;
        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        Opacity = 0;
        Show(); Hide();

        RAWINPUTDEVICE[] devs = new RAWINPUTDEVICE[1];
        devs[0].usUsagePage = 0x01;
        devs[0].usUsage = 0x06;
        devs[0].dwFlags = RIDEV_INPUTSINK;
        devs[0].hwndTarget = Handle;
        bool ok = RegisterRawInputDevices(devs, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
        _log.WriteLine("RAWREG " + ok + " err=" + Marshal.GetLastWin32Error());

        _proc = HookProc;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        _log.WriteLine("HOOK " + _hook + " err=" + Marshal.GetLastWin32Error());
    }

    static string DeviceName(IntPtr h)
    {
        uint size = 0;
        GetRawInputDeviceInfo(h, RIDI_DEVICENAME, null, ref size);
        if (size == 0) return "(unknown)";
        StringBuilder sb = new StringBuilder((int)size + 1);
        if (GetRawInputDeviceInfo(h, RIDI_DEVICENAME, sb, ref size) > 0)
        {
            string s = sb.ToString().ToLowerInvariant();
            int i = s.IndexOf("vid_");
            if (i >= 0) return s.Substring(i, Math.Min(17, s.Length - i));
            return s;
        }
        return "(unknown)";
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            if (k.dwExtraInfo.ToInt64() == InjectTag)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            int msg = wParam.ToInt32();
            bool isDown = msg == 0x0100 || msg == 0x0104;

            if (k.vkCode == VK_MENU || k.vkCode == VK_LMENU || k.vkCode == VK_RMENU)
            {
                if (isDown) AltDowns++;
                _log.WriteLine(string.Format("ALT w={0} vk=0x{1:X2} scan=0x{2:X2} altDev={3} (pass through)",
                    msg, k.vkCode, k.scanCode, _altDevice));
                // Do NOT swallow Alt: Alt+Tab must keep working.
                return CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            if (k.vkCode == VK_Q && isDown && _altDevice == TargetDevice)
            {
                Chords++;
                _log.WriteLine("CHORD alt+q -> VOLUME_DOWN (swallow Q only)");
                InjectKey(VK_VOLUME_DOWN);
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    static void InjectKey(ushort vk)
    {
        INPUT[] a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wVk = vk; a[0].u.ki.wScan = 0; a[0].u.ki.dwFlags = 1; a[0].u.ki.dwExtraInfo = (IntPtr)InjectTag;
        a[1].type = 1; a[1].u.ki.wVk = vk; a[1].u.ki.wScan = 0; a[1].u.ki.dwFlags = 3; a[1].u.ki.dwExtraInfo = (IntPtr)InjectTag;
        uint n = SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
        _log.WriteLine("SENDINPUT n=" + n + " err=" + Marshal.GetLastWin32Error());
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
                            ushort vk = ri.keyboard.VKey;
                            bool down = ri.keyboard.Message == 0x100 || ri.keyboard.Message == 0x104;
                            if (vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU)
                            {
                                if (down) _altDevice = dev; else _altDevice = "";
                                _log.WriteLine(string.Format("RI  ALT vk=0x{0:X2} scan=0x{1:X2} down={2} dev={3}",
                                    vk, ri.keyboard.MakeCode, down, dev));
                            }
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        base.WndProc(ref m);
    }

    public void Stop()
    {
        UnhookWindowsHookEx(_hook);
        _log.WriteLine("DONE altDowns=" + AltDowns + " chords=" + Chords);
        _log.Close();
        Close();
    }
}
'@

$out = "$env:TEMP\keymux-alt-modifier.log"
$p = New-Object KeyMuxAltProbe($out)
Write-Output "Hold Alt on the e-YOOSO keyboard and press Q. Also try Alt+Tab. (30 seconds)"
[System.Windows.Forms.Application]::DoEvents()
[System.Media.SystemSounds]::Beep.Play()

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 1000
$script:elapsed = 0
$timer.Add_Tick({
    $script:elapsed++
    if ($script:elapsed -ge 30) {
        $timer.Stop()
        $p.Stop()
        [System.Windows.Forms.Application]::ExitThread()
    }
})
$timer.Start()
[System.Windows.Forms.Application]::Run($p)
Write-Output "---- log ----"
Get-Content $out -Encoding UTF8 | Select-Object -Last 40
