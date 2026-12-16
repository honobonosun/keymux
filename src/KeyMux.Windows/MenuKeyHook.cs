using System.Runtime.InteropServices;
using KeyMux.Core;

namespace KeyMux.Windows;

/// <summary>
/// メニューキー（VK_APPS）の扱いをまとめた LL キーボードフック。
///
/// 2 つの使い方がある:
/// - 単独で押したとき: 半角/全角キー（VK_KANJI）として扱う（実測 §7）。
/// - 押しながら別のキーを打ったとき: 音量 / 再生 / 矢印 に割り当てる（実測 §9）。
///   メニューキーは修飾キーではないので、押している間を覚えておいて自分で判定する。
///
/// 注入した入力には dwExtraInfo のマーカーを付けて、自分で再処理しないようにする。
/// </summary>
public sealed class MenuKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;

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

    /// <summary>メニューキーを押している間 true。</summary>
    private bool _menuDown;

    /// <summary>このメニュー押下でコードを出したか。出したなら離しても半角/全角は出さない。</summary>
    private bool _chordFired;

    /// <summary>調査用のログ。環境変数 KEYMUX_MENU_LOG にパスを入れたときだけ書く。</summary>
    private static readonly string? LogPath = Environment.GetEnvironmentVariable("KEYMUX_MENU_LOG");

    /// <summary>最後にメニューキーを見た時刻。直後のキーを記録するために使う。</summary>
    private static long _lastAppsTick;

    private static void Log(string line)
    {
        if (string.IsNullOrEmpty(LogPath))
            return;

        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {line}\n");
        }
        catch
        {
            // ログが書けなくても動作は止めない。
        }
    }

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

    /// <summary>フックが今設置されているか（ハンドルが生きているか）。</summary>
    public bool IsInstalled => _hook != IntPtr.Zero;

    /// <summary>
    /// フックを張り直す。Windows は LL フックを黙って外すことがあるので、
    /// 手動で外してから付け直す。有効でなければ何もしない。
    ///
    /// 外れていたかどうかは <c>UnhookWindowsHookEx</c> の戻り値で分かる。
    /// Windows が既に外したフックをもう一度外そうとすると FALSE が返るため、
    /// そのときは「黙って外れていた」と数える。
    /// </summary>
    public ReinstallResult Reinstall()
    {
        if (!_enabled)
            return new ReinstallResult(false, false, false);

        var hadHook = _hook != IntPtr.Zero;
        var silentlyRemoved = false;

        if (hadHook)
        {
            silentlyRemoved = !UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            _proc = null;
        }

        Install();
        return new ReinstallResult(hadHook, silentlyRemoved, _hook != IntPtr.Zero);
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (k.dwExtraInfo.ToInt64() == InjectTag)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            var msg = wParam.ToInt32();
            var isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            var isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;

            if (k.vkCode == VK_APPS)
            {
                _lastAppsTick = Environment.TickCount64;
                if (isDown)
                {
                    // 押しっぱなしのリピートでは状態を戻さない。
                    // 戻すと、コードを出した後にリピートが来て、離したときに半角/全角まで出てしまう。
                    if (!_menuDown)
                    {
                        _menuDown = true;
                        _chordFired = false;
                    }
                    Swallowed++;
                    Log($"APPS down scan=0x{k.scanCode:X2} flags=0x{k.flags:X}");
                }
                else if (isUp)
                {
                    // メニュー単独で押して離したときだけ半角/全角を出す。
                    // コードを出したなら出さない。
                    Log($"APPS up chordFired={_chordFired} menuDown={_menuDown}");
                    if (_menuDown && !_chordFired)
                    {
                        SendKanji();
                        Injected++;
                    }
                    _menuDown = false;
                    _chordFired = false;
                }

                // down も up も飲み込む。アプリに中途半端な keyup を渡さない。
                return (IntPtr)1;
            }

            // 調査用: メニューキーの直後に来たキーを全部記録する。
            // メニューキーが押しっぱなしにならずタップで来る場合、_menuDown はすぐ false になるので
            // ここで見ないと「Q が届いているのか」が分からない。
            if (_lastAppsTick != 0 && Environment.TickCount64 - _lastAppsTick < 500)
            {
                Log($"AFTER vk=0x{k.vkCode:X2} scan=0x{k.scanCode:X2} isDown={isDown} menuDown={_menuDown} dt={Environment.TickCount64 - _lastAppsTick}ms");
            }

            // 調査用: 全キーの down を記録する（Q がそもそも届いているかを見る）。
            if (isDown && !string.IsNullOrEmpty(LogPath))
            {
                Log($"KEY vk=0x{k.vkCode:X2} scan=0x{k.scanCode:X2} flags=0x{k.flags:X}");
            }

            if (_menuDown)
            {
                // メニューキーを押している間に他のキーが押されたら、この押下は
                // 「修飾キーとして使った」とみなす。離しても半角/全角は出さない。
                // コード表にないキー（A など）でも同じ。表にないキーは素通しする。
                if (isDown && !_chordFired)
                {
                    _chordFired = true;
                    Log($"OTHER vk=0x{k.vkCode:X2} scan=0x{k.scanCode:X2} (suppress kanji)");
                }

                if (MenuChordMap.TryGet((ushort)k.vkCode, out var chord))
                {
                    Log($"CHORD vk=0x{k.vkCode:X2} scan=0x{k.scanCode:X2} isDown={isDown} -> 0x{chord.Vk:X2}");
                    if (isDown)
                    {
                        Swallowed++;
                        SendChord(chord);
                        Injected++;
                    }

                    // コードのキーは飲み込む。文字がそのまま入らないようにする。
                    return (IntPtr)1;
                }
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

    /// <summary>メディア / 矢印キーを注入する。拡張キーは E0 付きで送る。</summary>
    private static void SendChord(MenuChordKey chord)
    {
        var flags = chord.Extended ? 0x0001u : 0u; // KEYEVENTF_EXTENDEDKEY

        var inputs = new INPUT[2];

        inputs[0].type = 1;
        inputs[0].u.ki.wVk = chord.Vk;
        inputs[0].u.ki.wScan = chord.Scan;
        inputs[0].u.ki.dwFlags = flags;
        inputs[0].u.ki.dwExtraInfo = (IntPtr)InjectTag;

        inputs[1].type = 1;
        inputs[1].u.ki.wVk = chord.Vk;
        inputs[1].u.ki.wScan = chord.Scan;
        inputs[1].u.ki.dwFlags = flags | 2u; // KEYEVENTF_KEYUP
        inputs[1].u.ki.dwExtraInfo = (IntPtr)InjectTag;

        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        _enabled = false;
        Uninstall();
    }
}

/// <summary>フックの張り直し結果。</summary>
/// <param name="HadHook">張り直す前にハンドルを持っていたか。</param>
/// <param name="SilentlyRemoved">Windows が既に外していたか（Unhook が FALSE を返した）。</param>
/// <param name="Installed">張り直した後に設置できているか。</param>
public sealed record ReinstallResult(bool HadHook, bool SilentlyRemoved, bool Installed);
