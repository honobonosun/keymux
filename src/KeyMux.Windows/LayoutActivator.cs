using System.Runtime.InteropServices;

namespace KeyMux.Windows;

/// <summary>
/// 配列を現在のスレッドへ即時適用する。Preload はログオン時にしか読まれないため、
/// 書き換えだけでは今のセッションに反映されない。
/// </summary>
public static class LayoutActivator
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);

    private const uint KLF_ACTIVATE = 0x00000001;

    /// <summary>指定した配列 ID を読み込み、現在のスレッドに適用する。</summary>
    public static bool Activate(string layoutId)
    {
        var hkl = LoadKeyboardLayout(layoutId, KLF_ACTIVATE);
        if (hkl == IntPtr.Zero)
            return false;

        return ActivateKeyboardLayout(hkl, 0) != IntPtr.Zero;
    }
}
