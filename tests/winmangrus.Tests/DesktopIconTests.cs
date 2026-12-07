using FluentAssertions;
using Xunit;

namespace Winmangrus.Tests;

public sealed class DesktopIconTests
{
    [Theory]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Medium")]
    [InlineData(0, 0, false)]  // cut corner
    [InlineData(9, 9, false)]  // cut corner
    [InlineData(0, 5, true)]   // edge middle
    [InlineData(5, 0, true)]
    [InlineData(5, 5, true)]   // center
    [InlineData(1, 1, true)]   // inside the rounding
    [InlineData(10, 5, false)] // outside the square
    [InlineData(-1, 5, false)]
    public void Rounded_square_of_side_10_and_radius_2_contains_the_right_pixels(int x, int y, bool inside)
    {
        DesktopIcon.InRoundedSquare(x, y, 10, 2).Should().Be(inside);
    }

    [Theory]
    [Trait("Category", "Unit")]
    [Trait("Priority", "Low")]
    [InlineData(16, 10)]
    [InlineData(24, 15)]
    [InlineData(32, 20)]
    public void Badge_takes_five_eighths_of_the_icon(int size, int side)
    {
        DesktopIcon.BadgeSide(size).Should().Be(side);
    }
}
