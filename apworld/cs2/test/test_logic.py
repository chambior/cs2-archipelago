from ..data import BO_SCENARIOS, CLASSIC_PRIMARIES
from . import CS2TestBase


class TestDefault(CS2TestBase):
    options = {"map_count": 3}

    def test_goal_needs_helmet(self) -> None:
        self.collect_all_but(["Progressive Armor"])
        self.assertBeatable(False)
        self.collect(self.get_item_by_name("Progressive Armor"))
        self.assertBeatable(False)          # kevlar only
        self.collect(self.get_items_by_name("Progressive Armor"))
        self.assertBeatable(True)

    def test_goal_needs_a_classic_primary(self) -> None:
        self.collect_all_but(CLASSIC_PRIMARIES)
        self.assertBeatable(False)
        self.collect_by_name("AWP")
        self.assertBeatable(True)

    def test_goal_needs_two_allied_bots(self) -> None:
        self.collect_all_but(["Allied Bot"])
        bots = self.get_items_by_name("Allied Bot")
        self.assertEqual(len(bots), 4)
        self.collect(bots[0])
        self.assertBeatable(False)
        self.collect(bots[1])
        self.assertBeatable(True)

    def test_arms_race_needs_nothing(self) -> None:
        m = self.world.start_map
        self.assertTrue(self.can_reach_location(f"{m} - Arms Race Victory"))
        self.assertTrue(self.can_reach_location(f"{m} - Arms Race Golden Knife"))

    def test_multikill_needs_classic_item(self) -> None:
        self.collect_by_name("AK-47")
        self.assertFalse(self.can_reach_location("AK-47 Multi-kill"))
        self.collect_by_name(f"{self.world.start_map} Classic")
        self.assertTrue(self.can_reach_location("AK-47 Multi-kill"))
        self.assertTrue(self.can_reach_location("P2000 Multi-kill"))

    def test_pool(self) -> None:
        names = [i.name for i in self.multiworld.itempool]
        self.assertNotIn(self.world.start_map, names)
        self.assertNotIn(self.world.start_scenario, names)
        self.assertEqual(sum(s in names for s in BO_SCENARIOS), 4)
        self.assertEqual(names.count("Progressive Armor"), 4)


class TestNoAlliedBots(CS2TestBase):
    options = {"map_count": 3, "allied_bots": False}

    def test_no_bot_items(self) -> None:
        self.assertNotIn("Allied Bot", [i.name for i in self.multiworld.itempool])

    def test_goal_without_bots(self) -> None:
        self.collect_all_but([])
        self.assertBeatable(True)


class TestScenariosanity(CS2TestBase):
    options = {"map_count": 3, "scenariosanity": True}

    def test_per_map_scenarios(self) -> None:
        names = [i.name for i in self.multiworld.itempool]
        start = self.world.start_scenario
        for s in BO_SCENARIOS:
            if s != start:
                self.assertNotIn(s, names)
                for m in self.world.maps:
                    self.assertIn(f"{m} {s}", names)

    def test_scenario_needs_its_map_item(self) -> None:
        m = self.world.start_map
        s = next(x for x in BO_SCENARIOS if x != self.world.start_scenario)
        self.collect_all_but([f"{m} {s}"])
        self.assertFalse(self.can_reach_location(f"{m} - {s} Victory"))
        self.collect_by_name(f"{m} {s}")
        self.assertTrue(self.can_reach_location(f"{m} - {s} Victory"))


class TestRoundLocations(CS2TestBase):
    options = {"map_count": 3, "round_locations": True, "wins_required": 5}

    def test_round_locations_exist(self) -> None:
        m = self.world.maps[0]
        for r in (1, 2, 3, 4):
            self.assertIn(f"{m} - Retake Round {r} Won", self.world.created_locations)
        self.assertNotIn(f"{m} - Retake Round 5 Won", self.world.created_locations)


class TestElevenMaps(CS2TestBase):
    options = {"map_count": 11, "scenariosanity": True, "trap_count": 50}
