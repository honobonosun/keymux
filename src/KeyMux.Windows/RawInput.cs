using System.Runtime.InteropServices;
using System.Text;
using KeyMux.Core;

namespace KeyMux.Windows;

/// <summary>RawInput のキーボード 1 イベント。</summary>
public readonly record struct RawKeyboardEvent(
    string DeviceKey,
    ushort ScanCode,
    ushort VKey,
    bool IsKeyDown,
    bool IsExtended);

/// <summary>RawInput が見えているキーボード 1 台。</summary>
public sealed record RawKeyboardDevice(string DeviceKey, string DevicePath);

/// <summary>
/// RawInput（RIDEV_INPUTSINK）でキーボード入力を観測する。
/// どのデバイスから来たかを知るためだけに使う。飲み込みはしない。
/// </summary>
public sealed class RawInputSource : IDisposable
{
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIDI_DEVICENAME = 0x20000007;
    private const uint RIM_TYPEKEYBOARD = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWKEYBOARD
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUT
    {
        public RAWINPUTHEADER header;
        public RAWKEYBOARD keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST
    {
        public IntPtr hDevice;
        public uint dwType;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint uiCommand, StringBuilder? pData, ref uint pcbSize);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[]? pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);

    private readonly Dictionary<IntPtr, string> _deviceKeys = new();

    public event Action<RawKeyboardEvent>? KeyEvent;

    /// <summary>指定ウィンドウに RawInput を登録する。ウィンドウはメッセージループを持つこと。</summary>
    public void Attach(IntPtr hwnd)
    {
        var devs = new RAWINPUTDEVICE[1];
        devs[0].usUsagePage = 0x01;
        devs[0].usUsage = 0x06;
        devs[0].dwFlags = RIDEV_INPUTSINK;
        devs[0].hwndTarget = hwnd;

        if (!RegisterRawInputDevices(devs, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
            throw new InvalidOperationException(
                $"RawInput を登録できませんでした (Win32 error {Marshal.GetLastWin32Error()})。");
    }

    /// <summary>ウィンドウの WndProc から呼ぶ。WM_INPUT 以外は無視する。</summary>
    public void ProcessMessage(int msg, IntPtr lParam)
    {
        const int WM_INPUT = 0x00FF;
        if (msg != WM_INPUT)
            return;

        uint size = 0;
        GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref size, (uint)Marshal.SizeOf<RAWINPUTHEADER>());
        if (size == 0)
            return;

        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(lParam, RID_INPUT, buf, ref size, (uint)Marshal.SizeOf<RAWINPUTHEADER>()) != size)
                return;

            var ri = Marshal.PtrToStructure<RAWINPUT>(buf);
            if (ri.header.dwType != RIM_TYPEKEYBOARD)
                return;

            var deviceKey = ResolveDeviceKey(ri.header.hDevice);
            if (deviceKey is null)
                return;

            var isDown = ri.keyboard.Message == 0x0100 || ri.keyboard.Message == 0x0104;
            var isExtended = (ri.keyboard.Flags & 0x02) != 0;

            KeyEvent?.Invoke(new RawKeyboardEvent(
                deviceKey,
                ri.keyboard.MakeCode,
                ri.keyboard.VKey,
                isDown,
                isExtended));
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private string? ResolveDeviceKey(IntPtr hDevice)
    {
        if (_deviceKeys.TryGetValue(hDevice, out var cached))
            return cached;

        var key = DeviceKey.FromPath(GetDeviceName(hDevice));
        if (key is not null)
            _deviceKeys[hDevice] = key;

        return key;
    }

    private static string? GetDeviceName(IntPtr hDevice)
    {
        uint size = 0;
        GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, null, ref size);
        if (size == 0)
            return null;

        var sb = new StringBuilder((int)size + 1);
        return GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, sb, ref size) > 0 ? sb.ToString() : null;
    }

    /// <summary>現在見えているキーボードを機種キーで重複排除して返す。</summary>
    public static IReadOnlyList<RawKeyboardDevice> EnumerateKeyboards()
    {
        uint count = 0;
        var size = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        GetRawInputDeviceList(null, ref count, size);
        if (count == 0)
            return Array.Empty<RawKeyboardDevice>();

        var list = new RAWINPUTDEVICELIST[count];
        var got = GetRawInputDeviceList(list, ref count, size);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RawKeyboardDevice>();
        for (int i = 0; i < got; i++)
        {
            if (list[i].dwType != RIM_TYPEKEYBOARD)
                continue;

            var path = GetDeviceName(list[i].hDevice);
            var key = DeviceKey.FromPath(path);
            if (key is null || !seen.Add(key))
                continue;

            result.Add(new RawKeyboardDevice(key, path!));
        }

        return result;
    }

    public void Dispose()
    {
        KeyEvent = null;
    }
}
