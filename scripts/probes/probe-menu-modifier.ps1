# KeyMux probe: can VK_APPS (menu key) act as a modifier? menu + q -> volume down
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\probes\probe-menu-modifier.ps1
# ASCII only (PS5.1 reads UTF-8 as ANSI).

Add-Type -AssemblyName System.Windows.Forms
Add-Type -ReferencedAssemblies System.Windows.Forms -TypeDefinition @'
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public class KeyMuxMenuModifierProbe : Form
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
    const uint VK_Q = 0x51;
    const ushort VK_VOLUME_DOWN = 0xAE;
    const long InjectTag = 0x4B4D0003;

    static StreamWriter _log;
    static IntPtr _hook;
    static LowLevelKeyboardProc _proc;
    static bool _menuDown;

    /// <summary>メニューキーを1回でも見たら true。プローブを早めに終えるため。</summary>
    public static bool Done;

    public KeyMuxMenuModifierProbe(string path)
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

            _log.WriteLine(string.Format("LL w={0} vk=0x{1:X2} scan=0x{2:X2} menuDown={3}",
                msg, k.vkCode, k.scanCode, _menuDown));

            if (k.vkCode == VK_APPS)
            {
                if (isDown) { _menuDown = true; return (IntPtr)1; }
                if (isUp) { _menuDown = false; return (IntPtr)1; }
            }

            if (_menuDown && k.vkCode == VK_Q)
            {
                if (isDown)
                {
                    _log.WriteLine("CHORD menu+q -> VK_VOLUME_DOWN");
                    InjectKey(VK_VOLUME_DOWN);
                    Done = true;
                }
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    static void InjectKey(ushort vk)
    {
        INPUT[] a = new INPUT[2];
        a[0].type = 1; a[0].u.ki.wVk = vk; a[0].u.ki.wScan = 0; a[0].u.ki.dwFlags = 0; a[0].u.ki.dwExtraInfo = (IntPtr)InjectTag;
        a[1].type = 1; a[1].u.ki.wVk = vk; a[1].u.ki.wScan = 0; a[1].u.ki.dwFlags = 2; a[1].u.ki.dwExtraInfo = (IntPtr)InjectTag;
        uint n = SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
        _log.WriteLine("SENDINPUT n=" + n + " err=" + Marshal.GetLastWin32Error());
    }

    /// <summary>自己テスト: VK_APPS を押したまま Q を注入し、コードが成立するかを見る。</summary>
    public static void SelfTest()
    {
        INPUT[] a = new INPUT[4];
        a[0].type = 1; a[0].u.ki.wVk = (ushort)VK_APPS; a[0].u.ki.wScan = 0; a[0].u.ki.dwFlags = 0; a[0].u.ki.dwExtraInfo = IntPtr.Zero;
        a[1].type = 1; a[1].u.ki.wVk = (ushort)VK_Q; a[1].u.ki.wScan = 0; a[1].u.ki.dwFlags = 0; a[1].u.ki.dwExtraInfo = IntPtr.Zero;
        a[2].type = 1; a[2].u.ki.wVk = (ushort)VK_Q; a[2].u.ki.wScan = 0; a[2].u.ki.dwFlags = 2; a[2].u.ki.dwExtraInfo = IntPtr.Zero;
        a[3].type = 1; a[3].u.ki.wVk = (ushort)VK_APPS; a[3].u.ki.wScan = 0; a[3].u.ki.dwFlags = 2; a[3].u.ki.dwExtraInfo = IntPtr.Zero;
        uint n = SendInput(4, a, Marshal.SizeOf(typeof(INPUT)));
        _log.WriteLine("SELFTEST n=" + n + " err=" + Marshal.GetLastWin32Error());
    }

    public void Stop()
    {
        UnhookWindowsHookEx(_hook);
        _log.WriteLine("DONE");
        _log.Close();
        Close();
    }
}

public static class KeyMuxVolume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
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
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDevice device;
        enumerator.GetDefaultAudioEndpoint(0, 0, out device);
        var iid = typeof(IAudioEndpointVolume).GUID;
        object obj;
        device.Activate(ref iid, 23, IntPtr.Zero, out obj);
        var vol = (IAudioEndpointVolume)obj;
        float level;
        vol.GetMasterVolumeLevelScalar(out level);
        return level;
    }
}
'@

$out = "$env:TEMP\keymux-menu-modifier.log"
$p = New-Object KeyMuxMenuModifierProbe($out)

$before = 0.0
try { $before = [KeyMuxVolume]::Get() } catch { Write-Output "volume read failed: $($_.Exception.Message)" }
Write-Output ("volume before = {0:F3}" -f $before)
Write-Output "Press menu+q a few times (60 seconds)..."
[System.Windows.Forms.Application]::DoEvents()
[System.Media.SystemSounds]::Beep.Play()

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 1000
$script:elapsed = 0
$timer.Add_Tick({
    $script:elapsed++
    if ($script:elapsed -eq 2) {
        [KeyMuxMenuModifierProbe]::SelfTest()
    }
    if ($script:elapsed -ge 8 -or [KeyMuxMenuModifierProbe]::Done) {
        $timer.Stop()
        $p.Stop()
        [System.Windows.Forms.Application]::ExitThread()
    }
})
$timer.Start()
[System.Windows.Forms.Application]::Run($p)

$after = 0.0
try { $after = [KeyMuxVolume]::Get() } catch { Write-Output "volume read failed: $($_.Exception.Message)" }
Write-Output ("volume after  = {0:F3}" -f $after)
Write-Output "---- log ----"
Get-Content $out
