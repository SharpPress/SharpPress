using System.Globalization;
using System.Text.Json;
using SharpPress.Services;
using SharpPress.Services.Themes;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class StoreTextTests
    {
        private static readonly Dictionary<string, StoreTranslation> Fa = new()
        {
            ["FA"] = new StoreTranslation { Name = "فروشگاه", Description = "یک فروشگاه" },
            ["en-GB"] = new StoreTranslation { Name = "Shop (UK)" },
            ["de"] = new StoreTranslation()
        };

        [Fact]
        public void TheCurrentLanguageIsUsedAndEnglishIsTheFallback()
        {
            Assert.Equal("فروشگاه", StoreText.Name(Fa, "Shop", new CultureInfo("fa-IR")));
            Assert.Equal("یک فروشگاه", StoreText.Description(Fa, "A shop", new CultureInfo("fa")));
            Assert.Equal("Shop (UK)", StoreText.Name(Fa, "Shop", new CultureInfo("en-GB")));
            Assert.Equal("A shop", StoreText.Description(Fa, "A shop", new CultureInfo("en-GB")));
            Assert.Equal("Shop", StoreText.Name(Fa, "Shop", new CultureInfo("de")));
            Assert.Equal("Shop", StoreText.Name(Fa, "Shop", new CultureInfo("fr")));
            Assert.Equal("Shop", StoreText.Name(null, "Shop", new CultureInfo("fa")));
        }

        [Fact]
        public void StoreEntriesReadTranslationsFromTheirJson()
        {
            const string json = """{ "Name": "Shop", "Description": "A shop", "Translations": { "fa": { "Name": "فروشگاه", "Description": "یک فروشگاه" } } }""";
            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = new CultureInfo("fa");
            try
            {
                var plugin = JsonSerializer.Deserialize<StorePlugin>(json)!;
                var theme = JsonSerializer.Deserialize<StoreTheme>(json)!;
                var template = JsonSerializer.Deserialize<SiteTemplate>(json)!;
                Assert.Equal(new[] { "فروشگاه", "فروشگاه", "فروشگاه" }, new[] { plugin.LocalName, theme.LocalName, template.LocalName });
                Assert.Equal(new[] { "یک فروشگاه", "یک فروشگاه", "یک فروشگاه" }, new[] { plugin.LocalDescription, theme.LocalDescription, template.LocalDescription });
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }
    }
}
