using DosyaAra.App.Controls;

namespace DosyaAra.Tests;

public sealed class RadarTests
{
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(9, 9)]
    [InlineData(10, 10)]
    [InlineData(1_000, 12)]
    [InlineData(int.MaxValue, 14)]
    public void Blip_count_stays_readable(int found, int expected) => Assert.Equal(expected, Radar.NoktaSayisi(found));
}
