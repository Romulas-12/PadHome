# PadHome Privacy Policy

Last updated: 24 December 2026

PadHome runs on your PC. It has no server of its own, no account, no analytics and no ads. The developer does not receive any data about you.

## Discord extension

It is off until you turn it on, and you confirm the permission in the Discord window. PadHome never sees your password.

| Data | What for | Where it is kept |
|---|---|---|
| Your Discord user ID | to tell you apart from others in a channel | in memory only |
| Servers, channels, people in voice, who is speaking, voice settings | to show and control voice | in memory only |
| Notifications and the messages of the channel you open | to show them to you | in memory only, never saved |
| Access permission (OAuth2 token) | to stay connected | `%LOCALAPPDATA%\PadHome\extras`, encrypted by Windows for your user |
| Volume you chose for people, with their Discord user IDs; the last server you opened; your options | to restore them next time | `%LOCALAPPDATA%\PadHome\extras` |

This data is exchanged only between PadHome, the Discord app on your PC and Discord's sign-in address (`discord.com`). It is not sent to the developer or to anyone else, is not sold, and is not used for advertising or for training AI models.

**To delete it:** Disconnect in Settings → Extensions → Discord erases the permission from the PC. Remove PadHome in Discord, User Settings → Authorized Apps, to revoke it there. The chosen volumes and options are erased when you uninstall PadHome with "Erase the settings too", or delete the folder above.

## Everything else

- **Stores.** If you sign in to Steam or Battle.net, you do it on the store's own page. The sign-in and the list of your games stay on your PC, and Sign out erases both.
- **Network.** PadHome asks Steam for the public list of achievements and, when you are signed in, for your games and search results; downloads artwork from Steam and Blizzard; and asks GitHub for new versions. These services see your IP address, as with any website.
- **Shared PC.** The identifiers of games in your library are kept in `%ProgramData%\PadHome\libraries`, where other users of the same PC can read them.
- **Log.** A log with technical events is kept in `%LOCALAPPDATA%\PadHome` and is never sent anywhere.

## Changes and contact

A new version of this policy is published at the same address; its history is visible in the repository. Questions: https://github.com/Romulas-12/PadHome/issues.
