import itertools
import random
import unittest

from BaseClasses import CollectionState
from test.general import setup_multiworld
from worlds.spire2 import SlayTheSpire2World
from worlds.spire2.characters import character_list
from worlds.spire2.items import SIGHTS
from worlds.spire2.logic_table import (BOSS_GOLD, CHEST_GOLD_ITEM, ELITE_GOLD, PATH_RELIC_REWARDS, REGIONS,
                                       SHOP_GOLD_BY_COST_MODE, SHOP_SLOT_VALUES)
from worlds.spire2.rules import SpireHasPower
from worlds.spire2.world import BOSS_GOLD_ITEM_COUNT, CHEST_GOLD_ITEM_COUNT, ELITE_GOLD_ITEM_COUNT


class LogicTests(unittest.TestCase):
    # Test behaviour, not carefully balanced inventories that change whenever weights do:
    # no assertion here should need editing when a power value or table entry is retuned.
    options = {
        "characters": ["Silent"],
        "shuffle_all_cards": True,
        "campfire_sanity": True,
        "neow_sanity": True,
        "shop_sanity": True,
        "shop_card_slots": 5,
        "shop_neutral_card_slots": 2,
        "shop_relic_slots": 3,
        "shop_potion_slots": 3,
        "shop_remove_slots": True,
        # Gold Sanity adds a shop-gold penalty; the shop tests measure slot penalties alone.
        "gold_sanity": False,
    }
    shop_slots = (
        ("shop_card_slots", "Shop Card Slot", 5),
        ("shop_neutral_card_slots", "Shop Colorless Card Slot", 2),
        ("shop_relic_slots", "Shop Relic Slot", 3),
        ("shop_potion_slots", "Shop Potion Slot", 3),
    )

    def make_world(self, **options) -> SlayTheSpire2World:
        world = setup_multiworld(SlayTheSpire2World, seed=42,
                                 options={**self.options, **options}).worlds[1]
        assert isinstance(world, SlayTheSpire2World)
        return world

    @staticmethod
    def power_rule(world, act=1) -> SpireHasPower.Resolved:
        rule = SpireHasPower(world.characters[0].char_offset, 9, act=act,
                             rest=True, smith=1.0, remove=True, shop=True).resolve(world)
        assert isinstance(rule, SpireHasPower.Resolved)
        return rule

    def test_sparse_opening_guarantees_meet_first_power_check(self):
        for full_shuffle in (False, True):
            for seeded in (False, True):
                with self.subTest(shuffle_all_cards=full_shuffle, seeded=seeded):
                    world = self.make_world(include_floor_checks=False, shuffle_all_cards=full_shuffle,
                                            seeded=seeded)
                    state = CollectionState(world.multiworld)
                    for item, count in world.multiworld.early_items[1].items():
                        for _ in range(count):
                            state.collect(world.create_item(item), prevent_sweep=True)
                    self.assertTrue(world.get_entrance('Silent Mid Act 1').access_rule(state))

    def test_extra_power_can_replace_optional_support(self):
        world = self.make_world()
        state = CollectionState(world.multiworld)
        state.collect(world.create_item("Silent Progressive Smith"), prevent_sweep=True)
        bosses = [world.get_entrance(f"Silent Act {act} Boss Arena") for act in (1, 2, 3)]
        for boss in bosses:
            self.assertFalse(boss.access_rule(state))
        # Deliberately ample power, including diminishing returns and every missing-support
        # penalty: this checks for hidden hard gates, not a particular balance threshold.
        for _ in range(200):
            state.collect(world.create_item("Silent Card Reward"), prevent_sweep=True)
        for boss in bosses:
            with self.subTest(boss=boss.name):
                self.assertTrue(boss.access_rule(state))

    def test_start_of_act_ancients_unlock_checkpoints_after_their_checks(self):
        for mode in ("start_of_act", "anytime"):
            for neow in (False, True):
                world = self.make_world(ancient_relic_location=mode, neow_sanity=neow)
                state = CollectionState(world.multiworld)
                state.collect(world.create_item("Silent Progressive Smith"), prevent_sweep=True)
                for _ in range(100):
                    state.collect(world.create_item("Silent Card Reward"), prevent_sweep=True)
                for received in range(4):
                    for act in (2, 3):
                        with self.subTest(mode=mode, neow=neow, received=received, act=act):
                            required = act - 1 + int(neow)
                            entrance = world.get_entrance(f"Silent Early Act {act}")
                            self.assertEqual(mode == "anytime" or received >= required,
                                             entrance.access_rule(state))
                            if mode == "start_of_act" and received == required - 1:
                                # The encounter check must stay reachable before its reward gate.
                                self.assertTrue(world.get_location(f"Silent Ancient Act {act}").can_reach(state))
                    state.collect(world.create_item("Silent Progressive Ancient"), prevent_sweep=True)

    def test_unshuffled_slots_count_as_available(self):
        world = self.make_world()
        state = CollectionState(world.multiworld)
        for _, item, _ in self.shop_slots:
            state.collect(world.create_item(f"Silent {item}"), prevent_sweep=True)
        partial_world = self.make_world(**{option: total - 1 for option, _, total in self.shop_slots})
        partial_state = CollectionState(partial_world.multiworld)
        self.assertGreater(self.power_rule(world).shop_penalty(state), 0)
        self.assertEqual(self.power_rule(world).shop_penalty(state),
                         self.power_rule(partial_world).shop_penalty(partial_state))

    def test_restoring_shop_slots_reduces_penalty_to_zero(self):
        world = self.make_world()
        state = CollectionState(world.multiworld)
        rules = [self.power_rule(world, act) for act in (1, 2, 3)]
        penalties = [rule.shop_penalty(state) for rule in rules]
        self.assertTrue(all(penalty > 0 for penalty in penalties))
        for _, item, count in self.shop_slots:
            for tier in range(1, count + 1):
                with self.subTest(item=item, tier=tier):
                    state.collect(world.create_item(f"Silent {item}"), prevent_sweep=True)
                    updated = [rule.shop_penalty(state) for rule in rules]
                    for before, after in zip(penalties, updated):
                        self.assertLess(after, before)
                    penalties = updated
        self.assertEqual([0, 0, 0], penalties)

    def test_gold_items_cover_every_shop(self):
        supply = (CHEST_GOLD_ITEM_COUNT * CHEST_GOLD_ITEM + ELITE_GOLD_ITEM_COUNT * ELITE_GOLD
                  + BOSS_GOLD_ITEM_COUNT * BOSS_GOLD)
        for cost_mode, needed in enumerate(SHOP_GOLD_BY_COST_MODE):
            with self.subTest(cost_mode=cost_mode):
                self.assertLessEqual(max(needed), supply)

    def test_receiving_any_item_never_weakens_a_power_check(self):
        # Archipelago assumes logic is monotonic: collecting an item must never close a location.
        # Hand-tuned values can break that unnoticed, for example a rest penalty that grows once
        # smithing works, so that Rest and Smith together count for less than Rest alone, or a
        # card strength table that dips. Check every region row with every kind of support
        # shuffled, at every Rest and Smith count, adding one item at a time.
        items = (("Card Reward", 25), ("Rare Card Reward", 4), ("Relic", 13),
                 ("Progressive Starter Card", 3), ("Progressive Starter Relic", 3),
                 ("Progressive Rest", 4), ("Progressive Smith", 4), ("Progressive Shop Remove", 4),
                 ("Progressive Ancient", 4), ("Elite Gold", 10), ("Boss Gold", 3),
                 *((item, len(values) + 1) for item, values in SHOP_SLOT_VALUES))
        rng = random.Random(2026)
        failures = []
        for full_shuffle, ancients, neow in itertools.product((False, True), ("start_of_act", "anytime"),
                                                              (False, True)):
            # Necrobinder's starters also carry the missing card/relic synergy charge.
            world = self.make_world(characters=["Necrobinder"], shuffle_all_cards=full_shuffle,
                                    ancient_relic_location=ancients, neow_sanity=neow, gold_sanity=True,
                                    progressive_starter_card=True, progressive_starter_relic=True)
            name = world.characters[0].name
            offset = world.characters[0].char_offset
            rules = [SpireHasPower.for_region(offset, region, seeded=False, relic_rewards=relic_rewards).resolve(world)
                     for region in REGIONS for relic_rewards in (None, PATH_RELIC_REWARDS[region])]
            state = CollectionState(world.multiworld)
            counts = state.prog_items[world.player]
            for rests, smiths in itertools.product(range(5), repeat=2):
                for item, most in items:
                    counts[f"{name} {item}"] = rng.randint(0, most)
                counts[f"{name} Progressive Rest"] = rests
                counts[f"{name} Progressive Smith"] = smiths
                inventory = {item: counts[f"{name} {item}"] for item, _ in items}
                for rule in rules:
                    cards, power, required = rule.strength(state)
                    for item, _ in items:
                        counts[f"{name} {item}"] += 1
                        more_cards, more_power, more_required = rule.strength(state)
                        counts[f"{name} {item}"] -= 1
                        if (more_cards < cards - 1e-9
                                or more_power - more_required < power - required - 1e-9):
                            failures.append(
                                f"{rule.region} (relic cap {rule.relic_cap}), shuffle_all_cards={full_shuffle}, "
                                f"{ancients}, neow={neow}: one more {item} changed card strength "
                                f"{cards:g} -> {more_cards:g} and power margin {power - required:g} -> "
                                f"{more_power - more_required:g}; inventory {inventory}")
        self.assertFalse(failures, "\n".join(failures[:10]))

    def test_remembered_power_checks_match_the_full_tally(self):
        # Generation checks power through relics_needed, remembered by the counts in counted_items;
        # Universal Tracker explains it through tally. Changing one item at a time catches an item
        # that tally reads but counted_items leaves out: the rule would answer from the old count.
        most = {"Card Reward": 25, "Relic": 13, "Elite Gold": 9}
        rng = random.Random(2026)
        mismatches = []
        for full_shuffle, support, seeded in itertools.product((False, True), repeat=3):
            world = self.make_world(characters=["Necrobinder"], shuffle_all_cards=full_shuffle, seeded=seeded,
                                    gold_sanity=support, shop_sanity=support, campfire_sanity=support,
                                    progressive_starter_card=support, progressive_starter_relic=support,
                                    **{option: 2 for _, _, option in SIGHTS})
            name = world.characters[0].name
            sights = {item for item, _, _ in SIGHTS}
            items = sorted(item for item in world.item_names if item in sights or item.startswith(f"{name} "))
            rules = [child for entrance in world.get_entrances()
                     for child in getattr(entrance.access_rule, "children", (entrance.access_rule,))
                     if isinstance(child, SpireHasPower.Resolved)]
            self.assertTrue(rules)
            elite_regions = [region for region in world.get_regions() if " Elite " in region.name]
            state = CollectionState(world.multiworld)
            counts = state.prog_items[world.player]

            def compare(changed: str) -> None:
                for rule in rules:
                    cards, power, required = rule.tally(state)
                    if rule(state) != (cards >= rule.minimum_cards and power >= required):
                        mismatches.append(f"{rule.region} after changing {changed}: cards {cards:g}, "
                                          f"power {power:g} of {required:g}, {dict(counts)}")

            for _ in range(25):
                for item in items:
                    counts[item] = rng.randint(0, most.get(item.removeprefix(f"{name} "), 3))
                state.reachable_regions[world.player] = {region for region in elite_regions if rng.random() < 0.5}
                state.stale[world.player] = False
                compare("every item")
                for item in items:
                    held = counts[item]
                    counts[item] = 0 if held else 3
                    compare(item)
                    counts[item] = held
        self.assertFalse(mismatches, "\n".join(mismatches[:10]))

    def test_smith_and_removal_tiers_only_help_from_their_act(self):
        world = self.make_world()
        rules = [self.power_rule(world, act) for act in (1, 2, 3)]
        for item in ("Progressive Smith", "Progressive Shop Remove"):
            state = CollectionState(world.multiworld)
            for tier in (1, 2, 3):
                before = [rule.strength(state)[2] for rule in rules]
                state.collect(world.create_item(f"Silent {item}"), prevent_sweep=True)
                for act, rule in enumerate(rules, start=1):
                    with self.subTest(item=item, tier=tier, act=act):
                        after = rule.strength(state)[2]
                        if act < tier:
                            self.assertEqual(before[act - 1], after)
                        else:
                            self.assertLess(after, before[act - 1])

    def test_starters_restore_baseline_then_add_upgrade_power_without_hard_gates(self):
        world = self.make_world(characters=character_list,
                                progressive_starter_card=True, progressive_starter_relic=True)
        for config in world.characters:
            rule: SpireHasPower.Resolved = SpireHasPower(config.char_offset, 9).resolve(world)
            for kind in ("Card", "Relic"):
                state = CollectionState(world.multiworld)
                before = rule.strength(state)
                for tier in (1, 2, 3):
                    with self.subTest(character=config.name, kind=kind, tier=tier):
                        state.collect(world.create_item(f"{config.name} Progressive Starter {kind}"),
                                      prevent_sweep=True)
                        after = rule.strength(state)
                        if tier == 1:
                            self.assertEqual(after[:2], before[:2])
                            self.assertLess(after[2], before[2])
                        elif tier == 2:
                            self.assertGreater(after[1], before[1])
                            self.assertEqual(after[2], before[2])
                            if kind == "Card":
                                self.assertEqual(after[0] - before[0], after[1] - before[1])
                            else:
                                self.assertEqual(after[0], before[0])
                        else:
                            self.assertEqual(before, after)
                        before = after
            state = CollectionState(world.multiworld)
            for _ in range(100):
                state.collect(world.create_item(f"{config.name} Card Reward"), prevent_sweep=True)
            with self.subTest(character=config.name, gate="Late Act 1"):
                self.assertTrue(world.get_entrance(f"{config.name} Late Act 1").access_rule(state))

    def test_disabled_starter_options_give_no_power_credit(self):
        for kind in ("Card", "Relic"):
            with self.subTest(disabled_starter=kind):
                world = self.make_world(progressive_starter_card=kind != "Card",
                                        progressive_starter_relic=kind != "Relic")
                state = CollectionState(world.multiworld)
                rule = self.power_rule(world)
                before = rule.strength(state)
                for _ in range(2):
                    state.collect(world.create_item(f"Silent Progressive Starter {kind}"), prevent_sweep=True)
                self.assertEqual(before, rule.strength(state))

    def test_restored_starters_match_unshuffled_loadout(self):
        for character in character_list:
            baseline = self.make_world(characters=[character],
                                       progressive_starter_card=False, progressive_starter_relic=False)
            expected = self.power_rule(baseline).strength(CollectionState(baseline.multiworld))
            for card_enabled, relic_enabled in ((True, False), (False, True), (True, True)):
                with self.subTest(character=character, card=card_enabled, relic=relic_enabled):
                    world = self.make_world(characters=[character],
                                            progressive_starter_card=card_enabled,
                                            progressive_starter_relic=relic_enabled)
                    state = CollectionState(world.multiworld)
                    rule = self.power_rule(world)
                    self.assertGreater(rule.strength(state)[2], expected[2])
                    for kind, enabled in (("Card", card_enabled), ("Relic", relic_enabled)):
                        if enabled:
                            state.collect(world.create_item(f"{character} Progressive Starter {kind}"),
                                          prevent_sweep=True)
                    self.assertEqual(expected, rule.strength(state))

    def test_necrobinder_missing_synergy_is_charged_once_until_both_starters_return(self):
        world = self.make_world(characters=["Necrobinder"],
                                progressive_starter_card=True, progressive_starter_relic=True)
        rule = self.power_rule(world)
        synergy = "Missing starter card/relic synergy"
        for first in ("Card", "Relic"):
            with self.subTest(first=first):
                state = CollectionState(world.multiworld)
                charge = rule.power_adjustments(state)[synergy]
                state.collect(world.create_item(f"Necrobinder Progressive Starter {first}"), prevent_sweep=True)
                self.assertEqual(charge, rule.power_adjustments(state)[synergy])
                second = "Relic" if first == "Card" else "Card"
                state.collect(world.create_item(f"Necrobinder Progressive Starter {second}"), prevent_sweep=True)
                self.assertNotIn(synergy, rule.power_adjustments(state))
