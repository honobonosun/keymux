# KeyMux probe: log every LL hook event while the remap self-test runs
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-remap-log.ps1
# ASCII only.

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

public class KeyMuxLogHook : Form
{
    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode; public uint scanCode; public uint flags; public uint time; public IntPtr dwExtraInfo; }

    delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);

    static StreamWriter _log;
    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;

    public KeyMuxLogHook(string path)
    {
        _log = new StreamWriter(path, false, Encoding.UTF8);
        _log.AutoFlush = true;
        ShowInTaskbar = false;
        WindowState = FormWindowState.Minimized;
        Opacity = 0;
        Show(); Hide();
        _proc = HookProc;
        _hook = SetWindowsHookEx(13, _proc, GetModuleHandle(null), 0);
        _log.WriteLine("HOOK " + _hook);
    }

    static IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
            _log.WriteLine(string.Format("LL w={0} vk=0x{1:X2} scan=0x{2:X2} flags=0x{3:X} extra=0x{4:X}",
                wParam.ToInt32(), k.vkCode, k.scanCode, k.flags, k.dwExtraInfo.ToInt64()));
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Stop()
    {
        UnhookWindowsHookEx(_hook);
        _log.WriteLine("DONE");
        _log.Close();
        Close();
    }
}
'@

$out = "$env:TEMP\keymux-ll-log.log"
$p = New-Object KeyMuxLogHook($out)
$t = New-Object System.Windows.Forms.Timer
$t.Interval = 200
$script:step = 0
$t.Add_Tick({
    $script:step++
    if ($script:step -eq 30) {
        $t.Stop()
        $p.Stop()
        [System.Windows.Forms.Application]::ExitThread()
    }
})
$t.Start()
[System.Windows.Forms.Application]::Run($p)
Write-Output "log: $out"
Get-Content $out