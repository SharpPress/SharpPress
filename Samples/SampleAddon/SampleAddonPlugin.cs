using Microsoft.AspNetCore.Http;
using SamplePlugin;
using SharpPress.Plugins;

[assembly: PluginApiVersion(2)]
[assembly: PluginDependency("SamplePlugin", MinVersion = "2.0.0")]
[assembly: PluginDependency("SiteStats", Optional = true)]

namespace SampleAddon
{
    public class SampleAddonPlugin : IPlugin
    {
        public string Name => "SampleAddon";
        public string Version => "1.0.0";
        public string Author => "SharpPress";
        public string? Description => "Shows how one plugin builds on another: it needs SamplePlugin and uses its greeter directly.";

        public Task OnLoadAsync(IPluginContext context)
        {
            var greeter = context.Plugins.Get<ISampleGreeter>()
                ?? throw new InvalidOperationException("SamplePlugin did not provide a greeter.");

            context.MapGet("/sample-addon/hello/{name}", (string name) => Results.Text($"{greeter.Greet(name)} (through SampleAddon)"));

            context.MapGet("/sample-addon/message/{name}", async (string name) =>
            {
                var reply = await context.Plugins.CallAsync<string>("sample.greet", new { name });
                return Results.Text(reply ?? "No plugin answered sample.greet.");
            });

            context.MapGet("/sample-addon/status", () => Results.Json(new
            {
                samplePlugin = context.Plugins.VersionOf("SamplePlugin"),
                siteStatsInstalled = context.Plugins.IsRunning("SiteStats"),
                running = context.Plugins.Running
            }));

            context.Logger.Log("SampleAddon loaded on top of SamplePlugin " + context.Plugins.VersionOf("SamplePlugin"));
            return Task.CompletedTask;
        }

        public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;

        public Task OnUnloadAsync() => Task.CompletedTask;
    }
}
