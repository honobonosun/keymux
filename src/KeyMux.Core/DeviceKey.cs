using System.Text.RegularExpressions;

namespace KeyMux.Core;

/// <summary>
/// RawInput のデバイスパスから、機種を表す安定キーを取り出す。
/// 例: "\\?\hid#vid_046d&amp;pid_c534&amp;mi_00#..." → "vid_046d&amp;pid_c534"
/// 同じキーボードの複数コレクション（MI_00 / MI_01&Col01 など）は同じキーになる。
/// </summary>
public static partial class DeviceKey
{
    [GeneratedRegex(@"vid_([0-9a-f]{4})&pid_([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VidPid();

    public static string? FromPath(string? devicePath)
    {
        if (string.IsNullOrEmpty(devicePath))
            return null;

        var m = VidPid().Match(devicePath);
        if (!m.Success)
            return null;

        return "vid_" + m.Groups[1].Value.ToLowerInvariant() + "&pid_" + m.Groups[2].Value.ToLowerInvariant();
    }
}
