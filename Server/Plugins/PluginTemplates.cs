using SharpPress.Plugins;
using SharpPress.Services.Localization;

namespace SharpPress.Services
{
    public sealed class PluginTemplateRegistry
    {
        private sealed record Entry(string Owner, Func<TemplateContent, Task<IReadOnlyList<string>>> Handler);

        private sealed class Registration : IDisposable
        {
            private Action? _release;

            public Registration(Action release)
            {
                _release = release;
            }

            public void Dispose()
            {
                var release = Interlocked.Exchange(ref _release, null);
                release?.Invoke();
            }
        }

        private readonly object _lock = new();
        private readonly List<Entry> _entries = new();

        public IDisposable Add(string owner, Func<TemplateContent, Task<IReadOnlyList<string>>> handler)
        {
            var entry = new Entry(owner, handler);
            lock (_lock)
                _entries.Add(entry);

            return new Registration(() =>
            {
                lock (_lock)
                    _entries.Remove(entry);
            });
        }

        public async Task<List<LocalizedText>> ApplyAsync(IEnumerable<TemplatePlugin> plugins, string user)
        {
            var problems = new List<LocalizedText>();
            foreach (var plugin in plugins.Where(item => item.Content is { ValueKind: System.Text.Json.JsonValueKind.Object or System.Text.Json.JsonValueKind.Array }))
            {
                var handlers = HandlersFor(plugin.Name);
                if (handlers.Count == 0)
                {
                    problems.Add(new("core.admin.templates.contentUnsupported", new { name = plugin.Name }));
                    continue;
                }

                foreach (var handler in handlers)
                {
                    try
                    {
                        foreach (var problem in await handler(new TemplateContent(plugin.Content!.Value, user)))
                            problems.Add(new("core.admin.templates.pluginProblem", new { name = plugin.Name, message = problem }));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        problems.Add(new("core.admin.templates.pluginFailed", new { name = plugin.Name }));
                    }
                }
            }

            return problems;
        }

        private List<Func<TemplateContent, Task<IReadOnlyList<string>>>> HandlersFor(string owner)
        {
            lock (_lock)
                return _entries.Where(entry => string.Equals(entry.Owner, owner, StringComparison.OrdinalIgnoreCase)).Select(entry => entry.Handler).ToList();
        }
    }

    public sealed class PluginTemplates : IPluginTemplates
    {
        private readonly PluginTemplateRegistry _registry;
        private readonly string _owner;
        private readonly Action<IDisposable> _track;

        public PluginTemplates(PluginTemplateRegistry registry, string owner, Action<IDisposable> track)
        {
            _registry = registry;
            _owner = owner;
            _track = track;
        }

        public void OnApply(Func<TemplateContent, Task<IReadOnlyList<string>>> handler) => _track(_registry.Add(_owner, handler));
    }
}
