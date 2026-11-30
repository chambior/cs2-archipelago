from __future__ import annotations

from dataclasses import dataclass

from Options import Choice, DeathLink, OptionGroup, OptionSet, PerGameCommonOptions, Range, Toggle

from .data import MAP_NAMES


class MapCount(Range):
    """How many maps are in the seed. Each map adds its scenarios, its Arms Race and its Classic match.
    The goal is to win Classic on every one of them."""
    display_name = "Map Count"
    range_start = 3
    range_end = 11
    default = 7


class MapPool(OptionSet):
    """Maps the seed's maps are drawn from. List exactly Map Count maps to choose them yourself."""
    display_name = "Map Pool"
    valid_keys = MAP_NAMES
    default = frozenset(MAP_NAMES)


class WinsRequired(Range):
    """How many times a scenario (Prefire, Retake, Defense, Survival, Boss) must be won on a map for
    its victory location. A failed attempt starts over at once and does not count."""
    display_name = "Wins Required"
    range_start = 1
    range_end = 5
    default = 1


class ClassicFormat(Choice):
    """Classic match length: MR8 (first to 9 rounds), MR12 (13) or MR15 (16). A draw is a loss."""
    display_name = "Classic Format"
    option_mr8 = 8
    option_mr12 = 12
    option_mr15 = 15
    default = 8


class RoundLocations(Toggle):
    """With Wins Required above 1: one location per win before the last (the last one is the
    scenario's victory location)."""
    display_name = "Round Locations"


class SurvivalDeathCost(Range):
    """Survival (25 kills against 15 respawning bots): how many kills a death takes away.
    25 = a death starts the count over."""
    display_name = "Survival Death Cost"
    range_start = 0
    range_end = 25
    default = 5


class Scenariosanity(Toggle):
    """Each scenario is unlocked map by map ("Mirage Retake") instead of everywhere at once ("Retake").
    The starting scenario stays unlocked on every map."""
    display_name = "Scenariosanity"


class AlliedBots(Toggle):
    """Four Allied Bot items, each adding a permanent teammate (Classic, Boss, Retake, Defense).
    Off: no teammates, the items leave the pool and the logic never asks for them."""
    display_name = "Allied Bots"
    default = 1


class AceThreshold(Range):
    """Kills in one round needed for the multi-kill achievement of the rifles, auto-snipers and AWP (Classic only)."""
    display_name = "Rifle Multi-kill Threshold"
    range_start = 1
    range_end = 5
    default = 5


class MultiKillThreshold(Range):
    """Kills in one round needed for the multi-kill achievement of the pistols, SMGs, shotguns,
    machine guns and SSG 08 (Classic only)."""
    display_name = "Other Multi-kill Threshold"
    range_start = 1
    range_end = 5
    default = 4


class ZeusThreshold(Range):
    """Zeus kills in one round needed for the Zeus achievement (Classic only)."""
    display_name = "Zeus Multi-kill Threshold"
    range_start = 1
    range_end = 5
    default = 2


class TrapCount(Range):
    """Number of traps in the pool (molotov at your feet, weapon dropped, flashbang, two-bullet magazine).
    A trap received between rounds waits for the next round."""
    display_name = "Trap Count"
    range_start = 0
    range_end = 50
    default = 10


@dataclass
class CS2Options(PerGameCommonOptions):
    map_count: MapCount
    map_pool: MapPool
    wins_required: WinsRequired
    classic_format: ClassicFormat
    round_locations: RoundLocations
    survival_death_cost: SurvivalDeathCost
    scenariosanity: Scenariosanity
    allied_bots: AlliedBots
    ace_threshold: AceThreshold
    multikill_threshold: MultiKillThreshold
    zeus_threshold: ZeusThreshold
    trap_count: TrapCount
    death_link: DeathLink


OPTION_GROUPS = [
    OptionGroup("Maps", [MapCount, MapPool]),
    OptionGroup("Scenarios", [WinsRequired, ClassicFormat, RoundLocations, SurvivalDeathCost, Scenariosanity, AlliedBots]),
    OptionGroup("Achievements", [AceThreshold, MultiKillThreshold, ZeusThreshold]),
    OptionGroup("Items", [TrapCount]),
]
