# Changelog

All notable changes to SharpPress will be documented in this file.

## [3.25.22] - 2026-12-27

### Changed
- The site name can have any length. Setup and `pre.config` refused names shorter than 2 or longer than 100 characters; now only an empty name is refused.

## [3.25.21] - 2026-12-27

### Added
- A reverse proxy on another machine can prove itself with the `X-Proxy-Key` header. SharpPress then uses its `X-Forwarded-Host`, `X-Forwarded-Proto` and `X-Forwarded-For` headers. The readme explains how to make the key.

### Fixed
- Behind such a proxy, the link in the password reset email had the server's IP and port instead of the domain the visitor used. Links that plugins make, such as those in their emails, now use that domain too.

## [3.25.20] - 2026-12-25

### Fixed
- Templates didn't install plugins that have a space in their name, such as Form Builder or Gift Cards.

## [3.25.19] - 2026-12-25

### Changed
- The notice on the dashboard about an automatic update has a close button (X), so admins can dismiss it at any time.
- Updating a plugin that other plugins depend on is much faster. Memory is now cleaned once for the whole group instead of once per plugin, and that cleaning no longer gets slower with every update. With 15 dependent plugins, a second update in a row went from 79 to under 10 seconds.
- For plugin authors: `IPostMetaService.GetForKeyAsync(key)` lists the value of one extra field for every post that has it.

### Fixed
- The site could stop answering completely when a visitor opened a page at the moment a plugin was being stopped or updated.
- Extra fields that a plugin adds to the post editor are shown in the admin's language when the plugin has that translation.

### Security
- The public addresses `/api/posts` and `/api/posts/{slug}` gave out the excerpt and full text of password-protected posts. Both are now left empty for those posts.

## [3.25.18] - 2026-12-20

### Changed
- The notice on the dashboard about an automatic update now goes away 5 minutes after an admin first sees it, instead of staying for 7 days.

## [3.25.17] - 2026-12-20

### Added
- Plugins can show small badges, such as a trust seal, inside the footer of every theme. A plugin adds its badge to the new `page.footer.badges` filter, and the footer shows it in a centered row that wraps on phones. Nothing is added when no plugin has a badge. The default theme (2.3.1) shows it, and so do the themes built on it. Themes with their own footer need to show `Model.FooterBadges` to support it.

## [3.24.17] - 2026-12-20

### Changed
- Thumbnails and image sizes are now made with Magick.NET instead of SkiaSharp. SkiaSharp shipped debug files of about 100 MB for each Windows build and native files for many platforms, which made the program folder about 520 MB. Only images that really are JPEG, PNG, GIF, WebP, BMP, AVIF, HEIC, TIFF or ICO are read, and thumbnails now follow the photo's rotation. Windows x64, Linux x64 (including Alpine) and macOS on Apple silicon are included. Linux on ARM, Windows on ARM and 32-bit Windows can't use image features such as thumbnails. The ImageOptimizer plugin 1.1.0 uses the same library and needs this version.

## [3.23.17] - 2026-12-19

### Added
- Security updates can be installed on every site without an admin's click. When a GitHub release carries a file named `force-update.txt`, each site checks for it once an hour, downloads that release, checks it and installs it the same way as the Update button, with the usual backup and roll back. The text of the file is the reason, and the dashboard shows it to admins for a week: "SharpPress was updated from A to B automatically to fix a security problem." Only a newer version is installed, only from the SharpPress GitHub releases, and a version that was rolled back once is not retried. Sites that run without the built-in supervisor only log a warning, because they would not restart on their own. The check uses the release page and download links, not the GitHub API, so many sites on one host don't run into GitHub's limits.

## [3.22.17] - 2026-12-19

### Added
- Plugins can add their own steps to the setup screen that opens after a template or plugin is installed, with their own form, error messages next to what was typed, a Skip button, and a button that saves and stays on the step. A step can be opened again later from a link such as `/admin/setup?open=RankRun/connect`. RankRun 1.1.0 uses this to connect your Pufferland server and create your first ranks.
- When a signed-out visitor opens a page that needs signing in, such as the admin, the sign-in page shows where they were going and takes them back there after signing in.

## [3.21.17] - 2026-12-19

