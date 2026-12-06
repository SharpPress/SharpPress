using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using SharpPress.Models;
using SharpPress.Services;

namespace SharpPress.Tests
{
    public class Fake<T> : DispatchProxy where T : class
    {
        private Dictionary<string, Func<object?[], object?>> _handlers = new();

        public List<(string Method, object?[] Args)> Calls { get; } = new();

        public static (T Instance, Fake<T> Control) Create(Dictionary<string, Func<object?[], object?>>? handlers = null)
        {
            var instance = Create<T, Fake<T>>();
            var control = (Fake<T>)(object)instance;
            control._handlers = handlers ?? new();
            return (instance, control);
        }

        public bool WasCalled(string method) => Calls.Any(call => call.Method == method);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var method = targetMethod!;
            Calls.Add((method.Name, args ?? Array.Empty<object?>()));
            if (_handlers.TryGetValue(method.Name, out var handler))
                return handler(args ?? Array.Empty<object?>());

            return DefaultFor(method.ReturnType);
        }

        private static object? DefaultFor(Type type)
        {
            if (type == typeof(void))
                return null;
            if (type == typeof(Task))
                return Task.CompletedTask;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = type.GetGenericArguments()[0];
                var value = Empty(inner);
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, new[] { value });
            }

            return Empty(type);
        }

        private static object? Empty(Type type)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
                return Activator.CreateInstance(type);
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                return Activator.CreateInstance(type);
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }

    public static class PageHarness
    {
        private sealed class MemoryTempData : ITempDataProvider
        {
            private IDictionary<string, object> _values = new Dictionary<string, object>();

            public IDictionary<string, object> LoadTempData(HttpContext context) => _values;

            public void SaveTempData(HttpContext context, IDictionary<string, object> values) => _values = values;
        }

        public static IUserService Users(bool admin)
        {
            var (users, _) = Fake<IUserService>.Create(new()
            {
                ["GetUserAsync"] = _ => Task.FromResult(new User { Username = "admin", Roles = admin ? UserRole.Admin : UserRole.User })
            });
            return users;
        }

        public static T Prepare<T>(T page, IServiceProvider services, Dictionary<string, StringValues>? form = null, string? query = null) where T : PageModel
        {
            var http = new DefaultHttpContext { RequestServices = services };
            http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "admin"), new Claim(ClaimTypes.Role, "Admin") }, "test"));
            http.Request.Path = "/admin";
            if (query != null)
                http.Request.QueryString = new QueryString(query);
            if (form != null)
            {
                http.Request.ContentType = "application/x-www-form-urlencoded";
                http.Request.Form = new FormCollection(form);
            }

            var action = new ActionContext(http, new RouteData(), new Microsoft.AspNetCore.Mvc.RazorPages.CompiledPageActionDescriptor());
            page.PageContext = new PageContext(action);
            page.TempData = new TempDataDictionary(http, new MemoryTempData());
            return page;
        }

        public static IServiceProvider Services(Action<ServiceCollection>? configure = null)
        {
            var services = new ServiceCollection();
            var registry = new SharpPress.Services.Localization.TranslationRegistry(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "lang"));
            services.AddSingleton(registry);
            services.AddSingleton<SharpPress.Localization.ITranslator>(new SharpPress.Services.Localization.Translator(registry, new[] { "core" }, System.Globalization.CultureInfo.GetCultureInfo("en")));
            configure?.Invoke(services);
            return services.BuildServiceProvider();
        }

        public static string? Flash(PageModel page) => page.TempData["Flash"] as string;

        public static string? FlashError(PageModel page) => page.TempData["FlashError"] as string;
    }
}
