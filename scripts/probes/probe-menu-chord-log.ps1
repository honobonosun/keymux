# KeyMux probe: log real key events for menu+key chords and try the chord logic.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-menu-chord-log.ps1
# ASCII only (PS5.1 reads UTF-8 as ANSI).

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxChordLogProbe : Form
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

    const int WH_KEYBOARD_LL = 13;
    const uint VK_APPS = 0x5D;
    const ushort VK_VOLUME_DOWN = 0xAE;
    const long InjectTag = 0x4B4D0004;

    static StreamWriter _log;
    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;
    static bool _menuDown;
    static bool _chordFired;
    public static int MenuDowns;
    public static int Chords;

    public KeyMuxChordLogProbe(string path)
    {
        _log = new StreamWriter(path, false, Encoding.UTF8);
        _log.AutoFlush = true;
        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        Opacity = 0;
        Show(); Hide();

        _proc = HookProc;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        _log.WriteLine("HOOK " + _hook + " err=" + Marshal.GetLastWin32Error());
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            if (k.dwExtraInfo.ToInt64() == InjectTag)
                return CallNextHookEx(_hook, nCode, wParam, lParam);

            int msg = wParam.ToInt32();
            bool isDown = msg == 0x0100 || msg == 0x0104;
            bool isUp = msg == 0x0101 || msg == 0x0105;

            _log.WriteLine(string.Format("LL w={0} vk=0x{1:X2} scan=0x{2:X2} flags=0x{3:X} menuDown={4} chordFired={5}",
                msg, k.vkCode, k.scanCode, k.flags, _menuDown, _chordFired));

            if (k.vkCode == VK_APPS)
            {
                if (isDown) { _menuDown = true; _chordFired = false; MenuDowns++; _log.WriteLine("MENU DOWN"); }
                else if (isUp) { _log.WriteLine("MENU UP chordFired=" + _chordFired); _menuDown = false; _chordFired = false; }
                return (IntPtr)1;
            }

            if (_menuDown && k.vkCode == 0x51)
            {
                if (isDown)
                {
                    _chordFired = true;
                    Chords++;
                    _log.WriteLine("CHORD menu+q -> VOLUME_DOWN");
                    InjectKey(VK_VOLUME_DOWN);
                }
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    static void InjectKey(ushort vk)
    {
        INPUT[] a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wVk = vk; a[0].u.ki.wScan = 0; a[0].u.ki.dwFlags = 1; a[0].u.ki.dwExtraInfo = (IntPtr)InjectTag;
        a[1].type = 1; a[1].u.ki.wVk = vk; a[1].u.ki.wScan = 0; a[1].u.ki.dwFlags = 3; a[1].u.ki.dwExtraInfo = (IntPtr)InjectTag;
        uint n = SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
        _log.WriteLine("SENDINPUT n=" + n + " err=" + Marshal.GetLastWin32Error());
    }

    public void Stop()
    {
        UnhookWindowsHookEx(_hook);
        _log.WriteLine("DONE menuDowns=" + MenuDowns + " chords=" + Chords);
        _log.Close();
        Close();
    }
}
'@

$out = "$env:TEMP\keymux-menu-chord.log"
$p = New-Object KeyMuxChordLogProbe($out)
Write-Output "Press menu+q a few times (30 seconds)..."
[System.Windows.Forms.Application]::DoEvents()
[System.Media.SystemSounds]::Beep.Play()

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 1000
$script:elapsed = 0
$timer.Add_Tick({
    $script:elapsed++
    if ($script:elapsed -ge 30) {
        $timer.Stop()
        $p.Stop()
        [System.Windows.Forms.Application]::ExitThread()
    }
})
$timer.Start()
[System.Windows.Forms.Application]::Run($p)
Write-Output "---- log (menu / chord lines) ----"
Select-String -Path $out -Pattern "MENU|CHORD|SENDINPUT|DONE" | ForEach-Object { $_.Line }
Write-Output "---- last 20 ----"
Get-Content $out -Encoding UTF8 | Select-Object -Last 20
