from BaseClasses import ItemClassification
from Options import OptionError
import unittest
from test.general import setup_multiworld, setup_solo_multiworld
from worlds.AutoWorld import call_all
from worlds.spire2 import SlayTheSpire2World
from worlds.spire2.items import universal_items
from worlds.spire2.test import Spire2TestBase


class TestDraftShopOffByDefault(Spire2TestBase):
    options = {
        "characters": ["ironclad", "silent"],
    }

    def test_no_draft_tokens_are_added_while_shop_is_off(self):
        self.assertEqual(0, self.world.fill_slot_data()["draft_shop"])
        self.assertFalse(
            any(item.name in ("Draft Token", "Temporary Draft Token") for item in self.multiworld.itempool)
        )


class TestDraftShopEnabled(Spire2TestBase):
    options = {
        "characters": ["ironclad", "silent"],
        "draft_shop": True,
        "draft_tokens": 4,
        "temporary_draft_tokens": 5,
    }

    def test_adds_universal_permanent_and_temporary_tokens(self):
        permanent = [item for item in self.multiworld.itempool if item.name == "Draft Token"]
        temporary = [item for item in self.multiworld.itempool if item.name == "Temporary Draft Token"]
        self.assertEqual(4, len(permanent))
        self.assertEqual(5, len(temporary))
        self.assertEqual({universal_items["Draft Token"].code}, {item.code for item in permanent})
        self.assertEqual({universal_items["Temporary Draft Token"].code}, {item.code for item in temporary})
        self.assertTrue(all(item.classification == ItemClassification.useful for item in permanent))
        self.assertTrue(all(item.classification == ItemClassification.filler for item in temporary))

    def test_tokens_replace_filler_without_changing_pool_size(self):
        locations = [location for location in self.multiworld.get_locations()
                     if location.address is not None and location.item is None]
        self.assertEqual(len(locations), len(self.multiworld.itempool))

    def test_option_is_sent_in_slot_data(self):
        self.assertEqual(1, self.world.fill_slot_data()["draft_shop"])


class TestDraftTokensNeedFloorChecks(Spire2TestBase):
    options = {
        "characters": ["ironclad", "silent"],
        "include_floor_checks": False,
        "draft_shop": True,
        "draft_tokens": 4,
        "temporary_draft_tokens": 5,
    }

    def test_shop_stays_enabled_without_token_items(self):
        self.assertEqual(1, self.world.fill_slot_data()["draft_shop"])
        self.assertFalse(
            any(item.name in ("Draft Token", "Temporary Draft Token") for item in self.multiworld.itempool)
        )

    def test_tracker_ignores_token_counts_from_yaml(self):
        regenerated = setup_solo_multiworld(SlayTheSpire2World, steps=())
        # noinspection PyUnresolvedReferences
        regenerated.re_gen_passthrough = {self.game: self.world.fill_slot_data()}
        tracker_options = regenerated.worlds[1].options
        tracker_options.draft_tokens.value = 6
        tracker_options.temporary_draft_tokens.value = 8
        for step in ("generate_early", "create_regions", "create_items", "set_rules"):
            call_all(regenerated, step)
        self.assertFalse(
            any(item.name in ("Draft Token", "Temporary Draft Token") for item in regenerated.itempool)
        )


class TestDraftTokensFillerBudget(unittest.TestCase):
    def test_exceeding_filler_slots_raises_option_error(self):
        with self.assertRaisesRegex(OptionError, "draft tokens"):
            setup_multiworld(SlayTheSpire2World, options={
                "characters": ["ironclad"],
                "gold_sanity": False,
                "draft_shop": True,
                "draft_tokens": 10,
                "temporary_draft_tokens": 20,
                "bonus_items": [{"MAX_HP": {"Value": 6}}] * 19,
            })
