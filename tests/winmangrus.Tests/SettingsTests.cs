using FluentAssertions;
using Xunit;

namespace Winmangrus.Tests;

// Settings.FilePath is static: all tests that touch it live in this class, which xUnit runs sequentially.
public sealed class SettingsTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("winmangrus-tests-").FullName;

    public SettingsTests() => Settings.FilePath = Path.Combine(_dir, "winmangrus.json");

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "High")]
    public void Saved_settings_load_back_unchanged()
    {
        var s = new Settings { AutoRestore = false, DesktopHotkeys = [1, 3], DesktopIndicator = DesktopIndicator.Digit, IndicatorHintShown = true };
        s.Profiles.Add(new Profile
        {
            Name = "Home", Monitors = "0,0,1920x1080",
            Windows = [new SavedWindow { Exe = "a.exe", Class = "C", Title = "Окно", Left = -5, Top = 1, Right = 800, Bottom = 600, State = WindowState.Maximized }],
        });

        s.Save();

        Settings.Load().Should().BeEquivalentTo(s);
        Directory.GetFiles(_dir).Should().ContainSingle("the temp file is renamed into place");
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "High")]
    public void Broken_file_is_kept_as_bad_and_an_empty_configuration_is_used()
    {
        const string BROKEN = "{ \"profiles\": [ {";
        File.WriteAllText(Settings.FilePath, BROKEN);

        var s = Settings.Load();

        s.Profiles.Should().BeEmpty();
        File.ReadAllText(Settings.FilePath + ".bad").Should().Be(BROKEN);
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Medium")]
    public void Failed_save_leaves_no_temp_file()
    {
        Directory.CreateDirectory(Settings.FilePath); // a folder in place of the file makes the rename fail

        var save = () => new Settings().Save();

        save.Should().Throw<UnauthorizedAccessException>();
        Directory.GetFiles(_dir).Should().BeEmpty();
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Medium")]
    public void Find_ignores_case()
    {
        var s = new Settings { Profiles = [new Profile { Name = "Home Layout" }] };

        s.Find("home layout").Should().BeSameAs(s.Profiles[0]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Medium")]
    public void File_without_desktop_indicator_loads_with_off()
    {
        File.WriteAllText(Settings.FilePath, """{ "autoRestore": false }""");

        Settings.Load().DesktopIndicator.Should().Be(DesktopIndicator.Off);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [Trait("Priority", "High")]
    [InlineData("\"Ring\"")]
    [InlineData("\"7\"")]
    [InlineData("1")]
    [InlineData("{ \"a\": [1] }")]
    public void Unknown_desktop_indicator_reads_as_off_and_keeps_the_profiles(string value)
    {
        File.WriteAllText(Settings.FilePath, $$"""{ "desktopIndicator": {{value}}, "profiles": [ { "name": "Home" } ] }""");

        var s = Settings.Load();

        s.DesktopIndicator.Should().Be(DesktopIndicator.Off);
        s.Profiles.Should().ContainSingle(p => p.Name == "Home");
        File.Exists(Settings.FilePath + ".bad").Should().BeFalse();
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Medium")]
    public void Desktop_indicator_name_is_read_ignoring_case()
    {
        File.WriteAllText(Settings.FilePath, """{ "desktopIndicator": "badge" }""");

        Settings.Load().DesktopIndicator.Should().Be(DesktopIndicator.Badge);
    }
}
