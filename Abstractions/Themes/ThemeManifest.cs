using System.Text.Json.Serialization;

namespace SharpPress.Themes
{
    public static class ThemeSettingTypes
    {
        public const string Color = "color";
        public const string Font = "font";
        public const string Image = "image";
        public const string Text = "text";
        public const string Textarea = "textarea";
        public const string Toggle = "toggle";
        public const string Select = "select";
        public const string Number = "number";
        public const string Categories = "categories";

        public static readonly IReadOnlyList<string> All = new[] { Color, Font, Image, Text, Textarea, Toggle, Select, Number, Categories };
    }

    public class ThemeSettingOption
    {
        [JsonPropertyName("value")]
        public string Value { get; set; } = string.Empty;

        [JsonPropertyName("label")]
        public string Label { get; set; } = string.Empty;
    }

    public class ThemeSetting
    {
        [JsonPropertyName("key")]
        public string Key { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public string Type { get; set; } = ThemeSettingTypes.Text;

        [JsonPropertyName("label")]
        public string Label { get; set; } = string.Empty;

        [JsonPropertyName("group")]
        public string? Group { get; set; }

        [JsonPropertyName("default")]
        public string? Default { get; set; }

        [JsonPropertyName("cssVar")]
        public string? CssVar { get; set; }

        [JsonPropertyName("options")]
        public List<ThemeSettingOption> Options { get; set; } = new();

        [JsonPropertyName("min")]
        public double? Min { get; set; }

        [JsonPropertyName("max")]
        public double? Max { get; set; }

        [JsonPropertyName("unit")]
        public string? Unit { get; set; }
    }

    public class ThemeManifest
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("version")]
        public string Version { get; set; } = "1.0.0";

        [JsonPropertyName("author")]
        public string? Author { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        [JsonPropertyName("minHostVersion")]
        public string? MinHostVersion { get; set; }

        [JsonPropertyName("parent")]
        public string? Parent { get; set; }

        [JsonPropertyName("requires")]
        public Dictionary<string, string> Requires { get; set; } = new();

        [JsonPropertyName("suggests")]
        public Dictionary<string, string> Suggests { get; set; } = new();

        [JsonPropertyName("regions")]
        public List<string> Regions { get; set; } = new();

        [JsonPropertyName("menus")]
        public List<string> Menus { get; set; } = new();

        [JsonPropertyName("layouts")]
        public List<string> Layouts { get; set; } = new() { "default" };

        [JsonPropertyName("styles")]
        public List<string> Styles { get; set; } = new();

        [JsonPropertyName("settings")]
        public List<ThemeSetting> Settings { get; set; } = new();

        [JsonPropertyName("setup")]
        public List<string> Setup { get; set; } = new();
    }
}
