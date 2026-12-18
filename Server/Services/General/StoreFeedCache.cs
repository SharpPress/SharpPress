namespace SharpPress.Services.General
{
    public sealed class StoreFeedCache
    {
        public static readonly TimeSpan DefaultLifetime = TimeSpan.FromSeconds(30);

        private readonly TimeSpan _lifetime;
        private readonly Func<DateTime> _clock;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private (string Url, DateTime At, string Body)? _entry;

        public StoreFeedCache() : this(DefaultLifetime, () => DateTime.UtcNow)
        {
        }

        public StoreFeedCache(TimeSpan lifetime, Func<DateTime> clock)
        {
            _lifetime = lifetime;
            _clock = clock;
        }

        public async Task<string> GetAsync(string url, Func<CancellationToken, Task<string>> fetch, CancellationToken cancellationToken)
        {
            if (Fresh(url) is { } body)
                return body;

            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (Fresh(url) is { } again)
                    return again;

                var fetched = await fetch(cancellationToken);
                _entry = (url, _clock(), fetched);
                return fetched;
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Clear() => _entry = null;

        private string? Fresh(string url)
            => _entry is { } entry && entry.Url == url && _clock() - entry.At < _lifetime ? entry.Body : null;
    }
}
