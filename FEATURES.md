# ED Toolbox 2 — Features

A companion app for **Elite Dangerous** (Horizons & Odyssey), the successor to the EDEngineer mod. Built with Avalonia / .NET 8, with a dark, modern UI. It reads your journals live, so everything updates while you play.

## Overview
- A dashboard you can customise: drag tiles, resize them, add and remove them
- Credits, earnings, jumps and unsold data stat tiles, with sparklines and week-on-week change
- Live status from Status.json: credits, fuel, cargo, legal state and destination
- **This system tile:**
  - Bodies, values and signals
  - Government, allegiance, security and faction state
  - Your reputation and Powerplay
  - Your bounties, fines and vouchers to cash in
  - Material traders, tech brokers and the nearest Interstellar Factors
  - Click any of it for a detailed window
- Activity chart, commander card, materials, route, exobiology, Codex, carrier, market and mining tiles
- A loading screen with progress while your journals are read

## Engineering
- **Materials:**
  - Raw, manufactured, encoded and suit & weapon materials, with real journal counts
  - Default grouping by type and grade, and other groupings
- **Blueprints:**
  - Group by type, engineer, unlocked, requirements, have/need materials, or grade
  - A shopping list, with "Shopping list +" on every blueprint; click a blueprint for its have / need, and a material for where to find it
- **Engineers:**
  - Unlock steps with guides, reputation, who introduces whom, and an unlock tree
  - Pin a blueprint up to any grade (G1–G5) plus an experimental effect, and see the total materials with have/missing on hover
  - **Engineer window:**
    - Every module they offer
    - Each blueprint's effects and a short explanation
    - Materials per grade with what you have
    - All experimental effects, with their effects and costs

## Outfitting
- **Module prices everywhere**; engineered values and in-game size badges on every slot
- **Ship builder:**
  - Module tiles you drag into slots; size, slot type and shield-mass limits are enforced
  - Word search
  - Hover for stock vs engineered values (by grade and experimental)
  - Live changes to power, DPS, shields, jump range and more
- **My ships:**
  - All your ships with location and how many modules are engineered
  - Click a ship: every module per slot with blueprint, grade, engineer, experimental effect and stat changes
  - Module values (armour, power production, shields, DPS, mass, power draw…) with engineering applied
  - Filters: search, module type, slot, size, grade, experimental; one ship or all ships
  - Open the build in the planner
- **Stored modules:**
  - Where every module is stored (copyable location) and transfer info
  - Engineering and experimental effects
  - Filters and groupings
- **Suits & weapons planner:** imports your loadouts from the journal

## Exploration
- **This system:** bodies, values, signals, first discoveries and mapping
- **Route survey:**
  - Highlights systems with valuable bodies, exobiology, or both
  - Shows which bodies they are
  - FSS % from Spansh and your own scan %
  - Who discovered each system (EDSM), and a "Bookmarked" filter
- **Bookmarks:** mark a system, or one body in it, with a reason (exobiology, first footfall, valuable, undiscovered…) and a note on why you want to come back
  - Add them from This system, Route survey, any system's layout, the Galaxy map or the 3D system map
  - Gold flags on the Galaxy map ("Bookmarks" layer), marked bodies in the 3D system map ("Bookmarked" filter)
  - Exploration → Bookmarks lists them with your notes, search, reason filter and distance; saved in ED Toolbox only (the game has no API for galaxy map bookmarks)
- **Discovery info:** first discovered by (commander and date, from EDSM) on the Galaxy map, in layouts and Bookmarks; for the system you're in, which bodies were never discovered, mapped or walked on (journal)
- **Nearby:** systems around you with filters (bio, valuables, traders, brokers, Interstellar Factors, Powerplay…)
- **Places, Guardian sites and landmarks**
- **Road to Riches:** Spansh plans a route through nearby systems with terraformables, water, ammonia and earth-like worlds
  - Settings: jump range (from your ship), radius, max systems, min body value, max distance to arrival, mapping value, loop, avoid Thargoids
  - Next stop with its bodies; copy the next system (or auto-copy when a system is done)
  - Progress follows your FSS / DSS scans in the journal and is kept between runs
- **System detail windows:** geo and bio signals with values, valuable bodies, ring hotspots, stars, and stations with their services

## Surface
- Exobiology predictions with values and the first-footfall bonus
- SRV and settlements
- Guardian sites

## Colonisation
- **System planner** (inspired by Raven Colonial): the system as a tree with drawn star, planet and facility icons, body features, facility slots, estimated port economies, build order with tier points, system effects, unlocks and the commodities you need
- **Haul lists** you can tick off, name and save, with "Shopping list +"
- **Shared haul lists:** squadron members edit the same list at once through a shared folder
- **Construction tracking**
- **Frontier account (CAPI) login** to use your game data

