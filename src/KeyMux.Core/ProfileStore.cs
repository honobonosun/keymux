using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyMux.Core;

/// <summary>
/// プロファイル定義と管理エントリの JSON 永続化。
/// 保存先は %LOCALAPPDATA%\KeyMux\profiles.json。
/// </summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;

    public ProfileStore(string path) => _path = path;

    public static string DefaultPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KeyMux",
            "profiles.json");

    public ProfileDocument Load()
    {
        if (!File.Exists(_path))
            return ProfileDocument.Default();

        var json = File.ReadAllText(_path);
        var doc = JsonSerializer.Deserialize<ProfileDocument>(json, Options)
                  ?? throw new InvalidDataException("profiles.json が空です。");
        return doc;
    }

    public void Save(ProfileDocument document)
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(document, Options);
        File.WriteAllText(_path, json);
    }
}

public sealed record ProfileDocument(
    IReadOnlyList<KeyboardLayoutProfile> Profiles,
    ManagedEntries Managed,
    string? ActiveProfileId,
    bool MenuKeyAsKanji = false,
    bool AltAsModifier = false)
{
    public static ProfileDocument Default() => new(
        new[]
        {
            new KeyboardLayoutProfile("jis", "日本語 (JIS)", "00000411"),
            new KeyboardLayoutProfile("us", "English (US)", "00000409"),
        },
        ManagedEntries.Empty,
        null,
        MenuKeyAsKanji: false,
        AltAsModifier: false);
}
