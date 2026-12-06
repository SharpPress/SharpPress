using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class ThemeTests
    {
        private static readonly System.Version Host = new(2, 0, 0);

        private static string Manifest(string id, string? parent = null, string extra = "")
            => $$"""{ "id": "{{id}}", "name": "{{id}}", "version": "1.0.0" {{(parent == null ? "" : $", \"parent\": \"{parent}\"")}} {{extra}} }""";

        private static string CreateRoot(params (string Id, string Json)[] themes)
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            foreach (var (id, json) in themes)
            {
                Directory.CreateDirectory(Path.Combine(root, id));
                File.WriteAllText(Path.Combine(root, id, "theme.json"), json);
            }

            return root;
        }

        [Fact]
        public void ValidManifestParses()
        {
            var result = ThemeManifestReader.Parse(Manifest("blue", extra: """, "settings": [ { "key": "accent", "type": "color", "default": "#123456", "cssVar": "--site-accent" } ]"""), Host);

            Assert.True(result.IsValid, string.Join(" ", result.Errors));
            Assert.Equal("accent", result.Manifest!.Settings[0].Key);
        }

        [Theory]
        [InlineData("""{ "id": "Bad Id", "name": "x", "version": "1.0.0" }""")]
        [InlineData("""{ "id": "x", "name": "", "version": "1.0.0" }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "one" }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "minHostVersion": "9.0.0" }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "parent": "x" }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "layouts": [] }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "settings": [ { "key": "a", "type": "nope" } ] }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "settings": [ { "key": "a", "type": "select" } ] }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "settings": [ { "key": "a", "type": "color", "default": "red" } ] }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "settings": [ { "key": "a", "type": "text", "cssVar": "accent" } ] }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "settings": [ { "key": "a" }, { "key": "a" } ] }""")]
        [InlineData("""{ "id": "x", "name": "x", "version": "1.0.0", "settings": [ { "key": "a", "type": "number", "default": "big" } ] }""")]
        [InlineData("not json")]
        public void InvalidManifestsAreRejected(string json)
        {
            Assert.False(ThemeManifestReader.Parse(json, Host).IsValid);
        }

        [Fact]
        public void ManagerFallsBackToDefaultAndFollowsParents()
        {
            var root = CreateRoot(("default", Manifest("default")), ("base", Manifest("base")), ("child", Manifest("child", "base")), ("broken", "{"));
            var manager = new ThemeManager(root, Host);

            Assert.Equal("default", manager.Active.Id);
            Assert.False(manager.Find("broken")!.IsValid);
            Assert.Throws<InvalidOperationException>(() => manager.Activate("broken"));

            manager.Activate("child");

            Assert.Equal(new[] { "child", "base", "default" }, manager.Chain().Select(theme => theme.Id));
            Assert.Equal("child", new ThemeManager(root, Host).ActiveId);
            Directory.Delete(root, true);
        }

        [Fact]
        public void MissingParentsAndLoopsAreProblems()
        {
            var root = CreateRoot(("default", Manifest("default")), ("orphan", Manifest("orphan", "gone")), ("a", Manifest("a", "b")), ("b", Manifest("b", "a")), ("wrong", Manifest("other")));
            var manager = new ThemeManager(root, Host);

            Assert.Contains(manager.ProblemsFor("orphan"), problem => problem.Contains("not installed"));
            Assert.Contains(manager.ProblemsFor("a"), problem => problem.Contains("loop"));
            Assert.NotEmpty(manager.ProblemsFor("wrong"));
            Assert.NotEmpty(manager.ProblemsFor("missing"));
            Directory.Delete(root, true);
        }

        [Fact]
        public void ChildSettingsOverrideParentSettings()
        {
            var root = CreateRoot(
                ("default", Manifest("default", extra: """, "settings": [ { "key": "accent", "type": "color", "default": "#111111" }, { "key": "font", "type": "font" } ]""")),
                ("child", Manifest("child", "default", """, "settings": [ { "key": "accent", "type": "color", "default": "#222222" } ]""")));
            var manager = new ThemeManager(root, Host);
            manager.Activate("child");

            var settings = manager.SettingsFor();

            Assert.Equal(2, settings.Count);
            Assert.Equal("#222222", settings.Single(setting => setting.Key == "accent").Default);
            Directory.Delete(root, true);
        }

        [Fact]
        public async Task BuiltInDefaultThemeRendersEveryTemplate()
        {
            var manager = new ThemeManager();
            var renderer = new ThemeRenderer(manager, new Logger(Path.Combine(Path.GetTempPath(), "sharppress-tests")));
            var sample = new ThemeView
            {
                Title = "Hello",
                Posts = new[] { new ThemePost { Title = "First <post>", Url = "/blog/first", PublishedAt = new DateTime(2026, 1, 2) } },
                Post = new ThemePost { Title = "First", Content = "<p>Body</p>" },
                Settings = new Dictionary<string, string> { ["showSidebar"] = "true", ["footerText"] = "Footer" }
            };

            Assert.Empty(await renderer.TestRenderAsync(ThemeManager.DefaultThemeId, sample));

            sample.Template = "home";
            var html = await renderer.RenderPageAsync(sample);

            Assert.Contains("First &lt;post&gt;", html);
            Assert.Contains("/theme-assets/default/assets/theme.css", html);
            Assert.Contains("site-sidebar", html);
        }

        [Fact]
        public void ThemeAssetsResolveOnlyInsideTheAssetsFolder()
        {
            var manager = new ThemeManager();

            Assert.NotNull(SharpPress.Middlewares.ThemeAssetMiddleware.Resolve(manager, "/theme-assets/default/assets/theme.css"));
            Assert.Null(SharpPress.Middlewares.ThemeAssetMiddleware.Resolve(manager, "/theme-assets/default/theme.json"));
            Assert.Null(SharpPress.Middlewares.ThemeAssetMiddleware.Resolve(manager, "/theme-assets/default/assets/../theme.json"));
            Assert.Null(SharpPress.Middlewares.ThemeAssetMiddleware.Resolve(manager, "/theme-assets/missing/assets/theme.css"));
        }

        [Fact]
        public void SettingsSaveValidateAndBecomeCssVariables()
        {
            var root = CreateRoot(("default", Manifest("default", extra: """
                , "settings": [
                    { "key": "accent", "type": "color", "default": "#111111", "cssVar": "--site-accent" },
                    { "key": "size", "type": "number", "default": "16", "min": 10, "max": 30, "unit": "px", "cssVar": "--site-size" },
                    { "key": "font", "type": "font", "default": "system", "cssVar": "--site-font" },
                    { "key": "sidebar", "type": "toggle", "default": "false" },
                    { "key": "style", "type": "select", "default": "a", "options": [ { "value": "a" }, { "value": "b" } ] },
                    { "key": "logo", "type": "image", "cssVar": "--site-logo" }
                ]
                """)));
            var manager = new ThemeManager(root, Host);
            var store = new ThemeSettingsStore(manager);

            Assert.NotEmpty(store.Save("default", new Dictionary<string, string?> { ["size"] = "99" }));
            Assert.NotEmpty(store.Save("default", new Dictionary<string, string?> { ["logo"] = "javascript:alert(1)" }));
            Assert.Empty(store.Save("default", new Dictionary<string, string?> { ["accent"] = "#ABCDEF", ["size"] = "20", ["sidebar"] = "on", ["style"] = "b", ["font"] = "serif" }));

            var values = new ThemeSettingsStore(manager).EffectiveValues("default");
            Assert.Equal("#abcdef", values["accent"]);
            Assert.Equal("true", values["sidebar"]);
            Assert.Equal("b", values["style"]);

            var css = store.CssVariables("default");
            Assert.Contains("--site-accent:#abcdef;", css);
            Assert.Contains("--site-size:20px;", css);
            Assert.Contains("--site-font:Georgia", css);
            Assert.DoesNotContain("--site-logo", css);

            var preview = store.CssVariables("default", new Dictionary<string, string> { ["accent"] = "#222222", ["size"] = "bad" });
            Assert.Contains("--site-accent:#222222;", preview);
            Assert.Contains("--site-size:20px;", preview);

            store.Reset("default");
            Assert.Equal("#111111", store.EffectiveValues("default")["accent"]);
            Directory.Delete(root, true);
        }

        [Fact]
        public void PreviewTokensExpireAndUpdate()
        {
            var previews = new ThemePreviewStore();
            var token = previews.Create("default", new Dictionary<string, string> { ["a"] = "1" });

            previews.Update(token, "default", new Dictionary<string, string> { ["a"] = "2" });
            previews.Update("unknown", "default", new Dictionary<string, string>());

            Assert.Equal("2", previews.Find(token)!.Overrides["a"]);
            Assert.Null(previews.Find("unknown"));
            Assert.Null(previews.Find(null));
        }

        [Fact]
        public void LayoutsMergeAcrossTheChain()
        {
            var root = CreateRoot(("default", Manifest("default", extra: """, "layouts": ["default", "full-width"]""")), ("child", Manifest("child", "default", """, "layouts": ["default", "landing_page"]""")));
            var manager = new ThemeManager(root, Host);
            manager.Activate("child");

            Assert.Equal(new[] { "default", "landing_page", "full-width" }, manager.LayoutsFor());
            Assert.Equal("Landing page", ThemeManager.LayoutLabel("landing_page"));
            Assert.Equal("Full width", ThemeManager.LayoutLabel("full-width"));
            Directory.Delete(root, true);
        }

        [Fact]
        public async Task UnknownLayoutFallsBackToDefault()
        {
            var manager = new ThemeManager();
            var renderer = new ThemeRenderer(manager, new Logger(Path.Combine(Path.GetTempPath(), "sharppress-tests")));

            var full = await renderer.RenderPageAsync(new ThemeView { Layout = "full-width", Body = "<p>x</p>" });
            var unknown = await renderer.RenderPageAsync(new ThemeView { Layout = "../../secret", Body = "<p>x</p>" });

            Assert.Contains("layout-full", full);
            Assert.DoesNotContain("layout-full", unknown);
            Assert.Contains("<p>x</p>", unknown);
        }

        [Fact]
        public void BuiltInDefaultThemeIsValid()
        {
            var manager = new ThemeManager();

            Assert.True(manager.Find(ThemeManager.DefaultThemeId)?.IsValid, string.Join(" ", manager.ProblemsFor(ThemeManager.DefaultThemeId)));
        }
    }
}
