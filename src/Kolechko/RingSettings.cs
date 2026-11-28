using System.Text.Json;

namespace Kolechko;

internal sealed class RingSettings
{
    private readonly Dictionary<string, string> slides = DefaultBindings();
    public bool Enabled { get; set; } = true;
    public bool SlidesMode { get; private set; } = true;
    public Dictionary<string, string> CustomBindings { get; private set; } = DefaultBindings();
    public IReadOnlyDictionary<string, string> Bindings => SlidesMode ? slides : CustomBindings;

    internal static Dictionary<string, string> DefaultBindings() => new()
    {
        ["left"] = "previous", ["right"] = "next", ["center"] = "none", ["round"] = "none",
        ["wheelUp"] = "previous", ["wheelDown"] = "next"
    };
    private static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kolechko", "settings.json");

    public void SelectMode(bool slides) => SlidesMode = slides;

    public void ChangeBinding(string id, string action)
    {
        if (!slides.ContainsKey(id)) throw new ArgumentOutOfRangeException(nameof(id));
        if (!IsAction(action)) throw new ArgumentOutOfRangeException(nameof(action));
        if (Bindings[id] == action) return;
        if (SlidesMode)
        {
            CustomBindings = new Dictionary<string, string>(slides);
            SlidesMode = false;
        }
        CustomBindings[id] = action;
    }

    private static bool IsAction(string action) =>
        action is "previous" or "next" or "start" or "end" or "none";

    // Earlier versions stored only the effective Bindings dictionary.
    private sealed class Stored
    {
        public bool Enabled { get; init; } = true;
        public bool? SlidesMode { get; init; }
        public Dictionary<string, string>? Bindings { get; init; }
        public Dictionary<string, string>? CustomBindings { get; init; }
    }

    public static RingSettings Load()
    {
        var settings = new RingSettings();
        try
        {
            var saved = JsonSerializer.Deserialize<Stored>(File.ReadAllText(SettingsFile));
            if (saved == null) return settings;
            settings.Enabled = saved.Enabled;
            var custom = saved.CustomBindings ?? saved.Bindings;
            if (custom != null)
                foreach (var (button, action) in custom)
                    if (settings.slides.ContainsKey(button) && IsAction(action))
                        settings.CustomBindings[button] = action;
            settings.SlidesMode = saved.SlidesMode ??
                settings.slides.All(kv => settings.CustomBindings[kv.Key] == kv.Value);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return settings;
    }

    public void Save()
    {
        string path = SettingsFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string scratch = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(scratch, JsonSerializer.Serialize(this));
            File.Move(scratch, path, overwrite: true);
        }
        finally { File.Delete(scratch); }
    }
}
