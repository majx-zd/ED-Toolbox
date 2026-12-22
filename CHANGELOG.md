# Changelog

All notable changes to ED Toolbox 2. Newest first.

## Unreleased
- **Shopping list shows what each blueprint needs**: click a blueprint on the list to see its materials with have / need and how many are short; "Whole list" goes back to the total. Click any material for where to find it: how it's found, the nearest known places (click to show on the galaxy map, or copy the name) and your carrier's bartender.
- **"Shopping list +" is no longer covered**: the details popup on the Blueprints page now opens only from the blueprint's name, below it, so you can add one blueprint several times, or many different ones, without it getting in the way.
- **New: 3D galaxy map** (Galaxy map → "3D galaxy map ⧉"): the galaxy in its own window that you can turn, move and zoom, with your systems, route, bookmarks, friends and the other map layers. It has its own layer filters, separate from the 2D map. The star cloud is a drawn Milky Way, not real star positions.
- **New: Measure** ("📏 Measure" on the Galaxy map and in the 3D galaxy map): click two systems to see the real 3D distance in ly, the X / Y / Z difference, the flat distance and about how many jumps it is for your ship. Esc or right click clears it.
- **New: Bubble edge layer** on the Galaxy map (off by default): a circle 200 ly around Sol, the usual size given for the Bubble, and how far inside or outside it you are.
- **New: Hotspot finder** (Mining → Hotspot finder), nearest first:
  - **Ring hotspots** by mineral, with an optional second mineral, how many hotspots are in one ring, ring type, reserves and distance from arrival, plus the best nearby places to sell (Spansh).
  - **Surface mining**: landable bodies with Rhino mining sites, from Spansh and your own scans, with filters for mineral, raw material, body type and gravity. Elite doesn't record which minerals a site holds, so each body shows the likely ones for its ground type (odds from CMDR Grumlop's player survey).
