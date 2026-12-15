namespace KeyMux.Core;

/// <summary>レジストリへの 1 操作。</summary>
public abstract record RegistryOp;

public sealed record PreloadSet(int Position, string Value) : RegistryOp;
public sealed record PreloadDelete(int Position) : RegistryOp;
public sealed record SubstituteSet(string Name, string Value) : RegistryOp;
public sealed record SubstituteDelete(string Name) : RegistryOp;

/// <summary>適用する操作の列。空なら変更なし。</summary>
public sealed record RegistryDiff(IReadOnlyList<RegistryOp> Ops, ManagedEntries Managed)
{
    public bool IsEmpty => Ops.Count == 0;
    public static RegistryDiff None(ManagedEntries managed) => new(Array.Empty<RegistryOp>(), managed);
}

/// <summary>
/// 現在のレジストリ状態と目標プロファイル群から、必要な差分だけを計算する純粋関数。
/// 全削除して書き直さない。ユーザーが手で入れた値は ManagedEntries に無いので削除しない。
/// </summary>
public static class LayoutDiff
{
    public static RegistryDiff Compute(
        RegistryState current,
        IReadOnlyList<KeyboardLayoutProfile> desired,
        ManagedEntries managed)
    {
        var ops = new List<RegistryOp>();
        var nextManagedPositions = new HashSet<int>(managed.PreloadPositions);
        var nextManagedSubstitutes = new HashSet<string>(managed.SubstituteNames, StringComparer.OrdinalIgnoreCase);

        var desiredPreloadValues = desired
            .Select(p => p.PreloadValue)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // 1. 足りない Preload を末尾に追加する。既存の連番は保つ。
        var nextPosition = current.Preload.Count == 0 ? 1 : current.Preload.Keys.Max() + 1;
        foreach (var profile in desired)
        {
            var value = profile.PreloadValue;
            if (current.Preload.Values.Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase)))
                continue;

            ops.Add(new PreloadSet(nextPosition, value));
            nextManagedPositions.Add(nextPosition);
            nextPosition++;
        }

        // 2. 不要になった「自分で追加した」Preload だけを削除する。
        foreach (var position in managed.PreloadPositions)
        {
            if (!current.Preload.TryGetValue(position, out var value))
            {
                nextManagedPositions.Remove(position);
                continue;
            }
            if (desiredPreloadValues.Contains(value))
                continue;

            ops.Add(new PreloadDelete(position));
            nextManagedPositions.Remove(position);
        }

        // 3. Substitutes を揃える。
        foreach (var profile in desired)
        {
            if (profile.SubstituteId is null)
                continue;

            if (current.Substitutes.TryGetValue(profile.SubstituteId, out var existing) &&
                string.Equals(existing, profile.LayoutId, StringComparison.OrdinalIgnoreCase))
                continue;

            ops.Add(new SubstituteSet(profile.SubstituteId, profile.LayoutId));
            nextManagedSubstitutes.Add(profile.SubstituteId);
        }

        // 4. 不要になった「自分で追加した」Substitutes だけを削除する。
        var desiredSubstituteNames = desired
            .Where(p => p.SubstituteId is not null)
            .Select(p => p.SubstituteId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var name in managed.SubstituteNames)
        {
            if (!current.Substitutes.ContainsKey(name))
            {
                nextManagedSubstitutes.Remove(name);
                continue;
            }
            if (desiredSubstituteNames.Contains(name))
                continue;

            ops.Add(new SubstituteDelete(name));
            nextManagedSubstitutes.Remove(name);
        }

        var nextManaged = new ManagedEntries(
            nextManagedPositions.OrderBy(x => x).ToArray(),
            nextManagedSubstitutes.OrderBy(x => x, StringComparer.Ordinal).ToArray());

        return ops.Count == 0 ? RegistryDiff.None(nextManaged) : new RegistryDiff(ops, nextManaged);
    }
}
