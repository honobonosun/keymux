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

        var box = new TextBox
        {
            Multiline = true,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 14),
        };
        form.Controls.Add(box);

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

            // メニューキーフックが注入する VK_KANJI（タグ 0x4B4D0001）は、
            // 最後のデバイスが US でも ` に化けない（再処理しない）。
            box.Text = "";
            InjectVkTagged(0x19, 0x29, 0x4B4D0001);
            Pump(300);
            Check(box.Text, "", "menu-key injection is not remapped to '`'");

            Console.WriteLine($"remapped={engine.Remapped} last={engine.LastDeviceKey}");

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

    private static void InjectVk(ushort vk, ushort scan) => InjectVkTagged(vk, scan, 0);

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