### Fixed
- On phones the admin bar's account menu opened partly off the screen. It now opens toward the inside of the screen in both left-to-right and right-to-left languages.
- On phones the Screen options panel on admin list pages ran past the screen edge. It now fits the screen width.
- Tapping a link or button on a phone no longer flashes the browser's blue highlight, on the site and in the admin.
- Form fields use at least 16px text on touch screens, so phones don't zoom in when a field is tapped.
- Default theme 2.2.1: a drop-down menu that would open past the screen edge opens to the other side, the share bar's Copy link button is easier to tap, and the announcement bar and breadcrumbs show mixed Persian and English text in the right order.

## [3.21.16] - 2026-12-18

### Added
- The plugin store, theme store and templates pages have a search box. It looks in names, descriptions, authors and their translations, every word must match, and Persian letters typed with Arabic forms such as ي and ك are found too.
- The three pages are split into pages: 12 plugins, 6 themes or 6 templates per page.

### Changed
- The list from each store is kept for 30 seconds, so moving between pages or searching doesn't download it again.

## [3.20.16] - 2026-12-18

### Fixed
- A plugin that needs another plugin, such as a DigiShop payment gateway, no longer writes a "Plugin types wait for a dependency" line on every start. The dependency is now found while the plugin is first read. A plugin that really is waiting still says so once.
- AskUs, BackupKeeper, Bookings, Detour, LinkWatch, Newsletter, Replies and TranslationMap 1.0.1 show each saved or error message once. Before, their admin pages showed it twice.

## [3.20.15] - 2026-12-18

### Fixed
- Updating a plugin while the site runs no longer breaks its admin pages. Before, a page that uses a partial view, such as DigiShop's products list, gave an error until the site was restarted.
- When a plugin that others depend on is updated, each dependent plugin now starts once. Before, some started more than once and one could fail with "route is already registered".
- The Persian dashboard disk line now says the space is taken by the site.

## [3.20.14] - 2026-12-18

### Added
- `pre.config` takes an optional `Email` section with the SMTP host, port, login, security and sender, so a hosted site can send mail from its first start. A section that isn't valid is skipped and the log says why. The fields and their patterns are in `Hosting.md`.

## [3.19.14] - 2026-12-18

### Added
- A `pre.config` file next to `config.json` sets up the site on start without the setup wizard: database, admin account, site name, address, time zone, language and an optional template. The file is deleted once the setup is done because it holds passwords. If something in it is wrong, the log says what and the rest can be finished at `/setup`.

## [3.18.14] - 2026-12-17

### Fixed
- In a container, the dashboard's disk line shows only the space the site uses. It no longer shows the used, free and total space of the disk the container runs on.
- When the site's folder is inside a mounted server folder, as on game server panels, the whole mounted folder is measured, so the number matches what the panel shows.

## [3.18.13] - 2026-12-17

### Changed
- Plugin settings pages can split settings into sections, show help text under a field, and set the lowest and highest number a field accepts. Text fields follow the direction of what is typed, so addresses read left to right on a Persian admin.
- SpamGuard 1.0.1 uses this for a clearer settings page: Forms, Checks and Blocked words sections, short labels with help text, and one address or word per line.

### Fixed
- The dashboard's disk line no longer counts the disk's reserved space as used, so used space matches `df`.

## [3.18.12] - 2026-12-17

### Added
- Settings has an Email tab for the mail server: server, port, encryption (STARTTLS, SSL/TLS or none), username, password, from address and from name. The saved password is never shown, and leaving the field empty keeps it. A "Send a test email" button sends a test to your account's address and shows whether it worked.
- Email settings take effect as soon as they are saved, without a restart.
- New plugins in the store:
  - Bookings: visitors book appointments at /book or through `[bookings]` in a page. Services have their own length and price, the week has opening hours, and free times are worked out for each day from the opening hours, the notice period and existing bookings. Visitors get a confirmation email with a cancel link, and the owner can be emailed about new and cancelled bookings. The Bookings admin page lists upcoming and past bookings and manages services and opening hours.
  - SpamGuard: checks the contact, newsletter, comment, review, sign-up and booking forms with a hidden trap field, a signed time check, a link limit, a blocked word list and a per-visitor hourly limit. No outside service is used. The dashboard shows how many attempts were blocked in the last 7 days.
- New themes in the store:
  - Headline, for news and magazine sites: a lead story with two more beside it, a Latest list, up to four category columns and a list of further stories, with serif headlines and thin rules.
  - Studio, for portfolios: a large introduction, an image-first project grid from the categories you choose, a numbered list of services, recent journal posts and a contact call to action.

### Fixed
- The README's Site templates screenshot shows the template pictures.

## [3.17.12] - 2026-12-17

