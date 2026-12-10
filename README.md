# <img src="docs/logo.svg" alt="" width="36" height="36" align="center" /> SharpPress

A plugin-first content management system built on C# and .NET 8. SharpPress stores data in MySQL through a lightweight built-in ORM and is extended through hot-loadable plugins and themes that can add routes, pages, events, settings, scheduled jobs and even replace core services without a restart.

![The SharpPress dashboard](docs/screenshots/dashboard.jpg)

| Templates | Plugins |
|---|---|
| ![Ready-made site templates](docs/screenshots/templates.jpg) | ![Plugin management](docs/screenshots/plugins.jpg) |
| **Theme customizer** | **Persian, right to left** |
| ![Theme customizer with live preview](docs/screenshots/customize.jpg) | ![The admin panel in Persian](docs/screenshots/persian.jpg) |

## Highlights

- **Content:** posts, pages, categories, tags, scheduled publishing, media library with thumbnails, RSS, sitemap and robots.txt.
- **Interface:** responsive admin panel with light and dark themes. Plugin pages can use the same classes from `/assets/app.css`.
- **Themes:** a responsive default theme with bundled fonts, regions, widgets, menus, child themes, layouts per post, a customizer with live preview, and a theme store.
- **Search engines:** canonical links, Open Graph and Twitter tags, schema.org data, language alternates, category, tag, author and search pages, a sitemap and robots.txt.
- **Templates:** ready websites that install a theme, plugins, their settings, menus, widgets and starter pages in one step, followed by an optional setup.
- **Languages:** translated admin, themes and plugins, right-to-left layouts, and numbers and dates in each language's format. English and Persian are included.
- **Users and security:** JWT and cookie authentication, TOTP two-factor authentication, role-based access (User, Moderator, Support, Admin) and login lockout.
- **Admin panel:** dashboard, content management, user management, plugin management and a plugin store.
- **Plugin platform:** load, replace and unload plugins at runtime. The plugin API covers HTTP routes, MVC controllers and Razor Pages, middleware, an event bus with cancellable events, content filters and shortcodes, typed settings, custom post fields, a scheduler, private database tables and service replacement.
- **Storage:** a custom ORM that creates and updates tables from C# classes. No EF Core and no migration files.

## Requirements

- .NET 8 SDK
- MySQL 8

## Getting started

```bash
git clone https://github.com/your-username/SharpPress.git
cd SharpPress/Server
dotnet restore
dotnet run
```

The site listens on `http://localhost:12001` by default; set the `HTTP_PORT` environment variable to change it. Open `/setup` to enter the database connection and create the first administrator account. No default credentials exist.

## Project layout

| Path | Purpose |
|---|---|
| `Server/` | The web application: pages, endpoints, services, ORM and the plugin host. |
| `Abstractions/` | `SharpPress.Abstractions`, the contracts plugins compile against: `IPlugin`, `IPluginContext`, service interfaces, events and models. |
| `Samples/SamplePlugin/` | A buildable plugin that demonstrates every plugin feature. |
| `docs/` | Additional documentation. |

## Security

- Passwords are hashed with PBKDF2-SHA256 (210,000 iterations, random salt per user).
- The JWT secret is generated on first start and stored in `config.json`.
- Authentication cookies are HttpOnly and Secure.
- Raw SQL is restricted to `SELECT`; destructive statements are blocked at the ORM level.
- File operations are checked against path traversal.
- Plugin uploads, installs, enabling and disabling require an administrator.

Please report vulnerabilities privately as described in [SECURITY.md](SECURITY.md).

## Plugins

Plugins are class libraries that reference only `SharpPress.Abstractions` and implement `IPlugin`.

```csharp
[assembly: PluginApiVersion(2)]

public class MyPlugin : IPlugin
{
    public string Name => "MyPlugin";
    public string Version => "1.0.0";
    public string Author => "Your Name";
    public string? Description => "Says hello.";

    public Task OnLoadAsync(IPluginContext context)
    {
        context.MapGet("/hello/{name}", (string name) => Results.Text($"Hello {name}"));
        return Task.CompletedTask;
    }

    public Task OnUpdateAsync(IPluginContext context) => Task.CompletedTask;
    public Task OnUnloadAsync() => Task.CompletedTask;
}
```

Project file:

```xml
<ItemGroup>
  <FrameworkReference Include="Microsoft.AspNetCore.App" />
  <ProjectReference Include="..\SharpPress.Abstractions.csproj">
    <Private>false</Private>
    <ExcludeAssets>runtime</ExcludeAssets>
  </ProjectReference>
</ItemGroup>
```

Use `Microsoft.NET.Sdk.Razor` with `<AddRazorSupportForMvc>true</AddRazorSupportForMvc>` when the plugin ships Razor Pages or controllers.

### Installing and updating

Upload a `.dll`, a `.zip` package (the plugin `.dll` at its top level with any dependencies and files beside it, including an optional `icon.svg`, `icon.png` or `icon.webp` shown in the plugin list) or a `.pkg` in the admin panel, install it from the plugin store, or copy it to `plugins/` (or `plugins/MyPlugin/MyPlugin.dll` with its dependencies alongside). The server watches the folder, so adding, replacing or deleting a file loads, hot-swaps or unloads the plugin with no restart. Plugin assemblies are loaded from memory, so files are never locked, and a replacement that fails to load is rolled back to the previous version.

### Plugin API

Everything registered through `IPluginContext` is tracked and removed automatically when the plugin is disabled, replaced or deleted.

