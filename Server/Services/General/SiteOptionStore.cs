using SharpPress.Services.Database;

namespace SharpPress.Services.General
{
    public interface ISiteOptionStore
    {
        bool IsAvailable { get; }
        Task<string?> GetAsync(string name);
        Task SetAsync(string name, string value);
    }

    public class DatabaseSiteOptionStore : ISiteOptionStore
    {
        private readonly FeatherDatabase _database;
        private bool _tableReady;

        public DatabaseSiteOptionStore(FeatherDatabase database)
        {
            _database = database;
        }

        public bool IsAvailable => _database.IsConfigured;

        private async Task EnsureTableAsync()
        {
            if (_tableReady)
                return;

            await _database.CreateTable<SiteOption>();
            await _database.CreateIndex<SiteOption>(nameof(SiteOption.Name));
            _tableReady = true;
        }

        public async Task<string?> GetAsync(string name)
        {
            await EnsureTableAsync();
            return (await _database.GetByColumn<SiteOption>(nameof(SiteOption.Name), name))?.Value;
        }

        public async Task SetAsync(string name, string value)
        {
            await EnsureTableAsync();
            var option = await _database.GetByColumn<SiteOption>(nameof(SiteOption.Name), name) ?? new SiteOption { Name = name };
            option.Value = value;
            option.UpdatedAt = DateTime.UtcNow;
            await _database.SaveData(option);
        }
    }
}
