# cs2-archipelago

Counter-Strike 2 as an [Archipelago](https://archipelago.gg) game: a metroidvania-like run against
bots on a CS2 dedicated server. Maps are regions, scenarios sub-regions, weapons and equipment the keys.
Everything runs server-side in a CounterStrikeSharp plugin: the players' CS2 is never modified.
Gameplay only: the plugin never touches Valve inventory items (skins, knives, gloves, ranks).

**Status: in development.** The apworld generates; the plugin is not written yet.

## Layout

| Path | |
|---|---|
| `apworld/cs2/` | the Archipelago world (items, locations, logic, options) and its tests |
| `plugin/` | the CounterStrikeSharp plugin (to come) |
| `templates/Counter-Strike 2.yaml` | player YAML template |
| `data/maps/` | per-map data recorded in game (prefire bots, zones, jumps) |
| `tools/build-apworld.sh` | builds `dist/cs2.apworld` |

## The game in short

- **Goal**: win the Classic match on every map of the seed (MR8 by default, a draw is a loss).
- **Start**: one map, one random scenario, a P2000 and a knife, $800. Arms Race is open on every unlocked map.
- **Scenarios** (won once by default, option *wins_required*; a failed attempt starts over at once): Prefire, Retake, Defense, Survival, Boss; plus Classic (one item per map)
  and Arms Race.
- **Items**: maps, scenarios, Classic per map, 33 weapons, 5 grenades, Zeus, progressive armor (4) and defuse kit (2),
  up to 4 allied bots, discounts, kill bonus, money cap; fillers and traps.
- **Locations**: scenario wins per map (optionally each round won), Arms Race (golden knife, win), Classic win per map,
  38 weapon multi-kills, kills in a round, rounds without dying, 19 misc achievements. Jumps and pro clips
  (per map) are not defined yet.

## Items with a price

- **Healthshot**: unlocks buying a healthshot for $1000 (the filler *Free Healthshot* gives one for free).

## Jumps, positions and pro clips (achievements D and E)

Recorded in game on each map (`data/maps/<map>.json`, zones), then turned into locations by
`tools/gen_map_achievements.py` → `apworld/cs2/map_achievements.py` (stable IDs: re-run it after
recording new zones). 30 in total: Mirage 8, Cache 4, Nuke / Overpass / Train 3, Ancient / Cobblestone /
Dust II / Inferno 2, Vertigo 1, Anubis 0. Logic: the map; a timed or sided jump needs Classic on
that map; a clip needs its weapon (a scoped sniper for no-scopes) and a round with enemies there.

## Pool size (as generated, without jumps and pro clips)

| | 3 maps | 7 maps | 11 maps |
|---|---|---|---|
| Locations | 88 | 120 | 152 |
| + jumps and pro clips (depends on the maps drawn) | +3 to +15 (≈ 8) | +12 to +25 (≈ 19) | +30 |
| Items (non-filler, non-trap) | 71 | 79 | 87 |
| Traps (default 10) | 10 | 10 | 10 |
| Fillers | 7 | 31 | 55 |
| *scenariosanity*: items / fillers | 79 / 0 (9 traps) | 103 / 7 | 127 / 15 |
| *allied_bots off*: items / fillers | 67 / 11 | 75 / 35 | 83 / 59 |
| *round_locations* (wins_required 3): locations / fillers | 118 / 37 | 190 / 101 | 262 / 165 |

When the pool is too small, traps are dropped first (3 maps + scenariosanity leaves room for 9 traps and no filler).

## Development

Tests run inside an Archipelago checkout (0.6.8) with this world linked as `worlds/cs2`:

```bash
ln -s "$PWD/apworld/cs2" <Archipelago>/worlds/cs2
cd <Archipelago> && python -m unittest discover -s worlds/cs2/test -t .
```

Build the apworld: `tools/build-apworld.sh`, then drop `dist/cs2.apworld` into Archipelago's `custom_worlds/`.
