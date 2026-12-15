using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyMux.Core;

/// <summary>1 台のキーボードへの配列割り当て。</summary>
public sealed record DeviceAssignment(string DeviceKey, DeviceLayout Layout);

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

    public void Save(IReadOnlyList<DeviceAssignment> assignments)
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(assignments, Options);
        File.WriteAllText(_path, json);
    }
}
