# KeyMux probe: どの物理キーボードからキーが来たかを記録する(読み取り専用)
# 使い方: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probe-rawinput-keys.ps1 -Seconds 90
# 目的: 2 台のキーボードが入力層で区別できるか、同じ配列を共有しているかを実測する。
# キー内容はログに残すが、外部送信は一切しない。指定秒数で自動終了する。

param(
    [int]$Seconds = 90,
    [string]$OutFile = "$env:TEMP\keymux-rawkeys.log"
)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxRawKeyLog : Form
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUT
    {
        public RAWINPUTHEADER header;
        public RAWKEYBOARD keyboard;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, StringBuilder pData, ref uint pcbSize);

    const uint RID_INPUT = 0x10000003;
    const uint RIDI_DEVICENAME = 0x20000007;
    const uint RIDEV_INPUTSINK = 0x00000100;
    const int WM_INPUT = 0x00FF;

    StreamWriter _log;
    string _path;

    public KeyMuxRawKeyLog(string path)
    {
        _path = path;
        _log = new StreamWriter(path, false, Encoding.UTF8);
        _log.AutoFlush = true;
        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        Opacity = 0;
        Show();
        Hide();

        RAWINPUTDEVICE[] devs = new RAWINPUTDEVICE[1];
        devs[0].usUsagePage = 0x01;   // Generic Desktop
        devs[0].usUsage = 0x06;       // Keyboard
        devs[0].dwFlags = RIDEV_INPUTSINK;
        devs[0].hwndTarget = Handle;
        if (!RegisterRawInputDevices(devs, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE))))
            _log.WriteLine("ERROR: RegisterRawInputDevices failed: " + Marshal.GetLastWin32Error());
        else
            _log.WriteLine("READY " + DateTime.Now.ToString("HH:mm:ss"));
    }

    string DeviceName(IntPtr hDevice)
    {
        uint size = 0;
        GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, null, ref size);
        if (size == 0) return "(unknown)";
        StringBuilder sb = new StringBuilder((int)size + 1);
        if (GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, sb, ref size) > 0)
            return sb.ToString();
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
                        if (ri.header.dwType == 1) // RIM_TYPEKEYBOARD
                        {
                            string dev = DeviceName(ri.header.hDevice);
                            bool up = (ri.keyboard.Flags & 0x01) != 0;
                            _log.WriteLine(string.Format("{0:HH:mm:ss.fff} {1} vk=0x{2:X2} scan=0x{3:X2} {4}",
                                DateTime.Now, up ? "UP  " : "DOWN", ri.keyboard.VKey, ri.keyboard.MakeCode, dev));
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
        _log.WriteLine("DONE " + DateTime.Now.ToString("HH:mm:ss"));
        _log.Close();
        Close();
    }
}
'@

$log = New-Object KeyMuxRawKeyLog($OutFile)
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $Seconds * 1000
$timer.Add_Tick({ $timer.Stop(); $log.Stop(); [System.Windows.Forms.Application]::ExitThread() })
$timer.Start()
[System.Windows.Forms.Application]::Run($log)

Write-Output "log: $OutFile"
if (Test-Path $OutFile) { Get-Content $OutFile }
