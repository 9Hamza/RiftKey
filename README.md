# RiftKey

A lightweight Windows app for switching between your League of Legends accounts, with live game info and champion select pick suggestions.

![RiftKey with sample accounts](docs/screenshot.png)

## What it does

**One click account switching.** Save your accounts, press Sign in on one, and RiftKey closes League and the Riot Client, opens the Riot Client again and types your sign in. No more ending it from Task Manager.

**Folders and search.** Group accounts like mains and smurfs, and drag them around.

**Pick suggestions.** During champion select it suggests several champions for your role, based on your lane opponent first and then the rest of the enemy team.

**Live game.** See both teams with ranks, champion records and your lane matchup. No API key needed.

**Client restart.** One button for when League or the Riot Client freezes.

## Your data

* Accounts are saved only on your PC. RiftKey has no server.
* Passwords are encrypted with Windows DPAPI, so only your Windows user can read them.
* RiftKey types only while the Riot Client is the active window, and stops if it is not.
* While the Live game page is open, player names are sent to OP.GG to look up stats. Champion data and pictures come from Riot Data Dragon. Hidden names are never looked up.

Never share your `accounts.json` or `riftkey.log`. The log contains account names.

## Build it

You need Windows 10 or 11, the [.NET SDK](https://dotnet.microsoft.com/download) and the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), which most PCs already have.

```powershell
dotnet build src/RiftKey.csproj -c Release -o out/release
```

Then open `out/release/RiftKey.exe`. On first start it copies itself to `Documents\League of Legends`, where it also keeps your accounts.

Run the tests with:

```powershell
dotnet test tests
```

## Good to know

* The live game and pick features are new and have been tested with simulated games only.
* Stats come from [OP.GG](https://op.gg), whose terms allow personal, non commercial use.
* The local League client API that RiftKey reads is not officially supported by Riot and can change.

Built with C#, .NET Framework 4.8 and WebView2. The Inter font is included under the [SIL Open Font License](assets/fonts/Inter-OFL.txt).

RiftKey isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.
