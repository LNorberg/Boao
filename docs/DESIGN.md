# Boao — Design Document

> Working title. A desktop god-game / social simulation set in the ancient Near East,
> from the Bronze Age to the rise of Islam (c. 2000 BCE – 700 CE).

Status: draft v0.1 · Engine: Godot 4 (C#) · Platform: desktop (Windows / macOS / Linux)

---

## 1. Vision

You are a god that no one can see.

You act through weather, plague, dreams and whispered words. Humans never see your intent,
only consequences. They interpret what you do through their culture, their fears and their
ambitions. Out of these interpretations come prophets, covenants, scriptures, schisms and empires.

The game is a **sandbox**. There is no win screen. Its payoff is watching history happen and
recognising it, in moments like *"this is a flood story"*, *"this is an exodus"*,
*"this prophet was rejected in his own city and refounded his faith elsewhere"*.
Those moments arise from the simulation. They are never scripted.

### 1.1 Design pillars

1. **Hidden causality.** The player's actions are ambiguous to the people in the world. All gameplay
   tension comes from the gap between what you did and what they believe you did.
2. **Echoes, not reenactments.** Canonical stories (Hebrew Bible, New Testament, Qur'an, and the
   wider Mesopotamian, Canaanite, Egyptian and Persian traditions) appear as *archetypal
   patterns*. Named historical or scriptural figures are never playable or simulated.
3. **Religion as a living system.** Faiths are data structures that mutate, spread, blend, split
   and die, shaped by economics, politics and geography as much as by revelation.
4. **The record diverges from the truth.** The game keeps two histories: what actually happened,
   and what people remember and write down. Showing both is a core feature.
5. **Deep time.** One playthrough covers about 2,700 years. Simulation must run fast and stay
   stable over long horizons.

### 1.2 Non-goals

- No combat micro, no unit control, no city building by the player.
- No historical accuracy guarantees. The setting is *inspired by* the Near East, and the world
  is generated or semi-generated.
- No depiction of specific prophets or holy figures from living religions.

---

## 2. The player: the Hidden God

### 2.1 Identity

The player is a divine force with no name. Humans name you. Different peoples may attribute
your acts to different deities. One tribe credits the storm-god, another the moon-god, a third a
nameless "God of our fathers". Whether you are ever recognised as *one* god, and as *which* god,
is an emergent outcome.

There are other unseen forces in the world:

- **Nature.** Random climate and disaster events that the player did not cause but humans still interpret.
- **Rival powers (optional, later).** AI "gods" with their own agendas, indistinguishable from you
  to the people of the world. This enables an emergent arc from henotheism through monolatry to monotheism.

### 2.2 Divine powers

Powers cost **Presence**. Large acts are expensive, so the player must rely on people more than
on miracles.

**Presence is regional** (decided). Each map region has its own Presence pool:

- **Accrual:** a region gains Presence from devotion (prayer, sacrifice, pilgrimage) aimed at
  any deity that people there credit with one of *your* acts. Devotion to gods whose
  reputation rests only on natural events or human invention gives you nothing. Presence is
  not tied to a particular named god: it is attention that, unknowingly, reaches you.
- **Spending:** a power targeted at a region draws from that region's pool. Region-wide powers
  draw from every region they touch.
- **Diffusion:** a small share of each pool seeps to neighbouring regions along routes, and it
  travels with migrants, traders and exiles. A diaspora carries your Presence into new lands.
- **Baseline:** every region has a small floor that refills slowly, so cheap powers like
  Dream and Sign work even where no one knows you. That is how a faith gets started somewhere new.
- **Readability:** the Presence map lens shows pools as a heat map, and each power's targeting
  preview shows its cost against the local pool.

This makes geography theological. You are strong where you are remembered, and a people's
conquest, exile or conversion moves where you can act.

| Power | Scope | Example effect | Notes |
|---|---|---|---|
| **Dream** | One person | Places an image or message in a sleeper's mind | Cheap. Interpreted through the dreamer's traits and culture. |
| **Voice** | One person | Direct revelation, awake | Expensive. Creates a candidate prophet. Message fidelity depends on the person. |
| **Sign** | Local | Strange light, a burning bush, a bird omen, an eclipse "on cue" | Ambiguous by design. Witnesses argue about it. |
| **Weather** | Region | Rain, drought, storm, hail | Slow, broad, economically decisive. |
| **Fertility** | Household / herd / field | Barren to fruitful, or the reverse | Subtle. Drives genealogy stories. |
| **Pestilence** | Settlement | Plague, locusts, blight | Heavy. Strongly read as punishment. |
| **Catastrophe** | Region | Flood, earthquake, fire from the sky | Rare and very expensive. Seeds destruction narratives. |
| **Deliverance** | Event | Tips a battle, opens a path, an enemy army's sickness | Only modifies odds. Never guarantees outcomes. |
| **Silence** | Any | Deliberately withhold all action from a people | Free. Long silences have consequences too ("God has hidden his face"). |

**Rule: no power directly edits belief.** Powers change the world: bodies, weather, fields,
dreams. Belief changes only through the human **Interpretation System** (§5).

### 2.3 Player knowledge

- The player sees the **true world state**: real events, real causes and real intentions of named people.
- Toggle a **"Through Their Eyes"** lens to see the world as one faction believes it to be:
  their map of sacred places, their account of the past, their god(s).
- The **Chronicle** (§7) shows recorded history. The **Ledger** shows true history.

---

## 3. World

### 3.1 Map

- A stylised Near East: a great river valley (Egypt analogue), the Levant corridor, the
  Fertile Crescent with twin rivers (Mesopotamia analogue), the Arabian interior with oases and
  trade routes, Anatolian and Iranian highlands at the edges, and the sea to the west.
- **Hex or irregular-region map.** Recommendation: **irregular regions** (about 300–600 provinces)
  on a painted map, like grand-strategy games. Regions are better than hexes for routes and borders.
- Each region holds: terrain, water (river / rain / spring / oasis), soil fertility, climate
  variance, carrying capacity, settlements, routes and sacred sites.
- **Generation (decided):** a **hand-authored** base map and Bronze Age starting state, stored
  as data in `/data/map`. Seeds vary only climate, demographic noise and individual people,
  never geography. Procedural maps remain a possible late extra, not a design target.
- **Implementation:** real geography (Natural Earth coastlines and rivers, ETOPO1 relief) with
  hand-authored regions. `tools/mapgen/regions_src.json` names each region and gives its climate
  and anchor points. The generator assigns land by travel cost from the anchors, so mountains form
  borders, and bakes a painted relief map and a region ID raster. The game draws borders, selection
  and data lenses with a shader over the ID raster. 31 regions in v1, from the Cataracts to the Far
  Highlands and from Cilicia to the Southern Highlands.
- **Known simplifications:** modern coastlines (the ancient Persian Gulf reached further
  north-west, and the Delta coast has moved). These could be hand-corrected in the generator later.

### 3.2 Time

- **Tick = one season** (4 per year). About 10,800 ticks per full run.
- Named-person simulation runs per tick. Large aggregate systems (climate, demographics,
  belief drift) can run yearly.
- Speed controls: pause, 1×, 5×, 25×, "until something happens" (runs until the
  Chronicle records a notable event).

### 3.3 Eras (soft, emergent)

Eras are **not scripted**. They are labels the game applies when the world meets certain conditions.
The starting state approximates the Middle Bronze Age. What follows depends on the simulation.

| Approx. period | Typical world condition |
|---|---|
| Middle Bronze | City-states, temple economies, pastoral clans, local pantheons |
| Late Bronze | Great empires, diplomacy, chariot warfare |
| Collapse | Systemic breakdown: drought, migrations, sea raiders, fallen cities |
| Iron Age kingdoms | Small territorial kingdoms, national gods, prophets vs. kings |
| Imperial | Large multi-ethnic empires, deportations, imperial religion policy |
| Hellenistic analogue | Cosmopolitan cities, philosophy, syncretism |
| Late Antique | Universal religions, monasticism, councils, canon formation |
| Arabian awakening | Trade-city prophets, tribal confederation, rapid expansion |

The run ends at a soft horizon (about 700 CE equivalent) or continues indefinitely.

---

## 4. Society simulation

### 4.1 Level of detail

| Level | What | Simulated as |
|---|---|---|
| **Named persons** | Rulers, priests, prophets, heirs, matriarchs, merchants, scribes, notable followers | Full agents. About 2,000–10,000 alive at once. |
| **Households / clans** | Lineage groups | Lightweight records, promoted to named persons when relevant |
| **Populations** | Everyone else, per settlement | Aggregates: size, age bands, class mix, belief distribution, health, mood |

**Promotion:** an anonymous population member is promoted to a named person when something
happens to them, such as being the target of a Dream or Voice, witnessing a Sign, or rising to power.

### 4.2 Named persons

```
Person
  id, name, sex, birth_tick, death_tick?
  lineage: father, mother, spouses[], children[]
  settlement, household, class (slave / poor / free / elite / priestly / royal)
  traits (0..1): piety, ambition, charisma, scepticism, mysticism,
                 zeal, compassion, cunning, courage, literacy
  beliefs: BeliefProfile          # their personal version of their faith
  memories: [MemoryRef]           # events they experienced or were told
  relationships: [(person, kind, strength)]
  roles: [king, priest, prophet, scribe, elder, merchant, ...]
  claims: [revelation claims, throne claims, ...]
```

Genealogy is a first-class system. "Son of X, son of Y" is how these traditions tell history, so
lineage queries must be cheap and lineages must be visible in the UI as a tree.

### 4.3 Settlements and polities

- **Settlement types:** camp (nomadic), village, town, city, capital. Some settlements move.
- **Economy (abstract):** grain, herds, trade goods, labour, silver. Surplus funds temples,
  armies and scribes. Famine causes migration, debt slavery and unrest.
- **Polities:** clan, tribal confederation, city-state, kingdom, empire. They hold settlements,
  collect tribute, wage war, make treaties and set religious policy.
- **Power centres** inside a polity: **Crown**, **Temple**, **Elders / Tribe**, **Merchants**,
  **Army**. Their balance shapes which religious movements are tolerated and which are crushed.
- **Law:** polities accumulate a law code (a list of norms). Law can be credited to a deity,
  which makes it a covenant candidate.

### 4.4 Social dynamics that feed religion

- Oppression and inequality (slavery, debt, foreign rule) raise **receptivity to deliverance messages**.
- Urbanisation and trade raise **exposure to foreign gods** and syncretism.
- Conquest and deportation produce **diasporas**, so faiths must survive without land or temple.
- Literacy and scribal classes enable **written scripture**.
- Collapse and catastrophe raise **apocalyptic receptivity**.

---

## 5. Religion simulation

### 5.1 Faith as data

A **Faith** is a named cluster of believers sharing a sufficiently similar **BeliefProfile**.

```
BeliefProfile
  deities: [DeityConcept]
  practices: { sacrifice, prayer, purity, fasting, pilgrimage, circumcision-like rite,
               sabbath-like rest, almsgiving, asceticism, ... } -> weight
  institutions: { temple, priesthood, assembly, monastic, scholar-class, none }
  ethics: { justice, mercy, purity, loyalty, hospitality, sexual norms, ... } -> weight
  cosmology: { creation, flood, afterlife, judgement, resurrection, messiah, end-times } -> weight
  exclusivity: 0..1         # "other gods are false / forbidden"
  universality: 0..1        # "for all peoples" vs. "for our people"
  textuality: 0..1          # how much authority lives in written text
  sacred_places: [region / site]
  sacred_texts: [TextId]
  founding_story: [ChronicleEntryId]

DeityConcept
  name(s), epithets
  domains: storm, sky, sun, moon, fertility, war, death, wisdom, justice, ...
  transcendence: 0..1       # in nature vs. beyond it
  personal: 0..1            # speaks to individuals?
  morality: 0..1            # cares about human conduct?
  attributed_acts: [EventId]  # what this god is believed to have done
```

All of these are **vectors**. Religions can then be compared by distance:

- **Small distance:** same faith, regional variant.
- **Medium distance:** sect or heresy (tension scales with each side's exclusivity).
- **Large distance:** foreign religion.

The Faith clusters are **recomputed periodically**, so new religions appear and old ones merge.

### 5.2 Belief dynamics

Per tick or year, for populations and named persons:

- **Drift:** small random mutation, stronger in oral cultures and weaker with written text.
- **Transmission:** via family (strongest), marriage, trade contact, conquest, missionaries.
- **Syncretism:** contact between faiths merges deity attributes ("El absorbs Baal's storm
  domain"), more strongly where exclusivity is low.
- **Institutional inertia:** temples and priesthoods resist change. Prophets push against it.
- **Material feedback:** good harvests reinforce whoever gets credit. Disasters
  undermine whoever was in charge of keeping the gods happy.

### 5.3 The Interpretation System (core mechanic)

Every notable event, whether divine or natural, goes through interpretation:

```
Event (true cause known to the engine)
  -> Witnesses / those affected
  -> Each interpreting agent or population asks:
       1. Was this divine?           (scepticism, mysticism, event strangeness)
       2. Which god?                 (current beliefs, local sacred sites, domains)
       3. Why?                       (recent sins, recent piety, political interest)
       4. What should we do?         (repent, sacrifice, rebel, migrate, follow X)
  -> Interpretation records (competing)
  -> Spread via social network; most persuasive or most politically useful one wins
```

**Persuasiveness** depends on the speaker's charisma and status, how well the claim fits
existing belief, how vivid the event was, and **political utility** (kings like interpretations that
legitimise them, priests like ones that need priests, the oppressed like deliverance).

Example: the player sends drought to a city that has abandoned a sacred spring.
- The temple priests say the storm-god is angry about low offerings, so offerings should go up.
- A shepherd who had a Dream says the god of the spring was forgotten, so the people should return.
- The king says the enemy's magicians cursed the land, so the king should go to war.
- Which reading prevails depends on the simulation. The player's "true" intent may simply be lost.

### 5.4 Prophets

A **prophet** is any named person who publicly claims revelation. Origins:

| Origin | Description |
|---|---|
| **True** | Received the player's Voice (or repeated Dreams) |
| **Sincere** | Interpreted a natural event or illness as revelation |
| **Political** | Claims revelation for advantage (ambition and cunning high) |
| **Inherited** | Claims to continue a previous prophet's mission |

**Revelation themes (decided).** When the player uses Voice (or a strong Dream), they pick
**one or two themes** from a fixed set, plus an optional target (a person, place or people)
where the theme takes one:

| Theme | Gist | Optional target |
|---|---|---|
| **Exclusivity** | Turn from other gods | — |
| **Justice** | Care for the poor, the widow, the stranger | — |
| **Purity** | Be set apart; keep clean what is holy | — |
| **Departure** | Leave this place | A destination region |
| **Promise** | This land / this line is yours | A region or lineage |
| **Judgement** | Doom is coming on the wicked | A person, city or polity |
| **Repentance** | Return and be spared | A people |
| **Kingship** | Anoint or reject a ruler | A person |
| **Sanctuary** | Build me a house | A site |
| **Universality** | I am the god of all peoples | — |
| **Hope** | Deliverance and restoration will come | A people |
| **Law** | Live by these commandments | — |

Themes are deliberately coarse. Detail comes from the human who receives them.

**Message fidelity.** The recipient *distorts* the themes based on their traits and beliefs. A
zealous prophet hardens them, a merciful one softens them, an ambitious one bends them toward
themselves, and a sceptic may not proclaim them at all. Their culture supplies the concrete
content: *Law* becomes a dietary code in one society and a sabbath in another. The player never
fully controls the message.

**Prophet lifecycle:**

1. **Calling:** revelation, often resisted (low courage means reluctance or flight).
2. **Proclamation:** preaching. Follower recruitment runs as network diffusion.
3. **Opposition:** reaction from the Crown / Temple / Elders, scaled by the threat to them.
4. **Crisis:** arrest, exile, flight, trial, confrontation, signs demanded.
5. **Outcome:** martyrdom, exile and refounding, triumph and polity-building, absorption into
   the establishment, or obscurity.
6. **Afterlife of the message:** disciples, succession dispute, oral collection, written
   compilation, canonisation, schism. *This is where religions are made*, so it gets as much
   modelling weight as the prophet's life.

**Prophetic lineage:** prophets may claim continuity with earlier prophets or founders ("the god
of our father ___"). The game tracks these claims as a **graph of revelation**, the emergent
equivalent of the Abrahamic family tree.

### 5.5 Sacred places

Sites gain **sanctity** from events (theophanies, burials, miracles, battles, founding acts)
and from ritual use over time. High-sanctity places attract pilgrimage, temples, trade and
conflict. Several faiths can claim the same place, which is a deliberate source of long-term tension.

### 5.6 Texts

```
Text
  id, title (generated), faith, genre (law, oracle, hymn, chronicle, genealogy, wisdom, gospel-like, recitation-like)
  source_events: [EventId]
  content: [Claim]          # structured claims about events, gods, laws
  status: oral -> written -> compiled -> canonical
  copies: count / locations
  distortion: per-claim deviation from the true event
```

- Oral traditions mutate quickly. Written ones mutate slowly but can be **edited** by scribes
  with agendas. Compilations merge sources, sometimes contradictory ones (yes, the game knows
  about the documentary hypothesis).
- **Canon formation:** councils or scholar classes accept or reject texts. Rejected texts
  can survive in sects.
- Text destruction (burning of a temple or library) is a real loss.

---

## 6. Archetypes: how echoes happen

Archetype **detectors** watch the event stream for patterns. When one matches, the Chronicle
records it with an archetype tag and gives it a narrative frame. This makes emergent history
legible to the player.

Initial archetype library:

| Archetype | Detection sketch |
|---|---|
| **Call of the Patriarch** | A person receives revelation, migrates with their household to a new land, and their descendants come to hold it as promised |
| **Barren Mother** | Long barrenness, then a divine-credited birth, and the child becomes significant |
| **Rival Brothers** | Sibling conflict over inheritance or blessing, with one line favoured |
| **Flood / Destroyed City** | Catastrophe destroys a settlement interpreted as sinful, with a survivor household credited with righteousness |
| **Descent and Bondage** | A group migrates under famine to a richer land and is later enslaved or oppressed there |
| **Exodus** | An oppressed group leaves under a leader, with divine-credited signs and a wilderness period |
| **Covenant at the Mountain** | A group adopts a law code credited to a deity at a high-sanctity site |
| **Conquest / Settlement** | A migrating group takes or settles a land credited as divine gift |
| **Judges** | Repeated cycle: apostasy, oppression, deliverer, peace |
| **Prophet vs. King** | A prophet publicly condemns a ruler, with persecution or royal repentance |
| **Temple Built / Temple Destroyed** | A central sanctuary is built, then destroyed by conquest |
| **Exile and Return** | A deported elite keeps its faith abroad, becomes text-centred, and some return |
| **Wisdom Contest** | A faithful minority in a foreign court refuses idolatry and survives |
| **Suffering Righteous** | A pious person suffers catastrophic loss without apparent cause (the player's Silence counts) |
| **Apocalyptic Turn** | Under foreign oppression, end-times expectation spikes |
| **Rejected Teacher** | A charismatic teacher is executed by authorities, and the movement grows afterwards |
| **Mission to the Nations** | A particularist faith turns universal and missionaries cross ethnic lines |
| **Desert Fathers** | Ascetic withdrawal movement, monastic institutions |
| **Council and Creed** | An institution convenes to settle doctrine, with a schism following |
| **Flight and Refounding** | A prophet is expelled, welcomed by another city, builds a polity, and returns to the origin city |
| **Unification of Tribes** | A revelation-based confederation unites previously warring tribes and expands rapidly |
| **Succession Schism** | The founder dies, there is dispute over the heir (family vs. companions vs. council), and a durable split |

Each detector is **data-driven** (a declarative pattern over events, people and beliefs) so new
archetypes can be added without code changes.

**Echo strength.** Matches are scored. A weak match gets a single Chronicle line. A strong match
earns a highlighted "Echo" card with a short scripture-style passage.

---

## 7. Chronicle, Ledger and Scripture

- **Ledger (truth):** the engine's full event log with true causes, including player actions. Searchable and filterable.
- **Chronicle (memory):** what a chosen faith or polity *records*, with interpretations,
  omissions and distortions. Each faction has its own.
- **Scripture view:** canonised texts rendered as readable passages, with the "true events"
  available as footnotes. Comparing them side by side is a key feature.
- **Text generation:**
  - **v1:** template- and grammar-based (Tracery-style) in an archaic register: *"And in the
    fortieth year of Hazor-el the rains were withheld, and the people said…"*
  - **Later, optional:** LLM-generated passages from structured event data. Always optional,
    cached, and never authoritative: the simulation owns the facts.

---

## 8. Sensitivity guidelines

Real people hold these traditions sacred. The game should treat faith seriously.

1. **No canonical figures are simulated or depicted.** No Abraham, Moses, Jesus or Muhammad,
   and no direct depictions of any prophet of a living religion. Everyone in the world is generated.
2. **No real religion is "the right one" or "the fake one."** The player is an abstract
   divine force. The game makes no claim about real-world theology.
3. **Generated names and peoples** draw on Semitic, Egyptian, Hurrian and similar naming
   aesthetics but avoid reproducing real scriptural names for central characters.
4. **Respectful tone.** Satire and mockery are not part of the game's voice. Violence,
   persecution and slavery appear as historical realities, not spectacle.
5. **Interpretation is human.** The core theme is how people reach for meaning and
   community. The design should be legible to believers and sceptics alike.

---

## 9. User interface

- **Main view:** painted parchment-style regional map with settlements, routes, polity
  borders and a belief overlay.
- **Map lenses:** polity, faith (dominant), faith (diversity), sanctity, prosperity,
  unrest, climate, literacy, "Through Their Eyes" (per faction).
- **Person panel:** portrait (generated), traits, lineage tree, beliefs, memories, relationships.
- **Faith panel:** belief radar, deities with attributed acts, practices, institutions,
  texts, sacred places, sects and schisms over time.
- **Chronicle panel:** scrolling history with archetype "Echo" cards.
- **Power bar:** divine powers with Presence cost. Targeting mode on map or person.
- **Timeline:** zoomable from season to millennium, showing events, eras and faith lineage
  (a phylogenetic tree of religions).

Visual direction: illuminated manuscript meets ancient cartography. Warm ochres, lapis,
carnelian and malachite. Minimal animation, with emphasis on legibility at many zoom levels.

---

## 10. Technical architecture

### 10.1 Stack

- **Godot 4.x, .NET (C#) build.**
  - The simulation core is a **pure C# class library** (`Boao.Sim`) with **no Godot dependency**.
  - The Godot project (`Boao.Game`) handles rendering, UI, input and audio, and talks to the sim
    through a thin bridge.
- Why C#: performance well above GDScript for agent sims, strong tooling, and the sim can be
  unit-tested and run headless with `dotnet test` / a CLI runner, without the editor.
- Desktop-only is fine: Godot 4 C# does not export to web, which matches the non-browser goal.
- If profiling later demands it, hot loops can move to Rust or C++ via GDExtension. Not
  planned up front.

### 10.2 Repository layout (proposed)

```
/docs                 design docs, research notes
/sim/Boao.Sim         core simulation library (C#, no Godot)
/sim/Boao.Sim.Tests   unit + long-run regression tests
/sim/Boao.Sim.Cli     headless runner: run N years, dump stats / chronicle
/game                 Godot project (C#), references Boao.Sim
/data                 archetypes, name banks, text grammars, base map (JSON / YAML)
```

### 10.3 Simulation principles

- **Deterministic:** seeded RNG per subsystem. The same seed and player inputs give the same
  history. This makes replays, debugging and save files of the form seed + input log possible.
- **Data-oriented:** struct-of-arrays or a lightweight ECS for persons and populations. Avoid
  per-entity heap objects in hot paths.
- **Tick pipeline (per season):**
  1. Climate and environment
  2. Player divine actions applied
  3. Economy and demographics (aggregate)
  4. Named-person decisions (AI)
  5. Polity politics and war
  6. Interpretation pass on new events
  7. Belief transmission and drift
  8. Faith re-clustering (yearly)
  9. Archetype detection, Chronicle and text updates
- **Event bus:** every notable change emits a typed `Event` into the Ledger. Interpretation,
  Chronicle and archetype detection consume the stream.
- **Threading:** the sim runs on a worker thread. The renderer reads immutable snapshots. No
  Godot calls from sim code.
- **Save / load:** versioned binary snapshot plus, optionally, seed and input log.

### 10.4 AI for named persons

- **Utility AI** (score candidate actions by traits, needs and situation), not behaviour trees.
  It is easier to tune at scale.
- Action sets per role: ruler (tax, war, marry, build temple, persecute, patronise), priest
  (sacrifice, interpret, codify, oppose), prophet (preach, flee, confront, appoint successor),
  commoner-notables (follow, migrate, rebel, convert).

### 10.5 Tuning and observability

- The headless CLI runs 1,000 seeds × 2,700 years and reports aggregates: number of faiths,
  monotheism emergence rate, archetype frequency, collapse rate, and how many simulated years
  run per second.
- These are the main tuning instruments. The design is only "done" when the distribution of
  histories feels varied and readable.

---

## 11. Milestones

### M0 — Skeleton ✅

- Repo layout, `Boao.Sim` library, CLI runner, Godot project referencing it.
- Seeded RNG, tick loop, event bus, Ledger dump to text.
- Delivered: per-system RNG streams; phase-ordered pipeline; input log and exact replay;
  hand-authored 21-region starter map (`data/map/regions.json`, embedded in the sim);
  placeholder AR(1) climate with droughts and floods; the **Weather** power with its true cause
  recorded in the Ledger; Godot screen with schematic map, speed controls and live Ledger, the
  sim on a background thread. Full 2,700-year run: about 30 ms headless.

### M1 — Living world (no religion yet) ✅

- Small map (Levant + one river valley, about 40 regions, about 10 settlements).
- Populations, households, named persons with lineage, births, deaths and marriages.
- Abstract economy, famine and migration.
- Map view with settlements and a person inspector.
- Delivered, on the full real map rather than a small one:
  - **Data:** 81 hand-placed starting settlements (`data/world/settlements.json`, each checked
    against the region raster by the map generator) and 8 cultures (`data/world/cultures.json`)
    with syllable name banks, house-name formats and a list of reserved canonical names that are
    never generated.
  - **Economy:** each region has farm and herd capacities. Yield per head falls as a settlement
    nears its share of capacity and swings with moisture; river land is the most sensitive and
    springs the least. Stores carry up to four seasons and spoil. Shortage raises deaths and
    lowers births, so populations are Malthusian and sit near capacity. Prolonged hunger is a
    famine. Hungry people leave for better-fed neighbouring regions (herders range two regions
    away), joining a settlement or founding one; empty places are abandoned, and their survivors
    join the nearest neighbour. Villages grow into towns and towns into cities.
  - **People:** named persons are the notable families of each settlement: its ruler's house, a
    priestly house where there is a shrine, and one or two others. They age, marry (within and
    between neighbouring settlements, with alliances between ruling families and no marriage of
    close kin), have children, and die of age, hunger, childbirth or in infancy.
  - **Culture decides roles:** succession is agnatic or cognatic; lineage is patrilineal or
    matrilineal; residence after marriage is patrilocal or matrilocal. So queens, matrilineal
    houses and husbands who move to their wife's town all arise from data, not code (see open
    question 2). Heirs are found by primogeniture through each line in turn, then siblings'
    lines, then the house; when a line fails, the strongest local house takes over, or a new
    family rises.
  - **Bounded detail:** junior lines (adults far from rule or headship, with spouse and young
    children) fade back into the common folk once a settlement has more named people than its
    size warrants. Genealogies stay complete; about 1,500 people are simulated individually at
    any time.
  - **Significance:** every event is Minor (family life, and the politics of villages and
    camps), Normal or Major (successions in towns and cities). The default Ledger shows about 12
    events a year.
  - **UI:** settlement markers by type and livelihood, famine rings, names by zoom; a hypertext
    inspector for regions, settlements, persons and houses (with the house's line as a tree);
    a clickable Ledger with a Family life filter.
  - **Performance:** a full 2,700-year run takes about 12 s headless (about 230 years a second),
    against 30 ms for M0. That is ample for play (the fastest speed is 100 years a second), but
    M4's deep time needs a profiling pass: marriage matching and resident lookups are the
    likely costs.

### M2 — Gods and belief (the MVP) ✅

- BeliefProfile and DeityConcept, 3–5 starting local cults.
- Belief transmission, drift and syncretism. Faith clustering.
- Player powers: **Dream, Voice, Sign, Weather**, with Presence.
- Interpretation System v1.
- Prophet emergence and lifecycle v1 (calling, preaching, opposition, outcome).
- Chronicle with template-generated text.
- Archetype detectors: **Prophet vs. King**, **Covenant at the Mountain**, **Succession
  Schism**, **Destroyed City**.

**MVP success test:** a tester with no instructions watches a 300-year run, uses a handful of
powers, and can retell an interesting story of a faith's founding that they recognise as echoing
something.

- Delivered:
  - **Gods:** 19 invented gods (`data/world/deities.json`) with domains, transcendence,
    personal and moral character, and each culture's share of worship. Each culture also lists
    the concrete forms a revealed law takes there. Prophets of a radical message may proclaim a
    new god ("the God of" their father).
  - **Belief:** every settlement has a profile: devotion spread over gods, and how strongly it
    holds each of the 12 themes as doctrine. Belief spreads each year between settlements of the
    same region and, more weakly, neighbouring ones (damped across cultures, weighted by size),
    drifts, travels with migrants, and blends gods whose domains overlap (syncretism) where
    exclusivity is weak.
  - **Faiths** are clusters of similar profiles, recomputed every 10 years with hysteresis and
    merging so they persist: typically 9 to 17 living faiths. A faith takes its name from its
    chief god, or from a movement while the movement's god still leads; it lapses back to the
    old gods otherwise.
  - **Presence:** a pool per region (floor 30, cap 400). It grows with population, fervour and
    devotion to gods whose reputation rests on your acts (a god's *divine share*: credit for
    events that truly were yours, over all credit). Powers cost Dream 4, Sign 12, Weather 20 per
    8 seasons and Voice 30. Without your acts Presence stays at the floor, so a god who does
    nothing has little to spend.
  - **Interpretation v1:** droughts, floods, famines, signs and abandonment are read by folk,
    priests, rulers and prophets. Readings depend on strangeness, scepticism, mysticism and
    fervour; the winning reading credits a god by domain, and priests who promised relief are
    discredited when famine follows.
  - **Prophets v1:** a calling comes from your Voice or repeated Dreams (true), from a natural
    event read as revelation (sincere), or from a new dynasty's need for legitimacy (political).
    The called may refuse. Messages are distorted by the prophet's traits and culture. A prophet
    proclaims, gathers a movement and disciples, journeys to a seat of power, and is opposed:
    the ruler repents or arrests them, then executes, exiles or releases them. Exodus moves
    followers. Movements spread with momentum, are adopted as a place's belief at 60%, can
    overthrow a persecuting ruler, and on the founder's death may split between family and
    companions. About one prophet a decade arises without you.
  - **Chronicle:** each settlement keeps annals written by a small Tracery-style grammar
    ("In the ninth year of X, king of Y..."), recording interpretations, never true causes.
  - **Echoes:** four detectors (Prophet vs. King, Covenant at the Mountain, Succession Schism,
    Destroyed City) recognise shapes in the event stream, score them 0..1 and add a
    scripture-style passage to the Chronicle. They are code for now; making them declarative
    data (§6) is later work. A 900-year run yields about 30.
  - **UI:** Presence and Faith lenses; a star over places with an active prophet; belief,
    movements and chronicle on settlement pages; prophet and dream history on person pages;
    pages for faiths, gods, movements, a settlement's full chronicle, and the world's faiths,
    prophets and echoes; Sign, Dream and Voice with a theme picker, disabled when the region
    cannot pay.
  - **Performance:** a full run takes about 16 s headless (about 170 years a second).

### M3 — Polities and history

- Polities, war, tribute, deportation, religious policy.
- Sacred places and pilgrimage.
- Texts: oral to written, editing, compilation.
- More archetypes: Exodus, Exile and Return, Temple Built / Destroyed, Judges cycle.

### M4 — Deep time

- Full map, full 2000 BCE – 700 CE span, era labelling.
- Canon formation, councils, monasticism, universalism and missions.
- Faith phylogeny timeline view, Scripture view with true-event footnotes.
- Performance pass for 10k+ named persons.

### M5 — Polish and extras

- Rival hidden powers (optional mode).
- Procedural maps.
- Optional LLM text layer.
- Modding: archetypes, name banks, grammars and maps from `/data`.

---

## 12. Open questions

Resolved: Presence is regional (§2.2), revelation uses a fixed set of themes (§5.4), and the
starting map and state are hand-authored (§3.1).

1. **Player goals in a sandbox:** do we offer optional self-set "aspirations" (e.g. *"a faith
   that remembers you correctly"*) with no win state?
2. **Women's roles and agency:** matriarchs, prophetesses, priestesses and queens are
   historically present. Make sure role availability is driven by the simulated culture rather than hard-coded.
   *M1:* rule, lineage and residence already come from culture data. Religious roles must follow
   the same pattern in M2.
3. **Map scale vs. performance:** how many regions and named persons before the deep-time
   run becomes too slow for "watchable" speeds? *M1:* 31 regions, about 130 settlements and
   about 1,500 living named persons run at about 230 years a second.
4. **Art pipeline:** generated portraits (layered sprites) vs. abstract seals or icons.

---

## Appendix A — Glossary

- **Presence:** divine resource spent on powers.
- **Ledger:** the true event log.
- **Chronicle:** a faction's recorded and interpreted history.
- **Echo:** a detected archetype match.
- **BeliefProfile:** vector representation of a person's or population's religion.
- **Faith:** a cluster of similar BeliefProfiles with a name and institutions.
- **Interpretation:** a human explanation of an event (divine or not, which god, why, what to do).
