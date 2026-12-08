using SharpPress.Services;

namespace SharpPress.Plugins
{
    public sealed class SharedDataRegistry
    {
        private sealed record Entry(string Owner, Func<HttpContext, Task<object?>> Provider);

        private readonly object _gate = new();
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly Logger? _logger;

        public SharedDataRegistry(Logger? logger = null)
        {
            _logger = logger;
        }

        public static bool IsValidKey(string? key)
            => key is { Length: > 0 and <= 100 }
               && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
               && !key.StartsWith('.') && !key.EndsWith('.');

        public IDisposable Register(string owner, string key, Func<HttpContext, Task<object?>> provider)
        {
            if (!IsValidKey(key))
                throw new ArgumentException($"Shared data key '{key}' may use letters, digits, dots, dashes and underscores.", nameof(key));
            ArgumentNullException.ThrowIfNull(provider);

            var entry = new Entry(owner, provider);
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var existing) && !string.Equals(existing.Owner, owner, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Shared data key '{key}' is already used by {existing.Owner}.");
                _entries[key] = entry;
            }

            return new Registration(() =>
            {
                lock (_gate)
                {
                    if (_entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
                        _entries.Remove(key);
                }
            });
        }

        public IReadOnlyCollection<string> Keys
        {
            get
            {
                lock (_gate)
                    return _entries.Keys.ToList();
            }
        }

        public async Task<object?> GetAsync(HttpContext http, string key)
        {
            Entry? entry;
            lock (_gate)
                _entries.TryGetValue(key, out entry);
            if (entry == null)
                return null;

            try
            {
                return await entry.Provider(http);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.Log($"Shared data '{key}' from {entry.Owner} failed: {ex.Message}");
                return null;
            }
        }

        private sealed class Registration : IDisposable
        {
            private Action? _dispose;

            public Registration(Action dispose)
            {
                _dispose = dispose;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _dispose, null)?.Invoke();
            }
        }
    }
}
