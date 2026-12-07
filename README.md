# Boao

A desktop god-game / social simulation set in the ancient Near East, from the Bronze Age to the rise of Islam.

You are a hidden god. People can't see you, only what you do, and they interpret it. From those interpretations come prophets, covenants, scriptures and schisms. Familiar stories echo through the simulation. They are never scripted.

- Design: [docs/DESIGN.md](docs/DESIGN.md)
- Status: **M0 (skeleton)**: deterministic tick loop, event Ledger, hand-authored starter map, placeholder climate, and the Weather power.

![M0 screen](docs/img/m0.png)

## Layout

```
sim/Boao.Sim         simulation core: pure C#, no Godot dependency
sim/Boao.Sim.Tests   xUnit tests (determinism, replay, map validation, climate)
sim/Boao.Sim.Cli     headless runner: simulate centuries in milliseconds
game/                Godot 4.7 (.NET) project: rendering, UI, input
data/                game data (map, later archetypes, names, grammars), embedded into Boao.Sim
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

The runner prints speed, event counts by kind and true cause, and a Ledger hash. The same seed and inputs always give the same hash.

## Game

Open `game/project.godot` in the Godot .NET editor and press Play. Or, from the command line:

```bash
godot --path game
```

Click a region, then use **Send rain** or **Withhold rain**. The Ledger on the right shows what truly happened. Divine acts are marked with ✦ and in gold, and a drought you caused is recorded with its real cause.

Smoke test: run for a few seconds, cast one drought, save a screenshot and quit:

```bash
godot --path game -- --screenshot=out.png
```

## Principles

- **The sim never depends on Godot.** The game reads immutable snapshots and submits commands. The sim runs on its own thread.
- **Deterministic.** Seeded per-system RNG streams. A run is fully defined by its seed plus its input log, which `ScheduleReplay` reproduces exactly. Determinism is currently guaranteed on the same platform and runtime. Bit-identical results across OS/CPU (for shared replays) will need a deterministic math library for `Log` and `Cos`, which is tracked for later.
- **Every change is an event.** Everything notable is published to the Ledger with its true cause. Later systems (interpretation, Chronicle, archetype detection) consume that stream.
