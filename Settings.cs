using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Winmangrus;

enum WindowState { Normal, Maximized, Minimized }

/// <summary>How the tray icon shows the current virtual desktop.</summary>
enum DesktopIndicator { Badge, Digit, Off }

sealed class SavedWindow
{
    public string Exe { get; set; } = "";
    public string Class { get; set; } = "";
    public string Title { get; set; } = "";
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }
    public WindowState State { get; set; }
}

sealed class Profile
{
    public string Name { get; set; } = "";
    /// <summary>Monitor layout at save time; auto-restore picks the profile that matches the current one.</summary>
    public string Monitors { get; set; } = "";
    public List<SavedWindow> Windows { get; set; } = [];
}

sealed class Settings
{
    public bool AutoRestore { get; set; } = true;
    /// <summary>Desktop numbers (1-9) whose Ctrl+N hotkey switches to that virtual desktop.</summary>
    public List<int> DesktopHotkeys { get; set; } = [];
    [JsonConverter(typeof(DesktopIndicatorConverter))]
    public DesktopIndicator DesktopIndicator { get; set; } = DesktopIndicator.Off;
    /// <summary>Whether the user was told, on enabling a desktop hotkey, that the tray icon can show the desktop number.</summary>
    public bool IndicatorHintShown { get; set; }
    public List<Profile> Profiles { get; set; } = [];

    // Relaxed escaping keeps non-ASCII window titles readable in the file.
    static readonly SettingsJson Json = new(new JsonSerializerOptions(SettingsJson.Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    internal static string FilePath { get; set; } = Path.Combine(AppContext.BaseDirectory, "winmangrus.json"); // settable for tests

    public Profile? Find(string name) => Profiles.Find(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static Settings Load()
    {
        if (!File.Exists(FilePath)) return new();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(FilePath), Json.Settings) ?? new();
        }
        catch (JsonException)
        {
            // Keep the broken file for manual recovery instead of silently overwriting it on the next save.
            File.Copy(FilePath, FilePath + ".bad", true);
            return new();
        }
    }

    public void Save()
    {
        // One temp file per process: the tray and a command-line run may save at the same time.
        var tmp = $"{FilePath}.{Environment.ProcessId}.tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json.Settings));
            File.Move(tmp, FilePath, true);
        }
        catch
        {
            File.Delete(tmp);
            throw;
        }
    }
}

/// <summary>Reads a value it does not know (written by a newer version, or edited by hand) as Off instead of failing the whole file.</summary>
sealed class DesktopIndicatorConverter : JsonConverter<DesktopIndicator>
{
    public override DesktopIndicator Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        reader.Skip(); // no-op for a single token; skips an object or array
        return Enum.TryParse(text, true, out DesktopIndicator v) && Enum.IsDefined(v) && !int.TryParse(text, out _) ? v : DesktopIndicator.Off;
    }

    public override void Write(Utf8JsonWriter writer, DesktopIndicator value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Settings))]
partial class SettingsJson : JsonSerializerContext;

static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "winmangrus";
    static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) as string == Command;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, false);
        }
    }
}
