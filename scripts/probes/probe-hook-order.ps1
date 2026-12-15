# KeyMux probe: LL キーボードフックと RawInput の到着順を測る(読み取り専用)
# 使い方: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probe-hook-order.ps1 -Seconds 40
# 目的: 低レベルフック(飲み込めるがデバイス不明)と RawInput(デバイスが分かるが飲み込めない)を
#       同じキー押下で相関できるかを確認する。フックは素通し(CallNextHookEx)のみ。

param(
    [int]$Seconds = 40,
    [string]$OutFile = "$env:TEMP\keymux-hookorder.log"
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxHookProbe : Form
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

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, StringBuilder pData, ref uint pcbSize);
    [DllImport("user32.dll")]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);

    const int WH_KEYBOARD_LL = 13;
    const uint RID_INPUT = 0x10000003;
    const uint RIDI_DEVICENAME = 0x20000007;
    const uint RIDEV_INPUTSINK = 0x00000100;
    const int WM_INPUT = 0x00FF;

    static StreamWriter _log;
    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;

    public KeyMuxHookProbe(string path)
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
        if (GetRawInputDeviceInfo(h, RIDI_DEVICENAME, sb, ref size) > 0) return sb.ToString();
        return "(unknown)";
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            _log.WriteLine(string.Format("{0:HH:mm:ss.fff} LL  w={1} vk=0x{2:X2} scan=0x{3:X2} flags=0x{4:X} time={5} extra=0x{6:X}",
                DateTime.Now, wParam.ToInt32(), k.vkCode, k.scanCode, k.flags, k.time, k.dwExtraInfo.ToInt64()));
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
                            string shortDev = dev;
                            int i = dev.IndexOf("VID_");
                            if (i >= 0) shortDev = dev.Substring(i, Math.Min(28, dev.Length - i));
                            _log.WriteLine(string.Format("{0:HH:mm:ss.fff} RI  vk=0x{1:X2} scan=0x{2:X2} flags=0x{3:X} msg=0x{4:X} dev={5}",
                                DateTime.Now, ri.keyboard.VKey, ri.keyboard.MakeCode, ri.keyboard.Flags, ri.keyboard.Message, shortDev));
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
        _log.WriteLine("DONE");
        _log.Close();
        Close();
    }
}
'@

$log = New-Object KeyMuxHookProbe($OutFile)
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $Seconds * 1000
$timer.Add_Tick({ $timer.Stop(); $log.Stop(); [System.Windows.Forms.Application]::ExitThread() })
$timer.Start()
[System.Windows.Forms.Application]::Run($log)

Write-Output "log: $OutFile"
if (Test-Path $OutFile) { Get-Content $OutFile | Select-Object -First 40 }
