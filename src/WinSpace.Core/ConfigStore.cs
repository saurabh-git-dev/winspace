using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinSpace.Core;

public static class ConfigStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        // Keep "+", "`" and other characters readable for hand editing.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".winspace");

    public static string DefaultPath => Path.Combine(DefaultDirectory, "settings.json");

    /// <summary>
    /// Loads the config. A missing file is created from <paramref name="defaults"/>;
    /// a broken file is kept as settings.json.bad and replaced with defaults.
    /// </summary>
    public static AppConfig Load(string path, Func<AppConfig> defaults)
    {
        if (!File.Exists(path))
        {
            var created = defaults().Normalize();
            Save(path, created);
            return created;
        }

        try
        {
            var json = File.ReadAllText(path);
            var config = JsonSerializer.Deserialize<AppConfig>(json, Options);
            if (config is null) throw new JsonException("Empty settings file.");
            return config.Normalize();
        }
        catch (JsonException)
        {
            File.Copy(path, path + ".bad", overwrite: true);
            var fallback = defaults().Normalize();
            Save(path, fallback);
            return fallback;
        }
    }

    public static void Save(string path, AppConfig config)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(config, Options));
    }
}
