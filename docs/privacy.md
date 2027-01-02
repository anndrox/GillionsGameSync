# Privacy

This page says what Gillions Game Sync reads, where it goes and how you stop it. It's about the public version of the plugin. The [Testing version](#the-testing-version) does a few more things.

- [In short](#in-short)
- [What it sends](#what-it-sends)
- [What Gillions can send to your game](#what-gillions-can-send-to-your-game)
- [What stays on your PC](#what-stays-on-your-pc)
- [The Testing version](#the-testing-version)
- [Switch something off, or stop everything](#switch-something-off-or-stop-everything)
- [Before you share a file or a picture](#before-you-share-a-file-or-a-picture)

## In short

- Nothing about your character is sent before you connect the plugin to your Gillions account.
- The plugin only sends to Gillions, over a secure connection (HTTPS). Gillions passes Party Finder listings on to [xivpf.com](https://xivpf.com), but only if you turn that on.
- What touches other players' data is off until you turn it on.
- It never asks for your Square Enix password, and it doesn't send what players write in chat.
- You choose what to share on your **Game Sync** page on [gillions.app](https://gillions.app).

## What it sends

"At the start" means right after you connect for the first time.

### Your character

| What | At the start | Switch it off |
| --- | --- | --- |
| Items, gear, glamour plates, glamour dresser, currencies and gil changes | On | Disconnect |
| Retainers: names, jobs, levels, gear, gil, items, listings, sales and ventures | On | Disconnect |
| Jobs, quests, achievements, collections, reputation, Grand Company missions and other progress | On | Disconnect |
| Hunt bills, kill counts and your planned hunt route, with whether **Skip FATE targets** is on | On | Its own switch |
| Your company's submarines: names, parts, ranks, experience, routes, sectors and return times. Read from the workshop windows | On | Its own switch |
| Your world, zone and place on the map, and the teleport list you open, with its prices, to plan your hunt route | Off | Its own switch |
| How your character looks: face, body, gear and dyes | Off | Its own switch |

**Skip FATE targets** is a setting in the plugin, off until you turn it on. Gillions gets it so your hunts page there can leave out the same targets.

Your place on the map is rounded, and the plugin keeps only the latest one, for 45 seconds. Gillions doesn't store it.

Only you can see your character's look on Gillions, and only the latest one is kept. Turning the switch off removes it.

### What you see in the game

| What | At the start | What others see |
| --- | --- | --- |
| Market board listings and sales you look at: item, price, quantity, quality, world, the retainer's city and the time of a sale. No player or retainer names | On | Market prices, without names |
| What you get from desynthesis | On | Totals on item pages, once there are enough results. Never who got what |
| FATEs near you: which one, where, its progress and its time | Off | Totals, never who saw them |
| Party Finder listings you see, including other players' names, worlds, descriptions and part of their character ID | Off | Gillions passes them on to [xivpf.com](https://xivpf.com), where everyone can read them |

Each of these has its own switch.

**Collections:** your collections also count in the "Owned by" figures on the site. Those show no names. You can turn that off in your Game Sync settings on the site.

### The check-in

While you're connected and logged in, the plugin checks in with Gillions about every 15 seconds, a little more often while you use the Hunts page on the site. It sends:

- your character's name, world and character ID
- the version of the plugin and of the game
- which switches are on in the plugin

Without this, Gillions couldn't tell which character is playing or what you allowed.

After a sync, the plugin also tells Gillions which parts were sent, which were skipped and why.

Like every website you visit, Gillions also gets your internet address when the plugin connects.

## What Gillions can send to your game

Nothing here plays for you. It puts a link in your chat, opens your map or shows an alert.

| What | At the start |
| --- | --- |
| Item links you ask for on the site | On |
| Flags on your map for places you choose on the site | On |
| Party Finder links you ask for on the site | Off |
| An alert when a FATE you watch on the site is up | On |
| Your map opens with a flag for the next hunt target. While this is on, the plugin also tells Gillions when that target isn't up yet, so the route can skip it | Off |

For this, the plugin asks Gillions every few seconds whether there's something for you, and says when a link or flag has arrived. For FATE alerts it asks about every 30 seconds.

## What stays on your PC

The plugin keeps these on your PC, in its settings and in a few small files next to them:

- your settings
- the key for your connection to Gillions. Windows encrypts it, so it only works with your Windows account
- the name, world and character ID of each character you've synced
- the last details of your retainers, so Gillions still gets them after you leave the summoning bell
- hunt and submarine history
- today's Grand Company missions you've seen
- the last contents of your saddlebags, so they don't disappear from Gillions while the game hasn't loaded them
- records that haven't been sent yet
- fingerprints and the time of what it last sent, never its contents
- a log of when it synced and what went wrong, at most about 2 MB. It holds no names, and the plugin never sends it by itself

To record gil changes and hunt kills, the plugin reads the game's own messages, such as system messages and retainer sales. It takes the facts from them, like an amount or an item. It doesn't keep or send the text. If you turn on **Use Sonar's chat messages**, it also reads Sonar's hunt and FATE reports in your chat, to see whether a hunt target or a FATE you watch is up. It doesn't send those messages either.

It also writes short status lines to Dalamud's own log. They hold no names.

## The Testing version

The Testing version is for people who help try out new things. It does everything above, and also:

- sends where each item sits in your bags, your saddlebags and the retainer bag you have open
- sends fingerprints of the code it reads the game with, so Gillions can tell when that code has changed
- keeps the portrait lists Gillions last accepted on your PC, so a list the game hasn't fully loaded doesn't take portraits away from you
- can show and keep your daily and weekly progress on your PC, if you turn that on. It's never sent
- has a button that opens the game's own Achievements window. It does that only when you click it
- notes in its logs how full your housing storage is and some of the items in it, never the address. The logs stay on your PC
- has **Copy PRIVATE** buttons that copy your hunt bills, your submarines with their names, the FATEs you saw or your daily progress. Only share those with someone you trust

## Switch something off, or stop everything

- **One thing:** open your **Game Sync** page on [gillions.app](https://gillions.app), turn it off and press **Save**. In the game, `/gillionssync`, **Status**, **Sharing** shows what's on. In the game, under **Settings**, you switch map flags, FATE alerts and Sonar's chat messages.
- **Everything:** in the game, type `/gillionssync`, open **Status**, then **Connection**, and press **Disconnect Game Sync**. You can also press **Disconnect** next to your device on the site.
- **What's already on Gillions stays there** after that. What's saved on your PC stays too. **Disconnect Game Sync** in the game also deletes the key for your connection.
- **Delete it from Gillions:** you can ask Gillions to delete your account at any time. [About Gillions](https://gillions.app/help/about#privacy) says what is kept after that, and for how long.

## Before you share a file or a picture

- **Never share the plugin's settings file.** It holds your history and names, like those of your characters, retainers and submarines.
- **Never share a pairing code.** It connects a game to your account.
- **Copy support summary** (under **Support**) has versions, states and the times of your last syncs, but no character name.
- **Export sync log** (also under **Support**) saves a file on your desktop. It has no names, but it does show when you played, your hunt targets and kills, the teleport prices you saw, your Grand Company missions, when FATEs or your location were sent (never which FATE or where), and in the Testing version when you teleported or bought something on the market board (never where, what or for how much). It stays on your PC until you send it to someone yourself.
- Issues on GitHub are public. For a security problem, use the [security policy](../SECURITY.md) instead.

You can check all of this yourself: the [source code](https://github.com/anndrox/GillionsGameSync) is public. Developers find the older, detailed notes in the [privacy history](privacy-history.md).
