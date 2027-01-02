# PulseCast brand assets

The mark is a pair of flowing teal streams with a white pulse on a dark teal tile. The teal rim (`#1FA99C`) stands out on the dark theme and the tile (`#0B2228`) stands out on the light theme, each at 3:1 contrast or better, so one mark works in both.

| File | Use |
|---|---|
| `pulsecast-mark.svg` | Master mark, for sizes above 32 px |
| `pulsecast-mark-small.svg` | Simplified mark, for 32 px and below |
| `pulsecast-logo-dark.svg`, `pulsecast-logo-light.svg` | Mark with the PulseCast wordmark, for dark and light backgrounds (README) |
| `pulsecast.ico` | 16–256 px icon for the `.exe`, windows, taskbar, shortcuts, and installer |
| `png/pulsecast-mark-{16..1024}.png` | Raster marks. 32 is the favicon, 128 is used by WinForms, 180 and 192 suit touch icons |
| `png/pulsecast-logo-{dark,light}-{64,128,256}.png` | Raster wordmarks, named by height |

## Using the logo in new screens

- WPF: `<c:BrandLogo Width="48" Height="48" />` from `PulseCast.Studio.Controls`. Set `Icon="{x:Static c:BrandLogo.WindowIcon}"` on new windows.
- WinForms: `new BrandLogoBox(size)` and `Icon = BrandLogo.WindowIcon`.
- Web pages: `BrandAssets.BrandPage(html)` adds the favicon and the logo in the first `<h1>`. A content security policy must allow `img-src data:`.

## Changing the artwork

Edit the SVG files, then run `scripts/Export-BrandAssets.ps1`. Keep each SVG to `<path>` elements with a solid `fill`; the exporter and the WPF control read only those.
