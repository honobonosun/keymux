using System.Runtime.InteropServices;

namespace KeyMux.Windows;

/// <summary>
/// メニューキー（VK_APPS）を半角/全角キー（VK_KANJI）として扱う LL キーボードフック。
/// 実測（docs/verification-2026-12-15.md §7）で通った経路をそのまま使う:
/// VK_APPS の down/up を飲み込み、down で VK_KANJI を SendInput する。
/// 注入した入力には dwExtraInfo のマーカーを付けて、自分で再処理しないようにする。
/// </summary>
public sealed class MenuKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;

    private const uint VK_APPS = 0x5D;
    private const uint VK_KANJI = 0x19;
    private const ushort KANJI_SCAN = 0x29;

    /// <summary>注入入力に付けるマーカー。フックが自分の注入を再処理しないための印。</summary>
    public const long InjectTag = 0x4B4D0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private IntPtr _hook;
    private LowLevelKeyboardProc? _proc;
    private bool _enabled;

    /// <summary>フックが実際に VK_APPS を飲み込んだ回数。</summary>
    public int Swallowed { get; private set; }

    /// <summary>VK_KANJI を注入した回数。</summary>
    public int Injected { get; private set; }

    /// <summary>
    /// 有効/無効を切り替える。US モードのときだけ有効にする。
    /// フックの設置はメッセージループを持つスレッド（トレイの UI スレッド）で行うこと。
    /// </summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;

            if (value)
                Install();
            else
                Uninstall();

            _enabled = value;
        }
    }

    private void Install()
    {
        if (_hook != IntPtr.Zero)
            return;

        _proc = HookProc;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            throw new InvalidOperationException(
                $"キーボードフックを設置できませんでした (Win32 error {Marshal.GetLastWin32Error()})。");
    }

    private void Uninstall()
    {
        if (_hook == IntPtr.Zero)
            return;

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _proc = null;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (k.vkCode == VK_APPS && k.dwExtraInfo.ToInt64() != InjectTag)
            {
                var msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    Swallowed++;
                    SendKanji();
                    Injected++;
                }
                // up も飲み込む。アプリに中途半端な keyup を渡さない。
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static void SendKanji()
    {
        var inputs = new INPUT[2];

        inputs[0].type = 1;
        inputs[0].u.ki.wVk = (ushort)VK_KANJI;
        inputs[0].u.ki.wScan = KANJI_SCAN;
        inputs[0].u.ki.dwFlags = 0;
        inputs[0].u.ki.dwExtraInfo = (IntPtr)InjectTag;

        inputs[1].type = 1;
        inputs[1].u.ki.wVk = (ushort)VK_KANJI;
        inputs[1].u.ki.wScan = KANJI_SCAN;
        inputs[1].u.ki.dwFlags = 2; // KEYEVENTF_KEYUP
        inputs[1].u.ki.dwExtraInfo = (IntPtr)InjectTag;

        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        _enabled = false;
        Uninstall();
    }
}
