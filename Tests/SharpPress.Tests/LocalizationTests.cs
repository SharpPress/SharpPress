using System.Globalization;
using SharpPress.Middlewares;
using SharpPress.Services.Localization;

namespace SharpPress.Tests
{
    public class LocalizationTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory().FullName;

        public void Dispose() => Directory.Delete(_root, true);

        private string Folder(string name, params (string Culture, string Json)[] files)
        {
            var directory = Path.Combine(_root, name);
            Directory.CreateDirectory(directory);
            foreach (var (culture, json) in files)
                File.WriteAllText(Path.Combine(directory, culture + ".json"), json);
            return directory;
        }

        private TranslationRegistry Registry() => new(Folder("core",
            ("en", """{ "core": { "hello": "Hello {name}", "only": "English only", "posts": { "one": "{count} post", "other": "{count} posts" } } }"""),
            ("fa", """{ "core": { "hello": "سلام {name}", "posts": { "one": "{count} نوشته", "other": "{count} نوشته" } } }"""),
            ("fr", """{ "core.hello": "Bonjour {name}" }""")));

        [Fact]
        public void LookupFallsBackThroughTheCultureChain()
        {
            var registry = Registry();

            Assert.Equal("سلام Ana", new Translator(registry, new[] { "core" }, CultureInfo.GetCultureInfo("fa-IR")).Get("core.hello", new { name = "Ana" }));
            Assert.Equal("English only", new Translator(registry, new[] { "core" }, CultureInfo.GetCultureInfo("fa")).Get("core.only"));
            Assert.Equal("Bonjour Ana", new Translator(registry, new[] { "core" }, CultureInfo.GetCultureInfo("fr")).Get("core.hello", new { name = "Ana" }));
            Assert.Equal("core.missing", new Translator(registry, new[] { "core" }, CultureInfo.GetCultureInfo("en")).Get("core.missing"));
            Assert.Equal("Hello {name}", new Translator(registry, new[] { "core" }, CultureInfo.GetCultureInfo("en")).Get("core.hello"));
        }

        [Fact]
        public void PluralsPickTheRightForm()
        {
            var en = new Translator(Registry(), new[] { "core" }, CultureInfo.GetCultureInfo("en"));

            Assert.Equal("1 post", en.Plural("core.posts", 1));
            Assert.Equal("3 posts", en.Plural("core.posts", 3));
            Assert.Equal("3 posts", en.Get("core.posts", new { count = 3 }));
            Assert.Equal("one", PluralRules.Category("fa", 0));
            Assert.Equal("few", PluralRules.Category("ru", 3));
            Assert.Equal("many", PluralRules.Category("ru", 12));
            Assert.Equal("other", PluralRules.Category("ja", 1));
        }

        [Fact]
        public void OwnersAreSearchedBeforeCoreAndUnregisterCleanly()
        {
            var registry = Registry();
            var plugin = Folder("plugin", ("en", """{ "core.hello": "Plugin hi", "plugin.only": "Mine" }"""));
            var registration = registry.Register("plugin:sample", plugin);
            var translator = registry.For("plugin:sample");

            Assert.Equal("Plugin hi", translator.Get("core.hello"));
            Assert.Equal("Mine", translator.Get("plugin.only"));
            Assert.Equal("Hello {name}", registry.For().Get("core.hello"));

            registration.Dispose();

            Assert.Equal("plugin.only", translator.Get("plugin.only"));
        }

        [Fact]
        public void OverridesWinOverFiles()
        {
            var registry = Registry();
            registry.SetOverrides("core", "en", new Dictionary<string, string> { ["core.only"] = "Changed" });

            Assert.Equal("Changed", new Translator(registry, new[] { "core" }, CultureInfo.GetCultureInfo("en")).Get("core.only"));
            Assert.True(new Translator(registry, new[] { "core" }, CultureInfo.GetCultureInfo("en")).Has("core.only"));
        }

        [Fact]
        public void AvailableCulturesComeFromFiles()
        {
            Assert.Equal(new[] { "en", "fa", "fr" }, Registry().AvailableCultures());
            Assert.False(TranslationRegistry.IsValidCultureName("../etc"));
            Assert.False(TranslationRegistry.IsValidCultureName("xx-not-real-1"));
            Assert.Equal(new[] { "fa-IR", "fa", "en" }, TranslationRegistry.FallbackChain("fa-IR"));
        }

