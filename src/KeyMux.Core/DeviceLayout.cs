namespace KeyMux.Core;

/// <summary>物理キーボードに割り当てる配列。</summary>
public enum DeviceLayout
{
    /// <summary>JIS 配列のまま。何もしない。</summary>
    Jis,

    /// <summary>US 配列として記号キーを変換する。</summary>
    Us,

    /// <summary>このデバイスは変換しない。</summary>
    Ignore,
}

/// <summary>
/// 1 台の物理キーボードの割り当て。
/// </summary>
/// <param name="DeviceKey">"vid_046d&amp;pid_c534" 形式の安定キー。</param>
/// <param name="DisplayName">画面に出す名前。</param>
/// <param name="Layout">割り当てる配列。</param>
public sealed record KeyboardDevice(string DeviceKey, string DisplayName, DeviceLayout Layout);
