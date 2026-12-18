using System.Runtime.InteropServices;
using KeyMux.Core;

namespace KeyMux.Windows;

/// <summary>
/// US 配列のキーボードの打鍵を、JIS 配列の Windows 上で US 配列どおりの文字に直す。
///
/// 仕組み（実測に基づく）:
/// - LL キーボードフックは飲み込めるが、どのデバイスから来たかは分からない。
/// - RawInput はデバイスが分かるが、フックで飲み込んだ入力は届かない（§8.1）。
/// - フックが呼ばれた時点では、同じキーの WM_INPUT はまだ届いていない
///   （probe-hook-queue.ps1: keydown のフック時は PeekMessage で 0 件、
///   keyup のフック時には keydown の WM_INPUT が 1 件）。
/// - 半角/全角（scan 0x29, vk 0x19）は US の ` と同じスキャンで、Windows は
///   JIS 配列のとき両方に vk 0x19 を付ける。区別できるのはデバイスだけ。
/// - keydown だけ飲み込んで keyup を素通しすると、その keyup の WM_INPUT は届く
///   （probe-swallow-downonly.ps1）。
///
/// そこで、US と JIS で結果が違うキーは keydown を飲み込んで保留し、keyup を素通しして
/// 届く WM_INPUT でデバイスを確定してから「変換した文字」か「元のキー」かを注入する。
/// 保留は keydown の順に並べ、先頭から順に確定させる（打鍵の順序を崩さない）。
/// 「最後に打鍵したデバイス」で即断すると、キーボードを持ち替えた直後の 1 打鍵を
/// 必ず前のキーボードの割り当てで判断してしまうので、その近道は使わない。
/// </summary>
public sealed class RemapEngine : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;

    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const ushort VK_LSHIFT = 0xA0;
    private const ushort VK_RSHIFT = 0xA1;
    private const ushort VK_LMENU = 0xA4;
    private const ushort VK_RMENU = 0xA5;
    private const ushort SCAN_LSHIFT = 0x2A;
    private const ushort SCAN_RSHIFT = 0x36;
    private const ushort SCAN_LMENU = 0x38;

    /// <summary>保留したキーの WM_INPUT が来ないとき、元のキーとして送り直すまでの猶予。</summary>
    private const int PendingTimeoutMs = 250;

    /// <summary>タイマーの刻み。</summary>
    private const int TimerIntervalMs = 50;

    /// <summary>注入入力に付けるマーカー。フックが自分の注入を再処理しないための印。</summary>
    public const long InjectTag = 0x4B4D0002;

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

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    /// <summary>飲み込んで、デバイスが分かるのを待っているキー。</summary>
    private sealed class PendingKey
    {
        public ushort Vk;
        public ushort Scan;
        public bool ShiftHeld;
        public long Tick;
        public string? DeviceKey;
        // 半角/全角を追い越さないように待たせた通常キー。デバイス判定は不要。
        public bool? DeferredDown;
    }

    private readonly Dictionary<string, DeviceLayout> _assignments = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>keydown を飲み込んだ順に並べた保留キュー。</summary>
    private readonly List<PendingKey> _pending = new();

    private IntPtr _hook;
    private LowLevelKeyboardProc? _proc;
    private string? _lastDeviceKey;
    private bool _enabled;
    private System.Windows.Forms.Timer? _timer;

    /// <summary>物理 Alt を飲み込んでいる間 true。</summary>
    private bool _altDown;

    /// <summary>アプリに見せる Alt を注入済みか（Alt+Tab など、Alt を使うショートカットのとき）。</summary>
    private bool _altLive;

    /// <summary>Alt を注入するきっかけになったキー。このキーを離したら注入した Alt も離す。</summary>
    private ushort _altLiveKey;

    /// <summary>注入した Alt を下げた時刻。</summary>
    private long _altLiveTick;

    /// <summary>注入した Alt を下げたままにする上限。超えたら見張りが離す。</summary>
    private const int AltLiveMaxMs = 2000;

    /// <summary>Alt のコードで keydown を飲み込んだキー。keyup も飲み込むために覚えておく。</summary>
    private readonly HashSet<ushort> _altSwallowed = new();

    /// <summary>Alt を修飾キーとして扱うか（トレイのトグル）。</summary>
    public bool AltAsModifier { get; set; }

    /// <summary>飲み込んで変換した回数。</summary>
    public int Remapped { get; private set; }

    /// <summary>最後に打鍵が来たデバイス（RawInput 由来）。</summary>
    public string? LastDeviceKey => _lastDeviceKey;

    /// <summary>RawInput のイベントを取り込む。飲み込まない入力だけが来る。</summary>
    public void Observe(RawKeyboardEvent e)
    {
        if (e.IsKeyDown)
        {
            _lastDeviceKey = e.DeviceKey;
            return;
        }

        // keyup の WM_INPUT。このスキャンのキーのデバイスが分かったので確定する。
        for (int i = 0; i < _pending.Count; i++)
        {
            if (_pending[i].DeferredDown.HasValue || _pending[i].Scan != e.ScanCode || _pending[i].DeviceKey is not null)
                continue;

            _pending[i].DeviceKey = e.DeviceKey;
            break;
        }

        Flush();
    }

    /// <summary>割り当てを差し替える。</summary>
    public void SetAssignments(IEnumerable<DeviceAssignment> assignments)
    {
        _assignments.Clear();
        foreach (var a in assignments)
            _assignments[a.DeviceKey] = a.Layout;
    }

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

        _timer = new System.Windows.Forms.Timer { Interval = TimerIntervalMs };
        _timer.Tick += (_, _) =>
        {
            Flush();
            CheckAltState();
        };
        _timer.Start();
    }

    private void Uninstall()
    {
        if (_hook == IntPtr.Zero)
            return;

        _timer?.Stop();
        _timer?.Dispose();
        _timer = null;

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _proc = null;
        _pending.Clear();
        _altDown = false;
        _altLive = false;
        _altLiveKey = 0;
        _altSwallowed.Clear();
    }

    private static bool IsDown(ushort vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static bool IsAltVk(ushort vk) => vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU;

    private DeviceLayout LayoutFor(string deviceKey)
    {
        return _assignments.TryGetValue(deviceKey, out var layout) ? layout : DeviceLayout.Jis;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var tag = k.dwExtraInfo.ToInt64();

            // 自分（RemapEngine）とメニューキーフックの注入は触らない。
            // メニューキーの注入は VK_KANJI / scan 0x29 で来るので、US の ` と取り違えない。
            if (tag == InjectTag || tag == MenuKeyHook.InjectTag)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            var msg = wParam.ToInt32();
            var isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            var scan = (ushort)k.scanCode;

            // Alt を修飾キーとして使う。
            // Alt は飲み込む。素通しすると、注入した矢印に Alt が付いたまま
            // （Alt+矢印）アプリに届き、IME の候補選択などに使えないため。
            // 飲み込むと RawInput で Alt のデバイスが分からなくなるので、
            // 直前に打鍵したデバイス（_lastDeviceKey）が US 割り当てのときだけ修飾キーにする。
            if (AltAsModifier && IsAltVk((ushort)k.vkCode))
            {
                if (isDown)
                {
                    // 押しっぱなしのリピートは飲み込むだけ。
                    // ここで「コード表にないキー」の枝に落とすと、Alt を注入しつつ
                    // リピートも素通ししてしまい、down が 2 回・up が 1 回になって
                    // アプリ側で Alt が押しっぱなしになる。
                    if (_altDown)
                        return (IntPtr)1;

                    if (_lastDeviceKey is not null
                        && LayoutFor(_lastDeviceKey) == DeviceLayout.Us)
                    {
                        _altDown = true;
                        _altLive = false;
                        return (IntPtr)1;
                    }
                }
                else if (_altDown)
                {
                    // アプリに見せる Alt を注入していたら、こちらも離す。
                    if (_altLive)
                    {
                        InjectKey(VK_LMENU, SCAN_LMENU, down: false);
                        _altLive = false;
                        _altLiveKey = 0;
                    }

                    _altDown = false;
                    return (IntPtr)1;
                }
            }

            if (_altDown)
            {
                if (isDown && MenuChordMap.TryGetForAlt((ushort)k.vkCode, out var altChord))
                {
                    // 注入した Alt が残っていたら、コードを出す前に離す。
                    // 押しっぱなしからの回復も兼ねる。
                    if (_altLive)
                    {
                        InjectKey(VK_LMENU, SCAN_LMENU, down: false);
                        _altLive = false;
                        _altLiveKey = 0;
                    }

                    Remapped++;
                    _altSwallowed.Add((ushort)k.vkCode);
                    InjectChord(altChord);
                    return (IntPtr)1;
                }

                if (isDown)
                {
                    // 別のキーが押されたら、前のキーの Alt 注入は終わり。
                    // 押鍵で閉じないと同じスキャンコードで VK だけが違うキーの
                    // 打ち間違い（半角/全角など）で解放漏れになる。
                    if (_altLive)
                    {
                        InjectKey(VK_LMENU, SCAN_LMENU, down: false);
                        _altLive = false;
                        _altLiveKey = 0;
                    }

                    // コード表にないキー（Tab など）は Alt のショートカットとして通す。
                    // ここで初めて Alt を注入し、Alt+Tab や Alt+F4 を残す。
                    // このキーは記号変換にも掛けない（そのままアプリへ渡す）。
                    InjectKey(VK_LMENU, SCAN_LMENU, down: true);
                    _altLive = true;
                    _altLiveKey = (ushort)k.vkCode;
                    _altLiveTick = Environment.TickCount64;
                    return CallNextHookEx(_hook, nCode, wParam, lParam);
                }
            }

            // 注入した Alt は、きっかけのキーを離したら必ず離す。
            // 物理 Alt の up が来ない経路（Fn 層に飲まれるなど）では、注入した Alt が
            // 下がったまま残り、以後の入力が全部 Alt 付きになってしまう。
            // up の VK がきっかけのキーと違うことがあります（同じスキャンコードで
            // VK だけが違うキーの打ち間違い、押鍵と release の VK の食い違いなど）。
            // 一致判定だとその up で閉じず、見張りの 2 秒間 Alt が stuck します。
            // どちらの VK の up でも閉じる（別のキーの押鍵を挟んだ場合は
            // 上の押鍵側の解除で閉じ済み）。
            if (!isDown && _altLive)
            {
                // 物理 Alt がまだ押されていて、この up が Alt 系でなければ
                //「ショートカット中の別のキーの up」。注入 Alt は残す（Alt+Tab 等の chord 中）。
                // 物理 Alt の up 自体は上の Alt 系枝で処理済みなので、ここには来ない。
                if (IsDown(VK_MENU) && !IsAltVk((ushort)k.vkCode))
                    return CallNextHookEx(_hook, nCode, wParam, lParam);

                InjectKey(VK_LMENU, SCAN_LMENU, down: false);
                _altLive = false;
                _altLiveKey = 0;
                _altDown = false;
                return CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            // 物理 Alt を離したら、押鍵で閉じそこねた注入 Alt（_altLiveKey）も離す。
            // 物理 Alt の up は飲み込むので、RawInput では見えない。ここで離さないと
            // 別のキーの Alt 注入として残って、次の打鍵が Alt 付きになる。
            if (!isDown && IsAltVk((ushort)k.vkCode) && _altLiveKey != 0)
            {
                InjectKey(VK_LMENU, SCAN_LMENU, down: false);
                _altLive = false;
                _altLiveKey = 0;
                _altDown = false;
                return CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            // 飲み込んだコードのキーの up も飲み込む。
            // アプリに keydown なしの keyup だけを渡さない。
            if (!isDown && _altSwallowed.Remove((ushort)k.vkCode))
                return (IntPtr)1;

            // 押下をまだ送っていないキーは解放も同じ順に送る。
            // 先に Flush された場合は通常の物理解放がそのまま届く。
            if (!isDown && _pending.Count > 0 &&
                _pending.Exists(p => p.DeferredDown == true && p.Scan == scan && p.Vk == k.vkCode))
            {
                _pending.Add(new PendingKey { Vk = (ushort)k.vkCode, Scan = scan, DeferredDown = false });
                return (IntPtr)1;
            }

            if (isDown)
            {
                // Ctrl / Alt / Win と同時押しはショートカット。触らない。
                if (IsDown(VK_CONTROL) || IsDown(VK_MENU) || IsDown(VK_LWIN) || IsDown(VK_RWIN))
                    return CallNextHookEx(_hook, nCode, wParam, lParam);

                var shiftHeld = IsDown(VK_SHIFT);

                // 通常キーも半角/全角の判定待ちの間だけ入力順を守る。
                if (UsJisMap.Map(scan, shiftHeld) is null)
                {
                    if (_pending.Count > 0 && (k.flags & 1) == 0 &&
                        k.vkCode is (>= 0x30 and <= 0x39) or (>= 0x41 and <= 0x5A)
                            or (>= 0xBA and <= 0xC0) or (>= 0xDB and <= 0xDF) or 0xE2 or 0x20 or 0x08 or 0x0D &&
                        _pending.Exists(p => p.Scan == 0x29 || p.DeferredDown.HasValue))
                    {
                        _pending.Add(new PendingKey { Vk = (ushort)k.vkCode, Scan = scan,
                            ShiftHeld = shiftHeld, DeferredDown = true });
                        return (IntPtr)1;
                    }
                    return CallNextHookEx(_hook, nCode, wParam, lParam);
                }

                // 押しっぱなしのリピート。最初の 1 回だけ処理する。
                if (_pending.Exists(p => !p.DeferredDown.HasValue && p.Scan == scan))
                    return (IntPtr)1;

                // 飲み込んで保留する。keyup は素通しするので、その WM_INPUT でデバイスが分かる。
                _pending.Add(new PendingKey
                {
                    Vk = (ushort)k.vkCode,
                    Scan = scan,
                    ShiftHeld = shiftHeld,
                    Tick = Environment.TickCount64,
                });
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>
    /// 注入した Alt が下がったままになっていないか見張る。
    /// 物理 Alt の up が Fn 層などに飲まれて届かないと、アプリ側で Alt が押しっぱなしになる。
    /// 上限を超えたら強制的に離し、状態も戻す。
    /// </summary>
    private void CheckAltState()
    {
        if (!_altLive)
            return;

        if (Environment.TickCount64 - _altLiveTick < AltLiveMaxMs)
            return;

        InjectKey(VK_LMENU, SCAN_LMENU, down: false);
        _altLive = false;
        _altLiveKey = 0;
        _altDown = false;
    }

    /// <summary>
    /// 先頭から順に確定させる。デバイスが分かったものだけ処理し、分からないものが出てきたら
    /// そこで止める。一定時間 WM_INPUT が来ないものは、元のキーとして送り直す。
    /// </summary>
    private void Flush()
    {
        var now = Environment.TickCount64;

        while (_pending.Count > 0)
        {
            var p = _pending[0];

            if (p.DeferredDown is bool down)
            {
                _pending.RemoveAt(0);
                if (down)
                    Inject(new RemapPlan(p.Vk, p.Scan, ShiftAdjust.None), p.ShiftHeld, downOnly: true);
                else
                    InjectKey(p.Vk, p.Scan, down: false);
                continue;
            }

            if (p.DeviceKey is null)
            {
                if (now - p.Tick < PendingTimeoutMs)
                    return;

                _pending.RemoveAt(0);
                InjectRaw(p.Vk, p.Scan);
                continue;
            }

            _pending.RemoveAt(0);
            Resolve(p);
        }
    }

    /// <summary>デバイスが分かったので、変換するか元のまま送り直すかを決める。</summary>
    private void Resolve(PendingKey p)
    {
        if (LayoutFor(p.DeviceKey!) == DeviceLayout.Us)
        {
            var plan = UsJisMap.Map(p.Scan, p.ShiftHeld);
            if (plan is not null)
            {
                Remapped++;
                Inject(plan.Value, p.ShiftHeld);
                return;
            }
        }

        // US でない、または変換不要。飲み込んだ分を元のキーとして送り直す。
        InjectRaw(p.Vk, p.Scan);
    }

    private static void InjectRaw(ushort vk, ushort scan)
    {
        var inputs = new INPUT[2];
        inputs[0] = Key(vk, scan, down: true);
        inputs[1] = Key(vk, scan, down: false);
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>1 キーの down / up を注入する（Alt をアプリに見せるときに使う）。</summary>
    private static void InjectKey(ushort vk, ushort scan, bool down)
    {
        var inputs = new INPUT[1];
        inputs[0] = Key(vk, scan, down);
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Alt のコードで出したメディア / 矢印キーを注入する。</summary>
    private static void InjectChord(MenuChordKey chord)
    {
        var flags = chord.Extended ? 0x0001u : 0u; // KEYEVENTF_EXTENDEDKEY

        var inputs = new INPUT[2];
        inputs[0] = Key(chord.Vk, chord.Scan, down: true, flags);
        inputs[1] = Key(chord.Vk, chord.Scan, down: false, flags);
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// 変換した文字を注入する。シフトは「注入する時点の状態」を見て合わせる。
    /// キーを離した時点で注入するので、押した時点のシフト状態とは変わっていることがある。
    /// </summary>
    private static void Inject(RemapPlan plan, bool shiftHeldAtKeyDown, bool downOnly = false)
    {
        var wantShift = plan.Shift switch
        {
            ShiftAdjust.Press => true,
            ShiftAdjust.Release => false,
            _ => shiftHeldAtKeyDown,
        };

        var shiftDown = IsDown(VK_SHIFT);
        var shiftVk = IsDown(VK_RSHIFT) ? VK_RSHIFT : VK_LSHIFT;
        var shiftScan = shiftVk == VK_RSHIFT ? SCAN_RSHIFT : SCAN_LSHIFT;

        var inputs = new List<INPUT>(4);

        if (wantShift && !shiftDown)
            inputs.Add(Key(shiftVk, shiftScan, down: true));

        if (!wantShift && shiftDown)
            inputs.Add(Key(shiftVk, shiftScan, down: false));

        inputs.Add(Key(plan.Vk, plan.Scan, down: true));
        if (!downOnly)
            inputs.Add(Key(plan.Vk, plan.Scan, down: false));

        if (wantShift && !shiftDown)
            inputs.Add(Key(shiftVk, shiftScan, down: false));

        if (!wantShift && shiftDown)
            inputs.Add(Key(shiftVk, shiftScan, down: true));

        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort vk, ushort scan, bool down, uint flags = 0u)
    {
        var input = new INPUT();
        input.type = 1;
        input.u.ki.wVk = vk;
        input.u.ki.wScan = scan;
        input.u.ki.dwFlags = flags | (down ? 0u : 2u); // KEYEVENTF_KEYUP
        input.u.ki.dwExtraInfo = (IntPtr)InjectTag;
        return input;
    }

    public void Dispose()
    {
        _enabled = false;
        Uninstall();
    }
}