### Changed
- When the site runs in a container on a volume of its own, the dashboard's disk line shows the volume's used, free and total space and how much of it the site uses.
- The "too large", "took too long" and "something went wrong" pages, and the page at the live connection address, use the same design as the other status pages, in English and Persian.

### Fixed
- DigiShop setup forms (categories, coupons, shipping, taxes and emails) save in place. The message appears beside the form, and typed values stay after an error.

## [3.17.11] - 2026-12-14

### Added
- Plugins can group their admin menu items under one parent in the sidebar, and plugin settings appear together under the Settings item.
- Sidebar submenus open to the side on hover and stay open while the pointer moves toward them. They close when the pointer moves past them.

### Changed
- The sidebar keeps its brand and "View site" link in place while the menu scrolls, and submenu items show their icons.
- Buttons, fields, tabs and notices have short transitions, dialogs and the mobile menu animate in, and switching between light and dark fades. Motion is turned off when the system asks for reduced motion.
- Scrollbars are thinner and rounded.
- Tapping or clicking buttons and links no longer shows the browser's blue highlight. Checkboxes and radio buttons use the theme colour.
- The default theme's navigation submenus fade in and out, and its mobile menu slides in.

### Fixed
- The left edge of each sidebar submenu row could not be clicked.

## [3.17.10] - 2026-12-14

### Fixed
- In a container, the dashboard's disk line shows only the size of the site folder, never the host's disk.
- Spacing between form fields, cards, tables, notices and badges in the admin panel is more even.

## [3.17.9] - 2026-12-10

### Fixed
- Themes that use `ThemeVersion` in their templates, such as RedStore, could not be activated in 3.17.8.
- In a Docker or other container, the dashboard's disk line showed the host's free space and total. It now shows the free space and total of the volume that holds the site, or only the site's size when the site is not on a volume of its own.

## [3.17.8] - 2026-12-10

### Added
- The post editor has a publish box with status, visibility, publish date, Save draft, Preview and a Publish, Schedule or Update button. A future date schedules the post.
- The post's address is shown as a link under the title and can be changed with Edit, OK and Cancel.
- Password-protected posts. Visitors see a password form until they enter the right password, which is remembered for 10 days. Changing the password locks the post again. Protected posts show only their title in lists and feeds and are left out of the sitemap.
- Previews of drafts and scheduled posts for signed-in admins. Previews are not indexed by search engines.
- Revisions. Each save keeps a copy (up to 25 per post). The revisions page compares any two versions line by line and can restore one.
- Bulk Edit on the Posts list: change the status, type, categories and tags of many posts at once.
- A Reading tab in Settings: choose whether the home page shows the latest posts, a page or another address such as /shop, choose a page that lists the posts, set posts per page, and ask search engines not to index the site.
- A Permalinks tab in Settings with ready-made address patterns (type prefix, post name, date and name, numeric) or a custom one, with a preview. Old addresses keep working through permanent redirects.
- A new Menus editor: add pages, posts, categories and custom links from side boxes, order and nest them up to 3 levels by drag and drop or with buttons, and see which menu is in which theme location.
- An admin bar on public pages for signed-in admins, with links to the dashboard, New post or page, Edit this page, Customize, and Sign out.
- Dashboard boxes: At a glance (counts of content, users and plugins, with a warning when search engines are discouraged), Activity (upcoming and recent posts), Quick Draft, and Updates for SharpPress, plugins and themes.
- Themes are shown as cards with a details dialog (screenshot, version, author, description, parent theme, required plugins) and Activate, Live Preview, Delete and Update. Themes and plugins can each be set to update automatically.
- Plugins can be enabled, disabled, updated and removed without reloading the page.
- Forgot password. Users can ask for a reset link by email from the sign-in page and choose a new password. Links expire after 24 hours.
- Categories and tags can be renamed and their address changed.
- Theme and admin stylesheets and scripts are linked with a content hash, so browsers load the new file right after an update.
- Quick Edit can be used by plugins: rows marked with `data-quick-item` work with the core Quick Edit script (see the README).

### Changed
- The home page choice moved from the General tab to the new Reading tab.
- Row actions on the Plugins list wrap neatly on small screens.
- The default theme hides the site tagline on medium-width screens so the menu stays on one line.

### Fixed
- Pressing Apply on a list with no items selected, or with no bulk action chosen, now shows a message instead of doing nothing.