## Galaxy map
- Visited systems, your plotted route, places, Guardian sites, landmarks and search results
- Click a system for info, points of interest, Powerplay and stations
- **Powerplay layer:** who controls which systems, coloured per power, with a filter for one power or "my power"
- **3D galaxy map:** the galaxy in its own window to turn, move and zoom, with its own layer filters
- **Measure:** click two systems for the 3D distance in ly and about how many jumps it is (2D and 3D map)
- **Bubble edge** layer: 200 ly around Sol, and how far inside or outside you are
- Copy system names for the in-game galaxy map
- Titans layer (the eight Thargoid Titans) and Thargoid war layer (war states from your journals and Spansh)
- 3D system map in its own window: orrery with drawn planet and star textures, rings, stations, settlements, distances from the arrival star, filters and a location list
- **Friends:** friends' ships on the Galaxy map and in the 3D map, live between ED Toolbox users (encrypted group code, ntfy relay) or from EDSM; your own ship in the 3D map (docked, on the surface at your coordinates, or near a body)

## Codex
- Your Codex entries, with filters: all, logged by me, not logged yet, new
- Click a find for its location, distance, body, and who discovered or mapped it first
- Statistics

## Carrier
- Fleet carrier and squadron carrier: fuel, jumps, storage, cargo and trade orders
- **Hangar:** your ships, where they're docked, and their builds with engineering. Click a ship for its cargo, jump range, power, DPS and shields

## Squadron
- Members, ranks, carriers and ships, shared through a common folder
- Who is docked on the squadron carrier, and where everyone else is (copyable)

## Market & mining
- Market prices; buy and sell searches near you
- Mining tracker and an in-game overlay that stays on top in borderless mode
- **Hotspot finder** (Mining → Hotspot finder): ring hotspots by mineral (double hotspots in one ring, ring type, reserves, distance from arrival) and landable bodies with Rhino mining sites from Spansh plus your own scans, with the likely minerals per body (community odds by ground type) and filters for mineral, raw material share, body type and gravity, nearest first, with the best nearby sell price (Spansh)
- **Rhino deposit radar** on the Mining overlay: metres to a deposit you've mined or marked (Ctrl+Alt+M), and the way back to your ship

## Powerplay
- **Your standing:** power, rank, merits and next rank, with merits to go and the reward
- **Perks:** your power's bonuses as tiles
- **Modules:** module unlocks with ranks and progress
- **Ranks:** every rank with its merits and reward, filterable
- **Systems:** the systems you've visited for each power

## In-game overlays
- **Target**:
  - **Ship**: pilot, bounty, legal status, shields, hull, subsystem.
  - **Station**: pads, services, traders, shipyard.
  - **Body**: value with bonuses, bio, gravity.
  - **Next system**: star, bodies, value.
- **Contacts**:
  - ships you targeted, that scanned or interdicted you, or spoke in local
  - stations, carriers, conflict zones, resource sites, signal sources with time left
- **Exploration**: bodies worth mapping or sampling (green to do / red done), system value now → up to, next jump.
- **Surface / exobiology** and **Mining**.
- **Pickup toast**: a few seconds' note when you collect materials, data, commodities or suit items, with what you now have; pick categories, grade, shopping list or names, duration and lines.
- **Collected this session**: what you picked up since loading the game next to what's in storage (also an Overview tile).
- **Customisable**: add, remove and reorder info blocks (fuel, route, cargo, missions, legal, Powerplay, faction, clock…), and hide single details.
- **Appearance**: 7 themes, 4 layouts, custom colours, **Match HUD colours** slider.
- **VR mode**: the overlays as panels in your headset through SteamVR (any headset, Elite in SteamVR mode), each with its own spot, distance and size, fixed in the cockpit or following your head.
- **Behaviour**: fade when looking at cockpit panels or maps, stick to the game window, stay on screen, Move/Lock, size and opacity.

## Commander
- **Profile:** ranks, reputation and Inara lookup
- **Missions:** active missions, massacre stacks, cargo progress, expiry warnings, history; **community goals** with contribution and tier
- **HUD colours (EDHM):**
  - Edit EDHM themes: colours, brightness and modes, 760 settings
  - Apply them to the game, then press F11
  - Import EDHM-UI themes (zip, ThemeSettings.json or the older ini themes) and export zips that EDHM-UI can import
  - Automatic backups of your current HUD, with restore
  - The game's own HUD colour matrix editor, with a preview (no mod needed)
  - Live preview of the cockpit in your theme, and change tracking with undo
- **Controls:** back up, restore, import and export your key bindings

## General
- Dark and light themes, UI scaling, and pop-out windows for any page
- Search everything from the header
- English UI, no popups; all counts come from your real journals
- Data from your journals, Spansh, EDSM, Raven Colonial and Frontier CAPI; Inara support is waiting for API approval

## Credits
EDHM by psychicEgg and EDHM-UI by Blue Mystic (theme template, GPL-3.0). Colonisation costs data from SrvSurvey (GPL-3.0). Thanks to the Spansh, EDSM, Raven Colonial and Inara projects.
