# Capability Map: Site Themes and Shop

Status: approved

Raise the public side of SharpPress to a finished product: a default theme that looks good and ranks well on phones and desktops, a calm and warm Forest theme built the same way, and a DigiShop that matches what site owners expect from WooCommerce.

| Module id | Repository | Responsibility | Depends on |
|---|---|---|---|
| seo-core | SharpPress | Site address, canonical URL, post dates, Open Graph and Twitter tags, schema.org data, paging with prev/next, hreflang, given to every theme | — |
| default-theme | SharpPress | General site theme: header with mobile menu, home with latest posts, article and page layouts, pager, 404, footer, bundled fonts, RTL | seo-core |
| forest-theme | SharpPress_Plugins | Calm and warm child theme of default with its own palette, fonts, home and post pages | default-theme |
| shop-storefront | SharpPress_Plugins | Category pages, search, filter and sort, gallery, related products, mini cart, cart, checkout and order pages, mobile layout | seo-core, default-theme |
| shop-accounts | SharpPress_Plugins | My account: order history, saved addresses, guest orders linked to an account | shop-storefront |
| shop-reviews-seo | SharpPress_Plugins | schema.org Product data, product sitemap, ratings and moderated reviews | shop-storefront, seo-core |
| shop-admin-emails | SharpPress_Plugins | Product and order admin, sales report widget, order emails to customer and owner | shop-storefront, shop-accounts |
| forest-shop | SharpPress_Plugins | Forest versions of every DigiShop page including account and review pages | forest-theme, shop-reviews-seo, shop-accounts |
| redstore-theme | SharpPress_Plugins | Persian-first red marketplace shopping theme for DigiShop: search-led header, category strip, deals rail, dense product cards, mobile bottom bar, every shop page | shop-storefront, default-theme |

Build order: seo-core → default-theme → forest-theme → shop-storefront → redstore-theme → shop-accounts → shop-reviews-seo → shop-admin-emails → forest-shop

Modules after redstore-theme keep RedStore's templates working for the pages they add or change.

## Shared assumptions

- The design rules of `SPEC.md` hold for public themes, except that themes may bundle their own font files. No neon or saturated glow colors, gradients, glass, blurred orbs, animated backgrounds or decorative widgets.
- Fonts are SIL OFL licensed and served from the site itself: Inter for default, a serif heading face with Source Sans 3 for Forest, Vazirmatn for Persian in both. Each download is confirmed first.
- Targets on home, post and product pages, mobile and desktop: Lighthouse SEO 100, Accessibility 95 or higher, CLS under 0.1, no render-blocking requests to other hosts.
- The payment gateway contract and the plugin API stay compatible; DigiShop Test Gateway keeps working unchanged.

## Deferred

Wishlist, downloadable products, multiple currencies, regional tax rules, refunds workflow.

Module specs live beside this file as `SPEC-<module id>.md`.
