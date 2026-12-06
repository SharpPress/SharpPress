using Microsoft.Extensions.Localization;
using SharpPress.Localization;

namespace SharpPress.Services.Localization
{
    public sealed class RegistryStringLocalizer : IStringLocalizer
    {
        private readonly ITranslator _translator;

        public RegistryStringLocalizer(ITranslator translator)
        {
            _translator = translator;
        }

        public LocalizedString this[string name]
            => new(name, _translator.Get(name), !_translator.Has(name));

        public LocalizedString this[string name, params object[] arguments]
        {
            get
            {
                var text = _translator.Get(name);
                try
                {
                    return new LocalizedString(name, string.Format(_translator.Culture, text, arguments), !_translator.Has(name));
                }
                catch (FormatException)
                {
                    return new LocalizedString(name, text, true);
                }
            }
        }

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => Array.Empty<LocalizedString>();
    }

    public sealed class RegistryStringLocalizerFactory : IStringLocalizerFactory
    {
        private readonly RegistryStringLocalizer _localizer;

        public RegistryStringLocalizerFactory(ITranslator translator)
        {
            _localizer = new RegistryStringLocalizer(translator);
        }

        public IStringLocalizer Create(Type resourceSource) => _localizer;

        public IStringLocalizer Create(string baseName, string location) => _localizer;
    }
}
