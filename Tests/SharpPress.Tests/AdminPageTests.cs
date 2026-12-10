using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Pages;
using SharpPress.Pages.Admin;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Localization;
using SharpPress.Services.Themes;
using static SharpPress.Tests.PageHarness;

namespace SharpPress.Tests
{
    public class AdminPageTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));
        private readonly string _root;
        private readonly ThemeManager _themes;
        private readonly ThemeSettingsStore _settings;
        private readonly ThemePreviewStore _previews = new();
        private readonly MenuStore _menus;
        private readonly WidgetRegistry _registry = new();
        private readonly WidgetStore _widgets;
        private readonly ThemeInstaller _installer;
        private readonly IServiceProvider _services;

        public AdminPageTests()
        {
            _root = Directory.CreateTempSubdirectory().FullName;
            var source = Path.Combine(AppContext.BaseDirectory, "themes", "default");
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(_root, "default", Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            _themes = new ThemeManager(_root, new System.Version(9, 0, 0));
            _settings = new ThemeSettingsStore(_themes);
            _menus = new MenuStore(_themes);
            _widgets = new WidgetStore(_themes, _registry);
            var renderer = new ThemeRenderer(_themes, Log);
            _installer = new ThemeInstaller(_themes, renderer);
            _services = PageHarness.Services(services =>
            {
                services.AddSingleton(new ScreenOptionsStore(Path.Combine(_root, "screen-options.json")));
                services.AddSingleton(Fake<ITaxonomyService>.Create().Instance);
                services.AddSingleton(Fake<IPostService>.Create().Instance);
                services.AddSingleton(provider => new ThemePages(_themes, _settings, renderer, new FilterPipeline(Log), new ServerConfig(), _previews, _menus, _widgets, Log, provider.GetRequiredService<TranslationRegistry>()));
            });
        }

        public void Dispose() => Directory.Delete(_root, true);

        private static byte[] ThemeZip(string id)
        {
            using var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                using var writer = new StreamWriter(archive.CreateEntry("theme.json").Open(), Encoding.UTF8);
                writer.Write($$"""{ "id": "{{id}}", "name": "{{id}}", "version": "1.0.0", "parent": "default" }""");
            }

            return stream.ToArray();
        }

        private static Dictionary<string, StringValues> Form(params (string Key, string Value)[] values)
            => values.GroupBy(value => value.Key).ToDictionary(group => group.Key, group => new StringValues(group.Select(value => value.Value).ToArray()));

        [Fact]
        public async Task NonAdminsAreSentToSignIn()
        {
            var customize = Prepare(new CustomizeModel(Users(false), _themes, _settings, _previews), _services);
            var themes = Prepare(new ThemesModel(Users(false), _themes, _installer, _settings, _previews), _services);
            var menus = Prepare(new MenusModel(Users(false), _menus, Fake<IPostService>.Create().Instance, Fake<ITaxonomyService>.Create().Instance), _services);
            var widgets = Prepare(new WidgetsModel(Users(false), _widgets, _registry, _menus), _services);

            Assert.IsType<RedirectToPageResult>(await customize.OnGetAsync());
            Assert.IsType<UnauthorizedResult>(await customize.OnPostPreviewAsync("x"));
            Assert.IsType<RedirectToPageResult>(await themes.OnGetAsync());
            Assert.IsType<RedirectToPageResult>(await themes.OnPostDeleteAsync("x"));
            Assert.IsType<RedirectToPageResult>(await menus.OnGetAsync(null));
            Assert.IsType<RedirectToPageResult>(await widgets.OnGetAsync());
            Assert.IsType<RedirectToPageResult>(await widgets.OnPostAddAsync("sidebar", "text"));
        }

        [Fact]
        public async Task CustomizePreviewsSavesAndResets()
        {
            var page = Prepare(new CustomizeModel(Users(true), _themes, _settings, _previews), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync());
            Assert.NotEmpty(page.Groups);
            Assert.Equal("SharpPress Default", page.ThemeT[page.Theme.Name]);

            var token = page.PreviewToken;
            page = Prepare(new CustomizeModel(Users(true), _themes, _settings, _previews), _services, Form(("setting.accent", "#123456"), ("setting.showSidebar", "false"), ("setting.showSidebar", "true")));
            Assert.IsType<JsonResult>(await page.OnPostPreviewAsync(token));
            Assert.Equal("#123456", _previews.Find(token)!.Overrides["accent"]);
            Assert.Equal("true", _previews.Find(token)!.Overrides["showSidebar"]);

            page = Prepare(new CustomizeModel(Users(true), _themes, _settings, _previews), _services, Form(("setting.fontSize", "99")));
            await page.OnPostSaveAsync();
            Assert.NotNull(FlashError(page));

            page = Prepare(new CustomizeModel(Users(true), _themes, _settings, _previews), _services, Form(("setting.accent", "#abcdef")));
            await page.OnPostSaveAsync();
            Assert.Equal("Theme settings saved.", Flash(page));
            Assert.Equal("#abcdef", _settings.EffectiveValues("default")["accent"]);

            await page.OnPostResetAsync();
            Assert.NotEqual("#abcdef", _settings.EffectiveValues("default")["accent"]);
        }

        [Fact]
        public async Task ThemesPageUploadsActivatesPreviewsAndDeletes()
        {
            var page = Prepare(new ThemesModel(Users(true), _themes, _installer, _settings, _previews), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync());
            Assert.Equal("default", page.ActiveId);
            Assert.Equal("/theme-assets/default/assets/icon.svg", ThemesModel.IconUrl(page.Themes[0]));

            await page.OnPostUploadAsync(null);
            Assert.Equal("Choose a theme .zip file to upload.", FlashError(page));

            var zip = ThemeZip("blue");
            await page.OnPostUploadAsync(new FormFile(new MemoryStream(zip), 0, zip.Length, "package", "blue.zip"));
            Assert.Contains("blue was installed", Flash(page));
            Assert.Null(ThemesModel.IconUrl(_themes.Find("blue")!));

            var preview = Assert.IsType<RedirectResult>(await page.OnPostPreviewAsync("blue"));
            Assert.Contains(ThemePreviewStore.QueryKey, preview.Url);
            await page.OnPostPreviewAsync("missing");
            Assert.NotNull(FlashError(page));

            await page.OnPostActivateAsync("missing");
            Assert.StartsWith("The theme was not activated", FlashError(page));
            await page.OnPostActivateAsync("blue");
            Assert.Equal("blue is now the active theme.", Flash(page));

            await page.OnPostDeleteAsync("blue");
            Assert.Equal("Activate another theme before deleting this one.", FlashError(page));
            _themes.Activate("default");
            await page.OnPostDeleteAsync("blue");
            Assert.Equal("The theme was deleted.", Flash(page));
        }

        [Fact]
        public async Task ThemesDeleteInPlaceWhenAskedByHtmx()
        {
            var page = Prepare(new ThemesModel(Users(true), _themes, _installer, _settings, _previews), _services);
            var zip = ThemeZip("green");
            await page.OnPostUploadAsync(new FormFile(new MemoryStream(zip), 0, zip.Length, "package", "green.zip"));
            page.Request.Headers["HX-Request"] = "true";

            var refused = Assert.IsType<ContentResult>(await page.OnPostDeleteAsync("default"));
            Assert.Equal("none", page.Response.Headers["HX-Reswap"].ToString());
            Assert.Contains("sp-notice-error", refused.Content);
            Assert.Contains("hx-swap-oob=\"afterbegin:#admin-notices\"", refused.Content);

            page.Response.Headers.Remove("HX-Reswap");
            var deleted = Assert.IsType<ContentResult>(await page.OnPostDeleteAsync("green"));
            Assert.False(page.Response.Headers.ContainsKey("HX-Reswap"));
            Assert.Contains("sp-notice-success", deleted.Content);
            Assert.Contains("The theme was deleted.", deleted.Content);
            Assert.Null(_themes.Find("green"));
        }

        [Fact]
        public void ThemeNoticesAreEncoded()
            => Assert.Contains("&lt;b&gt;", ThemesModel.Notice(false, "<b>").Html());

        [Fact]
        public void OnlyDeletableThemesOfferDelete()
        {
            InstalledTheme Theme(string id, string? parent = null)
                => new() { Id = id, Directory = id, Manifest = new SharpPress.Themes.ThemeManifest { Id = id, Parent = parent } };

            var all = new[] { Theme("default"), Theme("base"), Theme("child", "base"), Theme("loose"), Theme("live") };
            Assert.False(ThemesModel.CanDelete(all[0], "live", all));
            Assert.False(ThemesModel.CanDelete(all[1], "live", all));
            Assert.True(ThemesModel.CanDelete(all[2], "live", all));
            Assert.True(ThemesModel.CanDelete(all[3], "live", all));
            Assert.False(ThemesModel.CanDelete(all[4], "LIVE", all));
        }

        [Fact]
        public async Task MenusPageListsSuggestionsAndSaves()
        {
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetPublishedPostsAsync"] = _ => Task.FromResult(new List<Post> { new() { Title = "About", Slug = "about", Type = PostType.Page } })
            });
            var (taxonomy, _) = Fake<ITaxonomyService>.Create(new()
            {
                ["GetAllCategoriesAsync"] = _ => Task.FromResult(new List<Category> { new() { Name = "News", Slug = "news" } })
            });

            var page = Prepare(new MenusModel(Users(true), _menus, posts, taxonomy), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync("footer"));
            Assert.Equal("footer", page.Location);
            Assert.Contains(page.Suggestions, item => item.Url == "/page/about");
            Assert.Contains(page.Suggestions, item => item.Url == "/category/news");

            page = Prepare(new MenusModel(Users(true), _menus, posts, taxonomy), _services, Form(("label", "Home"), ("url", "/"), ("level", "top"), ("label", "Bad"), ("url", "javascript:x"), ("level", "child")));
            await page.OnPostAsync("primary");
            Assert.Contains("needs an address", FlashError(page));

            page = Prepare(new MenusModel(Users(true), _menus, posts, taxonomy), _services, Form(("label", "Home"), ("url", "/"), ("level", "top")));
            await page.OnPostAsync("primary");
            Assert.Equal("The Main menu was saved.", Flash(page));
            Assert.Single(_menus.Get("primary"));

            Assert.IsType<RedirectToPageResult>(await page.OnPostAsync("nowhere"));
        }

        [Fact]
        public async Task WidgetsPageAddsSavesMovesAndRemoves()
        {
            var page = Prepare(new WidgetsModel(Users(true), _widgets, _registry, _menus), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync());
            Assert.Equal(new[] { "header", "sidebar", "footer" }, page.Regions);

            await page.OnPostAddAsync("nowhere", "text");
            Assert.NotNull(FlashError(page));
            await page.OnPostAddAsync("sidebar", "missing-type");
            Assert.Equal("That widget type is not available.", FlashError(page));

            await page.OnPostAddAsync("sidebar", "text");
            await page.OnPostAddAsync("sidebar", "image");
            Assert.Equal("Widget added.", Flash(page));
            var widgets = page.WidgetsIn("sidebar");
            Assert.Equal("Text", widgets[0].Title);
            Assert.Equal("Image", page.TypeOf(widgets[1])!.Name == "core.widgets.image.name" ? "Image" : "");

            page = Prepare(new WidgetsModel(Users(true), _widgets, _registry, _menus), _services, Form(("setting.src", "javascript:alert(1)")));
            await page.OnPostSaveAsync("sidebar", widgets[1].Id, "Logo");
            Assert.Equal("'Image address' must start with /, #, http:// or https://.", FlashError(page));

            await page.OnPostMoveAsync("sidebar", widgets[1].Id, -5);
            Assert.Equal(widgets[1].Id, page.WidgetsIn("sidebar")[0].Id);

            await page.OnPostRemoveAsync("sidebar", widgets[0].Id);
            Assert.Single(page.WidgetsIn("sidebar"));
            Assert.Equal("Sidebar", WidgetsModel.RegionLabel(_services.GetRequiredService<SharpPress.Localization.ITranslator>(), "sidebar"));
            Assert.Equal("My area", WidgetsModel.RegionLabel(_services.GetRequiredService<SharpPress.Localization.ITranslator>(), "my-area"));
        }

        private sealed class StoreHandler : HttpMessageHandler
        {
            public string Json { get; set; } = """{ "themes": [] }""";
            public bool Fail { get; set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(Fail ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json) });
        }

        [Fact]
        public async Task ThemeStorePageListsAndReportsInstallErrors()
        {
            var handler = new StoreHandler { Json = """{ "themes": [ { "Id": "blue", "Name": "Blue", "DownloadUrl": "http://insecure.test/b.zip" } ] }""" };
            var store = new ThemeStore(new HttpClient(handler), _themes, _installer, new System.Version(9, 0, 0), "https://store.test/themes.json");

            var page = Prepare(new ThemeStoreModel(Users(true), store), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync());
            Assert.Single(page.Themes);
            Assert.Equal(StoreThemeState.Available, page.StateOf(page.Themes[0]));

            Assert.IsType<RedirectToPageResult>(await page.OnPostInstallAsync("blue"));
            Assert.Equal("The plugin download address is not valid.", FlashError(page));

            handler.Fail = true;
            page = Prepare(new ThemeStoreModel(Users(true), store), _services);
            await page.OnGetAsync();
            Assert.Equal("The theme store could not be loaded. Please try again later.", page.ErrorMessage);

            Assert.IsType<RedirectToPageResult>(await Prepare(new ThemeStoreModel(Users(false), store), _services).OnGetAsync());
        }

        [Fact]
        public async Task SettingsPageSavesLanguagesAndGeneralOptions()
        {
            var path = Path.Combine(_root, "config.json");
            File.WriteAllText(path, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var config = new ConfigManager(path, Log, _ => null);
            var (bus, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(true) });
            var registry = _services.GetRequiredService<TranslationRegistry>();

            var page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            Assert.IsType<PageResult>(await page.OnGet());
            Assert.Equal("en", page.Input.DefaultLanguage);
            Assert.Contains("en", page.AvailableLanguages);

            page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            page.Input = new SettingsModel.SettingsInput { SiteName = "Renamed", SiteUrl = "site.test", DefaultLanguage = "xx", EnabledLanguages = new() { "en", "../bad" }, SessionTimeout = 30, HomePage = " /shop " };
            await page.OnPost();

            Assert.Equal("Settings saved.", page.TempData["SuccessMessage"]);
            Assert.Equal("Renamed", config.Config.SiteSettings.General.SiteName);
            Assert.Equal("/shop", config.Config.SiteSettings.General.HomePage);
            page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            await page.OnGet();
            Assert.Equal("/shop", page.Input.HomePage);
            Assert.Equal("en", config.Config.SiteSettings.General.DefaultLanguage);
            Assert.Equal(new[] { "en" }, config.Config.SiteSettings.General.EnabledLanguages);
            Assert.Equal("https://site.test", config.Config.PanelDomain);
            config.Config.SiteSettings.General.DefaultLanguage = "fa";
            page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            page.Input = new SettingsModel.SettingsInput { SiteName = "Renamed", SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30 };
            await page.OnPost();
            Assert.Contains("sp_lang=en", page.Response.Headers.SetCookie.ToString());
            Assert.Equal("English", SettingsModel.LanguageName("en"));
            Assert.Contains("(Persian)", SettingsModel.LanguageName("fa"));

            var (cancelling, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(false) });
            page = Prepare(new SettingsModel(config, Users(true), cancelling, registry), _services);
            page.Input = new SettingsModel.SettingsInput { SiteName = "Blocked" };
            await page.OnPost();
            Assert.Equal("Saving the settings was cancelled by a plugin.", page.TempData["ErrorMessage"]);
            Assert.Equal("Renamed", config.Config.SiteSettings.General.SiteName);

            Assert.IsType<RedirectToPageResult>(await Prepare(new SettingsModel(config, Users(false), bus, registry), _services).OnGet());
        }

        [Fact]
        public async Task SettingsTabComesFromTheQueryAndSavesStayOnThatTab()
        {
            var path = Path.Combine(_root, "config.json");
            File.WriteAllText(path, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var config = new ConfigManager(path, Log, _ => null);
            var (bus, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(true) });
            var registry = _services.GetRequiredService<TranslationRegistry>();

            var page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            await page.OnGet("security");
            Assert.Equal("security", page.ActiveTab);

            page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            await page.OnGet("nope");
            Assert.Equal("general", page.ActiveTab);

            page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            page.Input = new SettingsModel.SettingsInput { SiteName = "Tabbed", SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30 };
            var redirect = Assert.IsType<RedirectToPageResult>(await page.OnPost("advanced"));
            Assert.Equal("advanced", redirect.RouteValues!["tab"]);
            Assert.Equal("Tabbed", config.Config.SiteSettings.General.SiteName);
        }

        [Fact]
        public async Task SettingsSaveFromHtmxReturnsTheFormInPlaceWithoutRedirecting()
        {
            var path = Path.Combine(_root, "config.json");
            File.WriteAllText(path, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var config = new ConfigManager(path, Log, _ => null);
            var (bus, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(true) });
            var services = PageHarness.Services(s => s.AddMvcCore());
            var registry = services.GetRequiredService<TranslationRegistry>();

            var page = Prepare(new SettingsModel(config, Users(true), bus, registry), services);
            page.Request.Headers["HX-Request"] = "true";
            page.Input = new SettingsModel.SettingsInput { SiteName = "Partial", SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30 };
            var result = Assert.IsType<PartialViewResult>(await page.OnPost("security"));

            Assert.Equal("_SettingsForm", result.ViewName);
            Assert.Same(page, result.ViewData!.Model);
            Assert.Equal("success", page.Status!.Kind);
            Assert.Equal("Settings saved.", page.Status.Text);
            Assert.Equal("security", page.ActiveTab);
            Assert.Equal("Partial", page.Input.SiteName);
            Assert.Equal("Partial", config.Config.SiteSettings.General.SiteName);
        }

        [Fact]
        public async Task SettingsSaveFromHtmxKeepsTypedValuesWhenAPluginCancels()
        {
            var path = Path.Combine(_root, "config.json");
            File.WriteAllText(path, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var config = new ConfigManager(path, Log, _ => null);
            var (cancelling, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(false) });
            var services = PageHarness.Services(s => s.AddMvcCore());
            var registry = services.GetRequiredService<TranslationRegistry>();

            var page = Prepare(new SettingsModel(config, Users(true), cancelling, registry), services);
            page.Request.Headers["HX-Request"] = "true";
            page.Input = new SettingsModel.SettingsInput { SiteName = "Typed but blocked", SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30 };
            var result = Assert.IsType<PartialViewResult>(await page.OnPost());

            Assert.Equal("_SettingsForm", result.ViewName);
            Assert.Equal("danger", page.Status!.Kind);
            Assert.Equal("Saving the settings was cancelled by a plugin.", page.Status.Text);
            Assert.Equal("Typed but blocked", page.Input.SiteName);
        }

        [Fact]
        public async Task SettingsPageShowsTheStatusLeftByARedirect()
        {
            var path = Path.Combine(_root, "config.json");
            File.WriteAllText(path, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var config = new ConfigManager(path, Log, _ => null);
            var (bus, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(true) });
            var registry = _services.GetRequiredService<TranslationRegistry>();

            var page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            page.TempData["SuccessMessage"] = "Saved for later.";
            Assert.IsType<PageResult>(await page.OnGet("languages"));
            Assert.Equal("success", page.Status!.Kind);
            Assert.Equal("Saved for later.", page.Status.Text);
            Assert.Equal("languages", page.ActiveTab);

            page = Prepare(new SettingsModel(config, Users(true), bus, registry), _services);
            page.TempData["ErrorMessage"] = "Not saved.";
            Assert.IsType<PageResult>(await page.OnGet());
            Assert.Equal("danger", page.Status!.Kind);
            Assert.Equal("Not saved.", page.Status.Text);
        }

        [Fact]
        public async Task PluginPagesRenderInTheThemeAndThemesCanReplaceThem()
        {
            Directory.CreateDirectory(Path.Combine(_root, "default", "templates", "shop"));
            File.WriteAllText(Path.Combine(_root, "default", "templates", "shop", "item.cshtml"), """<p id="themed">@Model.Text("name")|@Model.Flag("on")|@Model.Items("rows").Count|@ThemeView.Text(Model.Items("rows")[0], "x")|@Model.Text("missing")</p>""");
            File.WriteAllText(Path.Combine(_root, "default", "templates", "shop", "broken.cshtml"), """@{ throw new InvalidOperationException("boom"); }""");
            _themes.Reload();

            var services = new ServiceCollection()
                .AddSingleton(_themes)
                .AddSingleton(Log)
                .AddSingleton(_services.GetRequiredService<ThemePages>())
                .BuildServiceProvider();
            var pages = new PluginPages(services);

            Assert.True(PluginPages.IsValidTemplate("shop/item"));
            Assert.False(PluginPages.IsValidTemplate("../secret"));
            Assert.False(PluginPages.IsValidTemplate("shop//item"));
            Assert.False(PluginPages.IsValidTemplate("/shop"));
            Assert.True(pages.ThemeHasTemplate("shop/item"));
            Assert.False(pages.ThemeHasTemplate("shop/none"));
            Assert.False(pages.ThemeHasTemplate("a b"));

            HttpContext Http()
            {
                var http = new DefaultHttpContext { RequestServices = _services };
                http.Request.Path = "/shop";
                http.Response.Body = new MemoryStream();
                return http;
            }

            string Body(HttpContext http)
            {
                http.Response.Body.Position = 0;
                return new StreamReader(http.Response.Body).ReadToEnd();
            }

            var data = new Dictionary<string, object?>
            {
                ["name"] = "Shirt",
                ["on"] = true,
                ["rows"] = new List<IReadOnlyDictionary<string, object?>> { new Dictionary<string, object?> { ["x"] = 7 } }
            };

            var themed = Http();
            Assert.True(await pages.WriteTemplateAsync(themed, "shop/item", "Shop", data, 201, "shop-page"));
            Assert.Equal(201, themed.Response.StatusCode);
            Assert.Contains("<p id=\"themed\">Shirt|True|1|7|</p>", Body(themed));
            Assert.Contains("shop-page", Body(themed));

            Assert.False(await pages.WriteTemplateAsync(Http(), "shop/none", "Shop", data));
            Assert.False(await pages.WriteTemplateAsync(Http(), "../x", "Shop", data));
            Assert.False(await pages.WriteTemplateAsync(Http(), "shop/broken", "Shop", data));

            var plain = Http();
            await pages.WriteAsync(plain, "Plain", "<p id=\"plain\">Hello</p>", 404);
            Assert.Equal(404, plain.Response.StatusCode);
            Assert.Contains("<p id=\"plain\">Hello</p>", Body(plain));
            Assert.Contains("<title>Plain", Body(plain));
        }

        [Fact]
        public async Task TemplatesApplyAThemeMenusWidgetsAndPagesThenAskForSetup()
        {
            Directory.CreateDirectory(Path.Combine(_root, "shop"));
            File.WriteAllText(Path.Combine(_root, "shop", "theme.json"), """{ "id": "shop", "name": "Shop", "version": "1.0.0", "parent": "default", "settings": [ { "key": "accent", "type": "color", "default": "#000000" }, { "key": "banner", "type": "text" }, { "key": "wide", "type": "toggle", "default": "true" } ], "setup": [ "banner", "wide" ] }""");
            _themes.Reload();

            var created = new List<Post>();
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetPostBySlugAsync"] = args => Task.FromResult((string)args[0]! == "contact" ? new Post() : null),
                ["GetAllPostsAsync"] = _ => Task.FromResult(new List<Post> { new() { Slug = "contact" } }),
                ["CreatePostAsync"] = args => { created.Add((Post)args[0]!); return Task.FromResult((Post)args[0]!); }
            });

            var queuePath = Path.Combine(_root, "queue.json");
            var pluginSettings = new PluginSettingsStore(Fake<IEventBus>.Create().Instance, Log);
            var queue = new SetupQueue(pluginSettings, _themes, queuePath);
            var provider = new ServiceCollection()
                .AddSingleton(queue).AddSingleton(_themes).AddSingleton(_settings).AddSingleton(_installer).AddSingleton(_menus).AddSingleton(_widgets).AddSingleton(_registry)
                .AddSingleton<PluginTemplateRegistry>()
                .AddScoped(_ => posts)
                .BuildServiceProvider();

            var handler = new StoreHandler { Json = """{ "templates": [ { "Id": "shop", "Name": "Shop", "MinVersion": "1.0", "Theme": { "Id": "shop", "Settings": { "accent": "#112233" } }, "Menus": { "primary": [ { "Label": "Home", "Url": "/", "Children": [ { "Label": "About", "Url": "/about" } ] } ] }, "Widgets": { "sidebar": [ { "Type": "text", "Title": "Hi", "Settings": { "text": "Hello" } } ] }, "Pages": [ { "Title": "About", "Slug": "about" }, { "Title": "Contact", "Slug": "contact" } ] }, { "Id": "future", "Name": "Future", "MinVersion": "99.0" }, { "Id": "../bad", "Name": "Bad" } ] }""" };
            var store = new TemplateStore(new HttpClient(handler), provider, new System.Version(9, 0, 0), "https://store.test/templates.json");

            var page = Prepare(new TemplatesModel(Users(true), store), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync());
            Assert.Equal(new[] { "shop", "future" }, page.Templates.Select(template => template.Id));
            Assert.True(page.IsIncompatible(page.Templates[1]));

            var preview = Prepare(new TemplatePreviewModel(Users(true), store), _services);
            Assert.IsType<PageResult>(await preview.OnGetAsync("shop"));
            Assert.Equal("shop", preview.Plan!.Theme);
            Assert.Equal(new[] { "about" }, preview.Plan.AddPages);
            Assert.Equal(new[] { "primary" }, preview.Plan.ReplaceMenus);
            Assert.Null(preview.Summary);

            preview = Prepare(new TemplatePreviewModel(Users(true), store), _services);
            Assert.IsType<PageResult>(await preview.OnGetAsync("missing"));
            Assert.Equal("That template is not available.", preview.ErrorMessage);
            Assert.Null(preview.Plan);

            preview = Prepare(new TemplatePreviewModel(Users(true), store), _services);
            Assert.IsType<PageResult>(await preview.OnGetAsync("future"));
            Assert.True(preview.Incompatible);
            Assert.Contains("99.0", preview.ErrorMessage);
            Assert.IsType<PageResult>(await preview.OnPostApplyAsync("future"));
            Assert.IsType<PageResult>(await preview.OnPostApplyAsync("missing"));
            Assert.IsType<PageResult>(await preview.OnPostApplyAsync("../bad"));
            Assert.Equal("That template is not available.", preview.ErrorMessage);
            Assert.Empty(created);

            Assert.IsType<RedirectToPageResult>(await Prepare(new TemplatePreviewModel(Users(false), store), _services).OnGetAsync("shop"));
            Assert.IsType<RedirectToPageResult>(await Prepare(new TemplatePreviewModel(Users(false), store), _services).OnPostApplyAsync("shop"));

            Assert.IsType<RedirectToPageResult>(await page.OnPostApplyAsync("future"));
            Assert.Contains("99.0", FlashError(page));
            Assert.IsType<RedirectToPageResult>(await page.OnPostApplyAsync("missing"));
            Assert.Equal("That template is not available.", FlashError(page));

            var applied = Assert.IsType<RedirectResult>(await page.OnPostApplyAsync("shop"));
            Assert.Equal("/admin/setup", applied.Url);
            Assert.Equal("shop", _themes.ActiveId);
            Assert.Equal("#112233", _settings.EffectiveValues("shop")["accent"]);
            Assert.Equal(new[] { "Home" }, _menus.Get("primary").Select(item => item.Label));
            Assert.Equal("Hello", _widgets.Get("sidebar").Single().Settings["text"]);
            Assert.Equal(new[] { "About" }, created.Select(post => post.Title));
            Assert.Equal(new SetupStep(SetupStep.Theme, "shop"), queue.Current);
            Assert.False(queue.AddPlugin("Missing"));
            Assert.Single(new SetupQueue(pluginSettings, _themes, queuePath).Steps);

            var unknownWidget = new TemplateApplyResult();
            await store.ApplyAsync(new SiteTemplate { Id = "w", Name = "W", Widgets = { ["sidebar"] = new() { new TemplateWidget { Type = "recent" }, new TemplateWidget { Type = "text", Settings = { ["text"] = "Kept" } } } } }, "admin", unknownWidget);
            var widgetError = Assert.Single(unknownWidget.Errors);
            Assert.Equal("core.admin.templates.widgetMissing", widgetError.Key);
            Assert.Contains("\"recent\"", widgetError.In(page.HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>()));
            Assert.Equal("Kept", _widgets.Get("sidebar").Single().Settings["text"]);

            var finish = Prepare(new TemplatePreviewModel(Users(true), store), _services);
            Assert.IsType<RedirectToPageResult>(await finish.OnPostApplyAsync("shop"));
            Assert.IsType<PageResult>(await finish.OnGetAsync("shop"));
            Assert.Equal("Shop", finish.Summary!.Name);
            Assert.Equal(1, finish.Summary.Pages);
            Assert.True(finish.Summary.NeedsSetup);
            Assert.Empty(finish.Summary.Problems);
            Assert.Null(finish.Plan);

            var wizardServices = PageHarness.Services(services =>
            {
                services.AddSingleton(provider2 => _services.GetRequiredService<ThemePages>());
            });
            var wizard = Prepare(new SetupWizardModel(Users(true), queue, pluginSettings, _themes, _settings, new TranslationRegistry()), wizardServices);
            Assert.IsType<PageResult>(await wizard.OnGetAsync());
            Assert.Equal(new[] { "banner", "wide" }, wizard.ThemeFields.Select(field => field.Setting.Key));
            Assert.Equal(1, wizard.Total);

            wizard = Prepare(new SetupWizardModel(Users(true), queue, pluginSettings, _themes, _settings, new TranslationRegistry()), wizardServices, Form(("setting.banner", "Sale"), ("setting.wide", "false")));
            Assert.IsType<RedirectResult>(await wizard.OnPostSaveAsync());
            Assert.Equal("Sale", _settings.EffectiveValues("shop")["banner"]);
            Assert.Equal("false", _settings.EffectiveValues("shop")["wide"]);
            Assert.Equal("#112233", _settings.EffectiveValues("shop")["accent"]);
            Assert.Null(queue.Current);
            Assert.IsType<RedirectResult>(await wizard.OnGetAsync());

            queue.AddTheme("shop");
            Assert.IsType<RedirectResult>(await wizard.OnPostSkipAsync());
            Assert.Null(queue.Current);
            queue.AddTheme("shop");
            Assert.IsType<RedirectResult>(await wizard.OnPostSkipAllAsync());
            Assert.Empty(queue.Steps);
        }

        [Fact]
        public async Task TemplateSkipSetupMarksTheThemeStepDone()
        {
            Directory.CreateDirectory(Path.Combine(_root, "shop"));
            File.WriteAllText(Path.Combine(_root, "shop", "theme.json"), """{ "id": "shop", "name": "Shop", "version": "1.0.0", "parent": "default", "settings": [ { "key": "banner", "type": "text" } ], "setup": [ "banner" ] }""");
            _themes.Reload();

            var queue = new SetupQueue(new PluginSettingsStore(Fake<IEventBus>.Create().Instance, Log), _themes, Path.Combine(_root, "skip-queue.json"));
            var provider = new ServiceCollection()
                .AddSingleton(queue).AddSingleton(_themes).AddSingleton(_settings).AddSingleton(_installer).AddSingleton(_menus).AddSingleton(_widgets).AddSingleton(_registry)
                .AddSingleton<PluginTemplateRegistry>()
                .AddScoped(_ => Fake<IPostService>.Create().Instance)
                .BuildServiceProvider();
            var store = new TemplateStore(new HttpClient(), provider, new System.Version(9, 0, 0), "https://store.test/templates.json");

            var first = new TemplateApplyResult();
            await store.ApplyAsync(new SiteTemplate { Id = "shop", Name = "Shop", Theme = new TemplateTheme { Id = "shop" } }, "admin", first);
            Assert.True(first.NeedsSetup);
            Assert.Equal(new SetupStep(SetupStep.Theme, "shop"), queue.Current);

            var second = new TemplateApplyResult();
            await store.ApplyAsync(new SiteTemplate { Id = "shop", Name = "Shop", Theme = new TemplateTheme { Id = "shop", SkipSetup = true } }, "admin", second);
            Assert.False(second.NeedsSetup);
            Assert.Empty(queue.Steps);
        }

        [Fact]
        public async Task TemplatesSetTheSiteNameLanguagesHomePageAndPostsPerPage()
        {
            Directory.CreateDirectory(Path.Combine(_root, "paged"));
            File.WriteAllText(Path.Combine(_root, "paged", "theme.json"), """{ "id": "paged", "name": "Paged", "version": "1.0.0", "parent": "default", "settings": [ { "key": "postsPerPage", "type": "number", "default": "10" } ] }""");
            _themes.Reload();
            Assert.Empty(await _installer.ActivateAsync("paged"));

            var configPath = Path.Combine(_root, "site-config.json");
            File.WriteAllText(configPath, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var config = new ConfigManager(configPath, Log, _ => null);
            var published = new List<object>();
            var (bus, _) = Fake<IEventBus>.Create(new() { ["PublishAsync"] = args => { published.Add(args[0]!); return Task.CompletedTask; } });
            var provider = new ServiceCollection()
                .AddSingleton(new SetupQueue(new PluginSettingsStore(Fake<IEventBus>.Create().Instance, Log), _themes, Path.Combine(_root, "site-queue.json")))
                .AddSingleton(_themes).AddSingleton(_settings).AddSingleton(_menus).AddSingleton(_widgets)
                .AddSingleton(config).AddSingleton(bus)
                .AddSingleton<PluginTemplateRegistry>()
                .AddSingleton(_services.GetRequiredService<TranslationRegistry>())
                .AddScoped(_ => Fake<IPostService>.Create().Instance)
                .BuildServiceProvider();
            var store = new TemplateStore(new HttpClient(), provider, new System.Version(9, 0, 0), "https://store.test/templates.json");

            var good = new TemplateApplyResult();
            await store.ApplyAsync(new SiteTemplate { Site = new TemplateSite { Name = " My store ", Tagline = "Everything", DefaultLanguage = "FA", EnabledLanguages = new() { "en", "zz" }, HomePage = "About Us", PostsPerPage = 24 } }, "admin", good);

            var general = config.Config.SiteSettings.General;
            Assert.Equal("My store", general.SiteName);
            Assert.Equal("Everything", general.SiteDescription);
            Assert.Equal("fa", general.DefaultLanguage);
            Assert.Equal(new[] { "fa", "en" }, general.EnabledLanguages);
            Assert.Equal("about-us", general.HomePage);
            Assert.Equal("24", _settings.EffectiveValues("paged")["postsPerPage"]);
            Assert.Equal("core.admin.templates.languageMissing", Assert.Single(good.Errors).Key);
            Assert.IsType<SharpPress.Events.SettingsUpdatedEvent>(Assert.Single(published));

            var bad = new TemplateApplyResult();
            await store.ApplyAsync(new SiteTemplate { Site = new TemplateSite { DefaultLanguage = "zz", HomePage = "//evil.test", PostsPerPage = 0 } }, "admin", bad);
            Assert.Equal(new[] { "core.admin.templates.languageMissing", "core.admin.templates.homeMissing", "core.admin.templates.perPageRange" }, bad.Errors.Select(error => error.Key));
            Assert.Equal("fa", general.DefaultLanguage);
            Assert.Equal("about-us", general.HomePage);

            var shop = new TemplateApplyResult();
            await store.ApplyAsync(new SiteTemplate { Site = new TemplateSite { HomePage = "/shop/" } }, "admin", shop);
            Assert.Empty(shop.Errors);
            Assert.Equal("/shop", general.HomePage);
            await store.ApplyAsync(new SiteTemplate { Site = new TemplateSite { HomePage = "posts" } }, "admin", shop);
            Assert.Equal(string.Empty, general.HomePage);
        }

        private sealed class RoutedHandler : HttpMessageHandler
        {
            public Dictionary<string, byte[]> Responses { get; } = new();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(Responses.TryGetValue(request.RequestUri!.ToString(), out var body)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        [Fact]
        public void OnlyNewerCompatibleVersionsOfInstalledPluginsAreUpdates()
        {
            StorePlugin Offer(string name, string version) => new() { Name = name, Version = version };

            var updates = PluginStore.PickUpdates(new (StorePlugin, string?, string?, bool)[]
            {
                (Offer("Shop", "2.0.0"), "Shop", "1.0.0", false),
                (Offer("Shop", "2.5.0"), "Shop", "1.0.0", false),
                (Offer("Shop", "2.1.0"), "Shop", "1.0.0", false),
                (Offer("Same", "1.0.0"), "Same", "1.0.0", false),
                (Offer("Older", "0.9.0"), "Older", "1.0.0", false),
                (Offer("Future", "9.0.0"), "Future", "1.0.0", true),
                (Offer("Absent", "9.0.0"), null, null, false),
                (Offer("Odd", "next"), "Odd", "1.0.0", false)
            });

            Assert.Equal("2.5.0", Assert.Single(updates).Value.Version);
            Assert.True(updates.ContainsKey("shop"));
        }

        [Fact]
        public async Task PluginStoreAndPackagesReportEveryProblem()
        {
            var provider = new ServiceCollection().BuildServiceProvider();
            var manager = new PluginManager(Log, Fake<IEventBus>.Create().Instance, provider, provider.GetRequiredService<IServiceScopeFactory>(), new AdminMenuService(), new PluginActionDescriptorChangeProvider(), new PluginStateService(), new PluginInterop());
            var packages = new PackageManager(Log, manager);

            Assert.Equal("core.admin.plugins.package.unsupported", (await packages.InstallAsync("a.exe", new byte[1])).Message);
            Assert.Equal("core.admin.plugins.package.invalid", (await packages.InstallAsync("a.pkg", Encoding.UTF8.GetBytes("null"))).Message);
            Assert.Equal("core.admin.plugins.package.invalid", (await packages.InstallAsync("a.zip", new byte[] { 1, 2 })).Message);
            Assert.False((await packages.InstallAsync("a.dll", new byte[] { 1, 2 })).Success);

            var handler = new RoutedHandler();
            var store = new PluginStore(new HttpClient(handler), manager, packages, new System.Version(2, 5, 3), "https://store.test/plugins.json");
            Assert.Equal("core.admin.store.loadFailed", (await store.InstallAsync("x", "admin")).Error!.Key);

            var emptyZip = Encoding.UTF8.GetBytes("not a zip");
            handler.Responses["https://store.test/plugins.json"] = Encoding.UTF8.GetBytes("""
            { "plugins": [
                { "Id": "1", "Name": "Shop", "DownloadUrl": "https://store.test/Shop.zip" },
                { "Id": "2", "Name": "PayPal", "DownloadUrl": "https://store.test/PayPal.dll", "Requires": [ { "Name": "Shop" }, { "Name": "Stats", "Optional": true } ] },
                { "Id": "3", "Name": "Future", "MinVersion": "9.0", "DownloadUrl": "https://store.test/Future.dll" },
                { "Id": "4", "Name": "Plain", "DownloadUrl": "http://store.test/Plain.dll" },
                { "Id": "5", "Name": "Gone", "DownloadUrl": "https://store.test/Gone.dll" },
                { "Id": "6", "Name": "Signed", "DownloadUrl": "https://store.test/Shop.zip", "Sha256": "00" },
                { "Id": "7", "Name": "Orphan", "DownloadUrl": "https://store.test/O.dll", "Requires": [ { "Name": "Nowhere" } ] },
                { "Id": "8", "Name": "" }
            ] }
            """);
            handler.Responses["https://store.test/Shop.zip"] = emptyZip;

            var listed = await store.ListAsync();
            Assert.Equal(7, listed.Count);
            Assert.True(store.IsIncompatible(listed[2]));
            Assert.False(store.IsInstalled(listed[0]));

            Assert.Equal("core.admin.store.notFound", (await store.InstallAsync("missing", "admin")).Error!.Key);
            Assert.Equal("core.admin.store.requires", (await store.InstallAsync("3", "admin")).Error!.Key);
            Assert.Equal("core.admin.store.badUrl", (await store.InstallAsync("Plain", "admin")).Error!.Key);
            Assert.Equal("core.admin.store.downloadFailed", (await store.InstallAsync("5", "admin")).Error!.Key);
            Assert.Equal("core.admin.store.checksum", (await store.InstallAsync("6", "admin")).Error!.Key);
            Assert.Equal("core.admin.plugins.dependencyMissing", (await store.InstallAsync("7", "admin")).Error!.Key);
            var paypal = await store.InstallAsync("PayPal", "admin");
            Assert.False(paypal.Succeeded);
            Assert.Equal("core.admin.plugins.installFailed", paypal.Error!.Key);

            var page = Prepare(new SharpPress.Pages.PluginStoreModel(store, Users(true)), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync());
            Assert.Single(page.IncompatiblePlugins);
            Assert.IsType<PageResult>(await page.OnPostInstallAsync("5"));
            Assert.Equal("The plugin could not be downloaded.", page.ErrorMessage);
            Assert.IsType<RedirectToPageResult>(await Prepare(new SharpPress.Pages.PluginStoreModel(store, Users(false)), _services).OnGetAsync());

            Assert.True(PluginStore.IsNewer("2.0.0", "1.9.9"));
            Assert.False(PluginStore.IsNewer("1.0.0", "1.0.0"));
            Assert.False(PluginStore.IsNewer("2.0.0", null));
            Assert.False(PluginStore.IsNewer("soon", "1.0.0"));
            Assert.Null(store.InstalledVersion(listed[0]));
            Assert.False(store.HasUpdate(listed[0]));
            Assert.Empty(await store.UpdatesAsync());
            Assert.Equal("core.admin.plugins.noUpdate", (await store.UpdateAsync("Shop", "admin")).Error!.Key);
            Assert.IsType<PageResult>(await page.OnPostUpdateAsync("1"));
            Assert.Equal("That plugin is not in the store.", page.ErrorMessage);
            Assert.IsType<RedirectToPageResult>(await Prepare(new SharpPress.Pages.PluginStoreModel(store, Users(false)), _services).OnPostUpdateAsync("1"));

            var offline = new PluginStore(new HttpClient(new RoutedHandler()), manager, packages, new System.Version(2, 5, 3), "https://store.test/none.json");
            Assert.Empty(await offline.UpdatesAsync());

            var templateServices = new ServiceCollection()
                .AddSingleton(manager).AddSingleton(store).AddSingleton(new PluginSettingsStore(Fake<IEventBus>.Create().Instance, Log))
                .AddSingleton(provider2 => new SetupQueue(provider2.GetRequiredService<PluginSettingsStore>(), _themes, Path.Combine(_root, "q.json")))
                .BuildServiceProvider();
            var templates = new TemplateStore(new HttpClient(handler), templateServices, new System.Version(9, 0, 0), "https://store.test/plugins.json");
            var applied = new TemplateApplyResult();
            await templates.ApplyAsync(new SiteTemplate { Id = "t", Name = "T", Plugins = { new TemplatePlugin { Name = "Gone" }, new TemplatePlugin { Name = "../bad" } } }, "admin", applied);
            Assert.Equal("core.admin.store.downloadFailed", applied.Errors.Single().Key);

            var pluginsPage = Prepare(new SharpPress.Pages.PluginsModel(Users(true), manager), PageHarness.Services(services => services.AddSingleton(packages).AddSingleton(store).AddSingleton(new ScreenOptionsStore(Path.Combine(_root, "plugin-screen.json")))));
            Assert.IsType<PageResult>(await pluginsPage.OnGet());
            Assert.Empty(pluginsPage.Updates);
            Assert.IsType<RedirectToPageResult>(await pluginsPage.OnPostUpdateAsync("Shop"));
            Assert.True(pluginsPage.StatusIsError);
            Assert.Equal("There is no newer version of Shop in the store.", pluginsPage.StatusMessage);
            Assert.IsType<RedirectToPageResult>(await Prepare(new SharpPress.Pages.PluginsModel(Users(false), manager), _services).OnPostUpdateAsync("Shop"));
            pluginsPage.PageContext.HttpContext.Request.Form = new FormCollection(new Dictionary<string, StringValues>(), new FormFileCollection
            {
                new FormFile(new MemoryStream(new byte[] { 1, 2 }), 0, 2, "pluginFile", "broken.zip")
            });
            Assert.IsType<RedirectToPageResult>(await pluginsPage.OnPostUpload(pluginsPage.Request.Form.Files[0]));
            Assert.True(pluginsPage.StatusIsError);
            Assert.Contains("not a valid .zip", pluginsPage.StatusMessage);
            Assert.IsType<RedirectToPageResult>(await pluginsPage.OnPostUpload(null!));
            Assert.Equal("Choose a plugin .dll or .zip file.", pluginsPage.StatusMessage);
            Assert.IsType<RedirectToPageResult>(await pluginsPage.OnPostEnableAsync("Nope"));
            Assert.True(pluginsPage.StatusIsError);

            handler.Responses.Remove("https://store.test/plugins.json");
            page = Prepare(new SharpPress.Pages.PluginStoreModel(store, Users(true)), _services);
            await page.OnGetAsync();
            Assert.Equal("The store could not be loaded. Please try again later.", page.ErrorMessage);
        }

        [Fact]
        public async Task PluginContextLoadsTranslationsAndTranslatesMenus()
        {
            var registry = new TranslationRegistry();
            var services = new ServiceCollection()
                .AddSingleton(Log)
                .AddSingleton<PluginEndpointDataSource>()
                .AddSingleton<SharpPress.Middleware.PluginMiddlewareRegistry>()
                .AddSingleton<IDashboardService, DashboardService>()
                .AddSingleton<ServiceOverrideRegistry>()
                .AddSingleton(Fake<IEventBus>.Create().Instance)
                .AddSingleton<IFilterPipeline>(new FilterPipeline(Log))
                .AddSingleton((SharpPress.Services.Database.FeatherDatabase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SharpPress.Services.Database.FeatherDatabase)))
                .AddSingleton(Fake<IPostMetaService>.Create().Instance)
                .AddSingleton(Fake<IScheduler>.Create().Instance)
                .AddSingleton<PluginSettingsStore>()
                .AddSingleton<PluginInterop>()
                .AddSingleton<PluginTemplateRegistry>()
                .AddSingleton(registry)
                .BuildServiceProvider();
            var menu = new AdminMenuService();
            var scope = new PluginScope();
            var context = new PluginContext(Log, services.GetRequiredService<IServiceScopeFactory>(), services, menu, scope, "SamplePlugin", Path.GetTempPath(), typeof(SamplePlugin.SampleDemoPlugin).Assembly);

            context.RegisterAdminMenuItem("sample.menu", "", "/admin/sample");
            Assert.Throws<InvalidOperationException>(() => context.Settings.Setup("Greeting"));
            context.Settings.Expose<SamplePlugin.SampleSettings>("Sample");
            context.Settings.Setup("Greeting", "Nope");
            var settingsStore = services.GetRequiredService<PluginSettingsStore>();
            Assert.Equal(new[] { "Greeting" }, settingsStore.FindSection("SamplePlugin")!.SetupProperties.Select(property => property.Name));
            var queue = new SetupQueue(settingsStore, _themes, Path.Combine(_root, "plugin-queue.json"));
            Assert.True(queue.AddPlugin("SamplePlugin"));
            Assert.True(queue.AddPlugin("SamplePlugin"));
            Assert.Single(queue.Steps);

            settingsStore.Merge("SamplePlugin", new Dictionary<string, string> { ["Greeting"] = "\"Salaam\"" });
            Assert.Equal("Salaam", context.Settings.Get<SamplePlugin.SampleSettings>().Greeting);

            var wizard = Prepare(new SetupWizardModel(Users(true), queue, settingsStore, _themes, _settings, registry), _services);
            Assert.IsType<PageResult>(await wizard.OnGetAsync());
            Assert.Equal("Greeting", wizard.PluginFields.Single().Property.Name);
            wizard = Prepare(new SetupWizardModel(Users(true), queue, settingsStore, _themes, _settings, registry), _services, Form(("Greeting", "Hi there")));
            Assert.IsType<RedirectResult>(await wizard.OnPostSaveAsync());
            Assert.Equal("Hi there", context.Settings.Get<SamplePlugin.SampleSettings>().Greeting);
            Assert.Empty(queue.Steps);

            var previous = System.Globalization.CultureInfo.CurrentUICulture;
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("fa");
            try
            {
                Assert.Equal(new[] { "بررسی امکانات نمونه", "تنظیمات نمونه" }, menu.GetItems().OrderBy(item => item.Order).Select(item => item.Label(registry)));
                Assert.Equal("بررسی امکانات نمونه", context.Translations["sample.menu"]);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentUICulture = previous;
            }

            context.Templates.OnApply(_ => Task.FromResult<IReadOnlyList<string>>(new[] { "Nothing to import" }));
            var templateRegistry = services.GetRequiredService<PluginTemplateRegistry>();
            var starter = new[] { new TemplatePlugin { Name = "SamplePlugin", Content = System.Text.Json.JsonDocument.Parse("[]").RootElement.Clone() } };
            Assert.Equal("core.admin.templates.pluginProblem", Assert.Single(await templateRegistry.ApplyAsync(starter, "admin")).Key);

            scope.Dispose();
            Assert.Equal("core.admin.templates.contentUnsupported", Assert.Single(await templateRegistry.ApplyAsync(starter, "admin")).Key);
            Assert.Empty(menu.GetItems());
            Assert.Equal("sample.menu", registry.ForPlugin("SamplePlugin")["sample.menu"]);
        }

        [Fact]
        public async Task ContentPagesUseTheirServices()
        {
            var (posts, postControl) = Fake<IPostService>.Create(new()
            {
                ["GetAllPostsAsync"] = _ => Task.FromResult(new List<Post> { new() { Title = "One" } })
            });
            var (taxonomy, taxonomyControl) = Fake<ITaxonomyService>.Create();
            var (media, mediaControl) = Fake<IMediaService>.Create(new()
            {
                ["UploadAsync"] = args => (string)args[1]! == "blocked.png" ? throw new EventCancelledException("No") : Task.FromResult(new MediaItem())
            });

            var postsPage = Prepare(new PostsModel(posts, Users(true)), _services);
            Assert.IsType<PageResult>(await postsPage.OnGet());
            Assert.Single(postsPage.Posts);
            await postsPage.OnPostDeleteAsync(3);
            Assert.True(postControl.WasCalled("DeletePostAsync"));
            Assert.Equal("Post deleted.", postsPage.TempData.Take().Single().Message);

            var categories = Prepare(new CategoriesModel(taxonomy, Users(true)), _services);
            Assert.IsType<PageResult>(await categories.OnGet());
            categories.NewCategory = new Category { Name = "News" };
            await categories.OnPostCreateAsync();
            await categories.OnPostDeleteAsync(1);
            Assert.True(taxonomyControl.WasCalled("CreateCategoryAsync"));
            Assert.Equal("Category deleted.", Flash(categories));

            var tags = Prepare(new TagsModel(taxonomy, Users(true)), _services);
            Assert.IsType<PageResult>(await tags.OnGet());
            tags.NewTag = new Tag { Name = "x" };
            await tags.OnPostCreateAsync();
            await tags.OnPostDeleteAsync(1);
            Assert.Equal("Tag deleted.", Flash(tags));

            var mediaPage = Prepare(new MediaModel(media, Users(true)), _services);
            Assert.IsType<PageResult>(await mediaPage.OnGet());
            mediaPage.HttpContext.Request.Form = new FormCollection(new Dictionary<string, StringValues>(), new FormFileCollection
            {
                new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "uploadedFiles", "a.png") { Headers = new HeaderDictionary(), ContentType = "image/png" },
                new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "uploadedFiles", "b.png") { Headers = new HeaderDictionary(), ContentType = "image/png" },
                new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "uploadedFiles", "blocked.png") { Headers = new HeaderDictionary(), ContentType = "image/png" }
            });
            await mediaPage.OnPostUploadAsync();
            Assert.Equal("2 files uploaded.", Flash(mediaPage));
            Assert.Equal("blocked.png was not uploaded: No", FlashError(mediaPage));
            await mediaPage.OnPostDeleteAsync(1);
            Assert.Equal("File deleted.", Flash(mediaPage));
            Assert.True(mediaControl.WasCalled("DeleteAsync"));
        }

        [Fact]
        public async Task MediaPickerListsUploadsAndSelectsTheNewFile()
        {
            var stored = new List<MediaItem> { new() { Id = 1, MediaType = "image", FileName = "old.png", FilePath = "old.png" } };
            var (media, mediaControl) = Fake<IMediaService>.Create(new()
            {
                ["GetAllAsync"] = _ => Task.FromResult(stored.ToList()),
                ["UploadAsync"] = args =>
                {
                    var name = (string)args[1]!;
                    if (name == "blocked.png")
                        throw new EventCancelledException("No");
                    var item = new MediaItem { Id = stored.Count + 1, FileName = name, FilePath = name, MediaType = name.EndsWith(".pdf") ? "document" : "image" };
                    stored.Add(item);
                    return Task.FromResult(item);
                },
                ["DeleteAsync"] = args =>
                {
                    stored.RemoveAll(item => item.Id == (int)args[0]!);
                    return Task.CompletedTask;
                }
            });

            var outsider = Prepare(new MediaModel(media, Users(false)), _services);
            Assert.IsType<UnauthorizedResult>(await outsider.OnGetPickerAsync("image", null));
            Assert.IsType<UnauthorizedResult>(await outsider.OnPostPickerUploadAsync("image"));

            var page = Prepare(new MediaModel(media, Users(true)), _services);
            var listed = Assert.IsType<PartialViewResult>(await page.OnGetPickerAsync("image", "old"));
            Assert.Equal("_MediaPicker", listed.ViewName);
            Assert.Single(Assert.IsType<MediaPickerView>(listed.Model).Items);

            page.HttpContext.Request.Form = new FormCollection(new Dictionary<string, StringValues>(), new FormFileCollection
            {
                new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "files", "new.png") { Headers = new HeaderDictionary(), ContentType = "image/png" },
                new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "files", "list.pdf") { Headers = new HeaderDictionary(), ContentType = "application/pdf" },
                new FormFile(new MemoryStream(new byte[] { 1 }), 0, 1, "files", "blocked.png") { Headers = new HeaderDictionary(), ContentType = "image/png" }
            });
            var uploaded = Assert.IsType<MediaPickerView>(Assert.IsType<PartialViewResult>(await page.OnPostPickerUploadAsync("image")).Model);
            Assert.Equal(2, uploaded.Selected);
            Assert.Equal(2, uploaded.Items[0].Id);
            Assert.DoesNotContain(stored, item => item.FileName == "list.pdf");
            Assert.True(mediaControl.WasCalled("DeleteAsync"));
            Assert.Equal(2, uploaded.Notices.Count);
            Assert.Contains("list.pdf", uploaded.Notices[0].Message);
            Assert.Contains("blocked.png", uploaded.Notices[1].Message);

            page.Request.Headers["X-Media-Picker"] = "true";
            Assert.IsType<NoContentResult>(await page.OnPostUpdateAltTextAsync(2, "New alt"));
            Assert.True(mediaControl.WasCalled("UpdateAltTextAsync"));
        }

        [Fact]
        public void ImageWidgetsRefuseUnsafeAddresses()
        {
            var region = _widgets.Regions().First();
            Assert.Null(_widgets.Add(region, "image"));
            var widget = _widgets.Get(region).Last();
            Assert.Equal("core.admin.widgets.badUrl", _widgets.Update(region, widget.Id, "", new Dictionary<string, string> { ["src"] = "javascript:alert(1)" })!.Key);
            Assert.Null(_widgets.Update(region, widget.Id, "", new Dictionary<string, string> { ["src"] = "/media/a.png" }));
        }

        [Fact]
        public async Task PostBulkActionsCountWhatChangedAndIgnoreEmptyChoices()
        {
            var stored = new Dictionary<int, Post>
            {
                [1] = new() { Id = 1, Title = "One", Status = PostStatus.Draft },
                [2] = new() { Id = 2, Title = "Two", Status = PostStatus.Published, PublishedAt = new DateTime(2026, 1, 1) },
                [3] = new() { Id = 3, Title = "Three", Status = PostStatus.Draft }
            };
            var (posts, control) = Fake<IPostService>.Create(new()
            {
                ["GetAllPostsAsync"] = _ => Task.FromResult(stored.Values.ToList()),
                ["GetPostByIdAsync"] = args => Task.FromResult(stored.TryGetValue((int)args[0]!, out var post) ? post : null),
                ["UpdatePostAsync"] = args => Task.FromResult((Post)args[0]!)
            });

            var page = Prepare(new PostsModel(posts, Users(true)), _services);
            Assert.IsType<RedirectResult>(await page.OnPostBulkAsync("publish", new[] { 1, 2, 2, 9 }));
            Assert.Equal(PostStatus.Published, stored[1].Status);
            Assert.NotNull(stored[1].PublishedAt);
            Assert.Equal(new DateTime(2026, 1, 1), stored[2].PublishedAt);
            Assert.Equal("1 post published.", page.TempData.Take().Single().Message);

            page = Prepare(new PostsModel(posts, Users(true)), _services);
            await page.OnPostBulkAsync("draft", new[] { 1, 2, 3 });
            Assert.Equal("2 posts set to draft.", page.TempData.Take().Single().Message);

            page = Prepare(new PostsModel(posts, Users(true)), _services);
            await page.OnPostBulkAsync("", new[] { 1 });
            await page.OnPostBulkAsync("delete", null);
            Assert.Empty(page.TempData.Take());
            Assert.False(control.WasCalled("DeletePostAsync"));

            await page.OnPostBulkAsync("delete", new[] { 1, 3 });
            Assert.Equal("2 posts deleted.", page.TempData.Take().Single().Message);

            Assert.IsType<RedirectToPageResult>(await Prepare(new PostsModel(posts, Users(false)), _services).OnPostBulkAsync("delete", new[] { 1 }));
        }

        [Fact]
        public async Task PostListFiltersByStatusMonthTypeAndCategory()
        {
            var all = new List<Post>
            {
                new() { Id = 1, Title = "Alpha", Status = PostStatus.Published, Type = PostType.Page, PublishedAt = new DateTime(2026, 3, 2), AuthorUsername = "admin" },
                new() { Id = 2, Title = "Beta", Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 4, 2), AuthorUsername = "sam" },
                new() { Id = 3, Title = "Gamma", Status = PostStatus.Scheduled, ScheduledAt = new DateTime(2026, 5, 2), AuthorUsername = "admin" }
            };
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetAllPostsAsync"] = _ => Task.FromResult(all.ToList()),
                ["GetPostCategoriesAsync"] = args => Task.FromResult((int)args[0]! == 2 ? new List<Category> { new() { Id = 7, Name = "News" } } : new List<Category>())
            });

            async Task<PostsModel> Load(string query)
            {
                var page = Prepare(new PostsModel(posts, Users(true)), _services, query: query);
                await page.OnGet();
                return page;
            }

            Assert.Equal(new[] { 3, 2, 1 }, (await Load("")).Posts.Select(post => post.Id));
            Assert.Equal(new[] { 3, 1 }, (await Load("?status=mine")).Posts.Select(post => post.Id));
            Assert.Equal(new[] { 2 }, (await Load("?category=7")).Posts.Select(post => post.Id));
            Assert.Equal(new[] { 1 }, (await Load("?month=2026-03")).Posts.Select(post => post.Id));
            Assert.Equal(new[] { 1 }, (await Load("?type=page")).Posts.Select(post => post.Id));
            Assert.Equal(new[] { 1, 2, 3 }, (await Load("?orderby=title&order=asc")).Posts.Select(post => post.Id));
            var searched = await Load("?s=gam");
            Assert.Equal(3, searched.Posts.Single().Id);
            Assert.Equal("No posts found.", searched.List.Empty);
            Assert.Equal(new[] { "2026-05", "2026-04", "2026-03" }, searched.Months);
            Assert.Equal(new[] { "all", "mine", "published", "draft", "scheduled" }, searched.List.Statuses.Select(status => status.Key));
        }

        [Fact]
        public void UsersCanNeverBulkDeleteThemselvesOrAnAdministrator()
        {
            var admin = new User { UUID = "a", Username = "boss", Roles = UserRole.Admin };
            Assert.False(UsersModel.CanBulkDelete(admin, admin));
            Assert.False(UsersModel.CanBulkDelete(new User { UUID = "b", Username = "other", Roles = UserRole.Admin }, admin));
            Assert.False(UsersModel.CanBulkDelete(new User { UUID = "c", Username = "BOSS", Roles = UserRole.User }, admin));
            Assert.True(UsersModel.CanBulkDelete(new User { UUID = "d", Username = "reader", Roles = UserRole.User }, admin));
        }

        [Fact]
        public async Task TaxonomyBulkDeleteAndScreenOptionsSave()
        {
            var (taxonomy, control) = Fake<ITaxonomyService>.Create(new()
            {
                ["GetAllTagsAsync"] = _ => Task.FromResult(new List<Tag> { new() { Id = 1, Name = "b" }, new() { Id = 2, Name = "a" } })
            });
            var categories = Prepare(new CategoriesModel(taxonomy, Users(true)), _services);
            await categories.OnPostBulkAsync("delete", new[] { 4, 5 });
            Assert.Equal("2 categories deleted.", categories.TempData.Take().Single().Message);
            var tags = Prepare(new TagsModel(taxonomy, Users(true)), _services);
            Assert.IsType<PageResult>(await tags.OnGet());
            Assert.Equal(new[] { "a", "b" }, tags.Tags.Select(tag => tag.Name));
            await tags.OnPostBulkAsync("delete", new[] { 1 });
            Assert.Equal("1 tag deleted.", tags.TempData.Take().Single().Message);
            Assert.True(control.WasCalled("DeleteTagAsync"));

            var options = Prepare(new ScreenOptionsModel(_services.GetRequiredService<ScreenOptionsStore>(), Users(true)), _services);
            Assert.IsType<LocalRedirectResult>(await options.OnPostAsync("tags", 5, new[] { "slug", "count" }, new[] { "count" }, "/admin/tags?s=a"));
            var saved = _services.GetRequiredService<ScreenOptionsStore>().Get("admin", "tags");
            Assert.Equal(5, saved.PerPage);
            Assert.Equal(new[] { "slug" }, saved.Hidden);
            Assert.IsType<RedirectResult>(await options.OnPostAsync("tags", 0, null, null, "https://evil.test/"));
            Assert.Equal(ListTable.DefaultPerPage, _services.GetRequiredService<ScreenOptionsStore>().Get("admin", "tags").PerPage);
            Assert.IsType<RedirectToPageResult>(await Prepare(new ScreenOptionsModel(_services.GetRequiredService<ScreenOptionsStore>(), Users(false)), _services).OnPostAsync("tags", 5, null, null, null));
        }

        [Fact]
        public async Task ScreenOptionsOnlyRedirectsToLocalPaths()
        {
            Assert.True(ScreenOptionsModel.IsLocal("/admin/posts?s=a"));
            Assert.True(ScreenOptionsModel.IsLocal("/"));
            Assert.False(ScreenOptionsModel.IsLocal(null));
            Assert.False(ScreenOptionsModel.IsLocal(""));
            Assert.False(ScreenOptionsModel.IsLocal("//evil.test"));
            Assert.False(ScreenOptionsModel.IsLocal("/\\evil.test"));
            Assert.False(ScreenOptionsModel.IsLocal("https://evil.test/"));
            var options = Prepare(new ScreenOptionsModel(_services.GetRequiredService<ScreenOptionsStore>(), Users(true)), _services);
            Assert.IsType<RedirectResult>(options.OnGet());
            Assert.IsType<RedirectToPageResult>(await Prepare(new CategoriesModel(Fake<ITaxonomyService>.Create().Instance, Users(false)), _services).OnPostBulkAsync("delete", new[] { 1 }));
        }

        [Fact]
        public async Task CategoriesListShowsTheTreeAndCounts()
        {
            var parent = new Category { Id = 1, Name = "Parent", Slug = "parent" };
            var child = new Category { Id = 2, Name = "Child", Slug = "child", ParentId = 1 };
            var (taxonomy, _) = Fake<ITaxonomyService>.Create(new()
            {
                ["GetAllCategoriesAsync"] = _ => Task.FromResult(new List<Category> { parent, child }),
                ["BuildCategoryTree"] = _ => new List<CategoryNode> { new() { Category = parent, Children = new List<CategoryNode> { new() { Category = child } } } }
            });
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetAllPostsAsync"] = _ => Task.FromResult(new List<Post> { new() { Id = 7 } }),
                ["GetPostCategoriesAsync"] = _ => Task.FromResult(new List<Category> { child, child })
            });
            var services = PageHarness.Services(s => s.AddSingleton(posts).AddSingleton(new ScreenOptionsStore(Path.Combine(_root, "categories-screen.json"))));
            var page = Prepare(new CategoriesModel(taxonomy, Users(true)), services);
            Assert.IsType<PageResult>(await page.OnGet());
            Assert.Equal(2, page.Rows.Count);
            Assert.Equal(1, page.Counts[2]);
            Assert.False(page.Counts.ContainsKey(1));
        }

        [Fact]
        public async Task UsersAndPluginsListsRejectNonAdminsAndIgnoreEmptySelections()
        {
            var guest = Users(false);
            var users = Prepare(new UsersModel(guest, null!, Log), _services);
            Assert.IsType<RedirectToPageResult>(await users.OnGet());
            Assert.IsType<RedirectToPageResult>(await users.OnPostBulkAsync("delete", new[] { "x" }));
            var plugins = Prepare(new PluginsModel(guest, null!), _services);
            Assert.IsType<RedirectToPageResult>(await plugins.OnGet());
            Assert.IsType<RedirectToPageResult>(await plugins.OnPostBulkAsync("disable", new[] { "Shop" }));
            var admin = Prepare(new UsersModel(Users(true), null!, Log), _services);
            Assert.IsType<RedirectToPageResult>(await admin.OnPostBulkAsync("delete", null));
            Assert.Empty(admin.TempData.Take());
        }

        [Fact]
        public async Task PostEditorValidatesAndSavesTheLayout()
        {
            var (posts, postControl) = Fake<IPostService>.Create(new()
            {
                ["GenerateUniqueSlugAsync"] = _ => Task.FromResult("hello")
            });
            var (taxonomy, _) = Fake<ITaxonomyService>.Create();
            var (media, _) = Fake<IMediaService>.Create();
            var (meta, metaControl) = Fake<IPostMetaService>.Create(new() { ["get_Fields"] = _ => new List<MetaField>() });

            var page = Prepare(new PostEditorModel(posts, taxonomy, media, Users(true), meta, _themes), _services);
            Assert.IsType<PageResult>(await page.OnGetAsync(0));
            Assert.Equal(new[] { "default", "full-width" }, page.Layouts);

            page.Post = new Post { Title = "" };
            Assert.IsType<PageResult>(await page.OnPostAsync());
            Assert.Equal("Title is required.", page.ModelState["Post.Title"]!.Errors[0].ErrorMessage);

            page = Prepare(new PostEditorModel(posts, taxonomy, media, Users(true), meta, _themes), _services);
            page.Post = new Post { Title = "Hello" };
            page.Meta = new Dictionary<string, string> { [ThemePages.LayoutMetaKey] = "full-width" };
            await page.OnPostAsync();

            Assert.True(postControl.WasCalled("CreatePostAsync"));
            Assert.Equal("hello", page.Post.Slug);
            Assert.Contains(metaControl.Calls, call => call.Method == "SetAsync" && (string)call.Args[1]! == ThemePages.LayoutMetaKey && (string?)call.Args[2] == "full-width");
            Assert.Equal("Post saved.", Flash(page));
        }
    
        [Fact]
        public void TrashKeepsTheOldSlugAndStatusForRestore()
        {
            Assert.Equal("hello__trashed", PostTrash.TrashedSlug("hello"));
            Assert.Equal("hello__trashed", PostTrash.TrashedSlug("hello__trashed"));
            Assert.Equal("hello", PostTrash.UntrashedSlug("hello__trashed"));
            Assert.Equal("plain", PostTrash.UntrashedSlug("plain"));
            Assert.Equal("untitled", PostTrash.UntrashedSlug("__trashed"));
            Assert.Equal(PostStatus.Published, PostTrash.RestoredStatus("1"));
            Assert.Equal(PostStatus.Scheduled, PostTrash.RestoredStatus("2"));
            Assert.Equal(PostStatus.Draft, PostTrash.RestoredStatus("4"));
            Assert.Equal(PostStatus.Draft, PostTrash.RestoredStatus("99"));
            Assert.Equal(PostStatus.Draft, PostTrash.RestoredStatus(null));
            var when = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
            Assert.Equal(when, PostTrash.TrashedAt(when.ToString("O"), DateTime.MinValue));
            Assert.Equal(DateTime.MinValue, PostTrash.TrashedAt("bad", DateTime.MinValue));
        }

        private static (PostTrash Trash, Dictionary<int, Post> Posts, Dictionary<(int, string), string> Meta, IPostService Service) TrashWorld(DateTime now, params Post[] items)
        {
            var stored = items.ToDictionary(post => post.Id);
            var meta = new Dictionary<(int, string), string>();
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetAllPostsAsync"] = _ => Task.FromResult(stored.Values.ToList()),
                ["GetPostByIdAsync"] = args => Task.FromResult(stored.TryGetValue((int)args[0]!, out var post) ? post : null),
                ["GetPostBySlugAsync"] = args => Task.FromResult(stored.Values.FirstOrDefault(post => post.Slug == (string)args[0]!)),
                ["GetPostsByStatusAsync"] = args => Task.FromResult(stored.Values.Where(post => post.Status == (PostStatus)args[0]!).ToList()),
                ["GetPostCategoriesAsync"] = _ => Task.FromResult(new List<Category>()),
                ["UpdatePostAsync"] = args => Task.FromResult((Post)args[0]!),
                ["DeletePostAsync"] = args => { stored.Remove((int)args[0]!); return Task.CompletedTask; }
            });
            var (metaService, _) = Fake<IPostMetaService>.Create(new()
            {
                ["GetAsync"] = args => Task.FromResult(meta.TryGetValue(((int)args[0]!, (string)args[1]!), out var value) ? value : null),
                ["SetAsync"] = args =>
                {
                    var key = ((int)args[0]!, (string)args[1]!);
                    if (args[2] is string value) meta[key] = value; else meta.Remove(key);
                    return Task.CompletedTask;
                }
            });
            return (new PostTrash(posts, metaService, () => now), stored, meta, posts);
        }

        [Fact]
        public async Task TrashRestoresStatusAndSlugAndEmptiesAfterThirtyDays()
        {
            var now = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc);
            var (trash, stored, meta, _) = TrashWorld(now,
                new Post { Id = 1, Slug = "about", Status = PostStatus.Published },
                new Post { Id = 2, Slug = "old", Status = PostStatus.Draft });

            Assert.True(await trash.TrashAsync(1));
            Assert.False(await trash.TrashAsync(1));
            Assert.False(await trash.TrashAsync(9));
            Assert.Equal(PostStatus.Trash, stored[1].Status);
            Assert.Equal("about__trashed", stored[1].Slug);
            Assert.Equal("1", meta[(1, PostTrash.StatusKey)]);

            stored[3] = new Post { Id = 3, Slug = "about", Status = PostStatus.Draft };
            Assert.True(await trash.RestoreAsync(1));
            Assert.False(await trash.RestoreAsync(1));
            Assert.Equal(PostStatus.Published, stored[1].Status);
            Assert.Equal("about-1", stored[1].Slug);
            Assert.Empty(meta);

            await trash.TrashAsync(1);
            await trash.TrashAsync(2);
            meta[(2, PostTrash.TimeKey)] = now.AddDays(-31).ToString("O");
            meta[(1, PostTrash.TimeKey)] = now.AddDays(-29).ToString("O");
            Assert.Equal(1, await trash.EmptyAsync(expiredOnly: true));
            Assert.False(stored.ContainsKey(2));
            Assert.True(stored.ContainsKey(1));
            Assert.Equal(1, await trash.EmptyAsync());
            Assert.False(stored.ContainsKey(1));
        }

        [Fact]
        public async Task PostsMoveToTrashRestoreAndEmpty()
        {
            var (trash, stored, _, posts) = TrashWorld(DateTime.UtcNow,
                new Post { Id = 1, Title = "One", Slug = "one", Status = PostStatus.Published },
                new Post { Id = 2, Title = "Two", Slug = "two__trashed", Status = PostStatus.Trash },
                new Post { Id = 3, Title = "Three", Slug = "three", Status = PostStatus.Draft });
            PostsModel Page(bool admin = true) => Prepare(new PostsModel(posts, Users(admin), trash), _services);

            async Task<PostsModel> Load(string query)
            {
                var page = Prepare(new PostsModel(posts, Users(true), trash), _services, query: query);
                await page.OnGet();
                return page;
            }

            var all = await Load("");
            Assert.Equal(new[] { 1, 3 }, all.Posts.Select(post => post.Id).OrderBy(id => id));
            Assert.Contains(all.List.Statuses, status => status.Key == "trash" && status.Count == 1);
            Assert.Contains(all.List.BulkActions, action => action.Key == "trash");
            Assert.False(all.InTrash);
            var inTrash = await Load("?status=trash");
            Assert.True(inTrash.InTrash);
            Assert.Equal(2, inTrash.Posts.Single().Id);
            Assert.Equal(new[] { "restore", "delete" }, inTrash.List.BulkActions.Select(action => action.Key));

            var page = Page();
            Assert.IsType<RedirectResult>(await page.OnPostTrashAsync(1));
            var notice = page.TempData.Take().Single();
            Assert.Equal("1 post moved to the Trash.", notice.Message);
            Assert.True(notice.Actions!.Single().Post);
            Assert.EndsWith("/admin/posts?handler=Restore&ids=1", notice.Actions!.Single().Url);
            page = Page();
            await page.OnPostTrashAsync(1);
            Assert.Empty(page.TempData.Take());

            page = Page();
            await page.OnPostRestoreAsync(new[] { 1, 2, 3, 9 });
            Assert.Equal("2 posts restored from the Trash.", page.TempData.Take().Single().Message);
            page = Page();
            await page.OnPostRestoreAsync(null);
            Assert.Empty(page.TempData.Take());

            page = Page();
            await page.OnPostBulkAsync("trash", new[] { 1, 3 });
            Assert.Equal("2 posts moved to the Trash.", page.TempData.Take().Single().Message);
            page = Page();
            await page.OnPostBulkAsync("restore", new[] { 1 });
            Assert.Equal("1 post restored from the Trash.", page.TempData.Take().Single().Message);

            page = Page();
            await page.OnPostEmptyTrashAsync();
            Assert.Equal("1 post deleted.", page.TempData.Take().Single().Message);
            Assert.False(stored.ContainsKey(3));
            page = Page();
            await page.OnPostEmptyTrashAsync();
            Assert.Empty(page.TempData.Take());

            Assert.IsType<RedirectToPageResult>(await Page(false).OnPostTrashAsync(1));
            Assert.IsType<RedirectToPageResult>(await Page(false).OnPostRestoreAsync(new[] { 1 }));
            Assert.IsType<RedirectToPageResult>(await Page(false).OnPostEmptyTrashAsync());
        }

        [Fact]
        public async Task PostEditorRefusesTrashedPostsAndCountsSkipThem()
        {
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetPostByIdAsync"] = _ => Task.FromResult<Post?>(new Post { Id = 5, Status = PostStatus.Trash }),
                ["GetAllPostsAsync"] = _ => Task.FromResult(new List<Post> { new() { Id = 5, Status = PostStatus.Trash }, new() { Id = 6 } }),
                ["GetPostCategoriesAsync"] = _ => Task.FromResult(new List<Category> { new() { Id = 7 } })
            });
            var (taxonomy, _) = Fake<ITaxonomyService>.Create();
            var (media, _) = Fake<IMediaService>.Create();
            var (meta, _) = Fake<IPostMetaService>.Create(new() { ["get_Fields"] = _ => new List<MetaField>() });

            var page = Prepare(new PostEditorModel(posts, taxonomy, media, Users(true), meta, _themes), _services);
            var redirect = Assert.IsType<RedirectResult>(await page.OnGetAsync(5));
            Assert.EndsWith("/admin/posts?status=trash", redirect.Url);
            Assert.StartsWith("You cannot edit this item", page.TempData.Take().Single().Message);

            Assert.Equal(1, (await CategoriesModel.CountsAsync(posts, false))[7]);
        }

        [Fact]
        public void QuickEditChecksTitleStatusAndDate()
        {
            var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
            Assert.Equal("core.admin.posts.titleRequired", PostsModel.ValidateQuick(" ", 0, null, now).Error);
            Assert.Equal("core.admin.quickEdit.badStatus", PostsModel.ValidateQuick("A", 4, null, now).Error);
            Assert.Equal("core.admin.quickEdit.badStatus", PostsModel.ValidateQuick("A", 9, null, now).Error);
            Assert.Equal("core.admin.quickEdit.badDate", PostsModel.ValidateQuick("A", 1, "tomorrow", now).Error);
            Assert.Equal("core.admin.quickEdit.scheduleFuture", PostsModel.ValidateQuick("A", 2, null, now).Error);
            Assert.Equal("core.admin.quickEdit.scheduleFuture", PostsModel.ValidateQuick("A", 2, "2026-12-01T10:00", now).Error);
            var (error, when) = PostsModel.ValidateQuick("A", 2, "2027-01-02T03:04", now);
            Assert.Null(error);
            Assert.Equal(SharpPress.Localization.SiteTime.FromSite(new DateTime(2027, 1, 2, 3, 4, 0)), when);
            Assert.Equal((null, null), PostsModel.ValidateQuick("A", 0, "", now));

            var scheduledAt = new DateTime(2027, 1, 2, 3, 4, 0, DateTimeKind.Utc);
            Assert.Equal(SharpPress.Localization.SiteTime.Input(scheduledAt), PostsModel.QuickDate(new Post { Status = PostStatus.Scheduled, ScheduledAt = scheduledAt }));
            Assert.Equal(SharpPress.Localization.SiteTime.Input(scheduledAt), PostsModel.QuickDate(new Post { Status = PostStatus.Published, PublishedAt = scheduledAt }));
            Assert.Equal("", PostsModel.QuickDate(new Post { Status = PostStatus.Draft, PublishedAt = scheduledAt }));
        }

        [Fact]
        public async Task QuickEditOpensSavesAndRefuses()
        {
            var stored = new Dictionary<int, Post>
            {
                [1] = new() { Id = 1, Title = "One", Slug = "one", Status = PostStatus.Draft },
                [2] = new() { Id = 2, Title = "About", Slug = "about", Status = PostStatus.Published },
                [3] = new() { Id = 3, Title = "Gone", Slug = "gone__trashed", Status = PostStatus.Trash }
            };
            var categories = new Dictionary<int, List<int>>();
            var tags = new Dictionary<int, List<int>>();
            var (posts, control) = Fake<IPostService>.Create(new()
            {
                ["GetPostByIdAsync"] = args => Task.FromResult(stored.TryGetValue((int)args[0]!, out var post) ? post : null),
                ["GetPostBySlugAsync"] = args => Task.FromResult(stored.Values.FirstOrDefault(post => post.Slug == (string)args[0]!)),
                ["UpdatePostAsync"] = args => Task.FromResult((Post)args[0]!),
                ["SetPostCategoriesAsync"] = args => { categories[(int)args[0]!] = (List<int>)args[1]!; return Task.CompletedTask; },
                ["SetPostTagsAsync"] = args => { tags[(int)args[0]!] = (List<int>)args[1]!; return Task.CompletedTask; },
                ["GetPostCategoriesAsync"] = args => Task.FromResult(categories.TryGetValue((int)args[0]!, out var ids) ? ids.Select(id => new Category { Id = id, Name = "C" + id }).ToList() : new List<Category>()),
                ["GetPostTagsAsync"] = _ => Task.FromResult(new List<Tag>())
            });
            PostsModel Page(bool admin = true) => Prepare(new PostsModel(posts, Users(admin)), _services);

            var form = Assert.IsType<PartialViewResult>(await Page().OnGetQuickEditAsync(1));
            Assert.Equal("_PostQuickEdit", form.ViewName);
            var view = Assert.IsType<QuickEditView>(form.ViewData.Model);
            Assert.Equal("One", view.Post.Title);
            Assert.Null(view.Error);
            Assert.IsType<NotFoundResult>(await Page().OnGetQuickEditAsync(9));
            Assert.Equal(409, Assert.IsType<ObjectResult>(await Page().OnGetQuickEditAsync(3)).StatusCode);
            Assert.IsType<ForbidResult>(await Page(false).OnGetQuickEditAsync(1));

            var saved = Assert.IsType<PartialViewResult>(await Page().OnPostQuickSaveAsync(1, " New title ", "About", (int)PostStatus.Published, "2026-11-01T09:30", new[] { 5, 5 }, new[] { 7 }));
            Assert.Equal("_PostRow", saved.ViewName);
            var row = Assert.IsType<PostRowView>(saved.ViewData.Model);
            Assert.Equal("New title", stored[1].Title);
            Assert.Equal("about-1", stored[1].Slug);
            Assert.Equal(PostStatus.Published, stored[1].Status);
            Assert.Equal(SharpPress.Localization.SiteTime.FromSite(new DateTime(2026, 11, 1, 9, 30, 0)), stored[1].PublishedAt);
            Assert.Equal(new List<int> { 5 }, categories[1]);
            Assert.Equal(new List<int> { 7 }, tags[1]);
            Assert.Single(row.Categories);

            await Page().OnPostQuickSaveAsync(2, "About", "", (int)PostStatus.Scheduled, "2099-01-01T00:00", null, null);
            Assert.Equal("about", stored[2].Slug);
            Assert.Equal(PostStatus.Scheduled, stored[2].Status);
            Assert.Equal(SharpPress.Localization.SiteTime.FromSite(new DateTime(2099, 1, 1)), stored[2].ScheduledAt);
            Assert.Empty(categories[2]);

            var page = Page();
            var refused = Assert.IsType<PartialViewResult>(await page.OnPostQuickSaveAsync(2, "", "x", 0, null, new[] { 5 }, null));
            Assert.Equal(422, refused.StatusCode);
            var again = Assert.IsType<QuickEditView>(refused.ViewData.Model);
            Assert.Equal("Title is required.", again.Error);
            Assert.Contains(5, again.CategoryIds);
            Assert.Equal("About", stored[2].Title);

            Assert.IsType<NotFoundResult>(await Page().OnPostQuickSaveAsync(9, "A", "", 0, null, null, null));
            Assert.Equal(409, Assert.IsType<ObjectResult>(await Page().OnPostQuickSaveAsync(3, "A", "", 0, null, null, null)).StatusCode);
            Assert.IsType<ForbidResult>(await Page(false).OnPostQuickSaveAsync(1, "A", "", 0, null, null, null));
            Assert.Equal(2, control.Calls.Count(call => call.Method == "UpdatePostAsync"));
        }

        [Fact]
        public async Task EditorAutosaveSavesDraftsAndKeepsLivePostsAside()
        {
            var stored = new Dictionary<int, Post>
            {
                [1] = new() { Id = 1, Title = "Draft", Slug = "draft", Status = PostStatus.Draft, UpdatedAt = new DateTime(2026, 1, 1) },
                [2] = new() { Id = 2, Title = "Live", Slug = "live", Content = "old", Status = PostStatus.Published, UpdatedAt = new DateTime(2026, 1, 1) },
                [3] = new() { Id = 3, Title = "Gone", Status = PostStatus.Trash },
                [4] = new() { Id = 4, Title = "Taken", Slug = "taken", Status = PostStatus.Draft }
            };
            var meta = new Dictionary<(int, string), string>();
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetPostByIdAsync"] = args => Task.FromResult(stored.TryGetValue((int)args[0]!, out var post) ? post : null),
                ["GetPostBySlugAsync"] = args => Task.FromResult(stored.Values.FirstOrDefault(post => post.Slug == (string)args[0]!)),
                ["UpdatePostAsync"] = args => Task.FromResult((Post)args[0]!)
            });
            var (metaService, _) = Fake<IPostMetaService>.Create(new()
            {
                ["get_Fields"] = _ => new List<MetaField>(),
                ["GetAllAsync"] = args => Task.FromResult(meta.Where(pair => pair.Key.Item1 == (int)args[0]!).ToDictionary(pair => pair.Key.Item2, pair => pair.Value)),
                ["SetAsync"] = args =>
                {
                    var key = ((int)args[0]!, (string)args[1]!);
                    if (args[2] is string value) meta[key] = value; else meta.Remove(key);
                    return Task.CompletedTask;
                }
            });
            var (taxonomy, _) = Fake<ITaxonomyService>.Create();
            var (media, _) = Fake<IMediaService>.Create();
            PostEditorModel Editor(bool admin = true) => Prepare(new PostEditorModel(posts, taxonomy, media, Users(admin), metaService, _themes), _services);

            Assert.True(PostEditorModel.SavesInPlace(PostStatus.Draft));
            Assert.True(PostEditorModel.SavesInPlace(PostStatus.Scheduled));
            Assert.False(PostEditorModel.SavesInPlace(PostStatus.Published));
            Assert.Null(PostEditorModel.Autosaved.Read(null));
            Assert.Null(PostEditorModel.Autosaved.Read("{broken"));

            var result = Assert.IsType<JsonResult>(await Editor().OnPostAutosaveAsync(1, "Draft two", "Taken", "short", "<p>body</p>"));
            Assert.Contains("Draft saved at", System.Text.Json.JsonSerializer.Serialize(result.Value));
            Assert.Equal("Draft two", stored[1].Title);
            Assert.Equal("taken-1", stored[1].Slug);
            Assert.Equal("<p>body</p>", stored[1].Content);
            Assert.Equal(PostStatus.Draft, stored[1].Status);

            await Editor().OnPostAutosaveAsync(2, "Live edit", "live", "", "new");
            Assert.Equal("old", stored[2].Content);
            Assert.Equal("Live", stored[2].Title);
            var copy = PostEditorModel.Autosaved.Read(meta[(2, PostEditorModel.AutosaveKey)])!;
            Assert.Equal("Live edit", copy.Title);
            Assert.Equal("new", copy.Content);

            var editor = Editor();
            await editor.OnGetAsync(2);
            Assert.Equal("Live edit", editor.Autosave!.Title);
            stored[2].UpdatedAt = DateTime.UtcNow.AddMinutes(5);
            editor = Editor();
            await editor.OnGetAsync(2);
            Assert.Null(editor.Autosave);

            Assert.IsType<NoContentResult>(await Editor().OnPostDiscardAutosaveAsync(2));
            Assert.False(meta.ContainsKey((2, PostEditorModel.AutosaveKey)));

            Assert.IsType<NotFoundResult>(await Editor().OnPostAutosaveAsync(9, "", "", "", ""));
            Assert.Equal(409, Assert.IsType<ObjectResult>(await Editor().OnPostAutosaveAsync(3, "", "", "", "")).StatusCode);
            Assert.IsType<ForbidResult>(await Editor(false).OnPostAutosaveAsync(1, "", "", "", ""));
            Assert.IsType<ForbidResult>(await Editor(false).OnPostDiscardAutosaveAsync(1));
        }
    }
}
