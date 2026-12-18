# RiftKey

A lightweight Windows app for switching between your League of Legends accounts, with ranks on every account, live game info, and pick suggestions, runes and builds in champion select.

![RiftKey with sample accounts](docs/screenshot.png)

## What it does

**One click account switching.** Save your accounts, press Sign in on one, and RiftKey closes League and the Riot Client, opens the Riot Client again and types your sign in. No more ending it from Task Manager.

**Ranks on every account.** Each card shows Solo/Duo and Flex with the rank emblem, tier, division and LP, plus games played and win rate. Refresh ranks asks the stats site to pull fresh numbers from Riot first, and the home page says when they were last updated. Ranks are looked up by Riot ID, which RiftKey learns the first time you sign in to an account.

**Folders and search.** Group accounts like mains and smurfs, and drag them around.

**Pick suggestions.** During champion select it suggests champions for your role. Counter pick looks at your lane opponent first and then both teams. Blind pick is for when you choose before your opponent: champions with few bad lanes that fit both teams so far. Both use stats from the rank of the account you are playing on, and the champions that account really plays rank higher.

![Champion select with runes and build](docs/champion-select.png)

**Runes and build.** Once you lock in you see the full rune page, summoner spells, starting items, core items in order, boots and skill order, all with icons. A matchup tip only shows when it is about that exact pair of champions.

**Live game.** See both teams with ranks, champion records and your lane matchup. No API key needed.

**Lives in the tray.** RiftKey stays open after signing in. The close button hides it to the tray next to the clock, and Quit in the tray menu is how you close it. It can start with Windows, hidden in the tray.

**Client restart.** One button, on the home page and in Settings, for when League or the Riot Client freezes.

## Where the numbers come from

| What | From |
| --- | --- |
| Ranks on account cards | u.gg, with OP.GG as a second source |
| Matchup win rates | u.gg, Lolalytics and OP.GG, averaged by how many games each one saw |
| Champion strength and blind picks | u.gg |
| Runes, spells, items and skill order | OP.GG for the exact matchup, else u.gg for the champion |
| Names and pictures | Riot Data Dragon and Community Dragon |

Answers are saved on your PC for up to a day, one request goes to a site at a time, and RiftKey says who it is to every site. If a site changes or does not answer, RiftKey carries on with the rest and shows the last numbers it saved. dpm.lol and the one trick sites turn away apps like this, and RiftKey does not try to get around that, so they are not used.

## Your data

* Accounts are saved only on your PC. RiftKey has no server.
* Passwords are encrypted with Windows DPAPI, so only your Windows user can read them. They are never sent to any website.
* RiftKey types only while the Riot Client is the active window, and stops if it is not.
* RiftKey only reads from the League client. It never picks, bans or acts for you.
* To show ranks, the Riot IDs of your own accounts are sent to u.gg and OP.GG. While the Live game page is open, the names of the players in your game are sent to OP.GG. Hidden names are never looked up.
* Saved ranks and site answers are kept in `%LOCALAPPDATA%\RiftKey`, apart from your accounts. Reset in Settings deletes them.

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

* The live game and pick features have been tested with simulated games against the real stats sites, not yet in a real match.
* The stats sites have no official API for this. RiftKey uses the same public data their own pages load, for personal, non commercial use. Any of them can change without notice.
* The local League client API that RiftKey reads is not officially supported by Riot and can change.

Built with C#, .NET Framework 4.8 and WebView2. The Inter font is included under the [SIL Open Font License](assets/fonts/Inter-OFL.txt).

RiftKey isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.