### DigiShop and Forest
- Products have a Trash with Restore, Delete permanently, Empty Trash, Undo and removal after 30 days, and Quick Edit for name, address, SKU, prices, stock, visibility, category and featured.
- Customers get a My account area with their orders, saved addresses and an account link in the shop header. Saved addresses can be used at checkout, and a guest order can be added to an account from its order page.
- Product reviews with star ratings, waiting for approval by default, with an admin page to approve, reject and delete them. Product cards show ratings, product pages include product data for search engines, and shop pages are listed in the sitemap.
- A Sales report with orders and revenue over a chosen period, a day-by-day table and top products.
- Order emails to customers (received, paid, shipped, completed, cancelled) and a new-order email to the shop owner, each switchable, with a Send a test email button.
- The Forest theme styles every shop page: shop home, products, categories, search, product with reviews, cart, checkout, order, account and not found.

## [2.17.8] - 2026-12-10

### Added
- Quick Edit on the Posts list. A post's title, address, status, date, categories and tags can be changed in place without opening the editor. Changes save on their own as you go, Update saves and closes, and Escape or Cancel closes the form.
- Auto save in the post editor. Drafts and scheduled posts are saved every minute and when you switch away from the tab. Edits to a published post are kept aside instead of going live, and the editor offers to restore or dismiss them next time. Leaving the editor with unsaved changes asks first.

## [2.16.8] - 2026-12-10

### Added
- Trash for posts and pages. Deleting moves an item to the Trash, where it can be restored to its old status and address or deleted permanently. The notice after trashing has an Undo link, the Trash view has an Empty Trash button, and items in the Trash for more than 30 days are deleted automatically.
- The editor has a Move to Trash button. A post in the Trash can't be edited until it is restored.
- The dashboard's disk line shows space used, free and total, for example "350 MB used, 5.2 GB free of 20 GB".

### Changed
- Re-publishing a post that was published before keeps its original publish date.

## [2.15.8] - 2026-12-10

