using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Pages;
using SharpPress.Plugins;
using SharpPress.Services;

namespace SharpPress.Tests
{
    public class PluginIconTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        [Fact]
        public void IconsAreFoundBesideThePluginInItsOwnFolder()
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            var own = Directory.CreateDirectory(Path.Combine(root, "plugins", "Shop")).FullName;
            var flat = Path.Combine(root, "plugins");
            File.WriteAllText(Path.Combine(flat, "icon.svg"), "<svg/>");

            Assert.Null(PluginsModel.IconFile(Path.Combine(own, "Shop.dll")));
            File.WriteAllText(Path.Combine(own, "icon.png"), "png");
            Assert.EndsWith("icon.png", PluginsModel.IconFile(Path.Combine(own, "Shop.dll")));
            File.WriteAllText(Path.Combine(own, "icon.svg"), "<svg/>");
            Assert.EndsWith("icon.svg", PluginsModel.IconFile(Path.Combine(own, "Shop.dll")));

            Assert.Null(PluginsModel.IconFile(Path.Combine(flat, "Flat.dll")));
            Assert.Null(PluginsModel.IconFile(null));
            Assert.Null(PluginsModel.IconFile(Path.Combine(root, "missing", "x.dll")));
            Assert.Equal("image/svg+xml", PluginsModel.IconTypes["ICON.SVG"]);
            Directory.Delete(root, true);
        }

        [Fact]
        public async Task IconRequestsNeedAnAdminAndAKnownPlugin()
        {
            var provider = new ServiceCollection().BuildServiceProvider();
            var manager = new PluginManager(Log, Fake<IEventBus>.Create().Instance, provider, provider.GetRequiredService<IServiceScopeFactory>(), new AdminMenuService(), new PluginActionDescriptorChangeProvider(), new PluginStateService(), new PluginInterop());

            var admin = PageHarness.Prepare(new PluginsModel(PageHarness.Users(true), manager), PageHarness.Services());
            Assert.IsType<NotFoundResult>(await admin.OnGetIconAsync("Missing"));
            Assert.IsType<NotFoundResult>(await admin.OnGetIconAsync(null!));
            Assert.Null(admin.IconUrl("Missing", null));

            var user = PageHarness.Prepare(new PluginsModel(PageHarness.Users(false), manager), PageHarness.Services());
            Assert.IsType<ForbidResult>(await user.OnGetIconAsync("Missing"));
        }

        [Fact]
        public void IconUrlsCarryTheFileVersion()
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            var own = Directory.CreateDirectory(Path.Combine(root, "plugins", "Shop")).FullName;
            File.WriteAllText(Path.Combine(own, "icon.svg"), "<svg/>");
            var provider = new ServiceCollection().BuildServiceProvider();
            var manager = new PluginManager(Log, Fake<IEventBus>.Create().Instance, provider, provider.GetRequiredService<IServiceScopeFactory>(), new AdminMenuService(), new PluginActionDescriptorChangeProvider(), new PluginStateService(), new PluginInterop());
            var page = new PluginsModel(PageHarness.Users(true), manager);

            Assert.StartsWith("/admin/plugins?handler=Icon&name=My%20Shop&v=", page.IconUrl("My Shop", Path.Combine(own, "Shop.dll")));
            Directory.Delete(root, true);
        }
    }
}
