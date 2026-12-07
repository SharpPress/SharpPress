using Microsoft.Extensions.DependencyInjection;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class DependencyTests
    {
        private static IReadOnlyList<PluginRequirement> Needs(params (string Name, string? Min, bool Optional)[] items)
            => items.Select(item => new PluginRequirement(item.Name, item.Min, item.Optional)).ToList();

        [Theory]
        [InlineData("1.2.0", "1.0.0", true)]
        [InlineData("1.0.0", "1.0.0", true)]
        [InlineData("0.9.9", "1.0.0", false)]
        [InlineData("2", "1.5", true)]
        [InlineData("1.0.0-beta", "1.0.0", true)]
        [InlineData("v1.1", ">=1.1", true)]
        [InlineData(null, null, false)]
        [InlineData("1.0", null, true)]
        [InlineData("1.0", "not-a-version", true)]
        public void VersionsAreCompared(string? installed, string? minimum, bool expected)
        {
            Assert.Equal(expected, PluginDependencies.Satisfies(installed, minimum));
        }

        [Fact]
        public void OnlyHardRequirementsBlock()
        {
            var running = new Dictionary<string, string> { ["Shopper"] = "1.0.0" };
            var unmet = PluginDependencies.Unmet(Needs(("Shopper", "2.0.0", false), ("Stats", null, true), ("Mail", null, false)), name => running.GetValueOrDefault(name));

            Assert.Equal(new[] { "Shopper", "Mail" }, unmet.Select(item => item.Requirement.Name));
            Assert.Equal("1.0.0", unmet[0].InstalledVersion);
            Assert.Equal("Shopper 2.0.0+", unmet[0].Requirement.Describe());
        }

        [Fact]
        public void DependentsIncludeChainsAndBoundPlugins()
        {
            var plugins = new List<(string, IReadOnlyList<PluginRequirement>, IReadOnlyCollection<string>)>
            {
                ("Shopper", Needs(), Array.Empty<string>()),
                ("PayPal", Needs(("Shopper", "1.0", false)), Array.Empty<string>()),
                ("PayPalPro", Needs(("PayPal", null, false)), Array.Empty<string>()),
                ("Stats", Needs(("Shopper", null, true)), Array.Empty<string>()),
                ("Bound", Needs(("Shopper", null, true)), new[] { "Shopper" })
            };

            Assert.Equal(new[] { "PayPal", "Bound", "PayPalPro" }, PluginDependencies.Dependents("Shopper", plugins, includeOptional: false));
            Assert.Contains("Stats", PluginDependencies.Dependents("Shopper", plugins, includeOptional: true));
            Assert.Empty(PluginDependencies.Dependents("PayPalPro", plugins, includeOptional: true));
        }

        [Fact]
        public void CyclesAreFound()
        {
            var cycles = PluginDependencies.Cycles(new (string, IReadOnlyList<PluginRequirement>)[]
            {
                ("A", Needs(("B", null, false))),
                ("B", Needs(("A", null, false))),
                ("C", Needs(("A", null, false), ("Missing", null, false))),
                ("D", Needs(("C", null, true)))
            });

            Assert.Single(cycles);
            Assert.Equal(new[] { "A", "B" }, cycles[0]);
        }

        [Fact]
        public void ThemeMapsBecomeRequirements()
        {
            var requirements = PluginDependencies.FromMap(new Dictionary<string, string> { ["Shopper"] = "1.0.0", ["Cart"] = "*" }, new Dictionary<string, string> { ["Shopper"] = "2.0", ["Reviews"] = "" });

            Assert.Equal(3, requirements.Count);
            Assert.False(requirements.Single(item => item.Name == "Shopper").Optional);
            Assert.Null(requirements.Single(item => item.Name == "Cart").MinVersion);
            Assert.True(requirements.Single(item => item.Name == "Reviews").Optional);
        }

        [Fact]
        public void AttributesAreRead()
        {
            var requirements = PluginDependencies.Read(typeof(SampleAddon.SampleAddonPlugin).Assembly);

            Assert.Contains(requirements, item => item.Name == "SamplePlugin" && item.MinVersion == "2.0.0" && !item.Optional);
            Assert.Contains(requirements, item => item.Name == "SiteStats" && item.Optional);
        }

        public interface IGateway
        {
            string Id { get; }
        }

        private sealed class Gateway : IGateway
        {
            public Gateway(string id) => Id = id;
            public string Id { get; }
        }

        [Fact]
        public async Task DirectorySharesServicesAndMessagesAndCleansUpByOwner()
        {
            var interop = new PluginInterop();
            interop.UseRunningPlugins(() => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Shopper"] = "1.2.0", ["PayPal"] = "1.0.0" });
            var tracked = new List<IDisposable>();
            var paypal = new PluginDirectory(interop, "PayPal", tracked.Add);
            var stripe = new PluginDirectory(interop, "Stripe", _ => { });
            var shopper = new PluginDirectory(interop, "Shopper", _ => { });
            var changes = 0;
            shopper.OnChanged(() => changes++);

            paypal.Provide<IGateway>(new Gateway("paypal"), "paypal");
            var stripeRegistration = stripe.Provide<IGateway>(new Gateway("stripe"));
            paypal.Handle("cart.total", payload => Task.FromResult<object?>(new { total = 42 }));
            stripe.Handle("cart.total", payload => Task.FromResult<object?>(new { total = 7 }));

            Assert.Equal(new[] { "paypal", "stripe" }, shopper.GetAll<IGateway>().Select(gateway => gateway.Id));
            Assert.Equal("paypal", shopper.Get<IGateway>("paypal")!.Id);
            Assert.Equal("stripe", shopper.Get<IGateway>()!.Id);
            Assert.Null(shopper.Get<string>());
            Assert.Equal(new[] { "PayPal", "Shopper" }, shopper.Running);
            Assert.True(shopper.IsRunning("paypal"));
            Assert.Equal("1.2.0", paypal.VersionOf("Shopper"));
            Assert.Null(paypal.VersionOf("Nope"));

            var total = await shopper.CallAsync<TotalReply>("cart.total");
            Assert.Equal(7, total!.Total);
            Assert.Equal(2, (await shopper.BroadcastAsync("cart.total")).Count);
            Assert.Null(await shopper.CallAsync("unknown"));
            Assert.Equal(2, changes);

            stripeRegistration.Dispose();
            stripeRegistration.Dispose();
            interop.RemoveOwner("Stripe");
            Assert.Equal(new[] { "paypal" }, shopper.GetAll<IGateway>().Select(gateway => gateway.Id));
            Assert.Equal(42, (await shopper.CallAsync<TotalReply>("cart.total"))!.Total);

            foreach (var registration in tracked)
                registration.Dispose();
            Assert.Empty(shopper.GetAll<IGateway>());
            Assert.Null(await shopper.CallAsync("cart.total"));
            Assert.Equal(new[] { "Shopper" }, interop.ProvidersOf<IGateway>().DefaultIfEmpty("Shopper"));
        }

        private sealed class TotalReply
        {
            public int Total { get; set; }
        }

        [Fact]
        public void ConvertHandlesTypedAndJsonValues()
        {
            Assert.Equal(5, PluginInterop.Convert<int>(5));
            Assert.Null(PluginInterop.Convert<string>(null));
            Assert.Equal(3, PluginInterop.Convert<TotalReply>(new { total = 3 })!.Total);
            Assert.Equal(4, PluginInterop.Convert<TotalReply>(System.Text.Json.JsonDocument.Parse("""{"Total":4}""").RootElement)!.Total);
        }

        [Fact]
        public void ThemesThatNeedAMissingPluginCannotBeActive()
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            Directory.CreateDirectory(Path.Combine(root, "default"));
            Directory.CreateDirectory(Path.Combine(root, "shop"));
            File.WriteAllText(Path.Combine(root, "default", "theme.json"), """{ "id": "default", "name": "d", "version": "1.0.0" }""");
            File.WriteAllText(Path.Combine(root, "shop", "theme.json"), """{ "id": "shop", "name": "s", "version": "1.0.0", "parent": "default", "requires": { "Shopper": "1.0.0" }, "suggests": { "Reviews": "*" } }""");
            var manager = new ThemeManager(root, new System.Version(9, 0, 0));
            var running = new Dictionary<string, string>();
            manager.PluginVersion = name => running.GetValueOrDefault(name);

            Assert.Contains(manager.ProblemsFor("shop"), problem => problem.Contains("Shopper 1.0.0+") && problem.Contains("not installed"));
            Assert.Throws<InvalidOperationException>(() => manager.Activate("shop"));

            running["Shopper"] = "0.5.0";
            Assert.Contains(manager.ProblemsFor("shop"), problem => problem.Contains("version 0.5.0"));

            running["Shopper"] = "1.1.0";
            manager.Activate("shop");
            Assert.Equal("shop", manager.Active.Id);
            Assert.Equal(2, manager.RequirementsOf(manager.Find("shop")!).Count);

            running.Remove("Shopper");
            Assert.Equal("default", manager.Active.Id);
            Assert.Equal("shop", manager.ActiveId);

            var view = new ThemeView { PluginVersion = name => running.GetValueOrDefault(name) };
            running["Reviews"] = "2.0";
            Assert.True(view.HasPlugin("Reviews"));
            Assert.False(view.HasPlugin("Reviews", "3.0"));
            Directory.Delete(root, true);
        }

        [Fact]
        public void PersianUsesNativeDigitsAndEnglishDoesNot()
        {
            var fa = new System.Globalization.CultureInfo("fa-IR");
            var en = new System.Globalization.CultureInfo("en-US");

            Assert.Equal("۱۲۳", SharpPress.Localization.CultureFormat.Number(123, fa));
            Assert.Equal("1,234.5", SharpPress.Localization.CultureFormat.Number(1234.5, en, "N1"));
            Assert.Equal("v۲ ok", SharpPress.Localization.CultureFormat.Digits("v2 ok", fa));
            Assert.DoesNotContain(SharpPress.Localization.CultureFormat.Date(new DateTime(2026, 3, 21), fa), c => c >= '0' && c <= '9');
            Assert.Equal("text", SharpPress.Localization.CultureFormat.Value("text", fa));
            Assert.Equal(string.Empty, SharpPress.Localization.CultureFormat.Value(null, fa));

            var translator = new SharpPress.Services.Localization.Translator(new SharpPress.Services.Localization.TranslationRegistry(Path.Combine(Path.GetTempPath(), "sp-empty-lang")), new[] { "core" }, fa);
            Assert.Equal("۵", translator.Number(5));
            Assert.Equal("x ۷", translator.Get("x {n}", new { n = 7 }));
        }

        [Theory]
        [InlineData("Server/lang")]
        [InlineData("Server/Themes/default/lang")]
        public void PersianHasEveryEnglishKey(string folder)
        {
            var root = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(root, "SharpPress.sln")))
                root = Path.GetDirectoryName(root)!;

            static IEnumerable<string> Keys(System.Text.Json.JsonElement element, string prefix)
                => element.ValueKind == System.Text.Json.JsonValueKind.Object
                    ? element.EnumerateObject().SelectMany(property => Keys(property.Value, prefix + "." + property.Name))
                    : new[] { prefix };

            var english = Keys(System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, folder, "en.json"))).RootElement, "");
            var persian = Keys(System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, folder, "fa.json"))).RootElement, "").ToHashSet();

            var missing = english.Where(key => !persian.Contains(key)).ToList();
            Assert.True(missing.Count == 0, "Missing in fa.json: " + string.Join(", ", missing));
        }

        [Fact]
        public void PluginsShipTheirOwnTranslations()
        {
            var target = Path.Combine(Path.GetTempPath(), "sp-plugin-lang-" + Guid.NewGuid().ToString("N"));
            var registry = new SharpPress.Services.Localization.TranslationRegistry(Path.Combine(target, "missing-core"));
            Assert.Null(registry.RegisterPlugin("SampleAddon", typeof(SampleAddon.SampleAddonPlugin).Assembly, target + "-none"));

            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "old.json"), "{}");
            using (registry.RegisterPlugin("SamplePlugin", typeof(SamplePlugin.SampleDemoPlugin).Assembly, target))
            {
                Assert.True(File.Exists(Path.Combine(target, "fa.json")));
                Assert.False(File.Exists(Path.Combine(target, "old.json")));
                var persian = new SharpPress.Services.Localization.Translator(registry, new[] { "plugin:SamplePlugin", "core" }, new System.Globalization.CultureInfo("fa"));
                Assert.Equal("بررسی امکانات نمونه", persian["sample.menu"]);
                Assert.Equal("sample.menu", registry.ForPlugin("Other")["sample.menu"]);

                var previous = System.Globalization.CultureInfo.CurrentUICulture;
                System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("fa");
                try
                {
                    Assert.Equal("بررسی امکانات نمونه", new AdminMenuItem { ResponsiblePlugin = "SamplePlugin", Name = "sample.menu" }.Label(registry));
                    var core = new SharpPress.Services.Localization.TranslationRegistry();
                    using (core.RegisterPlugin("SamplePlugin", typeof(SamplePlugin.SampleDemoPlugin).Assembly, target + "-core"))
                        Assert.Equal("تنظیمات نمونه", new AdminMenuItem { ResponsiblePlugin = "SamplePlugin", Name = "Sample", LabelKey = "core.admin.plugins.settingsMenu" }.Label(core));
                    Directory.Delete(target + "-core", true);
                }
                finally
                {
                    System.Globalization.CultureInfo.CurrentUICulture = previous;
                }
            }

            Directory.Delete(target, true);
        }

        private static byte[] Zip(params (string Name, byte[] Data)[] files)
        {
            using var buffer = new MemoryStream();
            using (var archive = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                foreach (var (name, data) in files)
                {
                    using var stream = archive.CreateEntry(name).Open();
                    stream.Write(data);
                }
            }

            return buffer.ToArray();
        }

        [Fact]
        public void ZipPackagesFindTheirPluginAndFiles()
        {
            var addon = File.ReadAllBytes(typeof(SampleAddon.SampleAddonPlugin).Assembly.Location);
            var sample = File.ReadAllBytes(typeof(SamplePlugin.SampleDemoPlugin).Assembly.Location);
            var text = System.Text.Encoding.UTF8.GetBytes("hi");

            var package = PackageManager.FromZip(Zip(("SampleAddon/SampleAddon.dll", addon), ("SampleAddon/assets/logo.svg", text), ("SampleAddon/.git/x", text), ("SampleAddon/Helper.dll", text)), out var error);
            Assert.Null(error);
            Assert.Equal("SampleAddon", package!.Name);
            Assert.Equal(new[] { "assets/logo.svg", "Helper.dll" }, package.FileDataList.Keys.OrderBy(key => key));

            Assert.Null(PackageManager.FromZip(Zip(("readme.txt", text)), out error));
            Assert.Equal("core.admin.plugins.package.noPlugin", error);
            Assert.Null(PackageManager.FromZip(Zip(("SampleAddon.dll", addon), ("SamplePlugin.dll", sample)), out error));
            Assert.Equal("core.admin.plugins.package.manyPlugins", error);
            Assert.Null(PackageManager.FromZip(Zip(("SampleAddon.dll", addon), ("../evil.txt", text)), out error));
            Assert.Equal("core.admin.plugins.package.badPath", error);
            Assert.Null(PackageManager.FromZip(text, out error));
            Assert.Equal("core.admin.plugins.package.invalid", error);
        }

        [Fact]
        public void ThumbnailsKeepTheShapeAndBrokenFilesAreReported()
        {
            var folder = Directory.CreateTempSubdirectory().FullName;
            var source = Path.Combine(folder, "wide.png");
            using (var bitmap = new SkiaSharp.SKBitmap(600, 300))
            {
                bitmap.Erase(SkiaSharp.SKColors.SteelBlue);
                using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
                using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(source, data.ToArray());
            }

            var thumb = Path.Combine(folder, "thumb.jpg");
            Assert.Equal("thumb.jpg", SharpPress.Services.General.ImageTools.Thumbnail(source, thumb, 150));

            Assert.Equal((600, 300), SharpPress.Services.General.ImageTools.Dimensions(source));
            Assert.Equal((150, 75), SharpPress.Services.General.ImageTools.Dimensions(thumb));

            var broken = Path.Combine(folder, "broken.png");
            File.WriteAllText(broken, "not an image");
            Assert.Equal((0, 0), SharpPress.Services.General.ImageTools.Dimensions(broken));
            Assert.Throws<InvalidDataException>(() => SharpPress.Services.General.ImageTools.Thumbnail(broken, thumb, 150));
            Directory.Delete(folder, true);
        }

        public sealed class CachedThing
        {
            public string Name { get; set; } = string.Empty;
        }

        [Fact]
        public void NewtonsoftAttributeCachesArePurged()
        {
            Newtonsoft.Json.JsonConvert.SerializeObject(new CachedThing());
            var getter = typeof(Newtonsoft.Json.JsonConvert).Assembly.GetType("Newtonsoft.Json.Serialization.CachedAttributeGetter`1")!.MakeGenericType(typeof(Newtonsoft.Json.JsonContainerAttribute));
            var store = getter.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)[0].GetValue(null)!;

            bool Contains() => store.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Select(field => field.GetValue(store))
                .OfType<System.Collections.IDictionary>()
                .Any(dictionary => dictionary.Contains(typeof(CachedThing)));

            Assert.True(Contains());

            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection().BuildServiceProvider();
            new RazorCacheCleaner(services, new Logger(Path.Combine(Path.GetTempPath(), "sharppress-tests"))).Purge(typeof(CachedThing).Assembly);

            Assert.False(Contains());
        }
    }
}
