using SharpPress.Pages;

namespace SharpPress.Tests
{
    public class SettingsTabsTests
    {
        [Theory]
        [InlineData(null, "general")]
        [InlineData("", "general")]
        [InlineData("   ", "general")]
        [InlineData("general", "general")]
        [InlineData("languages", "languages")]
        [InlineData(" Security ", "security")]
        [InlineData("ADVANCED", "advanced")]
        [InlineData("../etc", "general")]
        [InlineData("security'><script>", "general")]
        public void NormalizeAcceptsOnlyKnownTabs(string? tab, string expected)
        {
            Assert.Equal(expected, SettingsTabs.Normalize(tab));
        }
    }
}
