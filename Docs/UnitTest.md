# Unit Test Scene

`Assets/Scenes/UnitTest.unity`: put any units on the board, fight, and read the numbers. No shop, rounds, bench, board limit,
anti-stall or augments. Synergies work as in the game.

The mouse panel and the `unit_test` command are two front-ends of the same class (`UnitTestBench`), so both can be used on the
same running scene. Every `UnitData` asset in the project is available without registration.

## By hand

Menu `Tools > Unit Test > Open and Play`, or open the scene and press Play.

1. Pick a unit on the left, choose team and options, click a tile. Double-click a unit to use the first free tile.
2. `Space` starts the battle, `Space` again resets everyone to the start tiles.
3. Click a unit on the board or in the list on the right for its stats, options and actions (damage, stun, full MP, ...).

| Input | Action |
|---|---|
| Left click / drag | place or select / move (swaps with the unit on that tile) |
| Right drag, middle drag, wheel | orbit, pan, zoom |
| `Space`, `R`, `P` | start or reset, restart, pause |
| `F`, `B` | close-up of the selected unit, board view |
| `Del`, `Esc` | remove the selected unit, cancel |

The lineup is saved to `UserSettings/UnitTestLineup.json` on every change made in the panel and comes back on the next Play.

## Unit options

| Option | Effect |
|---|---|
| Passive | AI off: stands still and takes hits |
| Immortal | refills HP instead of dying |
| Charged | starts with full MP, so it opens with its skill |
| Overrides | numeric `UnitData` fields for this unit only, e.g. `maxHp=5000 critChance=0`. The asset is not changed |

Passive + Immortal = training dummy.

## From the command line (agents)

```bash
# Open (refuses if the current scene has unsaved changes), then wait until it is ready
unity-cli unit_test --params '{"action":"open"}'
until unity-cli unit_test --params '{"action":"report"}' 2>&1 | grep -q Preparation; do sleep 1; done

# One call = one test: place the lineup, fight, wait, print the report
unity-cli unit_test --params '{"action":"run","seconds":15,"speed":4,"seed":1,"lineup":[
  {"unit":"Chaos_1_Star1","charged":true,"overrides":"critChance=0"},
  {"unit":"Agent_1","team":"Enemy","passive":true,"immortal":true}]}'

# Look at it: the board, or a close-up of unit 1 from the front
unity-cli unit_test --params '{"action":"screenshot","path":"Temp/UnitTest/board.png"}'
unity-cli unit_test --params '{"action":"screenshot","id":1,"angle":0}'

unity-cli editor stop
```

| Action | Parameters |
|---|---|
| `units` | `filter` (asset, display or skill name) |
| `run` | `lineup` (omit to repeat the current one), `seconds` (30), `speed`, `seed` |
| `report`, `start`, `reset` | |
| `lineup` | `lineup`; replaces everything without starting |
| `add` | `unit`, `team`, `x`, `y`, `passive`, `immortal`, `charged`, `overrides` |
| `edit` | `id` + any of the options above |
| `move`, `remove` | `id`, `x`, `y` / `id` |
| `effect` | `id`, `effect` = `damage` `heal` `shield` `stun` `mp` `kill`, `amount` |
| `speed`, `pause` | `speed` / `paused` |
| `screenshot` | `path`, `id`, `angle` |

- `run` ends when a team is wiped out, or pauses at `seconds`, so a screenshot shows exactly that moment.
- `unit` accepts a unique part of the name. Tiles: `x` 0-6, `y` 0-3 player side, 4-7 enemy side; omitted = first free tile.
- Add `"json":true` for JSON instead of a table. Bad requests print `Error: ...` and exit with 1.
- Ids are the position in the given `lineup` (1, 2, 3, ...). `add` continues from there.
- CLI changes are not saved to the lineup file, so they never replace the lineup made by hand.

## Reading the report

- Numbers count from battle start. Damage is after defense and capped at the HP + shield that was left.
- `attackDmg` + `skillDmg` belong to the attacker. Synergy damage and bullets that land after the attacker died only show up in the
  target's `taken`.
- `ERROR` lines are errors logged since the last reset. One that appears right after a reset can come from a unit of the previous run.
- `seed` does not make a run exact: frame timing changes the order of the rolls, and damage moved by roughly 10% between equal runs.
  Use `critChance=0` against a passive target for exact numbers, or average several runs.
- `speed` 2, 5 and 10 gave the same attack count over 20 seconds.
