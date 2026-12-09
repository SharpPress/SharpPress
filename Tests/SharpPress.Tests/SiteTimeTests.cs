using System.Globalization;
using SharpPress.Localization;
using Xunit;

namespace SharpPress.Tests
{
    [CollectionDefinition("SiteTime", DisableParallelization = true)]
    public sealed class SiteTimeCollection
    {
    }

    [Collection("SiteTime")]
    public sealed class SiteTimeTests : IDisposable
    {
        public void Dispose() => SiteTime.Use("UTC");

        [Fact]
        public void TimesAreShownInTheSiteZoneAndStoredInUtc()
        {
            Assert.True(SiteTime.Use("Asia/Tehran"));
            var utc = new DateTime(2026, 1, 15, 22, 0, 0, DateTimeKind.Utc);
            Assert.Equal(new DateTime(2026, 1, 16, 1, 30, 0), SiteTime.ToSite(utc));
            Assert.Equal(new DateTime(2026, 1, 16, 1, 30, 0), SiteTime.ToSite(DateTime.SpecifyKind(utc, DateTimeKind.Unspecified)));
            Assert.Equal(utc, SiteTime.FromSite(new DateTime(2026, 1, 16, 1, 30, 0)));
            Assert.Equal(DateTimeKind.Utc, SiteTime.FromSite(new DateTime(2026, 1, 16, 1, 30, 0)).Kind);
            Assert.Equal("2026-01-16T01:30", SiteTime.Input(utc));
            Assert.Equal(string.Empty, SiteTime.Input(null));

            var en = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("1/16/2026", CultureFormat.Date(utc, en, "d"));
            Assert.Equal(SiteTime.ToSite(utc.ToLocalTime()), SiteTime.ToSite(utc));
        }

        [Fact]
        public void UnknownOrEmptyZonesFallBackToUtc()
        {
            Assert.False(SiteTime.Use("Mars/Olympus"));
            Assert.Equal(TimeZoneInfo.Utc, SiteTime.Zone);
            Assert.True(SiteTime.Use(null));
            Assert.Equal(TimeZoneInfo.Utc, SiteTime.Zone);
            var utc = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            Assert.Equal(new DateTime(2026, 6, 1, 12, 0, 0), SiteTime.ToSite(utc));
        }

        [Fact]
        public void ATimeSkippedByDaylightSavingStillSaves()
        {
            Assert.True(SiteTime.Use("America/New_York"));
            var skipped = new DateTime(2026, 3, 8, 2, 30, 0);
            Assert.Equal(new DateTime(2026, 3, 8, 7, 30, 0, DateTimeKind.Utc), SiteTime.FromSite(skipped));
        }
    }
}