        [Fact]
        public void CultureIsResolvedFromPrefixQueryCookieHeaderThenDefault()
        {
            var options = new LanguageOptions("en", new[] { "en", "fa" });

            Assert.Equal(("fa", "/blog/x"), CultureMiddleware.SplitPrefix(options, "/fa/blog/x"));
            Assert.Equal(("fa", "/"), CultureMiddleware.SplitPrefix(options, "/FA"));
            Assert.Equal((null, "/en/blog"), CultureMiddleware.SplitPrefix(options, "/en/blog"));
            Assert.Equal((null, "/fashion"), CultureMiddleware.SplitPrefix(options, "/fashion"));

            Assert.Equal("fa", CultureMiddleware.Resolve(options, "fa", "en", "en", "en"));
            Assert.Equal("fa", CultureMiddleware.Resolve(options, null, "fa", "en", null));
            Assert.Equal("fa", CultureMiddleware.Resolve(options, null, null, "fa", null));
            Assert.Equal("fa", CultureMiddleware.Resolve(options, null, "de", null, "de-DE, fa-IR;q=0.8, en;q=0.5"));
            Assert.Equal("en", CultureMiddleware.Resolve(options, null, null, "xx", "de"));
        }

        public static string RepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null && !File.Exists(Path.Combine(directory.FullName, "SharpPress.sln")))
                directory = directory.Parent;
            return directory!.FullName;
        }

        public static IReadOnlyList<string> UsedKeys(string prefix)
        {
            var pattern = new System.Text.RegularExpressions.Regex("\"(" + prefix + "\\.[A-Za-z0-9_.]+)\"");
            return Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "Server"), "*.cs*", SearchOption.AllDirectories)
                .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .SelectMany(file => pattern.Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
                .Where(key => key != "theme.json" && !key.EndsWith('.'))
                .Distinct()
                .OrderBy(key => key)
                .ToList();
        }

        [Fact]
        public void EveryKeyUsedInCodeHasAnEnglishText()
        {
            var root = RepositoryRoot();
            var core = new TranslationRegistry(Path.Combine(root, "Server", "lang"));
            var theme = new TranslationRegistry(Path.Combine(root, "Server", "Themes", "default", "lang"));
            var english = CultureInfo.GetCultureInfo("en");

            var missingCore = UsedKeys("core").Where(key => !new Translator(core, new[] { "core" }, english).Has(key)).ToList();
            var missingTheme = UsedKeys("theme").Where(key => !new Translator(theme, new[] { "core" }, english).Has(key)).ToList();

            Assert.Empty(missingCore);
            Assert.Empty(missingTheme);
        }

        [Fact]
        public void KeysBuiltAtRuntimeHaveEnglishTexts()
        {
            var core = new TranslationRegistry(Path.Combine(RepositoryRoot(), "Server", "lang"));
            var t = new Translator(core, new[] { "core" }, CultureInfo.GetCultureInfo("en"));
            var keys = Enum.GetNames<SharpPress.Models.PostType>().Select(name => "core.admin.postType." + name)
                .Concat(Enum.GetNames<SharpPress.Models.PostStatus>().Select(name => "core.admin.postStatus." + name))
                .Concat(SharpPress.Services.Themes.ThemeSettingsStore.FontStacks.Keys.Select(name => "core.admin.customize.font." + name))
                .Concat(new[] { "image", "video", "audio", "document" }.Select(name => "core.admin.media.kind." + name))
                .Concat(new SharpPress.Services.Themes.WidgetRegistry().Types.SelectMany(type => type.Fields.Select(field => field.Label).Append(type.Name)));

            Assert.Empty(keys.Where(key => !t.Has(key)));
        }

        [Fact]
        public void LanguageOptionsIgnoreInvalidNames()
        {
            var config = new SharpPress.Models.ServerConfig
            {
                SiteSettings = new SharpPress.Models.SiteSettings
                {
                    General = new SharpPress.Models.GeneralSettings { DefaultLanguage = "fa", EnabledLanguages = new() { "en", "../bad", "fa" } }
                }
            };

            var options = CultureMiddleware.Options(config);

            Assert.Equal("fa", options.Default);
            Assert.Equal(new[] { "fa", "en" }, options.Enabled);
        }
    }
}
