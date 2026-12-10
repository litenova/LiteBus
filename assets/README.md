# LiteBus Brand Assets

This folder holds the logo files and social images for LiteBus, a Litenova Solutions product. The packages use `logo/png/icon-128.png` as their NuGet icon. The site draws the mark from `site/src/components/Mark.astro` and serves copies of the icons and the share image from `site/public/`. Nothing else here ships anywhere.

## The Mark

The Litenova Solutions mark is a square frame around an L and a saffron `/>`. The LiteBus mark keeps the frame and the L, and replaces the `/>` with a saffron exchange sign `⇌`: two harpoons, one carrying a command or query to its handler and one carrying the result back. It sits beside LiteSpec's three rules and LiteCount's sigma. The marks are drawn on the same 240 grid at stroke weight 14:

- The frame runs 14 thick on all four sides.
- The L stands 120 tall and 40 wide, with a stem and foot 14 thick, positioned 43.68 from the left and 60 from the top.
- The exchange sign fills the slot from 97.68 to 196.32, the slot the Litenova `/>` fills, leaving a gap of 14 between the L's foot and the sign.
- The two rules run 14 thick and 14 apart, centered on the line at 120. Each barb is an arm of the Litenova chevron, at its angle (38 over 40) and its thickness, and reaches the L's top or its baseline.

At 48 pixels and below, the icons switch to a heavier cut (stroke 20, rules 20 apart) that keeps the harpoons apart.

The lockups set the name at half the mark's height, cap-centered on it and 96 units to its right, with Manrope's kerning and 0.01 em tracking, matching the Litenova Solutions and LiteSpec lockups. The stacked lockups center the name under the mark.

## Colors

The mark uses the Litenova Solutions colors rather than the site palette:

| Name | Hex | Use |
|---|---|---|
| Kohl navy | `#0F1B33` | Icon background; frame, L and name on light backgrounds |
| Paper | `#F6F7FA` | Frame, L and name on dark backgrounds |
| Saffron | `#EFA73A` | The exchange sign only |

The mono files render the whole mark in one color: navy for light backgrounds, white for photos and dark backgrounds where saffron would not hold.

## Using the Logo

- Leave clear space of at least a quarter of the mark's width on every side.
- Show the mark at 24 pixels or larger, and the horizontal lockup with the mark at 24 pixels or taller. Below that size, use the icon files.
- Place the `on-light` files on white or paper, and the `on-dark` files on navy or other dark backgrounds.
- Never recolor, stretch, rotate, outline, or add effects to the mark, and never set the name in another typeface. The name is Manrope Bold, converted to outlines in the lockup files.

## Logo Files

All SVGs live in `logo/` and their PNG renders in `logo/png/`. PNG files of the mark and lockups carry transparent backgrounds; icons and avatars are full navy squares.

| File | Use |
|---|---|
| `mark-on-dark.svg`, `mark-on-light.svg` | The mark alone |
| `mark-mono-white.svg`, `mark-mono-navy.svg` | The mark in one color |
| `lockup-on-dark.svg`, `lockup-on-light.svg` | Mark and name side by side: documents, slides, README headers |
| `lockup-stacked-on-dark.svg`, `lockup-stacked-on-light.svg` | Mark over the name, for square or centered placements |
| `lockup-mono-*.svg`, `lockup-stacked-mono-*.svg` | Lockups in one color |
| `icon.svg` | App icon: the mark on a navy square |
| `icon-small.svg`, `icon-rounded-small.svg` | The heavier cut for 48 pixels and below |
| `avatar.svg` | The mark on navy with extra margin, safe for circular crops |
| `favicon.ico` | 16, 32, and 48 pixel favicon |

PNG names state their size: `icon-512.png` is 512 pixels square, `lockup-on-light-96h.png` is 96 pixels tall, and `lockup-stacked-on-dark-1024w.png` is 1024 pixels wide. The 16, 32 and 48 pixel icons are renders of `icon-small.svg`; the larger icons are renders of `icon.svg`.

## Social Images

The `social/` folder holds images on navy carrying the site's headline and tagline, matching the Litenova Solutions and LiteSpec images:

| File | Use |
|---|---|
| `og-1200x630.png` | Link previews (Open Graph) at the standard size |
| `github-social-preview-1280x640.png` | GitHub repository social preview; the same image the site serves as `og.png` |

## Where Each File Goes

| Place | File |
|---|---|
| NuGet package icon (every package) | `logo/png/icon-128.png`, packed as `icon.png` |
| Repository README header | `logo/png/icon-128.png` |
| Site header and footer mark | `site/src/components/Mark.astro`, drawn from the same paths |
| Site favicon | `logo/icon-rounded-small.svg` as `favicon.svg`, its 32 pixel render as `favicon-32.png` |
| Apple touch icon | `logo/png/icon-180.png` as `apple-touch-icon.png` |
| Web app manifest icons | `logo/icon.svg`, `logo/png/icon-192.png`, `logo/png/icon-512.png` |
| Site lockup | `logo/lockup-on-light.svg` as `logo.svg` |
| Site share image | `social/github-social-preview-1280x640.png` as `og.png` |
| GitHub repository social preview | `social/github-social-preview-1280x640.png` |

## Updating

The SVG files are the sources. The PNG files, `favicon.ico`, the social images, and the copies in `site/public/` are renders of them.

When the mark changes, update `site/src/components/Mark.astro` and the SVG files together, then render the PNG files again at the sizes their names state and copy the site files listed above. When the site headline or tagline changes, render the social images again.
