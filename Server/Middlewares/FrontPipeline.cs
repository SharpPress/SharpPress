namespace SharpPress.Middlewares
{
    public static class FrontPipeline
    {
        public static IApplicationBuilder UseLanguageAndFiles(this IApplicationBuilder app, StaticFileOptions files)
        {
            app.UseMiddleware<CultureMiddleware>();
            app.Use(async (context, next) =>
            {
                if (string.Equals(context.Request.Path.Value, "/favicon.ico", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.Redirect(context.Request.PathBase + "/assets/logo.svg", permanent: true);
                    return;
                }
                await next();
            });
            app.UseStaticFiles(files);
            app.UseMiddleware<ThemeAssetMiddleware>();
            return app;
        }
    }
}
