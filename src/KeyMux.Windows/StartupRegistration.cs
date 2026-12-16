using Microsoft.Win32;

namespace KeyMux.Windows;

/// <summary>
/// Windows 起動時に KeyMux を自動で立ち上げるかどうか。
/// 書き込むのは HKCU\Software\Microsoft\Windows\CurrentVersion\Run の 1 値だけ。
/// 管理者権限は要らない。
/// </summary>
public static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "KeyMux";

    /// <summary>今の実行ファイルのパス。引用符で括って登録する。</summary>
    public static string CurrentCommand
    {
        get
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
                throw new InvalidOperationException("実行ファイルのパスを取得できませんでした。");

            return $"\"{exe}\"";
        }
    }

    /// <summary>スタートアップに登録されているか。</summary>
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        var value = key?.GetValue(ValueName) as string;
        return !string.IsNullOrEmpty(value);
    }

    /// <summary>スタートアップに登録する。今の実行ファイルで上書きする。</summary>
    public static void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        key.SetValue(ValueName, CurrentCommand, RegistryValueKind.String);
    }

    /// <summary>スタートアップから外す。</summary>
    public static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>登録の有無を反転する。</summary>
    public static bool Toggle()
    {
        if (IsEnabled())
        {
            Disable();
            return false;
        }

        Enable();
        return true;
    }
}
