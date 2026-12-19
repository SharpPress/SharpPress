using Microsoft.AspNetCore.Http;

namespace SharpPress.Plugins
{
    public sealed class SetupPageRequest
    {
        public SetupPageRequest(HttpContext http, IFormCollection? form, IReadOnlyList<string> errors)
        {
            Http = http;
            Form = form;
            Errors = errors;
        }

        public HttpContext Http { get; }
        public IFormCollection? Form { get; }
        public IReadOnlyList<string> Errors { get; }

        public string? Posted(string name) => Form != null && Form.TryGetValue(name, out var value) ? value.ToString() : null;
    }

    public interface ISetupPage
    {
        const string StayField = "setupStay";

        string Key { get; }
        string Title { get; }
        bool Needed => true;
        Task<string> HtmlAsync(SetupPageRequest request);
        Task<IReadOnlyList<string>> SaveAsync(SetupPageRequest request);
    }
}
