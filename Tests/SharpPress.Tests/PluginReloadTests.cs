using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Razor.Compilation;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Services;
using Xunit;

namespace SharpPress.Tests
{
    public class PluginReloadTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private sealed class Record
        {
        }

        [Fact]
        public void OnlyTheCurrentWaitingRecordIsRetried()
        {
            var current = new Record();
            var replaced = new Record();
            var records = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase) { ["Zibal Gateway"] = current };

            Assert.True(PluginDependencies.StillWaiting(records, "Zibal Gateway", current, true, false, 1));
            Assert.False(PluginDependencies.StillWaiting(records, "Zibal Gateway", replaced, true, false, 1));
            Assert.False(PluginDependencies.StillWaiting(records, "Zibal Gateway", current, true, true, 1));
            Assert.False(PluginDependencies.StillWaiting(records, "Zibal Gateway", current, false, false, 1));
            Assert.False(PluginDependencies.StillWaiting(records, "Zibal Gateway", current, true, false, 0));
            Assert.False(PluginDependencies.StillWaiting(records, "Other", current, true, false, 1));
        }

        [Fact]
        public async Task ResetViewsMakesTheCompilerSeeNewPluginViews()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddRazorPages();
            using var app = builder.Build();
            var services = app.Services;
            var compiler = services.GetRequiredService<IViewCompilerProvider>().GetCompiler();
            var parts = services.GetRequiredService<ApplicationPartManager>();
            var field = compiler.GetType().GetField("_compiledViews", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

            await compiler.CompileAsync("/Pages/_Missing.cshtml");
            Assert.NotNull(field.GetValue(compiler));

            parts.ApplicationParts.Add(new CompiledRazorAssemblyPart(typeof(PluginReloadTests).Assembly));
            Assert.True(new RazorCacheCleaner(services, Log).ResetViews());

            Assert.Null(field.GetValue(compiler));
            Assert.NotNull(services.GetRequiredService<IRazorViewEngine>());
        }

        [Fact]
        public void RoutesCanBeReadWhileAChangeIsAnnounced()
        {
            var routes = new SharpPress.Plugins.PluginEndpointDataSource(new ServiceCollection().BuildServiceProvider(), Log);
            var counts = new List<int>();
            void Watch() => routes.GetChangeToken().RegisterChangeCallback(_ =>
            {
                Watch();
                var read = Task.Run(() => routes.Endpoints.Count);
                counts.Add(read.Wait(TimeSpan.FromSeconds(5)) ? read.Result : -1);
            }, null);
            Watch();

            var endpoint = routes.Add("Shop", "GET", "/shop", () => "ok", null);
            Assert.Throws<InvalidOperationException>(() => routes.Add("Other", "GET", "/SHOP", () => "ok", null));
            routes.Remove(endpoint);
            routes.Remove(endpoint);

            Assert.Equal(new[] { 1, 0 }, counts);
            Assert.Empty(routes.Endpoints);
        }

        [Fact]
        public void PurgeEmptiesTheModelMetadataCache()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddRazorPages();
            using var app = builder.Build();
            var provider = app.Services.GetRequiredService<Microsoft.AspNetCore.Mvc.ModelBinding.IModelMetadataProvider>();
            var before = provider.GetMetadataForType(typeof(SharpPress.Models.Post));
            Assert.Same(before, provider.GetMetadataForType(typeof(SharpPress.Models.Post)));
            var cleaner = new RazorCacheCleaner(app.Services, Log);

            cleaner.Purge();
            Assert.Same(before, provider.GetMetadataForType(typeof(SharpPress.Models.Post)));

            cleaner.Purge(typeof(PluginReloadTests).Assembly, typeof(SamplePlugin.SampleDemoPlugin).Assembly);
            Assert.NotSame(before, provider.GetMetadataForType(typeof(SharpPress.Models.Post)));
        }

        [Fact]
        public void ResetViewsReportsWhenRazorIsMissing()
        {
            var services = new ServiceCollection().BuildServiceProvider();

            Assert.False(new RazorCacheCleaner(services, Log).ResetViews());
        }
    }
}
