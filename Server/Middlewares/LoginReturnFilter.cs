using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace SharpPress.Middlewares
{
    public sealed class LoginReturnFilter : IAlwaysRunResultFilter
    {
        public const string Key = "ReturnUrl";

        public static string? ReturnPath(HttpRequest request)
        {
            var path = request.PathBase + request.Path;
            if (path.Value is not { Length: > 0 } value || value.Equals("/login", StringComparison.OrdinalIgnoreCase) || value.Equals("/logout", StringComparison.OrdinalIgnoreCase))
                return null;
            var query = HttpMethods.IsGet(request.Method) ? request.QueryString.Value : string.Empty;
            return value + query;
        }

        public void OnResultExecuting(ResultExecutingContext context)
        {
            if (context.Result is not RedirectToPageResult redirect || !string.Equals(redirect.PageName, "/Login", StringComparison.OrdinalIgnoreCase))
                return;
            if (redirect.RouteValues?.ContainsKey(Key) == true || context.HttpContext.User.Identity?.IsAuthenticated == true)
                return;
            if (ReturnPath(context.HttpContext.Request) is not { } back)
                return;
            redirect.RouteValues ??= new RouteValueDictionary();
            redirect.RouteValues[Key] = back;
        }

        public void OnResultExecuted(ResultExecutedContext context)
        {
        }
    }
}
