using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using SharpPress.Middlewares;

namespace SharpPress.Tests
{
    public class LoginReturnTests
    {
        private static ResultExecutingContext Run(IActionResult result, string method, string path, string query = "", bool signedIn = false)
        {
            var http = new DefaultHttpContext();
            http.Request.Method = method;
            http.Request.Path = path;
            http.Request.QueryString = new QueryString(query);
            if (signedIn)
                http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "sam") }, "test"));
            var context = new ResultExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), new List<IFilterMetadata>(), result, new object());
            var filter = new LoginReturnFilter();
            filter.OnResultExecuting(context);
            filter.OnResultExecuted(new ResultExecutedContext(context, context.Filters, result, new object()));
            return context;
        }

        [Fact]
        public void LoginRedirectsRememberWhereTheVisitorWasGoing()
        {
            var redirect = new RedirectToPageResult("/Login");
            Run(redirect, "GET", "/admin/posts", "?page=2");
            Assert.Equal("/admin/posts?page=2", redirect.RouteValues![LoginReturnFilter.Key]);

            redirect = new RedirectToPageResult("/Login");
            Run(redirect, "POST", "/admin/settings", "?handler=Save");
            Assert.Equal("/admin/settings", redirect.RouteValues![LoginReturnFilter.Key]);

            redirect = new RedirectToPageResult("/Login", new { ReturnUrl = "/kept" });
            Run(redirect, "GET", "/admin");
            Assert.Equal("/kept", redirect.RouteValues![LoginReturnFilter.Key]);

            redirect = new RedirectToPageResult("/Login");
            Run(redirect, "GET", "/admin", signedIn: true);
            Assert.Null(redirect.RouteValues);

            redirect = new RedirectToPageResult("/Login");
            Run(redirect, "GET", "/login");
            Assert.Null(redirect.RouteValues);

            var other = new RedirectToPageResult("/Index");
            Run(other, "GET", "/admin");
            Assert.Null(other.RouteValues);
            Run(new RedirectResult("/x"), "GET", "/admin");
        }
    }
}
