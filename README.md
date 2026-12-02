# ED Toolbox 2

**An all-in-one companion app for Elite Dangerous (Horizons & Odyssey).**
It covers engineering, outfitting, exploration, colonisation, Powerplay, carriers, your squadron and HUD colours, all in one dark, modern window that updates live from your journals while you play.

ED Toolbox 2 is a full rewrite of my EDEngineer mod, built with Avalonia and .NET 8.

![System planner](docs/screenshots/colonisation.png)

---

## Highlights

- **Live from your journals**: credits, fuel, cargo, materials, location and legal state update while you play, using your real counts.
- **Engineering**:
  - Materials grouped by type and grade, and blueprints you can group six ways.
  - A shopping list.
  - Every engineer with unlock steps, the blueprints they offer, materials per grade and experimental effects.
- **Outfitting**:
  - A drag-and-drop ship builder with slot rules, and stock vs engineered values.
  - Templates for every ship (best modules, exploration, hauling, passengers, four mining types, PvE and PvP), stock or fully engineered, and their engineering straight onto the shopping list.
  - Live power, DPS and shield numbers.
  - Stored modules, and a suits & weapons planner.
- **Exploration**:
  - System values and signals, and a route survey that highlights valuable bodies and exobiology.
  - Nearby search, Places, Guardian sites, and Codex finds with who was first.
- **Colonisation**:
  - A system planner with tier points and facility effects.
  - Haul lists you can share with your squadron.
  - Frontier account (CAPI) login.
- **Galaxy map**: your route, visited systems and points of interest, plus a **Powerplay layer** showing who controls which systems, **Thargoid war and Titan layers**, and a **3D system map** (orrery) for any system.
- **Powerplay**: your rank, merits, next rank, perks, module unlocks and the full rank list.
- **Carrier & squadron**:
  - Fleet and squadron carrier status.
  - A hangar with every ship's build.
  - Squadron members, and who is docked where.
- **HUD colours**:
  - An EDHM theme editor that imports and exports EDHM-UI themes, with backups.
  - The game's own HUD colour matrix editor.
- **Missions & community goals**: expiry warnings, massacre stacks, cargo progress, CG contribution and tier.
- **In-game overlays**:
  - **Target**, **Contacts**, **Exploration**, **Surface** and **Mining**.
  - You choose what each shows: themes, layouts, Match HUD colours.
  - They fade when you look at a cockpit panel.
- **Mining**: a tracker, with its own overlay.

See **[FEATURES.md](FEATURES.md)** for the full list and **[CHANGELOG.md](CHANGELOG.md)** for what's new.

---

## Download & install

1. Download the latest `ED-Toolbox-2.x.x.zip` from **[Releases](../../releases)**.
2. Unzip it anywhere, for example `C:\Games\ED Toolbox`.
3. Run **`EDToolbox.exe`**.

That's it. There is no installer, and you don't need to install .NET (it's included).

**Requirements:** Windows 10 or 11, 64-bit.

On first start, ED Toolbox finds your journal folder automatically:
`%USERPROFILE%\Saved Games\Frontier Developments\Elite Dangerous`

If yours is somewhere else, change it in **Settings (⋯ → Settings)**.

### Updating
Unzip the new version over the old one, or into a new folder. Your settings, builds, haul lists, themes and backups are kept in `%APPDATA%`, so they stay where they are.

---

## Optional setup

| Feature | What to do |
|---|---|
| **Frontier account (colonisation, fleet)** | Colonisation → Frontier → *Log in*. This uses Frontier's official login in your browser. |
| **Squadron sharing** | Squadron → pick a folder you share with your squadron (OneDrive, Google Drive, Dropbox, a network share…). |
| **HUD colours** | Install EDHM (easiest with [EDHM-UI](https://bluemystical.github.io/edhm-api/)), then open Commander → HUD colours. ED Toolbox finds your game folder. Press **F11** in game after applying a theme. |
| **Overlays** | Commander → Overlays: turn on Target, Contacts, Exploration, Surface or Mining. Run the game in **Borderless** mode. Use **Move**, drag the overlay, then **Lock**. If an overlay hides behind the game, run ED Toolbox as administrator, or turn off Windows 11 *"Optimizations for windowed games"* for Elite. |
| **Inara** | Waiting for Inara to approve the app's API access. |

---

## Data sources

- **Your journals and Status.json**: read locally, never uploaded.
- **[Spansh](https://spansh.co.uk)**: system, body, station and Powerplay data, and nearest services.
- **[EDSM](https://www.edsm.net)**: coordinates and discovery data.
- **[Raven Colonial](https://ravencolonial.com)**: colonisation data.
- **Frontier CAPI**: only after you log in.

Without internet, everything that comes from your journals still works. Online data simply doesn't show.

---

## Privacy

ED Toolbox only reads your game files locally. It doesn't send your journals anywhere. The only exceptions are the services you turn on yourself (Frontier login, Inara, a squadron shared folder). Your Frontier login token is stored encrypted for your Windows user.

---

## Building from source

You need the **.NET 8 SDK**.

```bash
git clone https://github.com/<your-user>/<repo>.git   # replace with your repo
cd <repo>

# run (debug)
dotnet run --project src/App

# release build (Windows PowerShell): one self-contained exe, zipped
.\build.ps1 2.2.40
```

### Project layout

```
src/
  Core/   engine: journal reader, engineering, outfitting, colonisation, Powerplay, EDHM, data clients
  App/    Avalonia UI: shell, pages, windows, overlay
```

---

## Feedback

Found a bug or have an idea? Open an **[issue](../../issues)**. Please include your ED Toolbox version (shown in Settings) and what you were doing.

---

## Credits

### Contributors and testers

Thanks to the commanders who helped build and test ED Toolbox:

- **CMDR Cro Punisher**
- **CMDR MateMistic**
- **CMDR Ra'cci**

### Data and projects

- **EDEngineer**: the original project this grew from.
- **EDHM** by psychicEgg and **EDHM-UI** by Blue Mystic: HUD mod and theme format (template data, GPL-3.0).
- **SrvSurvey**: colonisation cost data (GPL-3.0).
- **Raven Colonial** (njthomson/RavenColonialWeb): facility points, effects and the economy / slot model of the System planner (GPL-3.0).
- **Spansh, EDSM, Raven Colonial, Inara**: community data that makes this possible.
- Elite Dangerous © Frontier Developments plc. ED Toolbox is a fan project, not affiliated with or endorsed by Frontier Developments.

## License

See [LICENSE](LICENSE). The bundled EDHM-UI template and SrvSurvey data are GPL-3.0, so releases that include them must follow the GPL-3.0 terms.

---

*o7, Commander. Fly safe.*
