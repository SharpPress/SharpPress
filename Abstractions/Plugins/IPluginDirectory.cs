namespace SharpPress.Plugins
{
    public interface IPluginDirectory
    {
        IReadOnlyList<string> Running { get; }

        bool IsRunning(string pluginName);

        string? VersionOf(string pluginName);

        IDisposable Provide<T>(T service, string? key = null) where T : class;

        T? Get<T>(string? key = null) where T : class;

        IReadOnlyList<T> GetAll<T>() where T : class;

        IDisposable Handle(string message, Func<object?, Task<object?>> handler);

        Task<object?> CallAsync(string message, object? payload = null);

        Task<TResult?> CallAsync<TResult>(string message, object? payload = null);

        Task<IReadOnlyList<object?>> BroadcastAsync(string message, object? payload = null);

        IDisposable OnChanged(Action callback);
    }
}
