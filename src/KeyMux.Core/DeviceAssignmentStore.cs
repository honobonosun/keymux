using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyMux.Core;

/// <summary>1 台のキーボードへの配列割り当て。</summary>
/// <param name="DeviceKey">"vid_046d&amp;pid_c534" 形式の安定キー。</param>
/// <param name="Layout">割り当てる配列。</param>
/// <param name="Alias">人間が読める名前。未設定なら null。</param>
public sealed record DeviceAssignment(string DeviceKey, DeviceLayout Layout, string? Alias = null)
{
    /// <summary>画面に出す名前。エイリアスが空でなければエイリアス、そうでなければ識別子。</summary>
    public string DisplayName =>
        string.IsNullOrWhiteSpace(Alias) ? DeviceKey : Alias!;
}

/// <summary>
/// デバイス割り当ての JSON 永続化。保存先は %LOCALAPPDATA%\KeyMux\devices.json。
/// レジストリには触らない（B案はレジストリ変更なし）。
/// </summary>
public sealed class DeviceAssignmentStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;

    public DeviceAssignmentStore(string path) => _path = path;

    public static string DefaultPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KeyMux",
            "devices.json");

    public IReadOnlyList<DeviceAssignment> Load()
    {
        if (!File.Exists(_path))
            return Array.Empty<DeviceAssignment>();

        var json = File.ReadAllText(_path);
        return JsonSerializer.Deserialize<List<DeviceAssignment>>(json, Options)
               ?? new List<DeviceAssignment>();
    }

    /// <summary>
    /// 既存の割り当てを残し、渡された分だけを更新して保存する。
    /// 識別フォームがエイリアスだけ保存しても、他のデバイスの割り当てを消さない。
    /// 空文字のエイリアスは未設定（null）として扱う。
    /// </summary>
    public void Save(IReadOnlyList<DeviceAssignment> assignments)
    {
        var merged = new List<DeviceAssignment>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var incoming in assignments)
        {
            var normalized = incoming with
            {
                Alias = string.IsNullOrWhiteSpace(incoming.Alias) ? null : incoming.Alias!.Trim(),
            };
            merged.Add(normalized);
            seen.Add(normalized.DeviceKey);
        }

        foreach (var existing in Load())
        {
            if (seen.Add(existing.DeviceKey))
                merged.Add(existing);
        }

        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(merged, Options);
        File.WriteAllText(_path, json);
    }
}
