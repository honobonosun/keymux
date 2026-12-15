using KeyMux.Core;
using Microsoft.Win32;

namespace KeyMux.Windows;

/// <summary>
/// HKCU\Keyboard Layout の読み書き。書き込みは差分のみで、全削除しない。
/// </summary>
public static class LayoutRegistry
{
    private const string LayoutKeyPath = @"Keyboard Layout";
    private const string PreloadSubKey = @"Keyboard Layout\Preload";
    private const string SubstitutesSubKey = @"Keyboard Layout\Substitutes";
    private const string ToggleSubKey = @"Keyboard Layout\Toggle";

    public static RegistryState Read()
    {
        var preload = new Dictionary<int, string>();
        using (var key = Registry.CurrentUser.OpenSubKey(PreloadSubKey))
        {
            if (key is not null)
            {
                foreach (var name in key.GetValueNames())
                {
                    if (int.TryParse(name, out var position) && key.GetValue(name) is string value)
                        preload[position] = value;
                }
            }
        }

        var substitutes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var key = Registry.CurrentUser.OpenSubKey(SubstitutesSubKey))
        {
            if (key is not null)
            {
                foreach (var name in key.GetValueNames())
                {
                    if (key.GetValue(name) is string value)
                        substitutes[name] = value;
                }
            }
        }

        var toggle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var key = Registry.CurrentUser.OpenSubKey(ToggleSubKey))
        {
            if (key is not null)
            {
                foreach (var name in key.GetValueNames())
                {
                    var value = key.GetValue(name);
                    if (value is not null)
                        toggle[name] = value.ToString() ?? string.Empty;
                }
            }
        }

        return new RegistryState(preload, substitutes, toggle);
    }

    public static void Apply(RegistryDiff diff)
    {
        if (diff.IsEmpty)
            return;

        foreach (var op in diff.Ops)
        {
            switch (op)
            {
                case PreloadSet set:
                    using (var key = Registry.CurrentUser.CreateSubKey(PreloadSubKey))
                        key.SetValue(set.Position.ToString(), set.Value, RegistryValueKind.String);
                    break;

                case PreloadDelete delete:
                    using (var key = Registry.CurrentUser.OpenSubKey(PreloadSubKey, writable: true))
                        key?.DeleteValue(delete.Position.ToString(), throwOnMissingValue: false);
                    break;

                case SubstituteSet set:
                    using (var key = Registry.CurrentUser.CreateSubKey(SubstitutesSubKey))
                        key.SetValue(set.Name, set.Value, RegistryValueKind.String);
                    break;

                case SubstituteDelete delete:
                    using (var key = Registry.CurrentUser.OpenSubKey(SubstitutesSubKey, writable: true))
                        key?.DeleteValue(delete.Name, throwOnMissingValue: false);
                    break;
            }
        }
    }

}
