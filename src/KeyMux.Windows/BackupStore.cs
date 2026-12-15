using System.Text.Json;
using KeyMux.Core;

namespace KeyMux.Windows;

/// <summary>
/// レジストリ書き込み前のバックアップ。書けない・読めない場合は例外にして、
/// 空の状態で上書きしない。
/// </summary>
public sealed class BackupStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _directory;

    public BackupStore(string directory) => _directory = directory;

    public static string DefaultDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KeyMux");

    /// <summary>現在の状態を保存し、そのパスを返す。</summary>
    public string Save(RegistryState state)
    {
        Directory.CreateDirectory(_directory);

        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
        var path = Path.Combine(_directory, $"backup-{stamp}.json");
        var json = JsonSerializer.Serialize(state, Options);
        File.WriteAllText(path, json);
        return path;
    }

}
