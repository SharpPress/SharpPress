using SharpPress.Localization;

namespace SharpPress.Services.Localization
{
    public sealed record LocalizedText(string Key, object? Args = null)
    {
        public string In(ITranslator translator) => translator.Get(Key, Args);

        public static LocalizedText Plain(string text) => new(text);

        public override string ToString() => Key;
    }
}
