# PadHome

[Українською](README.uk.md)

A home screen and Start for Windows 11 that you drive with a DualSense controller, so a PC under the TV feels like a console.

![The home screen: favourites, the chosen game, the library](docs/images/home.png)

<sub>The games in the pictures are made up.</sub>

**Status: early.** The home screen and Start work. [Install](#install) The interface is in English and Ukrainian.

## What it does

- **Games:** your favourites on top, the chosen game with its art across the screen, and the installed Steam and Battle.net library below. The store itself starts the game. The plus tile opens all games of your accounts, with search; PadHome installs and uninstalls Steam games itself if you are signed in, through the same requests Steam's site uses for remote installs; otherwise you confirm in the window of the store. PadHome shows the progress. The library and all games can be sorted: recent, by name, by play time, by size; in the library this is △.
- **A running game** comes first, with Resume and Close the game. PadHome asks the game to close the way the window's cross does, and forces it only when it does not respond and you agree.
- **Several users of one PC:** the files of games are shared, but everyone has a library of their own. A game installed by someone else shows up in All games only if your account has access to it, and then you just add it. An uninstalled game leaves only your library; its files are erased once it is in the library of no PadHome user. PadHome cannot see people who use a store without PadHome.
- **Achievements** of installed Steam games: what you have and since when, and how many players have it. PadHome reads yours from Steam's files on this PC and asks Steam for the public list of the game once a week, without your account.
- **HDR while playing:** for the games you choose PadHome turns HDR on before the start and off after the game. If HDR is already on, PadHome leaves it alone.
- **Power:** sleep, sleep after downloads, restart, shut down, switch user and sign out from the top right corner. If a game is running, PadHome warns first. In Xbox mode Windows has its own power menu, so PadHome hides this one.
- **Stores:** the Steam store opens in Big Picture. Battle.net has no controller support, so there the right stick moves the cursor, R2 clicks, the left stick scrolls, △ opens the touch keyboard and ○ is Esc. Signing in and buying always happen in the stores themselves.
- **Start:** tiles for the installed apps, with your pinned ones first.
- **Themes:** the default one follows the colour and the light or dark mode of Windows, at once when you change them. You can add your own or someone else's: colours, layout, background and animation in one small file. See [themes](themes/README.md).
- **Settings:** sound, themes with previews, stores, extensions, language.
- **Mouse and keyboard** work everywhere too. Button hints show DualSense buttons while you use the controller and keys otherwise.
- **Bluetooth:** add and remove devices from Settings. PadHome uses the Windows device list, so they also appear in Windows Settings.
- **Stick cursor** in browsers, Discord and Telegram; press △ on a tile in Start to add or remove any app.
- **Low battery notice** over the game at 15%.
- **Discord** (Settings → Extensions, off by default): an icon to the right of Start opens a small window with your servers, their voice channels and the people in them. From there you join, mute yourself, change the volume of a friend, disconnect and read chats. Messages can appear over the game, and the microphone button of DualSense mutes you while you play. Discord does not let other apps send messages, so a reply opens in Discord itself. **Until Discord approves PadHome, only invited testers can connect it.**
- **Extensions:** small folders like themes that you can add. For now they can only add apps to the stick cursor. See [extensions](extensions/README.md).
- **Battery levels** by the clock: DualSense, ROG mice on an Omni receiver, and Bluetooth devices whose level Windows knows. Over Bluetooth, DualSense reports its level only after Steam or a game has switched it to full reports.
- **Works beside Explorer.** PadHome does not replace the Windows shell. It changes the volume, the sound output, HDR and Bluetooth devices only when you ask it to.

## Controls

| Controller | Keyboard | Action |
|---|---|---|
| PS | Ctrl+Alt+Home, Ctrl+Alt+M | to the home screen, and from it back to the previous window |
| PS twice | | previous window |
| PS held | | home screen |
| D-pad, left stick | arrows | move |
| ✕ | Enter | select |
| ○ | Esc | back |
| □ | Delete | on the Games screen add to or remove from favourites; in Start pin or unpin |
| L1, R1 | Page Up, Page Down | switch between Games and Start |

PadHome has no window switcher of its own. In the Windows full screen experience (Xbox mode) the PS button opens the Windows switcher, and PadHome translates DualSense for it.

## Requirements

- Windows 11, x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build, or the .NET 10 Desktop Runtime to run
- DualSense or DualSense Edge, over USB or Bluetooth. Other controllers are not supported yet; the keyboard always works.

Steam may open Big Picture on the PS button as well. To stop it, turn off the Guide button option in Steam's controller settings.

## Install

1. Download [PadHome-Setup.exe](https://github.com/Romulas-12/PadHome/releases/latest/download/PadHome-Setup.exe) and run it.
2. Windows may warn about an unknown publisher, because the file is not signed: More info → Run anyway.
3. The installer shows what is missing and installs it when you press the button: the .NET 10 Desktop Runtime from Microsoft and the latest PadHome from here. Every file is checked against its checksum.

You need Windows 11 24H2 or later, x64. PadHome is installed for the current user only; administrator permission is asked for once, for .NET and Developer Mode.

**Windows Developer Mode** is needed for PadHome to update itself and to be the home app of Xbox mode, because its package is not signed yet. It lets Windows install unsigned apps, so if that does not suit you, clear the box: PadHome will work, and you can update it with the same installer.

Run the installer again to repair or uninstall PadHome. .NET and Developer Mode stay after that.

<details><summary>Without the installer</summary>

Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), x64, unpack `PadHome-X.Y.Z.zip` from the [latest release](https://github.com/Romulas-12/PadHome/releases/latest) into `%LOCALAPPDATA%\Programs\PadHome\X.Y.Z` and run `PadHome.exe`. For it to update itself, turn on Developer Mode and run `Add-AppxPackage -Register` in PowerShell for the `AppxManifest.xml` in that folder.

</details>

![The sorting list](docs/images/sorting.png)

## Build and run

```
dotnet build PadHome.slnx -c Release
dotnet run --project tests/PadHome.Tests
dotnet run --project src/PadHome
```

PadHome opens the home screen. `--background` only waits for the PS button; `--open-start` opens Start. To quit, choose Quit PadHome in the power menu.

Settings, pinned apps, launch times and the log are kept in `%LOCALAPPDATA%\PadHome`. The list of games in your library, identifiers only, is kept in the shared folder `%ProgramData%\PadHome\libraries`, where other users of this PC can read it. If you sign in to a store (Settings → Stores, optional), you do it on the store's own page in Microsoft Edge WebView2. PadHome does not read or store the password. The sign-in stays in a browser profile that Windows encrypts for your user, the list of games in `accounts`, and Sign out erases both. The list is read again twice a day and when you open all games. When you are signed in, what you type in the search of games is also sent to the Steam store, together with your Windows country for the prices; the menu of the store turns that off.

If you connect Discord, PadHome controls the Discord app on this PC through its local interface. You confirm the permission in the Discord window; PadHome never sees the password. The permission is kept in `extras`, encrypted by Windows for your user, and renewed at Discord every few days. The volumes you chose for people are kept there too, by their Discord identifiers. Messages are only shown and never saved.

Otherwise PadHome goes online for three things: once a week it asks Steam for the public list of achievements and their icons, it downloads artwork of your games, once, from the image servers of Steam and Blizzard (`--no-downloads` turns that off), and twice a day it asks GitHub for new versions of itself and its store modules (`--no-updates` turns that off). It installs an update only when you press Update.

## Game libraries

Each store is a module. Settings → Stores shows the connected ones and lets you remove a module or connect it again. To add one, implement [IStore](src/PadHome/Stores/IStore.cs) and list it in `Stores.All`.

- **Steam:** installed games, covers and play time are read from Steam's own files.
- **Battle.net:** installed games come from the Battle.net agent's list. Launch codes are not documented by Blizzard, so a game without a known code opens on its page in Battle.net, where you press Play.
- **Your own artwork:** put `cover.png`, `hero.png` or `logo.png` (or `.jpg` for the first two) into `%LOCALAPPDATA%\PadHome\art\<game>`, for example `art\battlenet-wowf` or `art\steam-3407390`. It replaces the default picture. The log shows the id of each game you start.

## Windows home app (experimental)

`packaging\build-package.ps1` builds a `package` folder that Windows can offer as the home app of its full screen experience (Xbox mode), so that PadHome opens at sign-in instead of the desktop. Registering it needs Developer Mode: `Add-AppxPackage -Register package\AppxManifest.xml`. Choosing a home app and starting it at sign-in is only available on devices Windows treats as gaming handhelds.

The icon is drawn by `dotnet run --project tools/IconMaker`.

## License

Copyright (C) 2026 Romulas-12. [GPL-3.0](LICENSE). [Terms of use](TERMS.md), [privacy policy](PRIVACY.md). PadHome is not affiliated with Microsoft, Sony, Valve, Blizzard or Discord; product names belong to their owners.
