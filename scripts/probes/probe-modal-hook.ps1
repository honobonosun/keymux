# KeyMux probe: does a LL keyboard hook fire while a modal dialog (ShowDialog, no owner) is open?
# ASCII only (PS5.1 reads UTF-8 as ANSI).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-modal-hook.ps1

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxModalHookProbe : Form
{
    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode; public uint scanCode; public uint flags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public INPUTUNION u; }

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);
    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")]
    static extern IntPtr GetActiveWindow();

    const int WH_KEYBOARD_LL = 13;
    const uint VK_APPS = 0x5D;

    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;
    public static int AppsSeen;
    public static int Swallowed;
    public static bool HookAlive = true;

    public static void Install()
    {
        _proc = HookProc;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        HookAlive = _hook != IntPtr.Zero;
    }

    public static void Uninstall()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            if (k.vkCode == VK_APPS)
            {
                AppsSeen++;
                Swallowed++;
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    static void TapApps()
    {
        var a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wVk = (ushort)VK_APPS; a[0].u.ki.wScan = 0x5D; a[0].u.ki.dwFlags = 0;
        a[1].type = 1; a[1].u.ki.wVk = (ushort)VK_APPS; a[1].u.ki.wScan = 0x5D; a[1].u.ki.dwFlags = 2;
        SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
    }

    // Open a modal dialog with no owner (same as the KeyMux identifier form),
    // then inject VK_APPS from a timer inside the dialog's nested loop.
    public static string RunModal()
    {
        Install();
        var dlg = new Form { Text = "modal probe", Width = 300, Height = 120, ShowInTaskbar = false };
        var timer = new Timer { Interval = 300 };
        int step = 0;
        timer.Tick += (s, e) =>
        {
            step++;
            if (step == 1)
            {
                TapApps();
            }
            else if (step == 2)
            {
                timer.Stop();
                dlg.Close();
            }
        };
        dlg.Shown += (s, e) => timer.Start();
        dlg.ShowDialog();
        timer.Dispose();
        Uninstall();
        return string.Format("hookAlive={0} appsSeen={1} swallowed={2}", HookAlive, AppsSeen, Swallowed);
    }
}
'@

$result = [KeyMuxModalHookProbe]::RunModal()
Write-Output "modal: $result"