- **New: Rhino deposit radar** on the Mining overlay, shown while you're in the SRV: the Rhino in the middle, the deposit as a cross-hair, how many metres ahead / behind and left / right it is, and the way back to your ship. Elite doesn't record where deposits are, so it guides you to spots you've already refined at (saved by themselves) or marked with Ctrl+Alt+M or "Mark deposit here" on the Mining page. If you customised the Mining overlay, add it under Overlays → Mining.
- **New: "On you (unsold)" on the Exploration overlay**: the value you are carrying and would lose if you died: unsold exobiology (analysed samples, with the ×5 first-footfall bonus where the body had no footfall) and unsold scan data (with the number of systems). Rebuilt from your journals at startup; resets when you sell or die. On by default; if you customised the Exploration overlay, add it under Overlays → Exploration.
- **Fixed: selling one species at Vista Genomics** cleared all your unsold exobiology; now only the species you sold are removed.
- **New: My ships** (Outfitting → My ships): all your ships in a list (where each one is, flying now / in transit, how many modules are engineered). Click one to see every installed module per slot (hardpoints, utility mounts, core and optional internals) with its values (armour, power production, shields, DPS, range, mass, power draw, resistances, jump range and more, with the engineering applied; the journal's own engineered values are used where it lists them) and its engineering: blueprint, grade and roll progress, the engineer, the experimental effect and each stat change (green better, red worse; hover for old → new values). Filter the modules by search text, module type, slot, size, grade and experimental, for one ship or "All ships" across your fleet. "Open in planner" loads the build into Ships, "Full stats" opens the ship window. Builds come from each ship's last Loadout in your journals, so a ship shows its modules once you've switched to it or flown it with Elite running.
- **Fixed: planner import** of a multi-cannon with Overcharged (the journal's "Weapon_Overcharged" wasn't recognised), and experimental effects on resistances (e.g. Layered Plating, Fast Charge) were applied 100× too strong in the planner's figures.
- **Engineer tiles show materials per grade with typical rolls**: the pinned blueprint's materials are now split per grade (per roll × rolls = total), followed by the total for G1 to your planned grade. Grades you are still levelling the engineer on count as "first time" and take more rolls (about 3 / 4 / 5 / 6 / 10 for G1–G5); grades the engineer is already past with you count as "leveled" (about 1 / 2 / 3 / 4 / 7). Rolls are random in game, so these are typical counts. The grade buttons and the engineer window (Modifications offered) use the same totals.
- **New: Bookmarks** (Exploration → Bookmarks): mark a system, or one body in it, to come back to, with a reason (Exobiology, First footfall, Valuable bodies, Undiscovered, Scenic, Revisit) and a note. "☆ Bookmark" in This system, Route survey, system layouts, the Galaxy map side panel and the 3D system map. Bookmarks show as gold flags on the Galaxy map (new "Bookmarks" layer) and bookmarked bodies get a gold ring and flag in the 3D system map (new "Bookmarked" filter). Clicking a bookmark shows your note. Saved in ED Toolbox only; Elite has no way for apps to add in-game bookmarks.
- **New: Discovery info**: the Galaxy map side panel, system layouts, Route survey and Bookmarks show who first discovered a system and its bodies (commander and date, from EDSM). For the system you're in, your journal shows how many bodies were undiscovered, never mapped or never walked on (first footfall). Frontier doesn't publish who first mapped or walked on a body, only whether someone did.
- **Overlays hide when you leave the game**: with "Only when Elite is in front" on (the default), overlays now hide when you alt-tab to ED Toolbox as well, not only to other apps; while you move an overlay they all stay up over ED Toolbox so you can place them. Overlays also hide whenever Elite isn't running. VR panels follow the game, not the desktop focus: they stay up while Elite runs.
- **New: VR mode for overlays** (Overlays → VR mode): every overlay you have switched on also floats as a panel in your headset, through SteamVR's overlay system (any headset, with Elite running through SteamVR; Oculus / Meta mode can't show them). Each overlay gets VR sliders for left/right, up/down, distance and size, and a "Follow my head" option; they move live. Panels fade on cockpit panels and maps like on the monitor. Optional: hide the monitor copies while in VR. ED Toolbox never starts SteamVR itself and lets go when SteamVR closes.
- **New: Pickup toast overlay** (Overlays → Pickup toast): when you collect a material, encoded data, a commodity (mining or scooped canisters) or a suit / weapon material, a small note shows for a few seconds with how many you got and how many you now have (G grade, have / max, FULL, shopping list need). Choose the categories, a minimum grade, only your shopping list or only certain names, how long it stays (2 to 30 s) and how many lines; "Test" shows a pretend pickup to place it.
- **New: Collected this session overlay**: everything you picked up since loading the game next to what you have in storage, with the same filters. Also a block you can add to any overlay.
- **New Overview tile: Collected this session** (Engineering group): totals per category and each item with its storage meter.
- **New: Road to Riches** (Exploration → Road to Riches): a Spansh route through nearby high-value bodies (terraformables, water, ammonia and earth-like worlds) with jump range, radius, max systems, min value, max distance to arrival, mapping, loop and avoid-Thargoids settings. Shows the next stop and its bodies, copies the next system (auto-copy when a system is done) and ticks bodies off from your scans and DSS mapping.
- **New: Friends on the maps** (Galaxy map → "👥 Friends"):
  - Friends' ships on the Galaxy map (Friends layer) and in the 3D system map, with "Their ship in 3D ⧉" to open their system and fly to them.
  - **Live with ED Toolbox friends**: everyone uses the same group code, and ED Toolbox shares your system, station, the body you're at and your spot on the surface as you play. Encrypted with the group code before it leaves your PC; passed on by a free ntfy relay (ntfy.sh, or your group's own server).
  - **EDSM**: add friends by commander name; their last EDSM position (system and station) is checked every 90 seconds. Their profile must be public, or they give you their EDSM API key.
  - Members of the Squadron shared folder show up too.
- **Your ship in the 3D system map**: docked at your station, at your spot on a planet's surface, or near the body you're at, updated live; "◎ My ship" flies to it. New "Ships" filter.

