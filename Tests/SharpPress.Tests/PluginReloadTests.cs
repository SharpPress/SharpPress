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
        public void ResetViewsReportsWhenRazorIsMissing()
        {
            var services = new ServiceCollection().BuildServiceProvider();

            Assert.False(new RazorCacheCleaner(services, Log).ResetViews());
        }
    }
}
