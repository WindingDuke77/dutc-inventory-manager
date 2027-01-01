# DUTC Inventory Manager

All-in-one inventory manager script for **Space Engineers** programmable blocks.
Sorting, autocrafting, turret ammo, bottle refilling, refinery/ice/uranium
balancing and sprite-drawn LCDs — fully backward compatible with Isy's
Inventory Manager setups and safe alongside Nanobot Build & Repair.

**➡ Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3789969690)**

![Screens](media/screens.png)

## Features

- Item sorting into type containers: Ores / Ingots / Components / Tools / Ammo / Bottles / Food, plus optional Ice / Gravel (single-item modded boxes are respected)
- Even balancing of every item across same-type containers, or a fill order with Isy's tags: `Ores [P1]` fills first, the overflow goes to `Ores [P2]` and moves back up when there is room (`[PMax]` = first, `[PMin]` = last)
- Turret + fixed gun ammo loading (subgrids and docked ships included)
- Autocrafting driven by the Autocrafting LCD's Custom Data, with deep modded-blueprint discovery
- Disassembling: `SteelPlate=1000D` melts the excess above the wanted amount back down
- Assembler feeding (ingots pre-stocked for the queue), refinery feeding + ore balancing, ice + uranium balancing (ice-burning reactors like Helios and farm Irrigation Systems get ice first and are never drained)
- Special containers with Isy's syntax and modes (`100`, `100M`, `100L`, `All`, `Others=0`). `Ingot/Iron=All` plus `Others=0` makes a one-item stockpile whose fill % an Event Controller can watch
- Bottle refilling through tanks — including bottles already in storage
- Multi-instance election (base + docked ship each running the script pick one active manager; `priority=10` in a PB's Custom Data picks it yourself, highest wins)
- Build Planner safe: the script only ever cancels queue entries it created itself
- Sprite LCD UI with auto-scroll, pixel-based layout (vertical screens supported), UI_SCALE option, item lists that continue across several screens (DUTC-inv, DUTC-inv 2...)
- Big-base safe: chunked scanning + counting, cached conveyor path checks, budgeted + resumable blueprint sweeps, results persisted in Storage
- Storage blocks without conveyor ports (armories, lockers, freight racks) are skipped silently instead of raising warnings

## Repository layout

| Path | Purpose |
|---|---|
| `src/00_config.cs` | All user settings (keywords, toggles, thresholds) — kept commented in the build |
| `src/01_main.cs` | State, entry point, step machine, Storage persistence |
| `src/02_scan.cs` | Block scanning (chunked), counting, container auto-assignment |
| `src/03_sort.cs` | Item sorting, container balancing, special containers |
| `src/04_craft.cs` | Autocrafting, blueprint discovery, crafting screen |
| `src/05_machines.cs` | Refineries, ice, uranium, turrets, assembler feeding, cleanup |
| `src/06_screens.cs` | Sprite LCD rendering |
| `src/07_helpers.cs` | Shared helpers (transfer engine, caches, classification) |
| `build.ps1` | Merges the modules into `DutcInventory_paste.cs` (minified, local variables get short names, config kept readable) |
| `build.bat` | Double-click wrapper for `build.ps1` |
| `Description.bbcode.txt` | Master copy of the Steam Workshop description |
| `tests/inv.cs` | Self-checks (blueprint names, refineries, election, Special/autocrafting setup...). They run inside the LCD preview tool of [dutc-ui-kit](https://github.com/WindingDuke77/dutc-ui-kit), which needs the game's DLLs, so they run locally before a release, not in CI |

## Getting the script

**Easiest:** grab the ready-built `DutcInventory_paste.cs` from the
[latest Release](https://github.com/WindingDuke77/dutc-inventory-manager/releases/latest)
— CI builds and attaches it automatically for every version tag — or subscribe
on the Workshop.

## Building yourself

Run `build.bat` (or `powershell -ExecutionPolicy Bypass -File build.ps1 -Copy`).

Merges `src/*.cs` in filename order, minifies everything outside the config module,
checks the 100k character PB limit and brace balance, writes
`DutcInventory_paste.cs` (git-ignored) and, with `-Copy`, puts it on your clipboard —
paste that into the Programmable Block. Prefer not to build? The
[Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3789969690)
always carries the latest built script.

Scripts are C# 6 (the Programmable Block compiler): no local functions, no
pattern matching, no `?.` on game interfaces you don't control. Final compile
verification happens in game via **Check Code**.

## Contributing

Bug reports and patches are very welcome — this script has been shaped heavily
by community testing and diffs. Open an issue or PR here, or post in the
[Workshop discussions](https://steamcommunity.com/workshop/filedetails/discussions/3789969690)
where most of the debugging happens. Credit is given in changelogs.

Thanks to **aantono**, **Oxnard**, **VFox32** and **seversti** for fixes,
diagnosis and relentless testing.