## 2.2.42
- **New: 3D system map** (Galaxy map → "System map ⧉", or "3D map ⧉" on any system): an orrery in its own window.
  - Stars, planets, moons, rings, stations, settlements and fleet carriers, each labelled with its distance from the arrival star.
  - Left drag moves the map, right drag rotates, the wheel zooms where the pointer is, right down to a body's surface (sharper textures close up); double click to fly to a body and its moons; run time forward to watch the orbits.
  - Planets and stars have their own drawn textures (gas giant bands, oceans and continents, ice, craters, star spots), lit by their star.
  - Orbits use the real orbital elements from Spansh or your journal (Scan / ScanBaryCentre), moved to the current time; distances are compressed so everything fits.
  - Filters: stars, planets, moons, stations, settlements, carriers; landable, bio, geo, rings, valuable, terraformable. A list of every location sorted by distance, and details of the selected one.
  - Opened for your own system, it follows your jumps.
  - Stations and carriers are small 3D models when you zoom in (Coriolis, Orbis, Ocellus, outpost, asteroid base, megaship, construction depot, fleet / squadron carrier), with their type, name and distance above them. Stations and carriers Spansh gives no distance for say "distance not known".
- **New: Titans layer** on the Galaxy map: the eight Thargoid Titans, where they arrived and when they were destroyed.
- **New: Thargoid war layer** on the Galaxy map: systems in Alert / Invasion / Controlled / Titan / Recovery, from your journals and from Spansh ("Load war states here").
- **Colonisation → System planner, rebuilt like Raven Colonial**:
  - The system as a real tree: stars, planets, moons, rings and belts joined by tree lines, with collapse / expand and "only bodies with facilities".
  - Drawn icons for every star class (incl. black holes, neutron stars, white dwarfs), planet type (gas giants, Earth-like, water, ammonia, icy, rocky, metal-rich…), rings, and each facility kind (Coriolis, Orbis, Ocellus, Dodec, asteroid base, outposts, installations, surface ports, settlements, hubs).
  - Body features as icons: landable, atmosphere, bio / geo signals, volcanism, rings, terraformable, tidally locked.
  - Facility slots per body (orbital / surface, used of available; surface estimated from the body, click to set the real number).
  - The economy a colony port on each body starts with, and an estimated economy for every port and settlement (body, strong and weak links, reserves) with a "why" breakdown.
  - Build order: move sites up and down, the first port is the free primary, running T2 / T3 points after each step, warnings for steps without enough points or a missing prerequisite (e.g. tourist settlements need a satellite).
  - Unlocks list (hubs, tourist / military / research installations, shipyards, Vista Genomics…).
  - **Cost to buy**: what the goods still to haul cost (total, after what you already carry, per commodity and per facility), at galactic average prices learnt from every market you open in game; hover a commodity for the cheapest price you have seen and where.
  - Raven Colonial import keeps the build order, primary port, slots and reserve level, and shows Raven Colonial's bodies when Spansh doesn't know the system.
- 🐞 Planner numbers: tier points, effects and economies for every facility now come from Raven Colonial's table (several settlements and installations had wrong points, and most had no effects). Extra starports now share one cost counter for T2 and T3, like the game.
- 🐞 README screenshot was missing.
- **Credits** in Settings: CMDR Cro Punisher, CMDR MateMistic and CMDR Ra'cci as contributors and testers.

## 2.2.40
- **New: Contacts overlay**: what's around you without opening the contacts panel.
  - **Ships**: ships you targeted (pilot, bounty, Wanted), who scanned, interdicted or attacked you, and who spoke in local chat.
  - **Signals in this system**: stations, carriers, conflict zones, resource sites, signal sources with time left and threat, installations.
  - Each group can be switched off.

## 2.2.39
- Overlay size slider keeps the overlay on screen: it grows away from the screen edge and is pulled back if it hangs over.

## 2.2.38
- 🐞 Two overlays in the same spot swapped places on top every second (flicker). Only other programs' windows now count as covering an overlay.
- 🐞 Overlays hanging over a screen edge are pulled back in.
- Each overlay gets its own default spot; overlays saved on top of each other are separated once.

## 2.2.37
- **Much faster start**: materials are read from your last login on, not the whole journal history.
- Overlays start after the journals are read and redraw at most ~4×/s.
- The start screen always updates and opens within 8 s of the journals being read (45 s maximum, was 2 minutes).
- Whole-history scans (visited systems, Codex, engineers, statistics) run after the first load.
- Startup timings are written to `startup-log.txt`.
- 🐞 Start screen hung at 0% for up to 2 minutes.

