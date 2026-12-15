using System.Text.RegularExpressions;

namespace KeyMux.Core;

/// <summary>プロファイルの検証。壊れた定義でレジストリを触らないための入口。</summary>
public static partial class Validation
{
    [GeneratedRegex("^[0-9a-fA-F]{8}$")]
    private static partial Regex LayoutIdPattern();

    public static IReadOnlyList<string> Validate(IReadOnlyList<KeyboardLayoutProfile> profiles)
    {
        var errors = new List<string>();

        if (profiles.Count == 0)
            errors.Add("プロファイルが 1 つもありません。");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in profiles)
        {
            if (string.IsNullOrWhiteSpace(p.Id))
                errors.Add("Id が空です。");
            else if (!ids.Add(p.Id))
                errors.Add($"Id が重複しています: {p.Id}");

            if (string.IsNullOrWhiteSpace(p.DisplayName))
                errors.Add($"{p.Id}: DisplayName が空です。");

            if (!IsLayoutId(p.LayoutId))
                errors.Add($"{p.Id}: LayoutId が 8 桁の 16 進ではありません: {p.LayoutId}");

            if (p.SubstituteId is not null && !IsLayoutId(p.SubstituteId))
                errors.Add($"{p.Id}: SubstituteId が 8 桁の 16 進ではありません: {p.SubstituteId}");
        }

        return errors;
    }

    public static bool IsLayoutId(string? value) =>
        !string.IsNullOrEmpty(value) && LayoutIdPattern().IsMatch(value);
}
