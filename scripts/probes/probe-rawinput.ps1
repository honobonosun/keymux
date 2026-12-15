# KeyMux probe: RawInput のキーボードデバイスを列挙する(読み取り専用)
# 使い方: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probe-rawinput.ps1
# 目的: 複数キーボードが入力層で別デバイスとして区別できるかを確認する。

Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class KeyMuxRawProbe
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RAWINPUTDEVICELIST
    {
        public IntPtr hDevice;
        public uint dwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RID_DEVICE_INFO_KEYBOARD
    {
        public uint dwType;
        public uint dwKeyboardMode;
        public uint dwNumberOfFunctionKeys;
        public uint dwNumberOfIndicators;
        public uint dwNumberOfKeysTotal;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RID_DEVICE_INFO
    {
        public uint cbSize;
        public uint dwType;
        public RID_DEVICE_INFO_KEYBOARD keyboard;
    }

    [DllImport("user32.dll")]
    public static extern uint GetRawInputDeviceList(IntPtr pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    public static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, StringBuilder pData, ref uint pcbSize);

    [DllImport("user32.dll")]
    public static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, ref RID_DEVICE_INFO pData, ref uint pcbSize);

    public const uint RIM_TYPEKEYBOARD = 1;
    public const uint RIDI_DEVICENAME = 0x20000007;
    public const uint RIDI_DEVICEINFO = 0x2000000b;

    public static List<string> List()
    {
        List<string> outList = new List<string>();
        uint count = 0;
        uint size = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
        GetRawInputDeviceList(IntPtr.Zero, ref count, size);
        if (count == 0) return outList;

        RAWINPUTDEVICELIST[] list = new RAWINPUTDEVICELIST[count];
        uint got = GetRawInputDeviceList(list, ref count, size);

        for (int i = 0; i < got; i++)
        {
            if (list[i].dwType != RIM_TYPEKEYBOARD) continue;

            string name = "(unknown)";
            uint nameSize = 0;
            GetRawInputDeviceInfo(list[i].hDevice, RIDI_DEVICENAME, (StringBuilder)null, ref nameSize);
            if (nameSize > 0)
            {
                StringBuilder sb = new StringBuilder((int)nameSize + 1);
                if (GetRawInputDeviceInfo(list[i].hDevice, RIDI_DEVICENAME, sb, ref nameSize) > 0)
                    name = sb.ToString();
            }

            RID_DEVICE_INFO info = new RID_DEVICE_INFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(RID_DEVICE_INFO));
            uint infoSize = info.cbSize;
            string keys = "";
            if (GetRawInputDeviceInfo(list[i].hDevice, RIDI_DEVICEINFO, ref info, ref infoSize) > 0)
            {
                keys = string.Format("mode={0} fkeys={1} indicators={2} total={3}",
                    info.keyboard.dwKeyboardMode,
                    info.keyboard.dwNumberOfFunctionKeys,
                    info.keyboard.dwNumberOfIndicators,
                    info.keyboard.dwNumberOfKeysTotal);
            }

            outList.Add(string.Format("handle=0x{0:X}  {1}  [{2}]", list[i].hDevice.ToInt64(), name, keys));
        }
        return outList;
    }
}
'@

Write-Output "=== RawInput keyboard devices (GetRawInputDeviceList) ==="
$devs = [KeyMuxRawProbe]::List()
if ($devs.Count -eq 0) { Write-Output "  (none)" }
foreach ($d in $devs) { Write-Output ("  " + $d) }
Write-Output ""
Write-Output ("  count = " + $devs.Count)
