using AutoFixture;
using FluentAssertions;
using Xunit;

namespace Winmangrus.Tests;

public class MatchTests
{
    readonly Fixture _fixture = new();

    SavedWindow Saved(string exe, string cls, string title, int left = 10, int top = 20, int right = 410, int bottom = 320) =>
        new() { Exe = exe, Class = cls, Title = title, Left = left, Top = top, Right = right, Bottom = bottom };

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "High")]
    public void Exact_title_wins_over_an_earlier_window_of_the_same_class()
    {
        string exe = _fixture.Create<string>(), cls = _fixture.Create<string>();
        var saved = Saved(exe, cls, "Inbox");
        var live = new List<LiveWindow> { new(1, exe, cls, "Other"), new(2, exe, cls, "Inbox") };

        var pairs = Layout.Match([saved], live);

        pairs.Should().ContainSingle().Which.Should().Be(((nint)2, saved));
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "High")]
    public void Falls_back_to_program_and_class_when_no_title_matches()
    {
        string cls = _fixture.Create<string>();
        var saved = Saved("App.EXE", cls, "Old title");
        var live = new List<LiveWindow> { new(7, "app.exe", cls, "New title") };

        Layout.Match([saved], live).Should().ContainSingle().Which.Handle.Should().Be(7);
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "High")]
    public void Exact_titles_are_paired_before_the_fallback_takes_a_window()
    {
        string exe = _fixture.Create<string>(), cls = _fixture.Create<string>();
        var renamed = Saved(exe, cls, "Renamed since");
        var exact = Saved(exe, cls, "B");
        var live = new List<LiveWindow> { new(1, exe, cls, "A"), new(2, exe, cls, "B") };

        var pairs = Layout.Match([renamed, exact], live);

        pairs.Should().BeEquivalentTo([((nint)2, exact), ((nint)1, renamed)]);
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Medium")]
    public void A_live_window_is_used_once()
    {
        string exe = _fixture.Create<string>(), cls = _fixture.Create<string>();
        var live = new List<LiveWindow> { new(3, exe, cls, "T") };

        Layout.Match([Saved(exe, cls, "T"), Saved(exe, cls, "T")], live).Should().ContainSingle();
    }

    [Fact]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Medium")]
    public void Another_window_class_is_not_matched()
    {
        string exe = _fixture.Create<string>();
        var live = new List<LiveWindow> { new(3, exe, "ClassB", "T") };

        Layout.Match([Saved(exe, "ClassA", "T")], live).Should().BeEmpty();
    }

    [Theory]
    [Trait("Category", "Unit")]
    [Trait("Priority", "High")]
    [InlineData(0, 0, 0, 0)]       // captured from a window closed before saving
    [InlineData(100, 100, 100, 500)] // zero width
    [InlineData(100, 100, 500, 50)]  // negative height
    public void Entry_with_an_empty_rectangle_is_not_applied(int left, int top, int right, int bottom)
    {
        string exe = _fixture.Create<string>(), cls = _fixture.Create<string>();
        var live = new List<LiveWindow> { new(5, exe, cls, "T") };

        Layout.Match([Saved(exe, cls, "T", left, top, right, bottom)], live).Should().BeEmpty();
    }
}
