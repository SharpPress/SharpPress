using SharpPress.Plugins;
using SharpPress.Services;
using Xunit;

namespace SharpPress.Tests
{
    public class PluginVersionTests
    {
        [Theory]
        [InlineData("2.3.3", "2.1.1", "2.3.3", true)]
        [InlineData("2.3.3", "2.3.3", "2.3.3", false)]
        [InlineData("2.3.3", "", "2.3.3", false)]
        [InlineData("1.0.0", "2.0.0", "2.0.0", false)]
        [InlineData("1.0.0", "", "1.0.0", false)]
        [InlineData(null, "2.0.0", "2.0.0", false)]
        [InlineData("", " 3.1.0 ", "3.1.0", false)]
        public void TheAssemblyVersionWinsUnlessItWasNeverSet(string? fromAssembly, string declared, string expected, bool warns)
        {
            var warnings = new List<string>();
            Assert.Equal(expected, PluginVersion.Pick(fromAssembly, declared, warnings.Add));
            Assert.Equal(warns, warnings.Count == 1);
            if (warns)
                Assert.Contains("declares version 2.1.1 but its assembly is 2.3.3", warnings[0]);
        }

        [Fact]
        public void AssemblyVersionsDropTheCommitSuffix()
        {
            var version = PluginVersion.OfAssembly(typeof(PluginVersion).Assembly);
            Assert.False(string.IsNullOrEmpty(version));
            Assert.DoesNotContain("+", version);
        }

        [Theory]
        [InlineData("2.3.2", "2.3.2", false)]
        [InlineData("2.3.2", "2.4.0", false)]
        [InlineData("2.3.2", "2.1.1", true)]
        [InlineData("2.3.2", null, true)]
        [InlineData("2.3.2", "", true)]
        public void UpdatesOnlySucceedWhenTheOfferedVersionLoaded(string offered, string? loaded, bool fails)
        {
            var problem = PluginStore.CheckLoadedVersion("DigiShop", offered, loaded);
            Assert.Equal(fails, problem != null);
            if (problem != null)
                Assert.Equal("core.admin.plugins.updateMismatch", problem.Key);
        }
    }
}
