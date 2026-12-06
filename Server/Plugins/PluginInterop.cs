using System.Text.Json;
using SharpPress.Plugins;

namespace SharpPress.Services
{
    public class PluginInterop
    {
        private sealed record Provided(string Owner, string? Key, object Service);

        private sealed record Handler(string Owner, string Message, Func<object?, Task<object?>> Run);

        private readonly object _gate = new();
        private readonly List<Provided> _services = new();
        private readonly List<Handler> _handlers = new();
        private readonly List<Action> _listeners = new();
        private Func<IReadOnlyDictionary<string, string>> _running = () => new Dictionary<string, string>();

        public void UseRunningPlugins(Func<IReadOnlyDictionary<string, string>> running) => _running = running;

        public IReadOnlyDictionary<string, string> Running => _running();

        public IDisposable Provide(string owner, object service, string? key)
        {
            var entry = new Provided(owner, key, service);
            lock (_gate)
                _services.Add(entry);
            NotifyChanged();
            return new Registration(() =>
            {
                lock (_gate)
                    _services.Remove(entry);
                NotifyChanged();
            });
        }

        public T? Get<T>(string? key) where T : class
        {
            lock (_gate)
                return _services.LastOrDefault(entry => entry.Service is T && (key == null || string.Equals(entry.Key, key, StringComparison.Ordinal)))?.Service as T;
        }

        public IReadOnlyList<T> GetAll<T>() where T : class
        {
            lock (_gate)
                return _services.Select(entry => entry.Service).OfType<T>().ToList();
        }

        public IReadOnlyList<string> ProvidersOf<T>() where T : class
        {
            lock (_gate)
                return _services.Where(entry => entry.Service is T).Select(entry => entry.Owner).Distinct().ToList();
        }

        public IDisposable Handle(string owner, string message, Func<object?, Task<object?>> run)
        {
            var handler = new Handler(owner, message, run);
            lock (_gate)
                _handlers.Add(handler);
            return new Registration(() =>
            {
                lock (_gate)
                    _handlers.Remove(handler);
            });
        }

        public async Task<object?> CallAsync(string message, object? payload)
        {
            Handler? handler;
            lock (_gate)
                handler = _handlers.LastOrDefault(item => string.Equals(item.Message, message, StringComparison.Ordinal));
            return handler == null ? null : await handler.Run(payload);
        }

        public async Task<IReadOnlyList<object?>> BroadcastAsync(string message, object? payload)
        {
            List<Handler> handlers;
            lock (_gate)
                handlers = _handlers.Where(item => string.Equals(item.Message, message, StringComparison.Ordinal)).ToList();

            var results = new List<object?>();
            foreach (var handler in handlers)
                results.Add(await handler.Run(payload));
            return results;
        }

        public static TResult? Convert<TResult>(object? value)
        {
            if (value == null)
                return default;
            if (value is TResult typed)
                return typed;
            var json = value is JsonElement element ? element.GetRawText() : JsonSerializer.Serialize(value);
            return JsonSerializer.Deserialize<TResult>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }

        public IDisposable OnChanged(Action listener)
        {
            lock (_gate)
                _listeners.Add(listener);
            return new Registration(() =>
            {
                lock (_gate)
                    _listeners.Remove(listener);
            });
        }

        public void NotifyChanged()
        {
            List<Action> listeners;
            lock (_gate)
                listeners = _listeners.ToList();
            foreach (var listener in listeners)
            {
                try
                {
                    listener();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Console.Error.WriteLine($"Plugin change listener failed: {ex.Message}");
                }
            }
        }

        public void RemoveOwner(string owner)
        {
            lock (_gate)
            {
                _services.RemoveAll(entry => entry.Owner == owner);
                _handlers.RemoveAll(entry => entry.Owner == owner);
            }
        }

        private sealed class Registration : IDisposable
        {
            private Action? _dispose;

            public Registration(Action dispose) => _dispose = dispose;

            public void Dispose()
            {
                Interlocked.Exchange(ref _dispose, null)?.Invoke();
            }
        }
    }

    public sealed class PluginDirectory : IPluginDirectory
    {
        private readonly PluginInterop _interop;
        private readonly string _owner;
        private readonly Action<IDisposable> _track;

        public PluginDirectory(PluginInterop interop, string owner, Action<IDisposable> track)
        {
            _interop = interop;
            _owner = owner;
            _track = track;
        }

        public IReadOnlyList<string> Running => _interop.Running.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();

        public bool IsRunning(string pluginName) => _interop.Running.ContainsKey(pluginName);

        public string? VersionOf(string pluginName) => _interop.Running.TryGetValue(pluginName, out var version) ? version : null;

        public IDisposable Provide<T>(T service, string? key = null) where T : class
        {
            var registration = _interop.Provide(_owner, service, key);
            _track(registration);
            return registration;
        }

        public T? Get<T>(string? key = null) where T : class => _interop.Get<T>(key);

        public IReadOnlyList<T> GetAll<T>() where T : class => _interop.GetAll<T>();

        public IDisposable Handle(string message, Func<object?, Task<object?>> handler)
        {
            var registration = _interop.Handle(_owner, message, handler);
            _track(registration);
            return registration;
        }

        public Task<object?> CallAsync(string message, object? payload = null) => _interop.CallAsync(message, payload);

        public async Task<TResult?> CallAsync<TResult>(string message, object? payload = null)
            => PluginInterop.Convert<TResult>(await _interop.CallAsync(message, payload));

        public Task<IReadOnlyList<object?>> BroadcastAsync(string message, object? payload = null) => _interop.BroadcastAsync(message, payload);

        public IDisposable OnChanged(Action callback)
        {
            var registration = _interop.OnChanged(callback);
            _track(registration);
            return registration;
        }
    }
}
