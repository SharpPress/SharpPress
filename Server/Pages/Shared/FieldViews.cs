using System.Reflection;
using SharpPress.Localization;
using SharpPress.Themes;

namespace SharpPress.Pages
{
    public sealed record PluginFieldView(PropertyInfo Property, object? Values, ITranslator T);

    public sealed record ThemeFieldView(ThemeSetting Setting, string Value, ITranslator ThemeT);
}
