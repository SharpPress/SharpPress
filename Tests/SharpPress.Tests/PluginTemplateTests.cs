using System.Text.Json;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.Localization;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class PluginTemplateTests
    {
        private static TemplatePlugin Plugin(string name, string? json = "[1]") => new()
        {
            Name = name,
            Content = json == null ? null : JsonDocument.Parse(json).RootElement.Clone()
        };

        private static object? Arg(LocalizedText text, string name) => text.Args!.GetType().GetProperty(name)!.GetValue(text.Args);

        [Theory]
        [InlineData("2.0.1", "2.1.1", true)]
        [InlineData("2.1.1", "2.1.1", false)]
        [InlineData("3.0.0", "2.1.1", false)]
        [InlineData("dev", "2.1.1", true)]
        [InlineData(null, "2.1.1", true)]
        [InlineData("2.0.1", "", false)]
        [InlineData("2.0.1", null, false)]
        [InlineData("2.0.1", "soon", false)]
        public void OlderInstalledPluginsAreUpdatedOnlyWhenTheTemplateAsks(string? installed, string? needed, bool tooOld)
            => Assert.Equal(tooOld, TemplateStore.IsTooOld(installed, needed));

        [Fact]
        public void PluginsWithSpacesInTheirNameAreInstalledToo()
        {
            var template = new SiteTemplate { Plugins = { Plugin("Bookings"), Plugin("Form Builder"), Plugin("SMS.ir Notifications"), Plugin(" ") } };
            Assert.Equal(new[] { "Bookings", "Form Builder", "SMS.ir Notifications" }, TemplateStore.NamedPlugins(template).Select(plugin => plugin.Name));
        }

        [Fact]
        public async Task HandlersReceiveTheContentAndTheUser()
        {
            var registry = new PluginTemplateRegistry();
            string? seenUser = null;
            var seenData = string.Empty;
            registry.Add("Shop", content =>
            {
                seenUser = content.User;
                seenData = content.Data.GetRawText();
                return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
            });

            Assert.Empty(await registry.ApplyAsync(new[] { Plugin("Shop", """{"items":2}""") }, "admin"));
            Assert.Equal("admin", seenUser);
            Assert.Equal("""{"items":2}""", seenData);
        }

        [Fact]
        public async Task ProblemsAreNamedAndPluginsWithoutContentAreIgnored()
        {
            var registry = new PluginTemplateRegistry();
            var calls = 0;
            registry.Add("Shop", _ =>
            {
                calls++;
                return Task.FromResult<IReadOnlyList<string>>(new[] { "Coupon SAVE is taken" });
            });

            var problems = await registry.ApplyAsync(new[] { Plugin("Shop"), Plugin("Shop", null), Plugin("Shop", "\"text\"") }, "admin");

            Assert.Equal(1, calls);
            var problem = Assert.Single(problems);
            Assert.Equal("core.admin.templates.pluginProblem", problem.Key);
            Assert.Equal("Shop", Arg(problem, "name"));
            Assert.Equal("Coupon SAVE is taken", Arg(problem, "message"));
        }

        [Fact]
        public async Task PluginsWithoutAHandlerAndFailingHandlersAreReportedByName()
        {
            var registry = new PluginTemplateRegistry();
            registry.Add("Broken", _ => throw new InvalidOperationException("boom"));

            var problems = await registry.ApplyAsync(new[] { Plugin("Old"), Plugin("Broken") }, "admin");

            Assert.Equal(new[] { "core.admin.templates.contentUnsupported", "core.admin.templates.pluginFailed" }, problems.Select(item => item.Key));
            Assert.Equal("Old", Arg(problems[0], "name"));
            Assert.Equal("Broken", Arg(problems[1], "name"));
        }

        [Fact]
        public async Task HandlersAreRemovedWhenTheRegistrationIsDisposed()
        {
            var registry = new PluginTemplateRegistry();
            var registration = registry.Add("Shop", _ => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>()));
            Assert.Empty(await registry.ApplyAsync(new[] { Plugin("Shop") }, "admin"));

            registration.Dispose();
            registration.Dispose();

            Assert.Equal("core.admin.templates.contentUnsupported", Assert.Single(await registry.ApplyAsync(new[] { Plugin("Shop") }, "admin")).Key);
        }
    }
}
