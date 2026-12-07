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
            page.Input = new SettingsModel.SettingsInput { SiteName = "Renamed", SiteUrl = "site.test", DefaultLanguage = "xx", EnabledLanguages = new() { "en", "../bad" }, SessionTimeout = 30 };
            await page.OnPost();

            Assert.Equal("Settings saved.", page.TempData["SuccessMessage"]);
            Assert.Equal("Renamed", config.Config.SiteSettings.General.SiteName);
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
        public void PluginContextLoadsTranslationsAndTranslatesMenus()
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
                .AddSingleton(registry)
                .BuildServiceProvider();
            var menu = new AdminMenuService();
            var scope = new PluginScope();
            var context = new PluginContext(Log, services.GetRequiredService<IServiceScopeFactory>(), services, menu, scope, "SamplePlugin", Path.GetTempPath(), typeof(SamplePlugin.SampleDemoPlugin).Assembly);

            context.RegisterAdminMenuItem("sample.menu", "", "/admin/sample");
            context.Settings.Expose<SamplePlugin.SampleSettings>("Sample");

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

            scope.Dispose();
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
            Assert.Equal("Post deleted.", Flash(postsPage));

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
    }
}
