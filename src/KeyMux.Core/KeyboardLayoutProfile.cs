namespace KeyMux.Core;

/// <summary>
/// 1 つの配列プロファイル。トレイのメニューに並ぶ単位。
/// </summary>
/// <param name="Id">プロファイルの識別子。一意であること。</param>
/// <param name="DisplayName">トレイに出す名前。</param>
/// <param name="LayoutId">実体の配列 ID（例: "00000411" は日本語）。</param>
/// <param name="SubstituteId">
/// 同じ実体配列を別プロファイルとして登録するときの別 ID（例: "d0010411"）。
/// 指定すると Preload にはこの ID を入れ、Substitutes で LayoutId に結び付ける。
/// </param>
/// <param name="Hotkey">将来のホットキー切り替え用。今は使わない。</param>
public sealed record KeyboardLayoutProfile(
    string Id,
    string DisplayName,
    string LayoutId,
    string? SubstituteId = null,
    string? Hotkey = null)
{
    /// <summary>Preload に書く値。SubstituteId があればそちら、なければ LayoutId。</summary>
    public string PreloadValue => SubstituteId ?? LayoutId;
}
