namespace SharpPress.Middlewares
{
    public static class FrontPipeline
    {
        public static IApplicationBuilder UseLanguageAndFiles(this IApplicationBuilder app, StaticFileOptions files)
        {
            app.UseMiddleware<CultureMiddleware>();
            app.UseStaticFiles(files);
            app.UseMiddleware<ThemeAssetMiddleware>();
            return app;
        }
    }
}
