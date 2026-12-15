# KeyMux probe: force our form to foreground, then test IME toggle paths (ASCII only)
Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxImeType3 : Form
{
    [DllImport("imm32.dll")] public static extern IntPtr ImmGetContext(IntPtr hWnd);
    [DllImport("imm32.dll")] public static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);
    [DllImport("imm32.dll")] public static extern bool ImmGetOpenStatus(IntPtr hIMC);
    [DllImport("imm32.dll")] public static extern bool ImmSetOpenStatus(IntPtr hIMC, bool fOpen);

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetFocus();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();

    public TextBox Box;
    public Timer T;
    public int Step;

    public KeyMuxImeType3()
    {
        Box = new TextBox();
        Box.Multiline = true;
        Box.Dock = DockStyle.Fill;
        Controls.Add(Box);
        Text = "KeyMux IME type probe 3";
        Width = 500; Height = 200;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        T = new Timer();
        T.Interval = 800;
        T.Tick += Tick;
        T.Start();
    }

    void ForceForeground()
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
    }

    void SendKey(ushort vk, ushort scan, bool up)
    {
        INPUT[] inputs = new INPUT[1];
        inputs[0].type = 1;
        inputs[0].u.ki.wVk = vk;
        inputs[0].u.ki.wScan = scan;
        inputs[0].u.ki.dwFlags = up ? (uint)2 : 0;
        SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
    }

    void Tap(ushort vk, ushort scan) { SendKey(vk, scan, false); SendKey(vk, scan, true); }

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
            ForceForeground();
            Console.WriteLine("fg=0x" + GetForegroundWindow().ToInt64().ToString("X") + " handle=0x" + Handle.ToInt64().ToString("X") + " ime=" + ImeState());
        }
        else if (Step == 2)
        {
            Console.WriteLine("after ForceForeground: fg=0x" + GetForegroundWindow().ToInt64().ToString("X") + " ime=" + ImeState());
            Box.Text = "";
            Tap(0x41, 0x1E);
        }
        else if (Step == 3)
        {
            Console.WriteLine("1) IME off, typed a -> [" + Box.Text + "]  ime=" + ImeState());
            Box.Text = "";
            Tap(0x19, 0x29); // VK_KANJI
        }
        else if (Step == 4)
        {
            Console.WriteLine("2) after SendInput VK_KANJI: ime=" + ImeState());
            Tap(0x41, 0x1E);
        }
        else if (Step == 5)
        {
            Console.WriteLine("2) typed a -> [" + Box.Text + "]  ime=" + ImeState());
            Box.Text = "";
            Tap(0x16, 0x00); // VK_IME_ON
        }
        else if (Step == 6)
        {
            Console.WriteLine("3) after SendInput VK_IME_ON: ime=" + ImeState());
            Tap(0x41, 0x1E);
        }
        else if (Step == 7)
        {
            Console.WriteLine("3) typed a -> [" + Box.Text + "]  ime=" + ImeState());
            T.Stop();
            Close();
        }
    }
}
'@

$form = New-Object KeyMuxImeType3
[System.Windows.Forms.Application]::Run($form)
