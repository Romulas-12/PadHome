# Making a theme

PadHome has one built-in theme, [default](default/theme.json). It takes its colour and its light or dark mode from Windows, and it cannot be deleted or replaced. You can add your own next to it.

A theme is a folder with a `theme.json` and, if you like, pictures. It holds data only, no code, so a theme from someone else cannot run anything on your PC.

1. In PadHome open **Settings → Themes → Add a theme**. This opens `%LOCALAPPDATA%\PadHome\themes`.
2. Make a folder there, for example `my-theme`, and put a `theme.json` in it. A `.zip` with the same files also works: PadHome unpacks it.
3. Go back to PadHome and pick the theme in **Settings → Themes**. The list and your later changes are read again every time you return to that screen.

Start from the default theme, or from this:

```json
{
  "name": { "uk": "Моя тема", "en": "My theme" },
  "author": "You",
  "base": "default",
  "colors": { "outline": "#FFB020", "accent": "windows" },
  "dark": { "background": ["#20242C", "#14171D", "#0A0C10"] },
  "light": { "background": ["#FFFFFF", "#F2EFE9", "#E4DED2"] },
  "background": { "image": "wallpaper.jpg", "shade": 0.4 }
}
```

Every field is optional. What you leave out, or get wrong, comes from the `base` theme.

| Field | Meaning |
|---|---|
| `name` | one string, or `uk` and `en` |
| `base` | folder name of the theme to start from |
| `colors`, `light`, `dark` | colours for both modes, then the ones only for the light or the dark mode of Windows. With `colors` alone the theme looks the same in both |
| `colors.tint` | how much of the Windows colour to mix into the background and panels, 0 to 0.5 |
| `colors.background`, `colors.switcher` | three colours, top to bottom |
| `colors.text`, `dim`, `focus`, `panel`, `outline`, `accent`, `button`, `buttonText` | `#RRGGBB`, or `"windows"` for the Windows colour, lightened or darkened if it would be hard to see. `buttonText` can be `"auto"` |
| `colors.tiles` | colours of the Start tiles; captions on them are white |
| `colors.lights` | slowly moving glows behind everything; `[]` for none |
| `shape.corners` | 0 square, 1 normal, up to 3 |
| `shape.outline`, `shape.glow` | outline width from 1 to 10, glow from 0 to 1 |
| `layout.menu` | `top` or `left` |
| `layout.sections` | what the games screen shows, in order: `favorites`, `recent`, `info`, `library` |
| `layout.columns` | library columns, 5 to 10 |
| `background.gameArt` | show the art of the chosen game |
| `background.moves` | slow background motion |
| `background.image`, `background.shade` | your own `.jpg` or `.png` from the same folder, and how much it is darkened, 0 to 1 |
| `animation.speed` | 0.3 to 3 |
| `animation.transition` | `slide`, `fade` or `none` |

To see a theme in another mode without changing Windows, start PadHome with `--look=light,#0078D4`.

To delete a theme you added, open it in **Settings → Themes**. Its folder goes to the Recycle Bin.

Comments and trailing commas are allowed. If a theme does not appear, the reason is in `%LOCALAPPDATA%\PadHome\padhome.log`.
