from __future__ import annotations

from typing import TYPE_CHECKING

from BaseClasses import Location, Region

from .map_achievements import MAP_ACHIEVEMENTS
from .data import (LADDER_MAPS, ARMS_RACE, BO_SCENARIOS, CLASSIC, GAME, KILLS_IN_A_ROUND, MAP_NAMES, MISC_ACHIEVEMENTS,
                   MULTIKILL_WEAPONS, ROUNDS_WITHOUT_DYING)

if TYPE_CHECKING:
    from . import CS2World

LOCATION_BASE = 73_200_000
MAX_ROUNDS = 4   # wins before the last one, Wins Required 5 (IDs: 5 per scenario, 0 unused)


class CS2Location(Location):
    game = GAME


# per map, in a block of 100 IDs
def bo_victory(m: str, s: str) -> str: return f"{m} - {s} Victory"
def bo_round(m: str, s: str, r: int) -> str: return f"{m} - {s} Round {r} Won"
def arms_race_knife(m: str) -> str: return f"{m} - {ARMS_RACE} Golden Knife"
def arms_race_win(m: str) -> str: return f"{m} - {ARMS_RACE} Victory"
def classic_win(m: str) -> str: return f"{m} - {CLASSIC} Victory"
# global
def multikill(w: str) -> str: return f"{w} Multi-kill"
def kills_in_round(n: int) -> str: return f"{n} Kill{'s' if n > 1 else ''} in a Round"
def rounds_alive(n: int) -> str: return f"{n} Rounds Without Dying"


def _all_locations() -> dict[str, int]:
    ids: dict[str, int] = {}
    for mi, m in enumerate(MAP_NAMES):
        base = LOCATION_BASE + 100 * mi
        for si, s in enumerate(BO_SCENARIOS):
            ids[bo_victory(m, s)] = base + si
            for r in range(1, MAX_ROUNDS + 1):
                ids[bo_round(m, s, r)] = base + 10 + 5 * si + r
        ids[arms_race_knife(m)] = base + 40
        ids[arms_race_win(m)] = base + 41
        ids[classic_win(m)] = base + 50
        # D and E: jumps, positions and pro clips recorded in game (slots 60..99, stable)
        for a in MAP_ACHIEVEMENTS:
            if a["map"] == m:
                ids[a["name"]] = base + 60 + a["slot"]
    g = LOCATION_BASE + 2000
    for i, (w, _) in enumerate(MULTIKILL_WEAPONS):
        ids[multikill(w)] = g + i
    for n in KILLS_IN_A_ROUND:
        ids[kills_in_round(n)] = g + 100 + n
    for n in ROUNDS_WITHOUT_DYING:
        ids[rounds_alive(n)] = g + 200 + n
    for i, (name, _, _) in enumerate(MISC_ACHIEVEMENTS):
        ids[name] = g + 300 + i
    return ids


LOCATION_NAME_TO_ID = _all_locations()

LOCATION_GROUPS = {m: {n for n in LOCATION_NAME_TO_ID if n.startswith(f"{m} - ")} for m in MAP_NAMES}
LOCATION_GROUPS["Jumps"] = {a["name"] for a in MAP_ACHIEVEMENTS if a["type"] == "jump"}
LOCATION_GROUPS["Pro Clips"] = {a["name"] for a in MAP_ACHIEVEMENTS if a["type"] == "clip"}
LOCATION_GROUPS["Multi-kills"] = {multikill(w) for w, _ in MULTIKILL_WEAPONS}
LOCATION_GROUPS["Achievements"] = ({kills_in_round(n) for n in KILLS_IN_A_ROUND}
                                   | {rounds_alive(n) for n in ROUNDS_WITHOUT_DYING}
                                   | {name for name, _, _ in MISC_ACHIEVEMENTS})


def win_locations(wins_required: int) -> int:
    """Wins with a location of their own: all but the last (the victory location)."""
    return wins_required - 1


def create_regions(world: CS2World) -> None:
    """Menu (global achievements) -> one region per map of the seed (map item)."""
    mw, p = world.multiworld, world.player
    menu = Region("Menu", p, mw)
    mw.regions.append(menu)

    def add(region: Region, name: str) -> None:
        region.locations.append(CS2Location(p, name, LOCATION_NAME_TO_ID[name], region))

    for w, _ in MULTIKILL_WEAPONS:
        add(menu, multikill(w))
    for n in KILLS_IN_A_ROUND:
        add(menu, kills_in_round(n))
    for n in ROUNDS_WITHOUT_DYING:
        add(menu, rounds_alive(n))
    for name, req, _ in MISC_ACHIEVEMENTS:
        # the ladder kill only exists with a map where it is realistic
        if req == "ladder" and not any(m in LADDER_MAPS for m in world.maps):
            continue
        add(menu, name)

    rounds = win_locations(world.options.wins_required.value) if world.options.round_locations else 0
    for m in world.maps:
        region = Region(m, p, mw)
        mw.regions.append(region)
        menu.connect(region, f"Play {m}")
        for s in BO_SCENARIOS:
            add(region, bo_victory(m, s))
            for r in range(1, rounds + 1):
                add(region, bo_round(m, s, r))
        add(region, arms_race_knife(m))
        add(region, arms_race_win(m))
        add(region, classic_win(m))
        for a in MAP_ACHIEVEMENTS:
            if a["map"] == m:
                add(region, a["name"])
