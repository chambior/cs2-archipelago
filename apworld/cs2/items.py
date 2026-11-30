from __future__ import annotations

from typing import TYPE_CHECKING

from BaseClasses import Item, ItemClassification as IC

from .data import (ALLIED_BOT, HEALTHSHOT, BO_SCENARIOS, CLASSIC, DISCOUNTS, FILLERS, GAME, GRENADES, KILL_BONUS, MAP_NAMES,
                   MONEY_CAP, PROGRESSIVE_ARMOR, PROGRESSIVE_KIT, TRAPS, WEAPONS, ZEUS)

if TYPE_CHECKING:
    from . import CS2World

ITEM_BASE = 73_200_000


def _all_item_names() -> list[str]:
    """Every item that can exist, in ID order (append-only)."""
    names: list[str] = []
    names += MAP_NAMES                                                    # maps
    names += BO_SCENARIOS                                                 # scenarios, everywhere
    names += [f"{m} {CLASSIC}" for m in MAP_NAMES]                        # Classic, per map
    names += [f"{m} {s}" for m in MAP_NAMES for s in BO_SCENARIOS]       # scenarios per map (scenariosanity)
    names += [w.name for w in WEAPONS]
    names += GRENADES
    names += [ZEUS, PROGRESSIVE_ARMOR, PROGRESSIVE_KIT, ALLIED_BOT]
    names += DISCOUNTS
    names += [KILL_BONUS, MONEY_CAP]
    names += FILLERS
    names += TRAPS
    names += [HEALTHSHOT]                                                 # appended later: IDs stay stable
    return names


ITEM_NAME_TO_ID = {name: ITEM_BASE + i for i, name in enumerate(_all_item_names())}

ITEM_GROUPS = {
    "Maps": set(MAP_NAMES),
    "Scenarios": set(BO_SCENARIOS) | {f"{m} {s}" for m in MAP_NAMES for s in BO_SCENARIOS},
    "Classic": {f"{m} {CLASSIC}" for m in MAP_NAMES},
    "Weapons": {w.name for w in WEAPONS},
    "Grenades": set(GRENADES),
    "Traps": set(TRAPS),
    "Fillers": set(FILLERS),
}

USEFUL = {"Decoy Grenade", *DISCOUNTS, KILL_BONUS, MONEY_CAP, HEALTHSHOT}
# copies beyond what the logic ever asks for are only useful
PROGRESSION_COPIES = {PROGRESSIVE_ARMOR: 2, PROGRESSIVE_KIT: 1, ALLIED_BOT: 2}


class CS2Item(Item):
    game = GAME


def classification(name: str) -> IC:
    if name in FILLERS:
        return IC.filler
    if name in TRAPS:
        return IC.trap
    if name in USEFUL:
        return IC.useful
    return IC.progression


def create_item(world: CS2World, name: str, classif: IC | None = None) -> CS2Item:
    return CS2Item(name, classif if classif is not None else classification(name), ITEM_NAME_TO_ID[name], world.player)


def create_pool(world: CS2World) -> None:
    o = world.options
    pool: list[CS2Item] = []

    pool += [create_item(world, m) for m in world.maps if m != world.start_map]
    if o.scenariosanity:
        pool += [create_item(world, f"{m} {s}") for m in world.maps for s in BO_SCENARIOS if s != world.start_scenario]
    else:
        pool += [create_item(world, s) for s in BO_SCENARIOS if s != world.start_scenario]
    pool += [create_item(world, f"{m} {CLASSIC}") for m in world.maps]
    pool += [create_item(world, w.name) for w in WEAPONS]
    pool += [create_item(world, g) for g in GRENADES]
    pool.append(create_item(world, ZEUS))
    pool.append(create_item(world, HEALTHSHOT))

    def progressive(name: str, count: int) -> None:
        for i in range(count):
            pool.append(create_item(world, name, IC.progression if i < PROGRESSION_COPIES[name] else IC.useful))

    progressive(PROGRESSIVE_ARMOR, 4)
    progressive(PROGRESSIVE_KIT, 2)
    if o.allied_bots:
        progressive(ALLIED_BOT, 4)
    pool += [create_item(world, d) for d in DISCOUNTS]
    pool += [create_item(world, KILL_BONUS) for _ in range(3)]
    pool += [create_item(world, MONEY_CAP) for _ in range(3)]

    slots = len(world.multiworld.get_unfilled_locations(world.player))
    if len(pool) > slots:
        raise Exception(f"{GAME} ({world.player_name}): {len(pool)} items for {slots} locations; "
                        f"add maps or turn on round_locations")
    traps = min(o.trap_count.value, slots - len(pool))
    pool += [create_item(world, world.random.choice(TRAPS)) for _ in range(traps)]
    pool += [create_item(world, world.get_filler_item_name()) for _ in range(slots - len(pool))]
    world.multiworld.itempool += pool