### Added
- Every admin list (Posts, Categories, Tags, Users, Plugins, Media, and DigiShop's Products and Orders) uses one list table. Each has status links with counts, a search box, sortable columns, a bulk action menu with Apply (confirmation is asked before anything is deleted or disabled), and row actions. Pages show 20 items by default, with a page box and Previous and Next links.
- Screen Options lets each admin choose how many items a page shows and which columns appear. It is saved per user and per list.
- Plugins can use the same list table: `ListTable` and its types live in `SharpPress.Abstractions` (see the README).


- A media picker. Image fields (theme logo and icon, the post's featured image, the Image widget) now show a preview with Select, Change and Remove buttons instead of asking for a typed address. They open one media window with Upload files and Media Library tabs. The library shows only the right kind of file and has search, Load more, and a details panel with editable alt text. A file you upload there is selected right away. The window remembers the tab you used last, starts on Upload when the library has nothing of that kind, and works with the keyboard and in right-to-left languages. "Use an address instead" still accepts an image hosted elsewhere.
- The post editor's Image button opens the same window, so images can be uploaded and searched while writing.
- Plugins get the same field by adding `data-media-picker="image"` to an input (see the README).

### Changed
- Admin messages: every screen shows them in the same place under the page heading, each one has a × to dismiss it, and they also appear after in-place actions such as deleting a theme. Errors are announced to screen readers. The same message is not shown twice, and at most five are kept.
- Plugin admin pages can show the same notices with `AdminNotice` (see the README). `TempData["Flash"]` and `TempData["FlashError"]` still work.

### Fixed
- Bulk actions on the Posts, Categories, Tags, Users and Plugins lists did nothing: the server rejected the form because it had no security token. Apply now works on every list.


- In Persian (and any other language with a URL prefix) the message after saving was lost, and some admin redirects jumped back to English. Admin redirects now keep the language prefix and the message is kept for the whole site.

## [2.14.8] - 2026-12-09

### Fixed
- Confirm dialogs got stuck open and their action never ran (for example deleting a theme). In-place loading was taking over the dialog's own form and sending a broken `DIALOG` request. Dialog forms, and links or forms that open a new tab, are now always left to the browser.
- A plugin update could install correctly but still report the old version and keep offering the update. SharpPress now reads a plugin's version from its DLL (set by `<Version>` in the plugin's `.csproj`). If the plugin's code declares a different version, SharpPress uses the DLL's and logs a warning. After an update, it is only reported as successful when the version that actually loaded matches the store's offer; otherwise it says "Update failed" with both versions.

### Changed
- Deleting a theme now happens in place: the button reads "Deleting…", the theme's card disappears and a notice appears, with no page reload. If the theme can't be deleted, the card stays and the reason is shown.
- The Delete button is no longer shown on themes that can't be deleted: the active theme, the built-in theme, and a theme another installed theme is based on.
- The plugin Update button reads "Updating…" while it works.

## [2.14.7] - 2026-12-09

### Added
- The whole site now works without full page reloads, in the admin and on public pages. Links and forms load in place with htmx (`hx-boost`), the address bar and Back button keep working, and without JavaScript everything still works as normal links and forms.
- In the admin, the server sends only the page content and an updated sidebar for these requests. On public pages it sends the page body, its title and any new stylesheets or scripts, plus the page language, direction and body classes, so switching between English and Persian flips the layout correctly.
- Every click now shows that something is happening: a thin progress bar at the top of the page, and a small spinner on the link or button you clicked, which can't be clicked again until the page arrives.
- Buttons and menu items look pressed when clicked.
- Tabs that only show a different part of the same page (Settings, and the DigiShop setup, product and order tabs) switch instantly, with no request at all.

### Changed
- Themes opt in by adding `hx-boost="true"` to their `<body>`; the default theme does. Theme and plugin scripts can listen for the `sp:page` event to set up a page that was loaded in place.
- A boosted request that leads somewhere with a different layout (for example from the admin to the public site), or to a file, loads as a full page instead.
- The default theme is now version 2.2.0.

## [2.13.7] - 2026-12-09

### Changed
- The update check no longer depends on GitHub's API, which allows only 60 requests an hour per IP address and often runs out on shared hosting. SharpPress now reads the latest version from the release page's redirect and the package checksum from a `SharpPress.zip.sha256` file published with each release. The API is still used for older releases that have no checksum file.
- Each release now includes `SharpPress.zip.sha256` next to `SharpPress.zip`.

## [2.13.6] - 2026-12-09

### Changed
- Admin tabs come from one shared piece, used by Settings and Menus, so every tab row looks and behaves the same.
- htmx no longer adds its own style tag to admin pages.

## [2.13.5] - 2026-12-09

### Security
- When an update package is unpacked, each file's full path is checked to be inside the staging folder before anything is written, so a crafted package cannot write files elsewhere.

## [2.13.4] - 2026-12-09

### Added
- Settings is split into tabs: General, Languages, Security and Advanced. Each tab has its own address (`?tab=...`), so a refresh or Back keeps the tab you were on.
- Settings saves in place when JavaScript is on. The page does not reload, the result appears at the top of the form, and focus moves to it. Without JavaScript the form still saves and reloads the page as before.
- The admin uses one set of buttons, fields, tabs, alerts and a sticky save bar, so screens look and behave the same. Disabled buttons and invalid fields are shown clearly.
- htmx 1.9.12 and Alpine.js 3.15.12 are included with SharpPress as local files. Nothing is loaded from another site.

### Fixed
- Saving Settings from a tab returns to that tab. Before, it always went back to General.

## [2.12.4] - 2026-12-09

### Added
- About 95 time zones to choose from in setup and Settings (for example Asia/Tehran), each shown with its UTC offset.
- The site's time zone is used for showing times: dates on the site, in the admin and in plugins are shown in it, and a scheduled post's time is typed in it. Everything is still stored and compared in UTC. Plugins get this through `SharpPress.Localization.SiteTime` and the existing date formatting.

### Fixed
- The Users page showed "last active" in UTC; it now uses the site's time zone like every other date.
- The update check looked for releases under the repository's old address, so it never offered an update. It now reads `SharpPress/SharpPress`. Sites on 2.11.4 need to install 2.12.4 by hand once; later updates appear on the dashboard.

## [2.11.4] - 2026-12-09

### Added
- The dashboard shows when a newer SharpPress release exists, with a link to what's new and an Update button. The check runs after the page has loaded and is cached for six hours, so it never slows the dashboard down.
- `/admin/update` installs the newest release from GitHub: it downloads it, checks its SHA-256, backs up the program files it replaces, puts the new ones in place and restarts, showing each step as it happens. Content, settings, `config.json`, plugins, themes (other than the bundled default theme), media and data are never touched.
- SharpPress now runs under a small built-in supervisor, so it can restart itself after an update without systemd, including inside Docker. Stop signals are passed on, so `docker stop` and Ctrl+C still shut it down cleanly. If the new version does not start, the previous one is restored and the dashboard says so. Set `SHARPPRESS_SUPERVISOR=0` to run without it.

### Changed
- Installed themes no longer show a screenshot or name placeholder on the Themes page; use Preview to see a theme.

### Fixed
- In a container, the dashboard's disk line showed the host's disk. It now shows how much space the site uses.

## [2.11.3] - 2026-12-09

### Added
- `context.Pages.SiteUrl(http)` gives plugins the site's configured address, so links sent to other sites (payment gateways, emails) use the real domain behind a proxy instead of the internal address.
- A "Home page" setting under Settings: leave it empty for the latest posts, name a page (for example `about`) to show it, or enter an address on the site (for example `/shop`) to show it at the root.
- Templates can describe site settings, images, categories, tags, posts, plugin starter data and setup skips; a plan shows what applying a template adds, keeps and replaces.
- `/admin/templates/{id}` shows what a template will change before it is applied, and a summary afterwards.
- Plugins can import a template's starter content with `context.Templates.OnApply`. A plugin that cannot import it is named in the summary and the rest of the template is still applied.
- The first-time setup asks, after the site details, whether to start from a template or start empty.
- Store plugins, themes and templates can carry names and descriptions in other languages (`"Translations": { "fa": { "Name": ..., "Description": ... } }`). The plugin store, theme store, template list, template page and setup show them in the current language and fall back to English.
- A template can ask for a minimum plugin version (`"MinVersion"` on a plugin entry). An older installed copy is updated from the store first; if that fails, the summary says so.

### Fixed
- Templates that ask for a widget the site does not have say which widget and area, and the rest of the template is still applied.

## [2.10.3] - 2026-12-09

### Added
- Installed plugins can be updated from the store. The plugins page shows "x.y.z available" and an Update button when the store has a newer version that works with this SharpPress, and the store page shows Update instead of Installed. Updates download over HTTPS, check the checksum, install required plugins first and keep the old version if the new one fails to start.

### Fixed
- Site and theme files load under a language prefix such as `/fa`, so the admin and theme pages there are styled again.
- Redirects from a wrong post prefix only go to a checked address on the same site.

## [2.9.3] - 2026-12-08

### Added
- Plugins share data with every page through `context.Pages.Share(key, provider)`, removed when the plugin turns off. Theme templates read it with `await Model.SharedAsync(key)` (or `SharedMapAsync`), loaded once per request; a failing provider gives no data instead of an error page.
- `context.Pages.WritePageAsync(http, new PluginPage { ... })` shows a plugin page with a list of theme templates to try, extra head tags, and its own description, robots, canonical path, share image, breadcrumbs and schema.org data.
- The installed plugins page shows each plugin's icon (`icon.svg`, `icon.png` or `icon.webp` beside the plugin's `.dll` in its folder), or its first letter when it has none.

