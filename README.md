# Gillions Game Sync

Gillions Game Sync is a plugin for FINAL FANTASY XIV on PC. It connects your character to [gillions.app](https://gillions.app), a free companion site, so the site can show your items, retainers, collections and progress. In the game, it helps you with your hunt bills and tells you when a FATE you're watching is up.

It reads what your game already shows you. It never plays for you: it doesn't move, target, teleport, buy or click anything.

- [Install](#install)
- [Connect it to gillions.app](#connect-it-to-gillionsapp)
- [What it sends, and how to switch it off](#what-it-sends-and-how-to-switch-it-off)
- [In the game](#in-the-game)
- [When something doesn't work](#when-something-doesnt-work)
- [Credits and licenses](#credits-and-licenses)
- [For developers](#for-developers)

<a name="stable"></a>

## Install

You need FINAL FANTASY XIV on PC, started with XIVLauncher and Dalamud. It doesn't work on console.

1. In the game, type `/xlsettings` and open **Experimental**.
2. Under **Custom Plugin Repositories**, paste this address, press **+** and save:

   ```text
   https://raw.githubusercontent.com/anndrox/GillionsGameSync/main/data/GillionsGameSync.json
   ```

3. Type `/xlplugins`, search for **Gillions Game Sync** and install it.

Updates come through the same list.

## Connect it to gillions.app

1. Make a free account on [gillions.app](https://gillions.app) and link the character you play. [Getting started](https://gillions.app/help/getting-started) shows how.
2. On the site, open your **Game Sync** page, go to **Add a device**, choose **Stable** and press **Create pairing code**. The code works once, for 15 minutes.
3. In the game, type `/gillionssync pair`, paste the code and press **Pair this device**.
4. Back on the site, choose what you want to share, and save.

Play the character you linked when you connect. Never share a pairing code with anyone.

## What it sends, and how to switch it off

Nothing about your character goes to Gillions before you connect. After that, this is what it sends:

| What | At the start | How to switch it off |
| --- | --- | --- |
| Your items, gear, glamour plates and glamour dresser, currencies and gil changes | On | Disconnect |
| Your retainers: names, items, listings, sales and ventures | On | Disconnect |
| Your jobs, quests, achievements, collections, reputation and other progress | On | Disconnect |
| Your hunt bills, kill counts and planned hunt route | On | Its own switch |
| Your company's submarines, from the workshop windows | On | Its own switch |
| Market board listings and sales you look at, without any names | On | Its own switch |
| What you get from desynthesis. Item pages only show totals from all players | On | Its own switch |
| Your world, your place on the map and teleport prices, to plan your hunt route | Off | Its own switch |
| FATEs near you, without saying who saw them | Off | Its own switch |
| Party Finder listings you see, including other players' listings. Gillions passes them on to [xivpf.com](https://xivpf.com) | Off | Its own switch |
| How your character looks: face, body, gear and dyes | Off | Its own switch |

**The switches are on your Game Sync page on gillions.app.** In the game, open `/gillionssync`, go to **Status** and look under **Sharing** to see what's on.

**To stop everything,** open `/gillionssync`, go to **Status**, open **Connection** and press **Disconnect Game Sync**. What Gillions already has stays there.

While you're connected and logged in, the plugin also checks in with Gillions about every 15 seconds. It sends your character's name, world and character ID, the plugin and game version, and which switches are on.

**It doesn't send:**

- your Square Enix password or any other password
- what players write in chat
- other files on your PC

To record your gil changes and hunt kills, it reads the game's own messages on your PC, such as system messages and retainer sales. It sends the facts from them, like an amount or an item, not the text.

Some things only update after you open them in the game, like a retainer's bag, your achievements or a hunt bill.

The details are in the [privacy notes](docs/privacy.md).

## In the game

Type `/gillionssync` to open the window, or `/gillionssync sync` to send your changes right away.

- **Hunts:** a list of your open bill targets, in the order of a suggested route. Click a target to mark it on your map. A small overlay can stay on screen while you hunt; turn it on with **Show overlay** on the Hunts page.
- **Hunt maps:** if you turn this on at gillions.app, your map opens with a flag for the next target. It's off at the start.
- **FATE alerts:** pick the FATEs you want to watch on gillions.app. When one is up, you get a chat line, a notification and a sound. You can turn the alert or just the sound off in **Settings**.
- **Links from the site:** press a button on gillions.app to get an item link in your chat or a flag on your map. Party Finder links work too, once you turn them on. All of these have a switch on your Game Sync page.
- **Sonar:** if you use Sonar, the plugin can use its chat messages about hunts and FATEs. It's off at the start.

Hunt updates, hunt maps and your location pause while you're in a duty.

## When something doesn't work

1. Open `/gillionssync` and look at **Status**. It says what's wrong and often has a button for it.
2. Just had a game patch? Some parts wait until the plugin is updated for it. Look for an update in `/xlplugins`.
3. Something is missing on the site? Open it once in the game, then press **Sync now**.
4. Hunt updates come late? [Check your PC's clock](https://gillions.app/help/pc-clock).
5. A character isn't recognized? Link it on gillions.app first.

There's more in [Something looks wrong or missing](https://gillions.app/help/support) and in the [Game Sync help](https://gillions.app/help/character-tools).

**Still stuck?** Ask on [Discord](https://discord.gg/H3yjyuXQuF), or [open an issue](https://github.com/anndrox/GillionsGameSync/issues) here. Say what you did, what you expected and what happened. In the plugin, **Support** has **Copy support summary**, which leaves out your character's name. Paste it in.

Issues are public. Leave out pairing codes, names and your plugin settings file. For a security problem, read the [security policy](SECURITY.md) instead.

## Credits and licenses

- The plugin is made by Gillions, under the [MIT license](LICENSE).
- Most hunt spawn points come from [FFXIV Teamcraft](https://github.com/ffxiv-teamcraft/ffxiv-teamcraft), under the MIT license. See the [third-party notices](https://github.com/anndrox/GillionsGameSync/blob/v1.0.31.25/THIRD-PARTY-NOTICES.txt).
- The other spawn points come from [Console Games Wiki](https://ffxiv.consolegameswiki.com) and its contributors, under the GNU Free Documentation License 1.3. See the [license and the list of pages](https://github.com/anndrox/GillionsGameSync/blob/v1.0.31.25/HUNT-POINTS-WIKI-LICENSE.txt).
- Party Finder data on the site is provided by [xivpf.com](https://xivpf.com).

Gillions is an independent fan project and is not affiliated with or endorsed by Square Enix. FINAL FANTASY XIV © SQUARE ENIX CO., LTD. All rights reserved.

## For developers

The [developer docs](docs/README.md) cover building, testing, compatibility and releases. The [changelog](docs/CHANGELOG.md) lists what changed in each version.

There is also a separate test version for invited testers. It has its own page: [Gillions Game Sync Testing](https://github.com/anndrox/GillionsGameSync-Testing#readme).

<!-- Legacy Testing feed (frozen, kept here for the existing manifest contract): https://github.com/anndrox/GillionsGameSync/releases/download/v0.0.64-testing/GillionsGameSyncTesting.json -->
