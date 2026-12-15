# KeyMux probe: does WM_INPUT still arrive when the LL hook swallows the key?
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-rawinput-swallow.ps1
# ASCII only (PS5.1 reads UTF-8 as ANSI).

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxSwallowProbe : Form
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

    static StreamWriter _log;
    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;
    static bool _swallow;

    public KeyMuxSwallowProbe(string path, bool swallow)
    {
        _swallow = swallow;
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
        _log.WriteLine("RAWREG " + ok + " err=" + Marshal.GetLastWin32Error() + " swallow=" + swallow);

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
        if (GetRawInputDeviceInfo(h, RIDI_DEVICENAME, sb, ref size) > 0) return sb.ToString();
        return "(unknown)";
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            _log.WriteLine(string.Format("LL w={0} vk=0x{1:X2} scan=0x{2:X2} flags=0x{3:X} extra=0x{4:X}",
                wParam.ToInt32(), k.vkCode, k.scanCode, k.flags, k.dwExtraInfo.ToInt64()));
            if (_swallow && k.scanCode == 0x0D)
            {
                _log.WriteLine("SWALLOW scan=0x0D");
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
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

    public static void InjectScan(ushort scan)
    {
        INPUT[] a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wScan = scan; a[0].u.ki.dwFlags = 0x0008;
        a[1].type = 1; a[1].u.ki.wScan = scan; a[1].u.ki.dwFlags = 0x0008 | 0x0002;
        SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
    }

    public void Stop()
    {
        UnhookWindowsHookEx(_hook);
        _log.WriteLine("DONE");
        _log.Close();
        Close();
    }
}
'@

function Run-Probe([bool]$swallow, [string]$out) {
    $p = New-Object KeyMuxSwallowProbe($out, $swallow)
    $timer = New-Object System.Windows.Forms.Timer
    $timer.Interval = 500
    $script:step = 0
    $timer.Add_Tick({
        $script:step++
        if ($script:step -eq 2) {
            [KeyMuxSwallowProbe]::InjectScan(0x0D)
        } elseif ($script:step -eq 5) {
            $timer.Stop()
            $p.Stop()
            [System.Windows.Forms.Application]::ExitThread()
        }
    })
    $timer.Start()
    [System.Windows.Forms.Application]::Run($p)
    Write-Output "--- swallow=$swallow ---"
    Get-Content $out
}

Run-Probe $false "$env:TEMP\keymux-swallow-false.log"
Run-Probe $true "$env:TEMP\keymux-swallow-true.log"
