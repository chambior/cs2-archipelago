"""Logic (brief, part 4.10). It never forbids trying a location early: it only makes sure the
seed can be finished. Every location on a map needs that map; a scenario location also needs
the scenario."""
from __future__ import annotations

from typing import TYPE_CHECKING, Callable

from BaseClasses import CollectionState

from . import locations as L
from .map_achievements import MAP_ACHIEVEMENTS
from .data import (ALLIED_BOT, LADDER_MAPS, BO_SCENARIOS, CLASSIC, CLASSIC_PRIMARIES, DEFENSE_PRIMARIES, GRENADES,
                   HEADSHOT_WEAPONS, KILLS_IN_A_ROUND, MISC_ACHIEVEMENTS, MULTIKILL_WEAPONS, PISTOLS,
                   PROGRESSIVE_ARMOR, PROGRESSIVE_KIT, RETAKE_PRIMARIES, ROUNDS_WITHOUT_DYING, SCOPED,
                   STARTING_PISTOL, WEAPONS, ZEUS)

if TYPE_CHECKING:
    from . import CS2World

Rule = Callable[[CollectionState], bool]


def set_rules(world: CS2World) -> None:
    p = world.player
    maps = world.maps
    sanity = bool(world.options.scenariosanity)
    allied = bool(world.options.allied_bots)

    def has_map(s: CollectionState, m: str) -> bool:
        return s.has(m, p)

    def has_scenario(s: CollectionState, m: str, sc: str) -> bool:
        # the starting scenario is a global item even with scenariosanity
        return has_map(s, m) and (s.has(sc, p) or (sanity and s.has(f"{m} {sc}", p)))

    def has_classic(s: CollectionState, m: str) -> bool:
        return has_map(s, m) and s.has(f"{m} {CLASSIC}", p)

    def kevlar(s: CollectionState) -> bool: return s.has(PROGRESSIVE_ARMOR, p)
    def helmet(s: CollectionState) -> bool: return s.has(PROGRESSIVE_ARMOR, p, 2)
    def kit(s: CollectionState) -> bool: return s.has(PROGRESSIVE_KIT, p)
    def bots(s: CollectionState, n: int) -> bool: return not allied or s.has(ALLIED_BOT, p, n)

    # what it takes to win each scenario
    win_req: dict[str, Rule] = {
        "Prefire": lambda s: s.has_any(HEADSHOT_WEAPONS, p),
        "Retake": lambda s: helmet(s) and kit(s) and s.has_any(RETAKE_PRIMARIES, p),   # kevlar + helmet (chambior 2026-11-30)
        "Defense": lambda s: kevlar(s) and s.has_any(DEFENSE_PRIMARIES, p),
        "Survival": lambda s: kevlar(s) and s.has_any(DEFENSE_PRIMARIES, p),
        "Boss": lambda s: helmet(s) and s.has_any(CLASSIC_PRIMARIES, p) and bots(s, 2),
    }
    classic_req: Rule = lambda s: helmet(s) and s.has_any(CLASSIC_PRIMARIES, p) and bots(s, 2)

    def can_win(s: CollectionState, m: str, sc: str) -> bool:
        return has_scenario(s, m, sc) and win_req[sc](s)

    def can_win_classic(s: CollectionState, m: str) -> bool:
        return has_classic(s, m) and classic_req(s)

    # achievements F and C count in every scenario but Prefire and Arms Race
    ROUND_SCENARIOS = ["Retake", "Defense", "Survival", "Boss"]

    def any_map(f: Callable[[CollectionState, str], bool]) -> Rule:
        return lambda s: any(f(s, m) for m in maps)

    play = any_map(lambda s, m: has_classic(s, m) or any(has_scenario(s, m, sc) for sc in ROUND_SCENARIOS))
    win = any_map(lambda s, m: can_win_classic(s, m) or any(can_win(s, m, sc) for sc in ROUND_SCENARIOS))
    in_classic = any_map(has_classic)
    # Boss has no bomb (chambior 2026-12-01): defusing needs Classic or Retake, planting needs Classic
    ct_defuse = any_map(lambda s, m: has_classic(s, m) or has_scenario(s, m, "Retake"))
    t_bomb = any_map(lambda s, m: has_classic(s, m) or has_scenario(s, m, "Defense"))
    t_plant = any_map(lambda s, m: has_classic(s, m))
    # Variety Hour (chambior, 2026-12-02): in Classic, with five primary weapons of one's own
    primaries = [w.name for w in WEAPONS if w.category != PISTOLS]

    ladder_maps = [m for m in maps if m in LADDER_MAPS]
    ladder = lambda s: any(has_classic(s, m) or any(has_scenario(s, m, sc) for sc in ROUND_SCENARIOS) for m in ladder_maps)

    # rounds with enough enemies coming at the player (chambior, first real seed: five headshots in a
    # round against the 3 bosses of Boss cannot be done, and in Retake the 4 bots hide on another site):
    # Classic, Defense, Survival
    five = any_map(lambda s, m: has_classic(s, m) or any(has_scenario(s, m, sc) for sc in ("Defense", "Survival")))

    misc_req: dict[str, Rule] = {
        "play": play,
        "five": five,
        "ladder": ladder,
        "win": win,
        "smoke": lambda s: play(s) and s.has("Smoke Grenade", p),
        "flash": lambda s: play(s) and s.has("Flashbang", p),
        "scoped": lambda s: play(s) and s.has_any(SCOPED, p),
        "variety": lambda s: in_classic(s) and s.has_from_list(primaries, p, 5),
        # two kills with one bullet: a scout or an AWP (chambior, 2026-12-02)
        "piercing": lambda s: play(s) and s.has_any(["SSG 08", "AWP"], p),
        "ct_defuse": ct_defuse,
        "t_bomb": t_bomb,
        "t_plant": t_plant,
    }

    loc = world.get_location
    # maps
    for m in maps:
        world.get_entrance(f"Play {m}").access_rule = lambda s, m=m: has_map(s, m)
        for sc in BO_SCENARIOS:
            rule: Rule = lambda s, m=m, sc=sc: can_win(s, m, sc)
            loc(L.bo_victory(m, sc)).access_rule = rule
            for r in range(1, L.MAX_ROUNDS + 1):
                name = L.bo_round(m, sc, r)
                if name in world.created_locations:
                    loc(name).access_rule = rule
        # Arms Race: nothing but the map (entrance)
        loc(L.classic_win(m)).access_rule = lambda s, m=m: can_win_classic(s, m)

    # D and E: jumps, positions and pro clips (the map item is the region's entrance)
    def access_rule(m: str, kind: str) -> Rule:
        if kind == "classic":
            return lambda s: has_classic(s, m)
        if kind == "play":
            return lambda s: has_classic(s, m) or any(has_scenario(s, m, sc) for sc in ROUND_SCENARIOS)
        if kind == "ct_defuse":
            return lambda s: has_classic(s, m) or has_scenario(s, m, "Retake")
        return lambda s: True

    for a in MAP_ACHIEVEMENTS:
        if a["name"] not in world.created_locations:
            continue
        acc = access_rule(a["map"], a["access"])
        any_of, all_of = a["any_of"], a["all_of"]
        loc(a["name"]).access_rule = (lambda s, acc=acc, any_of=any_of, all_of=all_of:
                                      acc(s) and (not any_of or s.has_any(any_of, p)) and s.has_all(all_of, p))

    # A. multi-kills: the weapon + a map with its Classic item (trying, not winning)
    for w, _ in MULTIKILL_WEAPONS:
        if w in (STARTING_PISTOL, "Knife"):
            loc(L.multikill(w)).access_rule = in_classic
        else:
            loc(L.multikill(w)).access_rule = lambda s, w=w: s.has(w, p) and in_classic(s)
    # B. kills in a round, in Classic
    for n in KILLS_IN_A_ROUND:
        loc(L.kills_in_round(n)).access_rule = in_classic
    # C. rounds in a row without dying
    for n in ROUNDS_WITHOUT_DYING:
        loc(L.rounds_alive(n)).access_rule = lambda s: play(s) and kevlar(s) and s.has_any(DEFENSE_PRIMARIES, p)
    # F. misc
    for name, req, _ in MISC_ACHIEVEMENTS:
        if name in world.created_locations:
            loc(name).access_rule = misc_req[req]

    world.multiworld.completion_condition[p] = lambda s: all(can_win_classic(s, m) for m in maps)


assert all(g in GRENADES for g in ("HE Grenade", "Molotov/Incendiary", "Smoke Grenade", "Flashbang"))
