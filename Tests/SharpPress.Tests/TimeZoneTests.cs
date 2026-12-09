using SharpPress.Services;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class TimeZoneTests
    {
        private static readonly DateTime Winter = new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void TheListHasManyZonesSortedByOffsetWithReadableLabels()
        {
            var choices = TimeZones.Choices(at: Winter);
            Assert.True(choices.Count > 80);
            Assert.Equal(choices.OrderBy(choice => choice.Offset).Select(choice => choice.Offset), choices.Select(choice => choice.Offset));
            Assert.Equal("(UTC+03:30) Asia/Tehran", choices.Single(choice => choice.Id == "Asia/Tehran").Label);
            Assert.Equal("(UTC-05:00) America/New York", choices.Single(choice => choice.Id == "America/New_York").Label);
            Assert.Equal("(UTC) UTC", choices.Single(choice => choice.Id == "UTC").Label);
            Assert.Equal(choices.Count, choices.Select(choice => choice.Id).Distinct().Count());
        }

        [Fact]
        public void ASavedZoneOutsideTheListStaysSelectable()
        {
            Assert.Contains(TimeZones.Choices("Asia/Kolkata", Winter), choice => choice.Id == "Asia/Kolkata");
            Assert.Equal("(UTC+04:00) Indian/Mauritius", TimeZones.Choices("Indian/Mauritius", Winter).Single(choice => choice.Id == "Indian/Mauritius").Label);
            Assert.Equal("Mars/Olympus", TimeZones.Choices("Mars/Olympus", Winter).Single(choice => choice.Id == "Mars/Olympus").Label);
        }

        [Theory]
        [InlineData("Asia/Tehran", true)]
        [InlineData("UTC", true)]
        [InlineData("Mars/Olympus", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlyRealZonesAreSaved(string? id, bool known) => Assert.Equal(known, TimeZones.IsKnown(id));
    }
}
