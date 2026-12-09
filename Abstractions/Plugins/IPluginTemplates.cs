using System.Text.Json;

namespace SharpPress.Plugins
{
    public sealed record TemplateContent(JsonElement Data, string User);

    public interface IPluginTemplates
    {
        void OnApply(Func<TemplateContent, Task<IReadOnlyList<string>>> handler);
    }
}
