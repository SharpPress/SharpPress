using System.Collections.Concurrent;
using System.Text;
using RazorLight;
using RazorLight.Razor;

namespace SharpPress.Services.Themes
{
    public sealed class ThemeRazorProject : RazorLightProject
    {
        public const string ImportsKey = "_ThemeImports.cshtml";

        private const string Imports = "@inherits RazorLight.TemplatePage<SharpPress.Services.Themes.ThemeView>\n@using SharpPress.Services.Themes\n";

        private readonly IReadOnlyList<string> _directories;

        public ThemeRazorProject(IReadOnlyList<string> directories)
        {
            _directories = directories;
        }

        public static string? NormalizeTemplateKey(string key)
        {
            var normalized = key.Replace('\\', '/').TrimStart('/');
            if (normalized.Length == 0 || normalized.Contains("..") || normalized.Contains(':') || !normalized.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase))
                return null;

            return normalized;
        }

        public string? Resolve(string key)
        {
            var normalized = NormalizeTemplateKey(key);
            if (normalized == null)
                return null;

            foreach (var directory in _directories)
            {
                var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, normalized));
                if (SharpPress.Plugins.PluginPaths.IsInside(directory, path) && File.Exists(path))
                    return path;
            }

            return null;
        }

        public override Task<RazorLightProjectItem> GetItemAsync(string templateKey)
        {
            var path = Resolve(templateKey);
            RazorLightProjectItem item = path == null
                ? new TextSourceRazorProjectItem(templateKey, string.Empty, false)
                : new TextSourceRazorProjectItem(templateKey, File.ReadAllText(path), true);
            return Task.FromResult(item);
        }

        public override Task<IEnumerable<RazorLightProjectItem>> GetImportsAsync(string templateKey)
            => Task.FromResult<IEnumerable<RazorLightProjectItem>>(new[] { new TextSourceRazorProjectItem(ImportsKey, Imports, true) });

        private sealed class TextSourceRazorProjectItem : RazorLightProjectItem
        {
            private readonly string _content;
            private readonly bool _exists;

            public TextSourceRazorProjectItem(string key, string content, bool exists)
            {
                Key = key;
                _content = content;
                _exists = exists;
            }

            public override string Key { get; }

            public override bool Exists => _exists;

            public override Stream Read() => new MemoryStream(Encoding.UTF8.GetBytes(_content));
        }
    }

    public class ThemeRenderer
    {
        private readonly ThemeManager _themes;
        private readonly Logger _logger;
        private readonly ConcurrentDictionary<string, RazorLightEngine> _engines = new(StringComparer.OrdinalIgnoreCase);

        public ThemeRenderer(ThemeManager themes, Logger logger)
        {
            _themes = themes;
            _logger = logger;
            _themes.Changed += Invalidate;
        }

        public void Invalidate() => _engines.Clear();

        private RazorLightEngine EngineFor(string themeId)
            => _engines.GetOrAdd(themeId, id => new RazorLightEngineBuilder()
                .UseProject(new ThemeRazorProject(_themes.Chain(id).Select(theme => theme.Directory).ToList()))
                .SetOperatingAssembly(typeof(ThemeRenderer).Assembly)
                .UseMemoryCachingProvider()
                .Build());

        public bool HasTemplate(string key, string? themeId = null)
            => new ThemeRazorProject(_themes.Chain(themeId).Select(theme => theme.Directory).ToList()).Resolve(key) != null;

        public async Task<string> RenderTemplateAsync(string key, ThemeView view, string? themeId = null)
        {
            var id = themeId ?? _themes.Active.Id;
            return await EngineFor(id).CompileRenderAsync(key, view);
        }

        public async Task<string> RenderPageAsync(ThemeView view, string? themeId = null)
        {
            var id = themeId ?? _themes.Active.Id;
            try
            {
                return await RenderWith(view, id);
            }
            catch (Exception ex) when (id != ThemeManager.DefaultThemeId)
            {
                _logger.Log($"Theme '{id}' failed to render, using the default theme: {ex.Message}");
                return await RenderWith(view, ThemeManager.DefaultThemeId);
            }
        }

        private async Task<string> RenderWith(ThemeView view, string themeId)
        {
            view.ThemeId = themeId;
            if (!string.IsNullOrEmpty(view.Template))
                view.Body = await RenderTemplateAsync($"templates/{view.Template}.cshtml", view, themeId);

            var layout = HasTemplate($"layouts/{view.Layout}.cshtml", themeId) ? view.Layout : "default";
            return await RenderTemplateAsync($"layouts/{layout}.cshtml", view, themeId);
        }

        public async Task<IReadOnlyList<string>> TestRenderAsync(string themeId, ThemeView sample)
        {
            var problems = new List<string>();
            var theme = _themes.Find(themeId);
            if (theme?.Manifest == null)
                return new[] { $"Theme '{themeId}' is not installed." };

            var engine = new RazorLightEngineBuilder()
                .UseProject(new ThemeRazorProject(_themes.Chain(themeId).Select(item => item.Directory).ToList()))
                .SetOperatingAssembly(typeof(ThemeRenderer).Assembly)
                .UseMemoryCachingProvider()
                .Build();

            var keys = theme.Manifest.Layouts.Select(layout => $"layouts/{layout}.cshtml")
                .Concat(new[] { "templates/home.cshtml", "templates/post.cshtml", "templates/404.cshtml" });

            foreach (var key in keys)
            {
                try
                {
                    sample.ThemeId = themeId;
                    await engine.CompileRenderAsync(key, sample);
                }
                catch (Exception ex)
                {
                    problems.Add($"{key}: {FirstLine(ex.Message)}");
                }
            }

            return problems;
        }

        private static string FirstLine(string message)
        {
            var line = string.Join(" ", message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2));
            return line.Length > 300 ? line[..300] : line;
        }
    }
}
