namespace SamplePlugin
{
    public interface ISampleGreeter
    {
        string Greet(string name);
    }

    public sealed class SampleGreeter : ISampleGreeter
    {
        private readonly Func<SampleSettings> _settings;

        public SampleGreeter(Func<SampleSettings> settings)
        {
            _settings = settings;
        }

        public string Greet(string name)
        {
            var settings = _settings();
            var text = $"{settings.Greeting} {name}";
            return settings.Shout ? text.ToUpperInvariant() : text;
        }
    }

    public sealed class GreetRequest
    {
        public string Name { get; set; } = string.Empty;
    }
}