| Member | Description |
|---|---|
| `MapGet`, `MapPost`, `Map`, `MapRoute` | Endpoints with route templates, parameters, dependency injection and optional role requirements. Paths under `/admin` require an administrator by default. |
| `UseMiddleware` | Ordered request middleware that can be added and removed at runtime. |
| `MapStaticFiles` | Serves a folder from the plugin or its data directory. |
| `Events` | Subscribe to events. Cancellable events (`PostCreatingEvent`, `PostUpdatingEvent`, `PostDeletingEvent`, `UserRegisteringEvent`, `LoginAttemptingEvent`, `MediaUploadingEvent`, `SettingsSavingEvent`) let a plugin veto or modify an action. |
| `Filters` | Content filters (`FilterKeys.*`) and `[shortcode]` handlers. |
| `Settings` | Typed per-plugin settings with an automatically generated admin form. `Settings.Setup(...)` picks fields for the optional setup shown after the plugin is turned on. |
| `Plugins` | Share services and messages with other plugins. Declare required or optional dependencies with `[assembly: PluginDependency("Name", MinVersion = "1.0.0")]`. |
| `Translations` | The plugin's own `lang/<culture>.json` files, embedded in its `.dll`. |
| `Filters` with `FilterKeys.StructuredData` | Add schema.org objects to the page's search engine data. |
| `Pages` | Show a page inside the active theme (`WriteAsync`), or let a theme replace it with its own `templates/<name>.cshtml` (`WriteTemplateAsync`, which passes the page's data to the template). `Share` gives every theme page data such as a cart count, read in templates with `await Model.SharedAsync("key")`. |
| `PostMeta` | Custom fields shown in the post editor and stored per post. |
| `Scheduler` | Recurring and daily jobs that remember their last run. |
| `Database` | Tables for the plugin's own entity types with versioned migrations. |
| `Services` | Replace or decorate core services such as `IPostService`, `IUserService`, `IMediaService`, `IEmailService` and `ICacheService`. |
| `RegisterAdminMenuItem`, `RegisterDashboardWidget` | Admin sidebar entries and dashboard panels. |
| `PluginStopping`, `DataDirectory`, `PluginDirectory` | Cancellation token and plugin folders. |

Admin pages show messages with `SharpPress.Pages.AdminNotice`: call `TempData.Notify(AdminNotice.Success("Saved."))` before a redirect, or return `this.NoticeResult(notice)` from an htmx handler. Notices appear under the page heading with a dismiss button; `.With(new NoticeAction(text, url, post))` adds a link or button such as Undo, `.Fixed()` removes the dismiss button and `.InPlace()` keeps the notice where it is printed. The older `TempData["Flash"]` and `TempData["FlashError"]` still work.

Any admin input with `data-media-picker="image"` (or `video`, `audio`, `file`) becomes a media field with Select, Change and Remove buttons that open the shared media window, where people can upload or pick from the library. The input keeps the file's address. `data-media-default="/path"` adds a Default button, and `data-media-alt="name"` fills the input with that name in the same row or form with the file's alt text. Scripts can open the window with `window.sharpPressMedia.open({ type: "image", onSelect: file => ... })`, and the input fires `sp:media-select` with `{ id, url, alt, type, name }` after a choice.

Admin list pages use the same list table as the built-in screens. Define a `ListDefinition<T>` (columns, statuses, search) and call `ListTable.Apply(items, ListQuery.From(Request.Query), definition, path, options)`, then render the shared `_ListTop`, `_ListNav` and `_ListHead` partials. `ListTable`, `ListQuery`, `ListDefinition<T>`, `ListResult<T>` and `IScreenOptionsStore` are in `SharpPress.Abstractions` (namespace `SharpPress.Pages`), so a plugin can build a list that matches the rest of the admin. The primary column can never be hidden, and each page shows at most 999 items.

Quick Edit is available on any list table that follows this contract, and the core script `quick-edit.js` is loaded in the admin layout, so a plugin needs no script of its own. The table has `data-quick-url="{base}/admin/your/page"`, an optional `data-quick-list-status` (the list's current status, sent with each request), and the text attributes `data-quick-failed`, `data-quick-saving`, `data-quick-saved` and `data-quick-changes-saved`. Each row is `tr[data-quick-item="{id}"]`, and its open button is `[data-quick-edit="{id}"]` with `aria-expanded`. `GET {url}?handler=QuickEdit&id={id}` returns `<tr data-quick-row="{id}">` containing `[data-quick-title]`, `[data-quick-error]` (with a `<p>`), `[data-quick-status]`, `[data-quick-update]`, `[data-quick-cancel]` and the antiforgery input. `POST {url}?handler=QuickSave&id={id}` returns the new row (200), the form row with the error (422), or plain text (403, 404 or 409).

### Sample plugin

`Samples/SamplePlugin` uses every feature above. Build it, upload `SamplePlugin.dll` in the admin panel and open **Sample feature check** in the sidebar to see each feature run live.

### Unloading

Plugins, including those with controllers and Razor Pages, unload completely. [docs/PluginUnloading.md](docs/PluginUnloading.md) explains how this works and how to diagnose a plugin that will not unload (enable `DebugMode` in `config.json` to log what still references it).

## Deployment

Run SharpPress behind a reverse proxy such as Nginx with TLS termination (see `Nginx Configuration.txt`) or as a systemd service.

```bash
dotnet publish Server -c Release -o /opt/sharppress
```

```ini
[Unit]
Description=SharpPress CMS
After=network.target mysql.service

[Service]
WorkingDirectory=/opt/sharppress
ExecStart=/usr/bin/dotnet SharpPress.dll
Restart=always
RestartSec=10
Environment=HTTP_PORT=12001
Environment=ASPNETCORE_ENVIRONMENT=Production

[Install]
WantedBy=multi-user.target
```

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) and the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

Released under the MIT License. See [LICENSE](LICENSE).

## Sponsors

[![Logo](https://pufferland.ir/favicon_48.png)](https://pufferland.ir)
