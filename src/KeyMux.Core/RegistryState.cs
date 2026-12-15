namespace KeyMux.Core;

/// <summary>
/// HKCU\Keyboard Layout 配下の 3 つのキーのスナップショット。
/// Preload は連番（1,2,3...）→ 配列 ID。Substitutes は別 ID → 実体配列 ID。
/// Toggle は切り替えホットキーの設定値。
/// </summary>
public sealed record RegistryState(
    IReadOnlyDictionary<int, string> Preload,
    IReadOnlyDictionary<string, string> Substitutes,
    IReadOnlyDictionary<string, string> Toggle)
{
    public static RegistryState Empty { get; } = new(
        new Dictionary<int, string>(),
        new Dictionary<string, string>(),
        new Dictionary<string, string>());
}

/// <summary>
/// KeyMux が自分で追加したエントリの記録。差分の削除対象をここに限る。
/// ユーザーが手で入れた値はここに無いので削除されない。
/// JSON でそのまま保存できるよう配列で持つ。
/// </summary>
public sealed record ManagedEntries(
    IReadOnlyList<int> PreloadPositions,
    IReadOnlyList<string> SubstituteNames)
{
    public static ManagedEntries Empty { get; } = new(Array.Empty<int>(), Array.Empty<string>());
}
