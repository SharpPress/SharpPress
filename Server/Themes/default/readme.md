# SharpPress Default theme

A general purpose theme for blogs, small business sites and portfolios. Child themes such as Forest build on its markup, so the class names below are kept stable between minor versions.

## Files

| File | Purpose |
|---|---|
| `layouts/default.cshtml` | Header, main column, optional sidebar, footer |
| `layouts/full-width.cshtml` | Same without the sidebar; articles use the full content width |
| `partials/head.cshtml` | Meta tags from `Model.SeoHead()`, font preload, stylesheet, script |
| `partials/header.cshtml` | Brand, primary menu with one dropdown level, language switch, search and theme buttons |
| `partials/footer.cshtml` | Footer widgets, footer menu, footer text, copyright, RSS link |
| `partials/announcement.cshtml` | Optional strip above the header; child themes may replace it |
| `partials/post-feed.cshtml` | Home feed: featured post, grid, pager and empty state |
| `partials/post-list.cshtml` | The post list used by archives and search; child themes may replace it |
| `partials/card.cshtml` | One post in a list. Set `Model.Item` and `Model.ItemStyle` (`featured`, `compact` or empty) before including it |
| `partials/pager.cshtml`, `breadcrumbs.cshtml`, `searchform.cshtml`, `sidebar.cshtml` | Shared pieces |
| `templates/home`, `post`, `page`, `archive`, `search`, `404` | Page bodies |
| `assets/theme.css`, `assets/theme.js` | The only stylesheet and script the theme loads |
| `assets/fonts` | Inter and Vazirmatn, SIL Open Font License 1.1 (license texts beside the fonts) |

## Class contract

| Area | Classes |
|---|---|
| Page | `theme-default`, `theme-<id of the active theme>`, `announcement`, `layout-default`, `layout-full`, `header-bar`, `header-centered`, `page-home`, `page-post`, `page-page`, `page-archive`, `page-404` |
| Frame | `container`, `site-header`, `site-header-inner`, `brand`, `brand-name`, `brand-logo`, `brand-tagline`, `header-actions`, `icon-button`, `site-menu`, `site-nav`, `sub-menu`, `has-children`, `language-switch`, `site-body`, `has-sidebar`, `site-main`, `site-sidebar`, `site-footer`, `footer-widgets`, `footer-bottom`, `footer-nav`, `footer-legal` |
| Lists | `intro`, `post-feed`, `card-grid`, `card`, `card-featured`, `card-media`, `card-body`, `card-category`, `card-title`, `card-excerpt`, `meta`, `pager`, `empty-state` |
| Articles | `entry`, `entry-header`, `entry-category`, `entry-title`, `entry-lead`, `entry-meta`, `entry-image`, `entry-content`, `prose`, `entry-footer`, `tag-list`, `share`, `post-nav`, `related`, `section-title`, `breadcrumbs` |
| Archives | `archive`, `archive-header`, `archive-kind`, `archive-title`, `archive-description`, `not-found`, `search-form` |
| Controls | `button`, `button-quiet`, `btn`, `btn-primary`, `link-button`, `notice`, `widget`, `widget-title`, `widget-links`, `visually-hidden`, `skip-link` |

## Design tokens

Child themes add their own CSS with `"styles": ["assets/name.css"]` in `theme.json` and change the look by overriding custom properties on `:root` (and in the same dark mode selectors the default theme uses): `--theme-font`, `--font-heading`, `--bg`, `--surface`, `--surface-2`, `--text`, `--text-strong`, `--muted`, `--border`, `--border-strong`, `--accent`, `--accent-strong`, `--accent-soft`, `--on-accent`, `--radius`, `--width`, `--measure` and the spacing scale `--space-1` to `--space-8`. Customizer settings feed `--site-accent`, `--site-bg`, `--site-text`, `--site-font`, `--site-font-size`, `--site-width` and `--site-radius`.
