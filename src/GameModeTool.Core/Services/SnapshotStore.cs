using System.Text.Json;
using System.Text.Json.Serialization;
using GameModeTool.Core.Models;

namespace GameModeTool.Core.Services;

public sealed class SnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _snapshotPath;

    public SnapshotStore(string? baseDirectory = null)
    {
        var dir = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameModeTool")
            : baseDirectory;

        Directory.CreateDirectory(dir);
        _snapshotPath = Path.Combine(dir, "sessions_snapshot.json");
    }

    public string SnapshotPath => _snapshotPath;

    public OptimizationSnapshot? Load()
    {
        if (!File.Exists(_snapshotPath))
            return null;

        try
        {
            var json = File.ReadAllText(_snapshotPath);
            return JsonSerializer.Deserialize<OptimizationSnapshot>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Save(OptimizationSnapshot snapshot)
    {
        var directory = Path.GetDirectoryName(_snapshotPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var tempPath = _snapshotPath + ".tmp";
        var json = JsonSerializer.Serialize(snapshot, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _snapshotPath, overwrite: true);
    }

    public void Clear()
    {
        if (File.Exists(_snapshotPath))
            File.Delete(_snapshotPath);
    }
}