## [2.8.3] - 2026-12-08

### Added
- Themes list extra stylesheets with `"styles"` in `theme.json`. The default theme loads them on every layout, parent themes first, so child themes no longer copy the head.
- A `categories` theme setting: the customizer shows a checklist of the site's categories.
- `Model.PostsIn(category, count)` gives theme templates the latest posts of a category.
- A `--font-heading` token in the default theme so child themes can set a heading font.
- Default theme 2.1.0: an optional announcement strip above the header, a `theme-<id>` class on the page, and shared `post-feed` and `post-list` partials that child themes can replace.

### Fixed
- Image settings in the customizer accept addresses on the site, such as `/uploads/logo.png`. Before, the browser refused to save them.

## [2.7.3] - 2026-12-08

### Added
- Search engine data for every theme page through `Model.SeoHead()`: canonical link, robots, prev and next links, language alternates, Open Graph and Twitter tags, an RSS link and one schema.org block (site, organization, post or page, breadcrumbs). Plugins add schema.org objects with `FilterKeys.StructuredData` or the `structuredData` page data key.
- Category, tag, author and search pages at `/category/{slug}`, `/tag/{slug}`, `/author/{name}` and `/search?q=`, and numbered pages on the home page.
- Theme data for update dates, categories, tags, reading time, breadcrumbs, related posts and the previous and next post.
- A new default theme: a header menu that folds away on phones, a featured post and card grid on the home page, readable articles with share links, archive, search and 404 pages, a three column footer, bundled Inter and Vazirmatn fonts, and new settings for posts per page, home introduction, images in lists, reading time and related posts.
- A "Theme font" choice in the customizer.

### Changed
- The default theme loads only its own stylesheet and script on public pages.
- The 404 page lists the latest posts.
- Theme files with a version in their address, and fonts, are cached for 30 days.