## 2.2.36
- Module prices everywhere in Outfitting: slot tiles, shop tiles, module panel, hover card, and stored modules (what you paid).

## 2.2.35
- 🐞 Target overlay followed the main ED Toolbox window (e.g. to a second monitor) even when locked.
- 🐞 Exploration overlay could end up off-screen.

## 2.2.34
- Overlays fade when you look at a cockpit panel, and on maps and menus (per overlay).
- Overlays stick to the game window (windowed mode, resolution changes).

## 2.2.33
- **Customisable overlays**: remove, reorder and add info blocks.
  - New blocks: location, fuel & jump, cargo, route, legal & bounties, credits, missions, Powerplay, system faction, clock.
  - Target overlay: switch each detail on or off.

## 2.2.32
- **Overlay appearance**:
  - 7 preset themes and 4 layouts (Panel, Card, Bracket, Minimal)
  - glass transparency
  - 8 custom colours
  - a **Match HUD colours** slider (from EDHM or the game's colour matrix)

## 2.2.31
- **New: Target overlay**: info about the ship, station, body or next system you lock.
- All overlays restyled like the game's side panels.
- New **Commander → Overlays** tab with live previews.

## 2.2.30
- **Exploration overlay**: body names (A 2, 3 d 1…) for bodies worth mapping and exobiology; green = to do, red = done.
- **Route survey**: body names with exobiology and DSS credits per system; possibly undiscovered systems are marked.
- **New payout formula**: first discovery ×2.6, first mapping, Odyssey and efficiency bonuses, ×5 first footfall.
- 🐞 Route survey didn't follow a re-plotted route.

## 2.2.29
- Module stats show stock → engineered values.
- 🐞 Hover cards were unreadable (light text on a light background).

## 2.2.28
- **New: Missions** (Commander → Missions):
  - active missions with expiry warnings, destination, and cargo and passenger progress
  - massacre stacks
  - history
- **New: Community goals**: contribution, top % band, tier, bonus.
- Missions and Community goals tiles on the Overview.

## 2.2.27
- HUD colours: live preview and change tracking (undo one, undo last, revert all).
- Outfitting: slot tiles show engineered values; size badges like in game (S/M/L/H, 0, MILITARY / LIMITED).
- 🐞 Armour slot showed no modules.

## 2.2.26
- 🐞 Powerplay didn't recognise "A. Lavigny-Duval".
- 🐞 Powerplay rank now comes from the game.

## 2.2.25
- **New: Powerplay tab**: rank, merits, next rank, perks, module unlocks, all ranks.
- Galaxy map **Powerplay layer** with power filter.
- **New: HUD colours (EDHM)**:
  - theme editor; apply to the game (then press F11)
  - import/export EDHM-UI themes
  - backups, and the game's colour matrix
- Controls moved under Commander.

## 2.2.24
- "This system" tile:
  - government, allegiance, security, faction state
  - your reputation, Powerplay
  - bounties, fines and vouchers
  - traders, brokers, nearest Interstellar Factors
- System details window.

## 2.2.23
- Engineer window: every module's blueprints, effects, materials per grade and experimental effects.

## 2.2.3 – 2.2.22: core features
- **Start and Overview**:
  - loading screen with progress
  - customisable Overview
  - live credits, fuel, cargo, legal state, destination
- **Engineering**:
  - materials grouped by type and grade
  - blueprints grouped six ways
  - engineer unlock guides and unlock tree
  - pinned blueprint plans G1–G5 + experimental
- **Outfitting**:
  - drag & drop ship builder with slot rules, stock vs engineered values and live stats
  - stored modules
  - suits & weapons planner
- **Exploration**:
  - system detail windows, exobiology values, points of interest
  - route survey highlights
  - Codex: who was first, logged filters
- **Colonisation**:
  - planner and haul lists, shared with your squadron
  - Frontier login
- **Squadron and carrier**:
  - Squadron tab
  - carrier hangar with ship builds
- 🐞 Credits shown wrong for some commanders.
- 🐞 Outfitting search showed every module.
- 🐞 Mining overlay went behind the game in borderless mode.

## 2.0
- Complete rewrite of the EDEngineer mod as a standalone app (Avalonia / .NET 8).
- Dark and light themes, UI scaling, pop-out windows, search everything; live journal reading.
