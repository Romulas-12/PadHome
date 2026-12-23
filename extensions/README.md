# Making an extension

An extension is a folder with an `extension.json`. Like a theme, it holds data only, no code, so an extension from someone else cannot run its own program on your PC. It tells PadHome which of its abilities to use and with what.

1. In PadHome open **Settings → Extensions → Add an extension**. This opens `%LOCALAPPDATA%\PadHome\extensions`.
2. Make a folder there, for example `my-apps`, and put an `extension.json` in it. A `.zip` with the same files also works: PadHome unpacks it.
3. Go back to PadHome. The new one is in the list, switched on.

```json
{
  "name": { "uk": "Мої програми", "en": "My apps" },
  "author": "You",
  "cursor": ["myapp.exe", "vlc.exe"]
}
```

| Field | Meaning |
|---|---|
| `name` | one string, or `uk` and `en` |
| `cursor` | program files where the right stick moves the cursor |

For now `cursor` is the only ability.

If an extension does not appear, the reason is in `%LOCALAPPDATA%\PadHome\padhome.log`.