### Fixed
- The sitemap and RSS feed list pages and articles at their real addresses instead of `/blog/...`, the sitemap includes archives and leaves out sign-in pages, and robots.txt blocks the admin, API, sign-in and search pages.
- Menu links to categories no longer lead to a missing page.
- A post opened with the wrong prefix, such as `/blog/about` for a page, redirects permanently to its real address.
- Post dates and page numbers on public pages follow the visitor's language.

## [2.6.3] - 2026-12-08

### Added
- Templates: ready websites from a template store, each with a theme, plugins, their settings, menus, widgets and starter pages.
- An optional setup step after a plugin is turned on, a theme is activated or a template is used. Plugins pick fields with `Settings.Setup(...)`, themes with `"setup"` in `theme.json`.
- Plugins can be uploaded or installed from the store as `.zip` packages, alongside `.dll` and `.pkg`.
- `context.Pages` lets plugins show pages inside the active theme, and lets themes replace a plugin's pages with their own `templates/<name>.cshtml`.
- `.filters` and `.plain-list` styles for admin pages.
- A SharpPress logo in the admin panel, sign-in pages and browser tab, and screenshots in the README.

### Changed
- Plugin settings pages and dashboard widgets show titles from the plugin's own translations.
- A plugin installed before the plugin it depends on now logs that it is waiting instead of an error.
- Thumbnails and image sizes use SkiaSharp instead of ImageSharp, which needs a Six Labors license key to build in Release.

## [2.5.3] - 2026-12-07

### Added
- Themes: regions, widgets, menus, child themes, layouts per post, theme settings and a customizer, theme icons and a theme store.
- Languages: translations for the admin, setup, sign in and themes, a language per visitor, and Persian.
- Right-to-left layouts, and numbers and dates shown in each language's format.
- `Language` in `config.json` (or `SHARPPRESS_LANGUAGE`) sets the language used on first run.
- Plugins can depend on other plugins, required or optional, and share services and messages with them.
- Plugins can ship their own translations inside their .dll.
- Site settings are stored in the database. `config.json` keeps only the database connection, the JWT secret and debug mode, and environment variables can override them.
- Sign in with a username or an email.

### Changed
- Plugin API version 2. Plugins must rebuild against it.
- Changing the default language in Settings also switches the admin to it.

### Fixed
- Turned-off plugins are now fully removed from memory.

## [1.5.3] - 2026-11-26

### Added
- A simple home page at `/` listing published posts. A `public_html/index.php` or `index.html` still takes its place.

### Changed
- Sign in and register messages are in English.

## [1.5.2] - 2026-11-26

### Changed
- New interface for the admin panel, sign in, register, setup, post and status pages: one shared stylesheet, light and dark themes, and layouts that work on phones.

### Fixed
- Post save errors and plugin store install errors are now shown.
- Deleting a category works.
- Category names and descriptions are no longer rendered as raw HTML.
- Setup accepts an empty site description.

## [1.4.2] - 2026-11-26

### Changed
- Plugin contracts moved to the new `SharpPress.Abstractions` assembly. Plugins must reference it instead of the server assembly and rebuild against plugin API version 1.
- Plugin loading rewritten: plugins are loaded from memory (DLLs are never locked), replaced atomically with automatic rollback, unloaded completely with everything they registered, and watched on disk for hot add, replace and delete.
- Core services are now registered by interface (`IPostService`, `IUserService`, `IMediaService`, `ITaxonomyService`, `IEmailService`, `ICacheService`, `IAuthenticationService`, `IValidationService`, `IVideoStreamingService`) and can be replaced or decorated by plugins at runtime.
- Plugin routes are real endpoints with HTTP verbs, route parameters and dependency injection.
- Plugin paths are resolved from the application directory everywhere.

### Added
- Plugin context: events, filters and shortcodes, settings with generated admin form, post meta fields, scheduler, plugin database with migrations, dashboard widgets, hot middleware, static files, service replacement.
- Cancellable events for post, user, login, media and settings actions; previously unused events are now published.
- Scheduled posts are published automatically.
- `Samples/SamplePlugin` buildable sample plugin with a live "Sample feature check" admin page covering every plugin feature.
- Plugins that ship MVC controllers or Razor Pages now unload completely: the host clears the framework caches that pin plugin types (see `docs/PluginUnloading.md`).
- Remove action for plugins in the admin panel and visible load errors.
- Unit and architecture tests, quality checks in CI, and automatic GitHub releases when the app version changes.

