# <img src="docs/logo.svg" alt="" width="36" height="36" align="center" /> SharpPress

SharpPress is a content management system built on C# and .NET 8. One ASP.NET Core application runs the public site, the admin panel and the plugin host. Content is stored in MySQL. Plugins and themes load at runtime, without a restart.

![The SharpPress dashboard](docs/screenshots/dashboard.png)

<table>
  <tr>
    <td align="center" valign="top" width="50%">
      <img src="docs/screenshots/templates.png" alt="Site templates" width="100%"><br>
      <sub>Site templates</sub>
    </td>
    <td align="center" valign="top" width="50%">
      <img src="docs/screenshots/plugins.png" alt="Plugin management" width="100%"><br>
      <sub>Plugin management</sub>
    </td>
  </tr>
  <tr>
    <td align="center" valign="top" width="50%">
      <img src="docs/screenshots/customize.png" alt="Theme customizer" width="100%"><br>
      <sub>Theme customizer with live preview</sub>
    </td>
    <td align="center" valign="top" width="50%">
      <img src="docs/screenshots/persian.png" alt="Persian admin panel" width="100%"><br>
      <sub>Persian, right to left</sub>
    </td>
  </tr>
</table>

## Table of Contents

- [Features](#features)
- [Architecture](#architecture)
- [Repository Structure](#repository-structure)
- [Dependencies](#dependencies)
- [Plugins](#plugins)
- [Themes](#themes)
- [Development](#development)
- [Deployment](#deployment)
- [Security](#security)
- [Documentation](#documentation)
- [Contributing](#contributing)
- [License](#license)
- [Sponsors](#sponsors)

## Features

- **Content:** posts and pages, scheduled publishing, revisions, categories, tags and a media library with thumbnails.
- **Public site:** RSS feed, sitemap, `robots.txt`, search engine metadata and language alternates.
- **Themes:** a default theme, child themes, a layout per post and a customizer with live preview.
- **Languages:** English and Persian.
- **Accounts:** cookie and JWT sign-in, two-factor authentication (TOTP), login lockout and four roles: User, Moderator, Support and Admin.
- **Plugins:** install, replace and unload at runtime.

## Architecture

```mermaid
flowchart LR
    Browser -->|HTTP| Web["Web layer<br/>Razor Pages, middleware"]
    Web --> Services["Core services"]
    Web --> PluginRoutes["Plugin routes"]
    PluginRoutes --> Services
    Services --> ORM["ORM"]
    ORM --> MySQL[(MySQL 8)]
    Folder["plugins/ folder"] -->|file watcher| PluginManager
    PluginManager --> PluginRoutes
```

- **Web layer:** Razor Pages for the public site and admin panel, and middleware for setup, language, themes and routing.
- **Core services** are interfaces, so a plugin can replace them.
- **Plugin host:** `PluginManager` watches the `plugins/` folder. Each plugin loads from memory, so its files are never locked. If a new version fails to load, the previous one is restored.

## Repository Structure

| Path | Purpose |
|---|---|
| `Server/` | The web application. |
| `Server/Themes/default/` | The default theme. |
| `Abstractions/` | `SharpPress.Abstractions`, the contracts plugins compile against. |
| `Samples/` | Sample plugins. |
| `Tests/SharpPress.Tests/` | Unit and architecture tests. |
| `scripts/check.ps1` | The quality gate. |
| `docs/` | Extra documentation and screenshots. |

## Dependencies

| Service | Required | Used for |
|---|---|---|
| MySQL 8 | Yes | All content, users, settings and plugin data. |
| SMTP server | No | Password-reset and account emails. |

## Plugins

A plugin is a class library that references only `SharpPress.Abstractions` and implements `IPlugin`:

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

The project references the abstractions without shipping them:

```xml
<ItemGroup>
  <FrameworkReference Include="Microsoft.AspNetCore.App" />
  <ProjectReference Include="..\SharpPress.Abstractions.csproj">
    <Private>false</Private>
    <ExcludeAssets>runtime</ExcludeAssets>
  </ProjectReference>
</ItemGroup>
```

Install a plugin by uploading a `.dll`, `.zip` or `.pkg` in the admin panel, installing it from the store, or copying the `.dll` into `plugins/`. A `.zip` must have the plugin `.dll` at its top level.

The plugin context covers:

- **Routes and middleware:** `MapGet`, `MapPost`, `MapRoute`, `UseMiddleware`, `MapStaticFiles`.
- **Events:** subscribe to events, including cancellable ones such as `PostCreatingEvent`.
- **Settings, filters and shortcodes**, and translations from the plugin's own `lang/` files.
- **Pages and theme templates**, custom post fields, a scheduler and private database tables.
- **Service replacement** for core services such as `IPostService` and `IUserService`.
- **Admin integration:** sidebar entries and dashboard widgets.

Plugins unload completely.

## Themes

A theme is a folder with a `theme.json` manifest and its own `layouts/`, `templates/`, `partials/`, `assets/` and `lang/` folders. A child theme names a `parent` and overrides only what it changes. Upload a theme as a `.zip` with `theme.json` at the top level.

The core repository ships the `default` theme. Forest, RedStore and the DigiShop shop plugin are in [SharpPress_Plugins](https://github.com/SharpPress/SharpPress_Plugins).

## Development

**Requirements:** .NET 8 SDK and MySQL 8.

```bash
git clone https://github.com/SharpPress/SharpPress.git
cd SharpPress/Server
dotnet restore
dotnet run
```

The site runs at `http://localhost:12001`. Set `HTTP_PORT` to change the port. Open `/setup` to connect the database and create the first administrator.

On first start the server writes `Server/config.json`, which holds the database connection and the JWT secret. The file is git-ignored. To supply the JWT secret from the environment instead, set `SHARPPRESS_JWT_SECRET`.

**Tests:** `dotnet test Tests/SharpPress.Tests`

**Quality gate:** before a change is handed back, run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check.ps1
```

Stop any running SharpPress process first, because it locks the built DLLs.

## Deployment

Run SharpPress behind a reverse proxy with TLS, such as Nginx (see [Nginx Configuration.txt](Nginx%20Configuration.txt)), or as a systemd service:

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
Environment=HTTP_PORT=12001
Environment=ASPNETCORE_ENVIRONMENT=Production

[Install]
WantedBy=multi-user.target
```

### A reverse proxy on another machine

SharpPress uses `X-Forwarded-For`, `X-Forwarded-Proto` and `X-Forwarded-Host` when the request also has the right `X-Proxy-Key` header. This works from any address. The key is made from `JwtSecret` in `config.json`:

```text
X-Proxy-Key = lowercase_hex( SHA256( UTF8( "sharppress-proxy-key:" + JwtSecret ) ) )
```

The proxy must replace these four headers on every request, not pass on what the visitor sent. Send the key only to SharpPress and keep it secret.

### Setting up a site without the setup wizard

A host can hand out a finished site by putting a `pre.config` file next to `config.json` before the first start. On start, SharpPress connects the database, creates the admin account, saves the site settings, optionally applies a template from the store, and then deletes the file because it holds passwords.

```json
{
  "Language": "en",
  "Database": { "Host": "localhost", "Port": 3306, "Name": "sharppress", "User": "sharppress", "Password": "database password" },
  "Admin": { "Username": "owner", "Email": "owner@example.com", "Password": "Str0ng!pass" },
  "Site": {
    "Name": "My Site",
    "Description": "",
    "Url": "https://example.com",
    "Timezone": "UTC",
    "AllowRegistration": false,
    "ForceHttps": true,
    "Template": ""
  }
}
```

- `Database` can be left out when the `SHARPPRESS_DB_*` environment variables are set.
- The admin password needs at least 8 characters with a lower case letter, an upper case letter, a digit and a symbol.
- If something is missing or wrong, the log says what. The file is kept, and the steps already done stay done. Fix the file and restart, or finish at `/setup`.
- If the site is already set up, the file is ignored and deleted.

See [Hosting.md](Hosting.md) for every field and the patterns a hosting panel can use to check them.

## Security

- Passwords are hashed with PBKDF2-SHA256 (210,000 iterations).
- Authentication cookies are HttpOnly and Secure.
- Repeated failed logins lock the account for a set time.
- Plugin uploads, installs and changes require an administrator.

Report vulnerabilities privately, as described in [SECURITY.md](SECURITY.md).

## Documentation

- [changelog.md](changelog.md): release notes.
- [CONTRIBUTING.md](CONTRIBUTING.md) and [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) and the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

MIT License. See [LICENSE](LICENSE).

## Sponsors

[![Logo](https://pufferland.ir/favicon_48.png)](https://pufferland.ir)
