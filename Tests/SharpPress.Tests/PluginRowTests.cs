using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Pages;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Tests
{
    public class PluginRowTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private static PluginsModel Create(bool admin)
        {
            var provider = new ServiceCollection().BuildServiceProvider();
            var manager = new PluginManager(Log, Fake<IEventBus>.Create().Instance, provider, provider.GetRequiredService<IServiceScopeFactory>(), new AdminMenuService(), new PluginActionDescriptorChangeProvider(), new PluginStateService(), new PluginInterop());
            var services = PageHarness.Services(registrations =>
            {
                registrations.AddSingleton(new ScreenOptionsStore(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json")));
                registrations.AddSingleton(new AutoUpdates(Fake<ISiteOptionStore>.Create().Instance));
            });
            return PageHarness.Prepare(new PluginsModel(PageHarness.Users(admin), manager), services);
        }

        [Fact]
        public async Task PluginHandlersReturnRowForHtmx()
        {
            var page = Create(true);
            Assert.IsType<RedirectToPageResult>(await page.OnPostEnableAsync("Missing"));
            Assert.True(page.StatusIsError);
            Assert.Contains("Missing", page.StatusMessage);

            page.HttpContext.Request.Headers["HX-Request"] = "true";
            var enable = Assert.IsType<ContentResult>(await page.OnPostEnableAsync("Missing"));
            Assert.Equal(string.Empty, enable.Content);
            Assert.Contains("sp-notice", page.HttpContext.Response.Headers["HX-Notice"].ToString());
            Assert.IsType<ContentResult>(await page.OnPostDisableAsync("Missing"));
            Assert.IsType<ContentResult>(await page.OnPostRemoveAsync("Missing"));
            Assert.IsType<NotFoundResult>(await page.OnPostAutoUpdateAsync("Missing", true));

            var guest = Create(false);
            Assert.IsType<RedirectToPageResult>(await guest.OnPostRemoveAsync("Missing"));
            Assert.IsType<RedirectToPageResult>(await guest.OnPostAutoUpdateAsync("Missing", true));
        }
    }
}
