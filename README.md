# Boao

A desktop god-game / social simulation set in the ancient Near East, from the Bronze Age to the rise of Islam.

You are a hidden god. People can't see you, only what you do, and they interpret it. From those interpretations come prophets, covenants, scriptures and schisms. Familiar stories echo through the simulation. They are never scripted.

- Design: [docs/DESIGN.md](docs/DESIGN.md)
- Status: **M1 (living world)**: a real-geography map of 31 regions with about 80 starting settlements in 8 cultures; an abstract farming and herding economy with famine, migration, new foundings and abandonment; named people who marry, have children, die and succeed to rule by their culture's customs; houses that rise and die out. No religion yet: that is M2.

![The world map](docs/img/map.png)

![Zoomed to the Levant: your drought over the Hill Country, famine rings on its villages, and the town of Kesalon in the inspector](docs/img/map-levant.png)

![A house and its line, in the inspector](docs/img/house.png)

## Layout

```
sim/Boao.Sim         simulation core: pure C#, no Godot dependency
sim/Boao.Sim.Tests   xUnit tests (determinism, replay, map, climate, population, families)
sim/Boao.Sim.Cli     headless runner: simulate centuries in milliseconds
game/                Godot 4.7 (.NET) project: rendering, UI, input
data/                game data (map, settlements, cultures and name banks), embedded into Boao.Sim
tools/mapgen/        map generator: real geography in, map assets out
docs/                design documents
```

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Godot 4.7.x, .NET edition](https://godotengine.org/download) (only for the game, not for the sim)

## Simulation core

Run the tests:

```bash
dotnet test
```

Run a full history (2000 BCE to 700 CE) headless, withholding rain from the Hill Country for 8 seasons in year 10, and write the Ledger to a file:

```bash
dotnet run --project sim/Boao.Sim.Cli -c Release -- --seed 7 --full --weather hill_country:dry:8@10 --ledger ledger.txt
```

The runner prints speed, event counts by kind and true cause, events per year by significance, and a Ledger hash. The same seed and inputs always give the same hash. Add `--report-every 100` to print settlements, population, named people, houses and famines every 100 years. A full run takes about 12 seconds.

## Game

Open `game/project.godot` in the Godot .NET editor and press Play. Or, from the command line:

```bash
godot --path game
```

Scroll to zoom, drag to pan. Circles are farming settlements (a dot inside marks a city); tents are herders' camps. Smaller places and names appear as you zoom in, and a pulsing red ring marks famine. Click a settlement or a region to open it in the inspector. Every name there is a link: follow a town to its ruler, the ruler to their parents, children and house, and the house to its family tree. **Back** retraces your steps.

**Send rain** and **Withhold rain** act on the region of whatever you are inspecting. **Terrain** and **Moisture** switch the map lens, and red hatching marks a drought.

The Ledger below the inspector shows what truly happened, and each line links to its subject. Divine acts are marked with ✦ and in gold, turning points (successions in towns and cities) are bold, and routine family life is hidden unless you switch on **Family life**.

Smoke test: run for a few seconds, cast one drought, save a screenshot and quit:

```bash
godot --path game -- --screenshot=out.png --focus=hill_country:3
```

`--focus` also opens the region's largest settlement in the inspector; add `--inspect=ruler` or `--inspect=house` to open its ruler or the ruler's house instead.

## Map

The map is generated from real geography by `tools/mapgen/build_map.py`:

- **Inputs:** `tools/mapgen/regions_src.json` (hand-authored names, climate and anchor points per region), Natural Earth coastlines, rivers and lakes, and ETOPO1 elevation. Modern reservoirs and canals are left out.
- **Regions:** each land pixel goes to the region it is cheapest to *travel* to from that region's anchors, so ridges and deserts become borders.
- **Outputs:** `data/map/regions.json` (for the sim: neighbours, label positions, areas), plus `game/assets/map/terrain.jpg` (the painted relief) and `regions.png` (the region ID raster the game uses for borders, picking and overlays).

To change the map, edit `regions_src.json` and regenerate. It needs Python 3.10+, numpy, pillow, scipy and scikit-image. Downloads are cached in `tools/mapgen/.cache`.

```bash
python3 tools/mapgen/build_map.py --preview preview.png
```

## Credits

- Coastlines, rivers and lakes: [Natural Earth](https://www.naturalearthdata.com/) (public domain).
- Elevation: ETOPO1, NOAA National Centers for Environmental Information (Amante & Eakins 2009), via NOAA CoastWatch ERDDAP (public domain).
- Map lettering: [Cinzel](https://github.com/NDISCOVER/Cinzel) by Natanael Gama, SIL Open Font License 1.1 (`game/assets/fonts/Cinzel-OFL.txt`).

## Principles

- **The sim never depends on Godot.** The game reads immutable snapshots and submits commands. The sim runs on its own thread.
- **Deterministic.** Seeded per-system RNG streams. A run is fully defined by its seed plus its input log, which `ScheduleReplay` reproduces exactly. Determinism is currently guaranteed on the same platform and runtime. Bit-identical results across OS/CPU (for shared replays) will need a deterministic math library for `Log` and `Cos`, which is tracked for later.
- **Every change is an event.** Everything notable is published to the Ledger with its true cause. Later systems (interpretation, Chronicle, archetype detection) consume that stream.
