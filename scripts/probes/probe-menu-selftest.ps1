# KeyMux probe: self-test the menu-key -> VK_KANJI path with synthetic VK_APPS (ASCII only)
# Injects VK_APPS (0x5D) with extraInfo=0 so the LL hook sees it like a real key press,
# swallows it, injects VK_KANJI, and checks whether the IME toggled.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxMenuSelfTest : Form
{
    [DllImport("imm32.dll")] public static extern IntPtr ImmGetContext(IntPtr hWnd);
    [DllImport("imm32.dll")] public static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);
    [DllImport("imm32.dll")] public static extern bool ImmGetOpenStatus(IntPtr hIMC);

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode; public uint scanCode; public uint flags; public uint time; public IntPtr dwExtraInfo; }

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);

    const int WH_KEYBOARD_LL = 13;
    const int WM_KEYDOWN = 0x0100;
    const int WM_SYSKEYDOWN = 0x0104;
    const uint INJECT_TAG = 0x4B4D0001;

    public TextBox Box;
    public Timer T;
    public int Step;
    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;
    static KeyMuxMenuSelfTest _self;
    public int Swallowed = 0;
    public int Injected = 0;

    public KeyMuxMenuSelfTest()
    {
        Box = new TextBox();
        Box.Multiline = true;
        Box.Dock = DockStyle.Fill;
        Controls.Add(Box);
        Text = "KeyMux menu->kanji self test";
        Width = 500; Height = 200;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        _self = this;
        _proc = HookProc;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        Console.WriteLine("hook=0x" + _hook.ToInt64().ToString("X") + " err=" + Marshal.GetLastWin32Error());
        T = new Timer();
        T.Interval = 800;
        T.Tick += Tick;
        T.Start();
    }

    static void SendKanji()
    {
        INPUT[] inputs = new INPUT[2];
        inputs[0].type = 1;
        inputs[0].u.ki.wVk = 0x19;
        inputs[0].u.ki.wScan = 0x29;
        inputs[0].u.ki.dwFlags = 0;
        inputs[0].u.ki.dwExtraInfo = (IntPtr)INJECT_TAG;
        inputs[1].type = 1;
        inputs[1].u.ki.wVk = 0x19;
        inputs[1].u.ki.wScan = 0x29;
        inputs[1].u.ki.dwFlags = 2;
        inputs[1].u.ki.dwExtraInfo = (IntPtr)INJECT_TAG;
        SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
    }

    static void SendApps()
    {
        INPUT[] inputs = new INPUT[2];
        inputs[0].type = 1;
        inputs[0].u.ki.wVk = 0x5D;
        inputs[0].u.ki.wScan = 0x5D;
        inputs[0].u.ki.dwFlags = 0;
        inputs[0].u.ki.dwExtraInfo = IntPtr.Zero;
        inputs[1].type = 1;
        inputs[1].u.ki.wVk = 0x5D;
        inputs[1].u.ki.wScan = 0x5D;
        inputs[1].u.ki.dwFlags = 2;
        inputs[1].u.ki.dwExtraInfo = IntPtr.Zero;
        SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            if (k.vkCode == 0x5D && k.dwExtraInfo.ToInt64() != INJECT_TAG)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    _self.Swallowed++;
                    SendKanji();
                    _self.Injected++;
                }
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    int ImeState()
    {
        IntPtr himc = ImmGetContext(Box.Handle);
        if (himc == IntPtr.Zero) return -1;
        bool open = ImmGetOpenStatus(himc);
        ImmReleaseContext(Box.Handle, himc);
        return open ? 1 : 0;
    }

    void Tick(object s, EventArgs e)
    {
        Step++;
        if (Step == 1)
        {
            IntPtr fg = GetForegroundWindow();
            uint pid;
            uint fgThread = GetWindowThreadProcessId(fg, out pid);
            uint me = GetCurrentThreadId();
            AttachThreadInput(me, fgThread, true);
            BringWindowToTop(Handle);
            SetForegroundWindow(Handle);
            Activate();
            Box.Focus();
            AttachThreadInput(me, fgThread, false);
            Console.WriteLine("fg=0x" + GetForegroundWindow().ToInt64().ToString("X") + " handle=0x" + Handle.ToInt64().ToString("X") + " boxfocus=" + Box.Focused);
            Console.WriteLine("ime before: " + ImeState());
        }
        else if (Step == 2)
        {
            Console.WriteLine("ime after focus: " + ImeState());
            SendApps();
        }
        else if (Step == 3)
        {
            Console.WriteLine("after synthetic VK_APPS: ime=" + ImeState() + " swallowed=" + Swallowed + " injected=" + Injected);
            SendApps();
        }
        else if (Step == 4)
        {
            Console.WriteLine("after 2nd synthetic VK_APPS: ime=" + ImeState() + " swallowed=" + Swallowed + " injected=" + Injected);
            T.Stop();
            UnhookWindowsHookEx(_hook);
            Close();
        }
    }
}
'@

$form = New-Object KeyMuxMenuSelfTest
[System.Windows.Forms.Application]::Run($form)
