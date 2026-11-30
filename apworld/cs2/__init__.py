"""Counter-Strike 2: a metroidvania-like run against bots on a CS2 server, driven by the
cs2-archipelago CounterStrikeSharp plugin. Maps are regions, scenarios sub-regions, weapons
and equipment the keys; the goal is to win the Classic match on every map of the seed."""
from __future__ import annotations

from typing import Any, Mapping

from BaseClasses import Tutorial
from Options import OptionError
from worlds.AutoWorld import WebWorld, World

from . import items, locations, rules
from .data import BO_SCENARIOS, FILLERS, GAME, MAP_BY_NAME, MAP_NAMES
from .options import OPTION_GROUPS, CS2Options


class CS2Web(WebWorld):
    theme = "partyTime"
    option_groups = OPTION_GROUPS
    tutorials = [Tutorial(
        "Setup Guide", "How to set up a CS2 server with the cs2-archipelago plugin and connect it to a room.",
        "English", "setup_en.md", "setup/en", ["chambior"])]


class CS2World(World):
    """Counter-Strike 2 against bots, on a dedicated server: unlock maps, scenarios, weapons,
    armor and teammates, and win the Classic match on every map of the seed."""
    game = GAME
    web = CS2Web()
    options_dataclass = CS2Options
    options: CS2Options
    item_name_to_id = items.ITEM_NAME_TO_ID
    location_name_to_id = locations.LOCATION_NAME_TO_ID
    item_name_groups = items.ITEM_GROUPS
    location_name_groups = locations.LOCATION_GROUPS
    origin_region_name = "Menu"

    maps: list[str]
    start_map: str
    start_scenario: str
    created_locations: set[str]

    def generate_early(self) -> None:
        pool = [m for m in MAP_NAMES if m in self.options.map_pool.value]
        count = self.options.map_count.value
        if len(pool) < count:
            raise OptionError(f"{GAME} ({self.player_name}): map_pool has {len(pool)} maps, map_count asks for {count}")
        chosen = set(self.random.sample(pool, count))
        self.maps = [m for m in MAP_NAMES if m in chosen]
        self.start_map = self.random.choice(self.maps)
        self.start_scenario = self.random.choice(BO_SCENARIOS)
        self.multiworld.push_precollected(self.create_item(self.start_map))
        self.multiworld.push_precollected(self.create_item(self.start_scenario))

    def create_regions(self) -> None:
        locations.create_regions(self)
        self.created_locations = {loc.name for loc in self.multiworld.get_locations(self.player)}

    def create_items(self) -> None:
        items.create_pool(self)

    def set_rules(self) -> None:
        rules.set_rules(self)

    def create_item(self, name: str) -> items.CS2Item:
        return items.create_item(self, name)

    def get_filler_item_name(self) -> str:
        return self.random.choice(FILLERS)

    def fill_slot_data(self) -> Mapping[str, Any]:
        return {
            "maps": [MAP_BY_NAME[m].code for m in self.maps],
            "map_names": self.maps,
            "start_map": MAP_BY_NAME[self.start_map].code,
            "start_scenario": self.start_scenario,
            **self.options.as_dict("wins_required", "classic_format", "round_locations", "survival_death_cost", "scenariosanity", "allied_bots",
                                   "ace_threshold", "multikill_threshold", "zeus_threshold", "death_link"),
        }
