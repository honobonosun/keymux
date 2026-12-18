using System.Runtime.InteropServices;
using KeyMux.Core;
using KeyMux.Windows;

namespace KeyMux.Windows.Tests;

/// <summary>
/// 実機のフック経路を自分で確かめる自己テスト。
/// RemapEngine に「US キーボードの打鍵」を教え込み、JIS 配列のままの Windows 上で
/// 記号キーを注入して、US 配列どおりの文字になるかを見る。
/// 実行中は他のキー入力に影響するので、トレイは止めてから走らせること。
/// </summary>
static class Program
{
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

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    private const string UsDevice = "vid_352d&pid_2380";
    private const string JisDevice = "vid_046d&pid_c534";

    private static RawKeyboardEvent KeyUp(string device, ushort scan, ushort vk)
        => new(device, scan, vk, IsKeyDown: false, IsExtended: false);

    /// <summary>既定の出力デバイスの音量（0..1）を読む。コード割り当ての確認用。</summary>
    private static class Volume
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out uint pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
        }

        public static float Get()
        {
            var vol = Open();
            vol.GetMasterVolumeLevelScalar(out var level);
            return level;
        }

        public static void Set(float level)
        {
            var vol = Open();
            var ctx = Guid.Empty;
            vol.SetMasterVolumeLevelScalar(level, ref ctx);
        }

        private static IAudioEndpointVolume Open()
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            enumerator.GetDefaultAudioEndpoint(0, 0, out var device);
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, 23, IntPtr.Zero, out var obj);
            return (IAudioEndpointVolume)obj;
        }
    }

    private static int _passed;
    private static int _failed;

    [STAThread]
    static int Main()
    {
        ApplicationConfiguration.Initialize();

        using var form = new Form
        {
            Text = "KeyMux 自己テスト",
            Width = 480,
            Height = 160,
            TopMost = true,
            StartPosition = FormStartPosition.CenterScreen,
        };

        var box = new KeyLogBox
        {
            Multiline = true,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 14),
        };
        form.Controls.Add(box);

        // 実際にアプリへ届いたキーと修飾キーを記録する（Alt が付いていないかを見る）。
        var received = box.Received;

        using var engine = new RemapEngine();
        engine.SetAssignments(new[]
        {
            new DeviceAssignment(UsDevice, DeviceLayout.Us),
            new DeviceAssignment("vid_046d&pid_c534", DeviceLayout.Jis),
        });

        // RawInput が「US キーボードの打鍵」を観測した状態を作る。
        engine.Observe(new RawKeyboardEvent(UsDevice, 0x1E, 0x41, IsKeyDown: true, IsExtended: false));
        engine.Enabled = true;

        form.Shown += (_, _) =>
        {
            ForceForeground(form);
            box.Focus();
            Application.DoEvents();

            Console.WriteLine($"focused={box.Focused} fg={GetForegroundWindow() == form.Handle}");

            // US の '=' (scan 0x0D) を、JIS 配列の Windows に注入する。
            // 変換が効けば '=' になり、効かなければ '^' のまま。
            // 判定は keyup の WM_INPUT で確定するので、keyup の観測を渡す。
            box.Text = "";
            InjectVk(0xDE, 0x0D);
            engine.Observe(KeyUp(UsDevice, 0x0D, 0xDE));
            Pump(300);
            Check(box.Text, "=", "US '=' becomes '=' (not '^')");

            // US の ']' (scan 0x1B) → JIS では '[' になるはずのもの。
            box.Text = "";
            InjectVk(0xDB, 0x1B);
            engine.Observe(KeyUp(UsDevice, 0x1B, 0xDB));
            Pump(300);
            Check(box.Text, "]", "US ']' becomes ']' (not '[')");

            // US の '[' (scan 0x1A) → JIS では '@' になるはずのもの。
            box.Text = "";
            InjectVk(0xC0, 0x1A);
            engine.Observe(KeyUp(UsDevice, 0x1A, 0xC0));
            Pump(300);
            Check(box.Text, "[", "US '[' becomes '[' (not '@')");

            // US の '\' (scan 0x2B) → JIS では ']' になるはずのもの。
            box.Text = "";
            InjectVk(0xDD, 0x2B);
            engine.Observe(KeyUp(UsDevice, 0x2B, 0xDD));
            Pump(300);
            Check(box.Text, "\\", "US '\\' becomes '\\'");

            // JIS キーボードの半角/全角 (scan 0x29) は、US の ` と同じスキャン。
            // JIS の割り当てなら元のキーのまま（` にならない）。
            box.Text = "";
            InjectVk(0x19, 0x29);
            engine.Observe(KeyUp(JisDevice, 0x29, 0x19));
            Pump(300);
            Check(box.Text, "", "JIS kanji key stays kanji (not '`')");

            // 半角/全角の解放通知より先に K の押下・解放と A の押下が届く。
            received.Clear();
            InjectDown(0x19, 0x29);
            InjectVk(0x4B, 0x25);
            InjectDown(0x41, 0x1E);
            Pump(20);
            Check(received.Count == 0, true, "letters wait for kanji device resolution");
            InjectUp(0x19, 0x29);
            engine.Observe(KeyUp(JisDevice, 0x29, 0x19));
            Pump(50);
            InjectUp(0x41, 0x1E);
            Pump(50);
            Check(string.Join(",", received.Select(r => r.Split('|')[0])
                .Where(v => v is "0x4B" or "0x41")), "0x4B,0x41", "deferred K and A arrive once in order");

            // メニューキーフックが注入する VK_KANJI（タグ 0x4B4D0001）は、
            // 最後のデバイスが US でも ` に化けない（再処理しない）。
            box.Text = "";
            InjectVkTagged(0x19, 0x29, 0x4B4D0001);
            Pump(300);
            Check(box.Text, "", "menu-key injection is not remapped to '`'");

            // US キーボードの Fn+Esc（scan 0x29、VK_OEM_3）は ` になるはず。
            box.Text = "";
            received.Clear();
            InjectVk(0xC0, 0x29);
            engine.Observe(KeyUp(UsDevice, 0x29, 0xC0));
            Pump(300);
            Check(box.Text, "`", "US scan 0x29 becomes '`'");
            Check(received.All(r => !r.Contains("alt=True")) && (Control.ModifierKeys & Keys.Alt) == 0,
                true, "US grave has no Alt during or after remapping");

            // 半角/全角（JIS、scan 0x29）を打った直後の US 側の `。
            // 実機（e元素 Fn+Esc）で ` が出ない報告の再現。半角/全角の keyup の
            // WM_INPUT が ` の判定より後に来ると、` が JIS 扱いで素通しになり、
            // 素の ` は JIS 配列で半角/全角に化けて何も出ない。
            box.Text = "";
            InjectVk(0x19, 0x29);                    // 半角/全角 down（JIS）
            engine.Observe(new RawKeyboardEvent(JisDevice, 0x29, 0x19, IsKeyDown: true, IsExtended: false));
            InjectVk(0xC0, 0x29);                    // ` down（US）
            engine.Observe(new RawKeyboardEvent(UsDevice, 0x29, 0xC0, IsKeyDown: true, IsExtended: false));
            engine.Observe(KeyUp(UsDevice, 0x29, 0xC0)); // ` up（WM_INPUT 先到り）
            engine.Observe(KeyUp(JisDevice, 0x29, 0x19)); // 半角/全角 up（WM_INPUT 後 arrival）
            Pump(300);
            Check(box.Text, "`", "US '`' after JIS kanji key stays '`' (no cross-device mix-up)");

            Console.WriteLine($"remapped={engine.Remapped} last={engine.LastDeviceKey}");

            // フックの張り直し。外れていなければ Unhook は成功する（SilentlyRemoved=false）。
            using var reinstallHook = new MenuKeyHook { Enabled = true };
            var first = reinstallHook.Reinstall();
            Check(first.HadHook, true, "reinstall sees the installed hook");
            Check(first.SilentlyRemoved, false, "healthy hook is not reported as silently removed");
            Check(first.Installed, true, "reinstall installs the hook again");
            Check(reinstallHook.IsInstalled, true, "hook is installed after reinstall");
            reinstallHook.Enabled = false;
            var off = reinstallHook.Reinstall();
            Check(off.Installed, false, "reinstall does nothing when disabled");

            // メニューキーのコード割り当て。menu+q で音量が下がる。
            // メニューキーは修飾キーではないので、押している間をフックが覚えている。
            using var menuHook = new MenuKeyHook { Enabled = true };
            // テストの前に音量を戻す（0 のままだと下がりようがない）。
            Volume.Set(0.5f);
            var volBefore = Volume.Get();
            InjectDown(0x5D, 0x5D);
            Pump(80);
            InjectDown(0x51, 0x10);
            InjectUp(0x51, 0x10);
            Pump(80);
            InjectUp(0x5D, 0x5D);
            Pump(400);
            var volAfter = Volume.Get();
            Console.WriteLine($"volume {volBefore:F3} -> {volAfter:F3} swallowed={menuHook.Swallowed} injected={menuHook.Injected}");
            Check(volAfter < volBefore, true, "menu+q lowers the volume");

            // メニュー単独なら半角/全角。文字は入らない。
            box.Text = "";
            InjectDown(0x5D, 0x5D);
            Pump(80);
            InjectUp(0x5D, 0x5D);
            Pump(300);
            Check(box.Text, "", "menu alone inserts no text");

            // メニュー + コード表にないキー（A）は、修飾キーとして使ったとみなす。
            // 半角/全角は注入しない（IME の状態を変えない）。
            var injectedBefore = menuHook.Injected;
            InjectDown(0x5D, 0x5D);
            Pump(80);
            InjectDown(0x41, 0x1E);
            InjectUp(0x41, 0x1E);
            Pump(80);
            InjectUp(0x5D, 0x5D);
            Pump(300);
            Check(menuHook.Injected == injectedBefore, true, "menu+A does not send kanji");

            // Alt を修飾キーにする。Alt は飲み込む（注入する矢印に Alt を付けないため）。
            // 直前に打鍵したデバイスが US 割り当てのときだけ修飾キーとして扱う。
            engine.AltAsModifier = true;
            Volume.Set(0.5f);
            var altVolBefore = Volume.Get();
            // 直前に US キーボードで打鍵した状態を作る（Alt は飲み込むので RawInput で見えない）。
            engine.Observe(new RawKeyboardEvent(UsDevice, 0x1E, 0x41, IsKeyDown: true, IsExtended: false));
            InjectDown(0xA4, 0x38);
            Pump(80);
            InjectDown(0x51, 0x10);
            InjectUp(0x51, 0x10);
            Pump(80);
            InjectUp(0xA4, 0x38);
            Pump(400);
            var altVolAfter = Volume.Get();
            Console.WriteLine($"alt volume {altVolBefore:F3} -> {altVolAfter:F3}");
            Check(altVolAfter < altVolBefore, true, "alt+q lowers the volume");

            // Alt+J は素の左矢印。Alt が付いたまま（Alt+左）にならないことを、
            // 実際にアプリへ届いたキーと修飾キーで確かめる。
            box.Focus();
            Pump(50);
            received.Clear();
            engine.Observe(new RawKeyboardEvent(UsDevice, 0x1E, 0x41, IsKeyDown: true, IsExtended: false));
            InjectDown(0xA4, 0x38);
            Pump(80);
            InjectDown(0x4A, 0x24);
            InjectUp(0x4A, 0x24);
            Pump(80);
            InjectUp(0xA4, 0x38);
            Pump(300);
            Console.WriteLine($"received after alt+j: [{string.Join(", ", received)}]");
            // IME が有効だと矢印は VK_PROCESSKEY (0xE5) として届く。大事なのは Alt が付かないこと。
            Check(received.Count > 0 && received.All(r => r.Contains("alt=False")), true,
                "alt+j arrives without the Alt modifier");

            // Alt+Tab はコードにしない（Windows のショートカットを残す）。
            // コード表にないキーは Alt を注入して素通しする。
            var altRemappedBefore = engine.Remapped;
            received.Clear();
            InjectDown(0xA4, 0x38);
            Pump(80);
            InjectDown(0x09, 0x0F);
            InjectUp(0x09, 0x0F);
            Pump(80);
            InjectUp(0xA4, 0x38);
            Pump(300);
            Console.WriteLine($"received after alt+Tab: [{string.Join(", ", received)}]");
            Check(engine.Remapped == altRemappedBefore, true, "alt+Tab is not remapped");
            // Tab は Alt 付き（WM_SYSKEYDOWN）でアプリへ届く。Alt を注入して通している証拠。
            // IME が有効だと VK は VK_PROCESSKEY (0xE5) になるので、メッセージと Alt で見る。
            Check(received.Any(r => r.Contains("alt=True") && r.Contains("msg=0x104")), true,
                "alt+Tab reaches the app with Alt");

            // Alt を押しっぱなしにしても、リピートで Alt を二重に注入しない。
            // 注入した Alt は、きっかけのキー（Tab）を離した時点で必ず離れる。
            // 物理 Alt の up が来ない（Fn 層に飲まれる）経路でも押しっぱなしにしないための保険。
            received.Clear();
            engine.Observe(new RawKeyboardEvent(UsDevice, 0x1E, 0x41, IsKeyDown: true, IsExtended: false));
            InjectDown(0xA4, 0x38);
            Pump(60);
            InjectDown(0xA4, 0x38); // リピート
            Pump(60);
            InjectDown(0xA4, 0x38); // リピート
            Pump(60);
            InjectDown(0x09, 0x0F);
            InjectUp(0x09, 0x0F);   // きっかけのキーを離す（物理 Alt の up は来ない）
            Pump(200);
            // その後の打鍵は Alt なしで届くこと。Tab は chord 中のため Alt 付きが正常。
            // A 単独に Alt が付いていたら（alt=True, msg=0x100）stuck の証拠。
            received.Clear();
            InjectDown(0x41, 0x1E);
            InjectUp(0x41, 0x1E);
            Pump(200);
            Console.WriteLine($"received after alt repeat + tab up: [{string.Join(", ", received)}]");
            Check(received.TrueForAll(r => !r.Contains("alt=True") || r.Contains("msg=0x104")), true,
                "alt is not stuck after repeat + key up without physical Alt up");
            InjectUp(0xA4, 0x38);
            Pump(200);

            // 物理 Alt の up が来ない（Fn 層に飲まれる）経路の再現。
            // Tab で Alt 注入 → 物理 Alt の up も Tab の up も送らない。
            // その代わり VK_OEM_3（` / 半角/全角）の押鍵→up が来る。
            // 修正後はVK の違う押鍵で注入 Alt を一旦閉じ、 chord 中（物理 Alt down 中）の
            // 別のキーの up では閉じない。物理 Alt up 後の A は alt=False で届く。
            received.Clear();
            engine.Observe(new RawKeyboardEvent(UsDevice, 0x1E, 0x41, IsKeyDown: true, IsExtended: false));
            InjectDown(0xA4, 0x38);
            Pump(60);
            InjectDown(0x09, 0x0F); // Tab で Alt 注入（VK_TAB = 0x09）
            Pump(60);
            InjectDown(0xC0, 0x29); // VK の違うキーの押鍵。ここで注入 Alt を一旦閉じる。
            Pump(60);
            InjectUp(0xC0, 0x29);   // chord 中の別キー up では閉じない（閉じ済み）
            Pump(100);
            InjectDown(0x41, 0x1E); // 物理 Alt down 中のため Alt 付き chord（0x104）が正常
            InjectUp(0x41, 0x1E);
            Pump(100);
            InjectUp(0xA4, 0x38);   // 物理 Alt の up
            Pump(100);
            // chord 中の Alt 付き行（Tab 系）を流してから、最後の A を見る。
            // A 単独の打鍵に alt=True（msg=0x100）が付いていたら stuck の証拠。
            InjectDown(0x41, 0x1E);
            InjectUp(0x41, 0x1E);
            Pump(200);
            Console.WriteLine($"received after alt release: [{string.Join(", ", received)}]");
            Check(received.TrueForAll(r => !r.Contains("alt=True") || r.Contains("msg=0x104")), true,
                "alt is released after the physical Alt up arrives");

            StartupTests.Run((actual, expected, name) => Check(actual, expected, name));

            form.Close();
        };

        Application.Run(form);

        Console.WriteLine();
        Console.WriteLine($"passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void Pump(int ms)
    {
        var until = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < until)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static void ForceForeground(Form form)
    {
        var fg = GetForegroundWindow();
        var fgThread = GetWindowThreadProcessId(fg, out _);
        var me = GetCurrentThreadId();
        AttachThreadInput(me, fgThread, true);
        BringWindowToTop(form.Handle);
        SetForegroundWindow(form.Handle);
        AttachThreadInput(me, fgThread, false);
        form.Activate();
    }

    private static void Check(string actual, string expected, string name)
    {
        if (actual == expected)
        {
            _passed++;
            Console.WriteLine($"  ok   {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL {name} (expected=[{expected}], actual=[{actual}])");
        }
    }

    private static void Check(bool actual, bool expected, string name)
    {
        if (actual == expected)
        {
            _passed++;
            Console.WriteLine($"  ok   {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  FAIL {name} (expected={expected}, actual={actual})");
        }
    }

    private static void InjectVk(ushort vk, ushort scan) => InjectVkTagged(vk, scan, 0);

    private static void InjectDown(ushort vk, ushort scan) => InjectKey(vk, scan, down: true);

    private static void InjectUp(ushort vk, ushort scan) => InjectKey(vk, scan, down: false);

    private static void InjectKey(ushort vk, ushort scan, bool down, bool extended = false)
    {
        var inputs = new INPUT[1];
        inputs[0].type = 1;
        inputs[0].u.ki.wVk = vk;
        inputs[0].u.ki.wScan = scan;
        inputs[0].u.ki.dwFlags = (extended ? 1u : 0u) | (down ? 0u : 2u);
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void InjectVkTagged(ushort vk, ushort scan, long tag)
    {
        var inputs = new INPUT[2];
        inputs[0].type = 1;
        inputs[0].u.ki.wVk = vk;
        inputs[0].u.ki.wScan = scan;
        inputs[0].u.ki.dwFlags = 0;
        inputs[0].u.ki.dwExtraInfo = (IntPtr)tag;
        inputs[1].type = 1;
        inputs[1].u.ki.wVk = vk;
        inputs[1].u.ki.wScan = scan;
        inputs[1].u.ki.dwFlags = 2;
        inputs[1].u.ki.dwExtraInfo = (IntPtr)tag;
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }
}

/// <summary>
/// 届いた WM_KEYDOWN を記録するテキストボックス。
/// 矢印は TextBox の KeyDown に来ず ProcessKey として扱われるので、ウィンドウメッセージで見る。
/// </summary>
sealed class KeyLogBox : TextBox
{
    public List<string> Received { get; } = new();

    protected override void WndProc(ref Message m)
    {
        const int WM_KEYDOWN = 0x0100;
        const int WM_SYSKEYDOWN = 0x0104;
        if (m.Msg == WM_KEYDOWN || m.Msg == WM_SYSKEYDOWN)
        {
            var vk = (int)m.WParam;
            var alt = (Control.ModifierKeys & Keys.Alt) != 0;
            Received.Add($"0x{vk:X2}|alt={alt}|msg=0x{m.Msg:X}");
        }

        base.WndProc(ref m);
    }
}

/// <summary>スタートアップ登録の自己テスト。実際の Run キーを触るので、元の状態に戻す。</summary>
static class StartupTests
{
    public static void Run(Action<bool, bool, string> check)
    {
        Console.WriteLine("StartupRegistration");

        var before = StartupRegistration.IsEnabled();

        try
        {
            StartupRegistration.Enable();
            check(StartupRegistration.IsEnabled(), true, "enable registers startup");

            StartupRegistration.Disable();
            check(StartupRegistration.IsEnabled(), false, "disable removes startup");

            var toggled = StartupRegistration.Toggle();
            check(toggled, true, "toggle from off turns on");
            check(StartupRegistration.IsEnabled(), true, "toggle on is registered");

            toggled = StartupRegistration.Toggle();
            check(toggled, false, "toggle from on turns off");
            check(StartupRegistration.IsEnabled(), false, "toggle off is removed");
        }
        finally
        {
            // 元の状態に戻す。
            if (before)
                StartupRegistration.Enable();
            else
                StartupRegistration.Disable();
        }
    }
}