### Fixed
- Plugin upload, enable, disable and store install now require an admin.
- Package installs reject paths outside the plugin folder; store downloads verify an optional SHA-256 checksum and the minimum version.
- Disabling and re-enabling a plugin no longer leaves a half-unloaded plugin behind.

## [1.0.0] - 2026-05-22

### Added

####  Admin Dashboard Redesign
- Complete redesign of admin interface with modern dark theme
- Responsive grid-based layout system
- Smooth animations and transitions
- Real-time statistics and metrics display
- Improved navigation with sidebar menu

####  Advanced User Management System
- User details modal with comprehensive information display
- Ban/Unban functionality for user accounts
- Account lock/unlock with configurable duration (default 60 minutes)
- Password reset token generation (24-hour expiry)
- Two-factor authentication (2FA) disable/manage
- User deletion with confirmation dialogs
- Live activity tracking with "last active" indicators
- Account status indicators (Online, Offline, Locked)
- Verification badges for verified email
- 2FA security badges
- Audit logging for all admin actions
- Toast notifications for all user actions
- Failed login attempt tracking and display

####  Enhanced Plugin System
- **New: Razor Pages Support** - Plugins can now register and manage Razor Pages with PageModels
- Plugin enable/disable functionality with proper state management
- Global plugin route protection via `PluginEnabledFilter`
- Automatic route blocking for disabled plugins (returns 404)
- Plugin type mapping system for route protection
- Admin menu item auto-hiding when plugin is disabled
- Menu item tracking and management per plugin
- Plugin statistics (total, active, disabled count)
- Plugin filter provider for cross-cutting authorization
- Better plugin lifecycle management
- Plugin state persistence and recovery

####  Enhanced Security
- Improved `UserControlMiddleware` with better error handling
- JWT token validation on every request
- Automatic token renewal when expiring soon (5-minute window)
- Banned user detection and suspension page display
- Maintenance mode with admin-only access bypass
- Cookie-based session management with secure flags
- HTTPS/Secure cookie requirements
- HttpOnly flag for token cookies
- Lax cookie policy

####  User Control Middleware (Internationalization)
- English language support (previously Persian/Farsi only)
- Professional ban notification page with:
  - Clear suspension message
  - Reason for suspension display
  - Support contact information
  - Appeal process link
  - Return to home button
- Maintenance mode page with:
  - Professional design
  - Estimated time display
  - Support contact option
  - Progress indicator animation
  - Helpful message
- Configurable support email and appeal URL
- Responsive design for all devices
- Smooth animations and modern styling

####  Role-Based Access Control
- Admin role with full system access
- Support role for customer support team
- Moderator role for content moderation
- User role for regular users
- Banned role with complete access restriction
- Role hierarchy and permission checking
- Multiple role assignment support
- Role-based filtering in user management

####  Plugin Architecture Improvements
- Type-to-plugin mapping for automatic route protection
- Plugin unloading with proper cleanup and GC
- Collectable assembly contexts for memory efficiency
- Plugin dependency resolution
- Unmanaged DLL support for native libraries

### Changed

#### Breaking Changes
- **Middleware registration order** - `PluginEnabledFilter` must be added to controller options
- **Plugin context** - Now includes `PluginManager` parameter
- **Menu service** - Added internal methods for tracking plugin menu items

#### Improvements
- User activity tracking now fire-and-forget to avoid blocking requests
- Better error messages in user control middleware
- Improved logging throughout user management system
- Password reset tokens now use GUID format
- Token expiry times more explicitly defined
- Plugin loading errors more descriptive
- Action descriptor cache invalidation more thorough

### Fixed

- Plugin routes not being blocked when disabled
- Menu items remaining visible for disabled plugins
- Token renewal not persisting renewed token
- User activity not updating correctly
- Failed login attempts not being tracked
- Password reset tokens not being generated properly
- Type discovery issues in plugin assemblies
- Modal not closing after user deletion
- Action buttons not disabling during request

### Security

- Added CSRF protection to user management actions
- Improved JWT token validation
- Better password reset token security
- Admin-only endpoint protection on all user actions
- Confirmation dialogs for destructive actions
- Audit logging for all user modifications
- Rate limiting ready (framework in place)

### Performance

- Optimized user query with pagination (default 100 users)
- Lazy-loaded user details in modal
- Efficient plugin type mapping
- Minimal database queries for activity updates
- Compiled Razor Pages for faster rendering
- Optimized CSS with modern grid system

### Dependencies

- ASP.NET Core 6.0+ requirement maintained
- No new external dependencies added
- Uses built-in ASP.NET Core features