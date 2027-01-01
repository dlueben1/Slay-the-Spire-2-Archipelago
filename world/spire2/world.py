import logging
import re
import string
import typing
from copy import deepcopy
from math import ceil
from typing import List, Optional, Any

from BaseClasses import CollectionState, Item, Location, Region, MultiWorld, ItemClassification
from Options import OptionError
from worlds.AutoWorld import World
from .regions import create_regions
from .rules import FALLBACK_REASON, is_sparse, select_logic, set_rules
from . import rules_old
from .logic_table import (CHEST_GOLD_ITEMS, COMBAT_GOLD_ITEMS, PATH_RELIC_REWARDS, REGIONS, RELIC_POWER,
                          SMITH_POWER_BY_TIER, card_reward_strength, card_reward_table, card_rewards_needed)
from .web_world import SlayTheSpire2Web
from .characters import (CharacterConfig, character_list, vanilla_character_ids, character_registry,
                         registered_character_blocks, unique_character_ids, character_identity,
                         needs_generic_block)
from .constants import NUM_CUSTOM, ASCENSION_LIST, CHAR_OFFSET, GENERIC_CHARACTER_BLOCKS
from .items import (item_table, chars_to_items, bonus_item_table, ItemType, base_event_item_pairs, ItemData,
                    item_groups, BONUS_ENCHANTMENT_TIERS, BONUS_ENCHANTMENT_VALUES, BONUS_MAX_HP_LIMIT,
                    normalize_bonus_enchantment, parse_bonus_card_pool, SIGHTS)
from .locations import (location_table, MAX_CARD_REWARDS, loc_ids_to_data, LocationData, LocationType,
                        create_location_data)
from .options import Spire2Options

COMBAT_GOLD_ITEM_COUNT = COMBAT_GOLD_ITEMS
CHEST_GOLD_ITEM_COUNT = CHEST_GOLD_ITEMS
ELITE_GOLD_ITEM_COUNT = 9
BOSS_GOLD_ITEM_COUNT = 2
# Gold Sanity has more locations than gold items (Elite Gold 6 and 7 have no gold of their own).
# Filler takes the rest, so the gold budget stays the same.
GOLD_SANITY_FILLER_COUNT = (
    sum(1 for data in create_location_data() if data.type == LocationType.Gold)
    - (COMBAT_GOLD_ITEM_COUNT + ELITE_GOLD_ITEM_COUNT + CHEST_GOLD_ITEM_COUNT + BOSS_GOLD_ITEM_COUNT)
)
assert GOLD_SANITY_FILLER_COUNT >= 0, "Gold Sanity has more gold items than locations"

SPARSE_SHOP_ITEM_TYPES = {ItemType.SHOP_CARD, ItemType.SHOP_NEUTRAL, ItemType.SHOP_RELIC, ItemType.SHOP_POTION,
                          ItemType.SHOP_REMOVE}


def sparse_placement_rank(item: 'SlayTheSpire2Item') -> int:
    """When fill should place this progression item in a sparse world; lower ranks go first.

    Items placed first are placed while nearly every other item is still held, so they can take
    the late checks. Card Rewards, which matter least one at a time, should take those. Support
    that early gates need goes last, when only early checks are still reachable.
    """
    item_type = item.item_data.type
    if item_type == ItemType.CARD_REWARD:
        return 0
    if item_type in (ItemType.RELIC, ItemType.RARE_CARD_REWARD) or item_type in SPARSE_SHOP_ITEM_TYPES:
        return 1
    if item.name.endswith(" Progressive Smith"):
        return 2
    if item_type == ItemType.PROGRESSIVE_ANCIENT:
        return 3
    if item.name.endswith(" Progressive Rest"):
        return 4
    # Unlocks and anything else.
    return 5


def validate_bonus_entry(bonus_type: str, selector: dict) -> None:
    """Rejects bonus entries the client could not honour. Relic and card names are checked by the
    client, which knows the game's relics and cards; the rest is checked here."""
    pools = selector.get("Pools")
    value = selector.get("Value")
    if bonus_type == "MAX_HP":
        amount = int(value) if isinstance(value, int) or (isinstance(value, str) and value.isdigit()) else None
        if pools is not None or amount is None or not 1 <= amount <= BONUS_MAX_HP_LIMIT:
            raise OptionError(f"A MAX_HP bonus item needs a Value from 1 to {BONUS_MAX_HP_LIMIT}.")
    elif bonus_type in ("ENCHANTMENT", "ENCHANTED_CARDS"):
        if pools is not None:
            unknown = [pool for pool in pools if pool not in BONUS_ENCHANTMENT_TIERS]
            if unknown:
                raise OptionError(
                    f"Unknown {bonus_type} pools {unknown}. "
                    f"Supported pools: {', '.join(BONUS_ENCHANTMENT_TIERS)}"
                )
        elif not isinstance(value, str) or normalize_bonus_enchantment(value) not in BONUS_ENCHANTMENT_VALUES:
            raise OptionError(
                f"Unknown {bonus_type} enchantment '{value}'. "
                f"Supported enchantments: {', '.join(BONUS_ENCHANTMENT_VALUES.values())}"
            )
    elif bonus_type == "CARDS":
        if pools is not None:
            for pool in pools:
                try:
                    parse_bonus_card_pool(pool)
                except ValueError as reason:
                    raise OptionError(f"CARDS bonus pool '{pool}' is not valid: {reason}.") from None
        elif not isinstance(value, str):
            raise OptionError("A CARDS bonus item's Value must be a card name, not a number.")
    elif isinstance(value, int):
        raise OptionError(f"A {bonus_type} bonus item's Value must be a relic name, not a number.")


class SlayTheSpire2Item(Item):
    game = "Slay the Spire II"

    def __init__(self, item_data: ItemData, name: str, classification: ItemClassification, code: Optional[int], player: int):
        super().__init__(name, classification, code, player)
        self.item_data = item_data


class SlayTheSpire2Location(Location):
    game = "Slay the Spire II"


class SlayTheSpire2World(World):
    game = "Slay the Spire II"
    web = SlayTheSpire2Web()
    options_dataclass = Spire2Options
    options: Spire2Options
    # Named modded characters use ID blocks from 200, so IDs can reach 1,000,000 and above.
    compat_flag = 4
    origin_region_name = "Neow's Room"

    # Build the final Item Table
    item_name_to_id = {
        name: data.code for name, data in item_table.items()
    }
    item_name_groups = item_groups

    ut_can_gen_without_yaml = True

    location_name_to_id = location_table
    # No location groups beyond Archipelago's built-in "Everywhere". Act groups had to leave out numbered card
    # rewards, whose act depends on options, yet they still made up most of the data package.

    filler_universal: dict[str, int]
    filler_characters: dict[str, dict[str, int]]
    filler_fallbacks: dict[str, str]

    def __init__(self, mw: MultiWorld, player: int):
        super().__init__(mw, player)
        self.characters: List[CharacterConfig] = []
        self.modded_num: int = 0
        self.modded_chars: List[CharacterConfig] = []
        self.total_shop_locations: int = 0
        self.total_shop_items: int = 0
        self.effective_logic = "new"
        self.logic_fallback_reason = None

    def generate_early(self) -> None:
        if hasattr(self.multiworld, 're_gen_passthrough'):
            self._setup_ut(self.multiworld.re_gen_passthrough[self.game])
            return
        if self.options.use_advanced_characters.value == 0:
            self._handle_basic_chars()
        else:
            self._handle_advanced_chars()

        if not self.characters:
            raise OptionError("At least one character must be configured")
        if self.options.include_floor_checks.value == 0:
            # Progressive starter items replace floor-check filler. Without those locations there
            # is no filler budget for them, so disable global and per-character settings.
            self.options.progressive_starter_card.value = 0
            self.options.progressive_starter_relic.value = 0
            for config in self.characters:
                config.progressive_starter_card = False
                config.progressive_starter_relic = False
            # Sight items take the same filler budget. Turn the challenges off rather than only
            # leaving the items out, because slot data would otherwise hide things for good.
            self.options.hidden_intents.value = 0
            self.options.hidden_health.value = 0
            self.options.hidden_piles.value = 0
            self.options.hidden_map.value = 0
            self.options.hidden_cards.value = 0
            self.options.hidden_relics.value = 0
            # Draft tokens as well; the shop still has the ones runs earn.
            self.options.draft_tokens.value = 0
            self.options.temporary_draft_tokens.value = 0
        names = {config.official_name for config in self.characters}
        if len(names) != len(self.characters):
            raise OptionError(f"Found duplicate characters: {[c.official_name for c in self.characters]}")
        if not any(not config.locked for config in self.characters):
            raise OptionError("No character started unlocked!")
        generic_chars = [config for config in self.characters if config.char_offset in GENERIC_CHARACTER_BLOCKS]
        if len(generic_chars) > NUM_CUSTOM:
            raise OptionError(
                f"StS 2 only supports {NUM_CUSTOM} characters without a predefined name; "
                f"got {len(generic_chars)}: {[c.option_name for c in generic_chars]}"
            )
        self.total_shop_items = (self.options.shop_card_slots.value + self.options.shop_neutral_card_slots.value +
                                 self.options.shop_relic_slots.value + self.options.shop_potion_slots.value)
        self.total_shop_locations = self.total_shop_items + (3 if self.options.shop_remove_slots else 0)
        if self.total_shop_locations <= 0:
            self.options.shop_sanity.value = 0
        select_logic(self)
        if self.logic_fallback_reason:
            logging.info("Slay the Spire II player %s: %s", self.player, self.logic_fallback_reason)
        num_chars_goal = self.options.num_chars_goal.value
        if num_chars_goal > len(self.characters):
            self.options.num_chars_goal.value = 0
        if not self.options.include_floor_checks:
            # Give sparse starts enough support to open Mid Act 1.
            # Mixing cards and relics meets the power/card floor within the available checks;
            # ordinary cards alone can fill every opening slot and still fall short.
            early_items = self.multiworld.early_items[self.player]
            if self.effective_logic == "old":
                # Old logic's Mid Act 1 needs 3 power. It values a half-shuffled Card Reward at 2,
                # so one Card Reward and one Relic use the same two early slots as two Relics.
                cards, relics = (1, 2) if self.options.shuffle_all_cards else (1, 1)
            else:
                mid_act_1 = REGIONS["Mid Act 1"]
                power = mid_act_1.power_for(bool(self.options.seeded))
                if self.options.campfire_sanity:
                    # The opening holds a Rest but no Smith, so Mid Act 1 charges its smith share.
                    power += SMITH_POWER_BY_TIER[0] * mid_act_1.smith
                vanilla_cards = 0 if self.options.shuffle_all_cards else mid_act_1.vanilla_card_strength
                table = card_reward_table(bool(self.options.shuffle_all_cards))
                cards = card_rewards_needed(table, mid_act_1.minimum_cards - vanilla_cards)
                card_strength = card_reward_strength(table, cards) + vanilla_cards
                # Relics past those a run can claim in Mid Act 1 do not help; Card Rewards make up
                # the rest.
                claimable = self.options.relic_rewards_available_anytime.value + PATH_RELIC_REWARDS["Mid Act 1"]
                relics = min(max(0, ceil((power - card_strength) / RELIC_POWER)), claimable)
                cards = card_rewards_needed(table, max(mid_act_1.minimum_cards, power - relics * RELIC_POWER)
                                            - vanilla_cards)
            for config in self.characters:
                if config.locked:
                    continue
                if cards:
                    early_items[f"{config.name} Card Reward"] = cards
                early_items[f"{config.name} Relic"] = relics
                if self.options.campfire_sanity:
                    early_items[f"{config.name} Progressive Rest"] = 1
                if self.options.neow_sanity:
                    early_items[f"{config.name} Progressive Ancient"] = 1
        # for weight in self.options.trap_weights.values():
        #     if weight > 0:
        #         break
        # else:
        #     self.options.trap_chance.value = 0

    def _get_unlocked_char(self, characters: List[str]) -> Optional[str]:
        if len(characters) <= 0:
            raise OptionError("At least one character must be selected.")
        locked_opt = self.options.lock_characters.value
        unlocked_char = None
        if locked_opt == 1:
            unlocked_char = self.random.choice([x for x in characters])
        elif locked_opt == 2:
            unlocked_char_value = self.options.unlocked_character.value
            # Convert to string if it's an int index
            if isinstance(unlocked_char_value, int):
                unlocked_char_value = character_list[unlocked_char_value]

            # If unlocked_character is empty string (meaning "any"), randomly select from available characters
            if unlocked_char_value == "":
                unlocked_char = self.random.choice([x for x in characters])
            else:
                # Validate that the selected character is in the configured characters list
                for char in characters:
                    if character_identity(char) == character_identity(unlocked_char_value):
                        return char
                # We really shouldn't be able to get here anymore...but if we do, let us know, because it means this logic needs more work...
                raise OptionError(
                    f"Configured {unlocked_char_value} as the first unlocked character, but was not one of: {characters}")
        return unlocked_char

    def _select_character_names(self, char_options: List[str], unlocked_char: Optional[str]) -> List[str]:
        num_rand_chars = self.options.pick_num_characters.value
        if num_rand_chars == 0 or num_rand_chars >= len(char_options):
            selected_chars = list(char_options)
        else:
            remaining = list(char_options)
            if unlocked_char is not None:
                remaining.remove(unlocked_char)
                selected_chars = [unlocked_char] + self.random.sample(remaining, k=num_rand_chars - 1)
            else:
                selected_chars = self.random.sample(remaining, k=num_rand_chars)

        # Only characters without a vanilla or predefined block use the limited generic blocks.
        generic_chars = [char for char in selected_chars if needs_generic_block(char)]
        excess = len(generic_chars) - NUM_CUSTOM
        if excess > 0:
            supported_chars = [char for char in char_options
                               if not needs_generic_block(char) and char not in selected_chars]
            # A random subset may substitute unselected vanilla or predefined characters to meet the cap.
            # Never silently reduce the requested roster or remove its fixed unlocked character.
            if num_rand_chars == 0 or len(supported_chars) < excess:
                raise OptionError(f"StS 2 supports at most {NUM_CUSTOM} selected characters without a "
                                  "predefined name; reduce the roster or Pick Number of Characters")
            candidates = [char for char in generic_chars if char != unlocked_char]
            for char in self.random.sample(candidates, k=excess):
                selected_chars.remove(char)
            selected_chars.extend(self.random.sample(supported_chars, k=excess))

        # Sampling chooses membership, not numbering. Keep the candidates' relative YAML order.
        selected = set(selected_chars)
        return [char for char in char_options if char in selected]

    @staticmethod
    def _character_assignments(selected_chars: List[str]):
        modded_num = 0
        generic_num = 0
        for option_name in selected_chars:
            character_id = option_name.casefold()
            mod_num = 0
            if character_id not in vanilla_character_ids:
                modded_num += 1
                mod_num = modded_num
            block = registered_character_blocks.get(character_id)
            if block is None:
                generic_num += 1
                block = GENERIC_CHARACTER_BLOCKS[generic_num - 1]
            yield option_name, character_registry[block].name, block, mod_num

    def _handle_basic_chars(self) -> None:
        char_options = unique_character_ids(
            sorted(self.options.characters.value) + self.options.modded_characters.value)
        ascension_down: typing.Set[str] = self.options.ascension_down.value
        ascension: typing.Set[str] = self.options.ascension.value
        ascension = self._to_ascensions(ascension)
        ascension_down = self._to_ascension_downs(ascension_down, ascension)
        if self.options.include_floor_checks.value == 0:
            ascension_down = set()
        ascension_down = ascension.intersection(ascension_down)

        seeds = {
            option_name: "".join(self.random.choice(string.ascii_letters) for _ in range(16))
            for option_name in char_options
        } if self.options.seeded else {}

        unlocked_char = self._get_unlocked_char(char_options)
        selected_chars = self._select_character_names(char_options, unlocked_char)
        configs = []
        for option_name, name, char_offset, mod_num in self._character_assignments(selected_chars):
            locked = unlocked_char is not None and unlocked_char.lower() != option_name.lower()
            configs.append(CharacterConfig(
                name,
                option_name,
                char_offset,
                mod_num,
                seeds.get(option_name, ""),
                locked,
                ascension=ascension,
                ascension_down=ascension_down,
                progressive_starter_card=self.options.progressive_starter_card.value,
                progressive_starter_relic=self.options.progressive_starter_relic.value,
            ))
        self.characters = configs
        self.modded_chars = [config for config in self.characters if config.mod_num > 0]
        self.modded_num = len(self.modded_chars)


    @staticmethod
    def _to_ascensions(ascensions: typing.Set[str]) -> typing.Set[str]:
        ret = set()
        if len(ascensions) == 1:
            try:
                number = int(next(iter(ascensions)))
                for i in range(0, number):
                    ret.add(ASCENSION_LIST[i].lower())
                return ret
            except (TypeError, ValueError, IndexError):
                return {asc.lower() for asc in ascensions}

        for asc in ascensions:
            try:
                number = int(asc)
                ret.add(ASCENSION_LIST[number - 1].lower())
            except (TypeError, ValueError, IndexError):
                ret.add(asc.lower())
        return ret

    @staticmethod
    def _to_ascension_downs(ascension_downs: typing.Set[str], ascensions: typing.Set[str]) -> typing.Set[str]:
        ret = set()
        if len(ascension_downs) == 1:
            try:
                number = int(next(iter(ascension_downs)))
                asc_list = ASCENSION_LIST[::-1]
                count = 0
                for i in range(0, len(asc_list)):
                    asc = asc_list[i].lower()
                    if asc in ascensions:
                        ret.add(asc_list[i].lower())
                        count += 1
                    if count >= len(ascensions) or count >= number:
                        break
                return ret
            except (TypeError, ValueError, IndexError):
                return {asc.lower() for asc in ascension_downs}

        for asc in ascension_downs:
            try:
                number = int(asc)
                ret.add(ASCENSION_LIST[number - 1].lower())
            except (TypeError, ValueError, IndexError):
                ret.add(asc.lower())
        return ret


    def _handle_advanced_chars(self) -> None:
        advanced_chars = list(self.options.advanced_characters.keys())
        char_options = unique_character_ids(advanced_chars)
        if len(char_options) != len(advanced_chars):
            raise OptionError("Advanced Characters contains duplicate character IDs (case-insensitive)")
        if char_options != advanced_chars:
            raise OptionError("Advanced character IDs must not have leading or trailing whitespace")
        include_ascension_down = self.options.include_floor_checks.value != 0
        seeds = {
            option_name: "".join(self.random.choice(string.ascii_letters) for _ in range(16))
            for option_name in char_options
        } if self.options.seeded else {}

        unlocked_char = self._get_unlocked_char(char_options)
        selected_chars = self._select_character_names(char_options, unlocked_char)
        configs = []
        for option_name, name, char_offset, mod_num in self._character_assignments(selected_chars):
            options = self.options.advanced_characters[option_name]
            locked = unlocked_char is not None and unlocked_char.lower() != option_name.lower()
            ascension = self._to_ascensions(options['ascension'])
            ascension_down = self._to_ascension_downs(options['ascension_down'], ascension)
            if not include_ascension_down:
                ascension_down = set()
            ascension_down = ascension.intersection(ascension_down)
            configs.append(CharacterConfig(
                name,
                option_name,
                char_offset,
                mod_num,
                seeds.get(option_name, ""),
                locked,
                ascension=ascension,
                ascension_down=ascension_down,
                progressive_starter_card=options.get(
                    'progressive_starter_card', self.options.progressive_starter_card.value),
                progressive_starter_relic=options.get(
                    'progressive_starter_relic', self.options.progressive_starter_relic.value),
            ))
        self.characters = configs
        self.modded_chars = [config for config in self.characters if config.mod_num > 0]
        self.modded_num = len(self.modded_chars)

    def create_regions(self) -> None:
        create_regions(self, self.player)
        # Region creation already follows character/act/stage order, including shop branches.
        self._ut_region_order = {region.name: index for index, region in enumerate(self.get_regions())}

    def custom_ut_sort(self, region_label: str, location_label: str) -> str:
        region_order = self._ut_region_order.get(region_label, len(self._ut_region_order))
        def pad_number(match: re.Match[str]) -> str:
            return match.group().zfill(10)

        # UT may append a modded-character alias; retain it while sorting check numbers naturally.
        location_key = re.sub(r"\d+", pad_number, location_label.casefold())
        return f"{region_order:04d}:{location_key}"

    def create_region(
            self,
            player: int,
            prefix: Optional[str],
            name: str,
            config: CharacterConfig,
            locations: list[str] | None = None,
            exits: list[str] | None = None,
    ):
        ret = Region(f"{prefix} {name}" if prefix is not None else name, player, self.multiworld)
        locs: dict[str, Optional[int]] = dict()
        for location in locations or ():
            loc_name = f"{prefix} {location}" if prefix is not None else location
            loc_id = location_table.get(loc_name, 0)
            loc_data = loc_ids_to_data.get(loc_id, None)
            if self._should_include_location(loc_data, config):
                locs[loc_name] = loc_id
        if locations:
            ret.add_locations(locs, SlayTheSpire2Location)
        for destination in exits or ():
            exit_name = f"{prefix} {destination}" if prefix is not None else destination
            ret.create_exit(exit_name)
        return ret

    # Creates individual items based on the item table
    def create_item(self, name: str) -> SlayTheSpire2Item:
        data = item_table[name]
        item_id = data.code
        classification = data.classification
        if self.effective_logic == 'new' and name.endswith((' Elite Gold', ' Boss Gold')) and not self.options.gold_sanity:
            # New logic counts Elite and Boss Gold only with Gold Sanity, for shop choices and each
            # act's shop gold; legacy boss gates still need it.
            classification = ItemClassification.useful
        elif name.endswith(' Chest Gold') and (self.effective_logic != 'new' or not self.options.gold_sanity):
            # New logic counts Chest Gold like Elite Gold with Gold Sanity; old logic never does.
            classification = ItemClassification.useful
        return SlayTheSpire2Item(data, name, classification, item_id, self.player)

    def build_filler_pools(self) -> None:
        """Cache positive per-item weights and character-specific gold fallbacks.

        Also called lazily when AP requests replacement filler before create_items.
        """
        trap_weights = {
            "Weak Trap": self.options.weak_trap_weight.value,
            "Frail Trap": self.options.frail_trap_weight.value,
            "Vulnerable Trap": self.options.vulnerable_trap_weight.value,
            "No Draw Trap": self.options.no_draw_trap_weight.value,
            "Tangled Trap": self.options.tangled_trap_weight.value,
            "Vakuu Trap": self.options.vakuu_trap_weight.value,
            "Confused Trap": self.options.confused_trap_weight.value,
            "Sloth Trap": self.options.sloth_trap_weight.value,
            "Dazed Trap": self.options.dazed_trap_weight.value,
        }
        self.trap_weights = {name: weight for name, weight in trap_weights.items() if weight > 0}
        if self.options.trap_chance.value > 0 and not self.trap_weights:
            raise OptionError("Trap Chance is greater than 0, but all trap weights are None. "
                              "Enable a trap weight or set Trap Chance to 0.")

        # --- Universal (buff) item pools ---
        # Map each universal item name to its configured option weight value.
        # These items are character-agnostic: they can apply to any character's run.
        universal_item_option_map = {
            "Free Attack": self.options.free_attack_filler_weight.value,
            "Free Power": self.options.free_power_filler_weight.value,
            "Free Skill": self.options.free_skill_filler_weight.value,
            "Dexterity": self.options.dexterity_filler_weight.value,
            "Strength": self.options.strength_filler_weight.value,
            "Plating": self.options.plating_filler_weight.value,
            "Friendship": self.options.friendship_filler_weight.value,
            "Post-Combat Card Upgrade": self.options.post_combat_card_upgrade_filler_weight.value,
            "Post-Combat Card Removal": self.options.post_combat_card_removal_filler_weight.value,
            "Additional Card Reward": self.options.additional_card_reward_filler_weight.value,
            "Buffer": self.options.buffer_filler_weight.value,
            "Vigor": self.options.vigor_filler_weight.value,
            "Thorns": self.options.thorns_filler_weight.value,
            "Artifact": self.options.artifact_filler_weight.value,
        }

        self.filler_universal = {
            name: weight for name, weight in universal_item_option_map.items() if weight > 0
        }
        self.filler_characters = {}
        self.filler_fallbacks = {}
        for config in self.characters:
            gold_weights = {}
            for name, data in chars_to_items[config.name].items():
                if data.type != ItemType.GOLD or data.classification != ItemClassification.filler:
                    continue
                if "One Gold" in name:
                    self.filler_fallbacks[config.name] = name
                    weight = self.options.one_gold_filler_weight.value
                elif "Five Gold" in name:
                    weight = self.options.five_gold_filler_weight.value
                else:
                    continue
                if weight > 0:
                    gold_weights[name] = weight
            self.filler_characters[config.name] = gold_weights

    def get_filler_item(self, character: Optional[str] = None) -> str:
        """Roll for a trap, then draw by item weight within the selected category.

        Ordinary filler includes only the selected character's gold.

        A high item has five times the probability of a low item regardless of how
        many other items share either weight. Zero-weight items are excluded.
        """
        if not hasattr(self, 'filler_universal'):
            self.build_filler_pools()
        if self.options.trap_chance.value > 0 and self.random.randrange(100) < self.options.trap_chance.value:
            return self.random.choices(list(self.trap_weights), weights=list(self.trap_weights.values()), k=1)[0]
        if character is None and self.characters:
            character = self.random.choice(self.characters).name

        weights = self.filler_universal | self.filler_characters.get(character, {})
        if not weights:
            return self.filler_fallbacks.get(character, "Ironclad One Gold")
        return self.random.choices(list(weights), weights=list(weights.values()), k=1)[0]

    def get_filler_item_name(self) -> str:
        """AP framework entry point for fill and item-link replacements."""
        return self.get_filler_item()

    def create_items(self) -> None:
        # Pre-compute filler item pools once here so `get_filler_item()` is just a simple lookup
        self.build_filler_pools()

        pool = []
        filler_counts: list[tuple[CharacterConfig, int]] = []
        card_reward_count = MAX_CARD_REWARDS if self.options.shuffle_all_cards.value else MAX_CARD_REWARDS // 2
        for config in self.characters:
            # ascension_downs = min(config.ascension_down, config.ascension)
            for name, data in chars_to_items[config.name].items():
                amount = 0
                if ItemType.CARD_REWARD == data.type:
                    amount = card_reward_count
                # elif ItemType.RARE_CARD_REWARD == data.type or ItemType.BOSS_RELIC == data.type:
                elif ItemType.RARE_CARD_REWARD == data.type:
                    amount = 2
                elif ItemType.PROGRESSIVE_ANCIENT == data.type:
                    amount = 2 if self.options.neow_sanity.value == 0 else 3
                elif ItemType.RELIC == data.type:
                    amount = 10
                elif ItemType.PROGRESSIVE_STARTER_CARD == data.type:
                    amount = 2 if config.progressive_starter_card else 0
                elif ItemType.PROGRESSIVE_STARTER_RELIC == data.type:
                    amount = 2 if config.progressive_starter_relic else 0
                elif ItemType.CAMPFIRE == data.type:
                    if self.options.campfire_sanity.value != 0:
                        amount = 3
                elif ItemType.CHAR_UNLOCK == data.type:
                    if self.options.lock_characters.value != 0 and config.locked:
                        amount = 1
                    else:
                        self.push_precollected(self.create_item(name))
                elif ItemType.GOLD == data.type:
                    if self.options.gold_sanity.value != 0:
                        if 'Combat Gold' in name:
                            amount = COMBAT_GOLD_ITEM_COUNT
                        elif 'Chest Gold' in name:
                            amount = CHEST_GOLD_ITEM_COUNT
                        elif 'Elite Gold' in name:
                            amount = ELITE_GOLD_ITEM_COUNT
                        elif 'Boss Gold' in name:
                            amount = BOSS_GOLD_ITEM_COUNT
                elif ItemType.POTION == data.type:
                    if self.options.potion_sanity.value != 0:
                        amount = 9
                elif ItemType.ASCENSION_DOWN == data.type:
                    if self.options.include_floor_checks.value != 0:
                        # dumb math cause I've made this hard
                        base_item_code = data.code - (CHAR_OFFSET*config.char_offset)
                        amount = 1 if ASCENSION_LIST[base_item_code - 19].lower() in config.ascension_down else 0
                elif self.options.shop_sanity.value != 0:
                    if ItemType.SHOP_CARD == data.type:
                        amount = self.options.shop_card_slots.value
                    elif ItemType.SHOP_NEUTRAL == data.type:
                        amount = self.options.shop_neutral_card_slots.value
                    elif ItemType.SHOP_RELIC == data.type:
                        amount = self.options.shop_relic_slots.value
                    elif ItemType.SHOP_POTION == data.type:
                        amount = self.options.shop_potion_slots.value
                    elif ItemType.SHOP_REMOVE == data.type and self.options.shop_remove_slots.value != 0:
                        amount = 3
                pool.extend(
                    self.create_item(name)
                    for _ in range(amount)
                )

            if self.options.include_floor_checks.value:

                # remaining_checks = 51 - ascension_downs
                remaining_checks = 48 - len(config.ascension_down)
                if 'DoubleBoss'.lower() in config.ascension and 'DoubleBoss'.lower() not in config.ascension_down:
                    remaining_checks += 1

                # Generate filler items for floor checks using the weighted filler system
                progressive_starter_items = (
                    (2 if config.progressive_starter_card else 0) +
                    (2 if config.progressive_starter_relic else 0)
                )
                filler_num = remaining_checks - progressive_starter_items
                filler_counts.append((config, filler_num))
            if self.options.gold_sanity.value and GOLD_SANITY_FILLER_COUNT:
                filler_counts.append((config, GOLD_SANITY_FILLER_COUNT))
            # Pair up our event locations with our event items
            for base_event, base_item in base_event_item_pairs.items():
                event = f"{config.name} {base_event}"
                item = f"{config.name} {base_item}"
                item_data = item_table[item]
                event_item = SlayTheSpire2Item(item_data, item, item_data.classification, item_data.code, self.player)
                self.multiworld.get_location(event, self.player).place_locked_item(event_item)

        bonus_item_names = []
        for bonus_entry in self.options.bonus_items.value:
            bonus_type = next(iter(bonus_entry))
            bonus_data = bonus_item_table.get(bonus_type)
            if bonus_data is None:
                raise OptionError(
                    f"Unknown Bonus Items type '{bonus_type}'. "
                    f"Supported types: {', '.join(sorted(bonus_item_table))}"
                )
            validate_bonus_entry(bonus_type, bonus_entry[bonus_type])
            bonus_item_names.append(bonus_data.item_name)
        # Challenge items take filler slots the same way Bonus Items do.
        for sight_item, _, hidden_option in SIGHTS:
            bonus_item_names += [sight_item] * getattr(self.options, hidden_option).value
        if self.options.draft_shop.value:
            bonus_item_names += ["Draft Token"] * self.options.draft_tokens.value
            bonus_item_names += ["Temporary Draft Token"] * self.options.temporary_draft_tokens.value

        available_filler_slots = sum(count for _, count in filler_counts)
        if len(bonus_item_names) > available_filler_slots:
            raise OptionError(
                f"Configured {len(bonus_item_names)} Bonus Items, challenge items and draft tokens, but only "
                f"{available_filler_slots} filler slots are available."
            )

        pool.extend(self.create_item(name) for name in bonus_item_names)
        bonus_slots_remaining = len(bonus_item_names)
        for config, filler_count in filler_counts:
            consumed_slots = min(bonus_slots_remaining, filler_count)
            bonus_slots_remaining -= consumed_slots
            for _ in range(filler_count - consumed_slots):
                pool.append(self.create_item(self.get_filler_item(character=config.name)))

        self.multiworld.itempool += pool
        self.shuffle_bonus_items()

    def shuffle_bonus_items(self) -> None:
        """Shuffles the Bonus Items entries within each kind, once per seed. The client gives the
        Nth copy found of a kind that kind's Nth entry, so a YAML would otherwise hand out its
        entries in the order they were written, every seed. Each kind keeps its places in the list.
        Called after the item pool is built, so the extra draw does not move the filler rolls."""
        entries = self.options.bonus_items.value
        entries_by_kind: dict[str, list] = {}
        for entry in entries:
            entries_by_kind.setdefault(next(iter(entry)), []).append(entry)
        for kind_entries in entries_by_kind.values():
            self.random.shuffle(kind_entries)
        self.options.bonus_items.value = [entries_by_kind[next(iter(entry))].pop() for entry in entries]

    def _should_include_location(self, data: Optional[LocationData], config: CharacterConfig) -> bool:
        if data is None:
            return True
        if data.type == LocationType.Floor and self.options.include_floor_checks == 0:
            return False
        elif data.type == LocationType.Campfire and self.options.campfire_sanity == 0:
            return False
        elif data.type == LocationType.Ancient:
            if self.options.neow_sanity == 0 and "Ancient Act 1" in data.name:
                return False
            return True
        elif data.type == LocationType.Shop:
            if self.options.shop_sanity.value == 0:
                return False
            total_shop = self.total_shop_locations
            return total_shop >= data.id - 36
        elif data.type == LocationType.Start and (self.options.lock_characters.value == 0 or not config.locked):
            return False
        elif data.type == LocationType.Gold and self.options.gold_sanity.value == 0:
            return False
        elif data.type == LocationType.Potion and self.options.potion_sanity.value == 0:
            return False
        return True

    def collect(self, state: CollectionState, item: Item) -> bool:
        if self.effective_logic == "old":
            return rules_old.collect(self, state, item)
        return super().collect(state, item)

    def remove(self, state: CollectionState, item: Item) -> bool:
        if self.effective_logic == "old":
            return rules_old.remove(self, state, item)
        return super().remove(state, item)

    def write_spoiler_header(self, spoiler_handle) -> None:
        spoiler_handle.write(f"Effective logic: {self.effective_logic}\n")
        if self.logic_fallback_reason:
            spoiler_handle.write(f"Logic fallback: {self.logic_fallback_reason}\n")

    def set_rules(self) -> None:
        set_rules(self)

    def fill_hook(self, progitempool: List[Item], usefulitempool: List[Item], filleritempool: List[Item],
                  fill_locations: List[Location]) -> None:
        # A sparse world on new logic has about one location per item. Fill takes each player's
        # items from the end of this pool, so order this world's own items by placement rank,
        # within the positions they already hold. Other players' items do not move.
        if self.effective_logic != "new" or not is_sparse(self.options):
            return
        positions = [index for index, item in enumerate(progitempool) if item.player == self.player]
        # Python's sort is stable, so items of one rank keep their shuffled order.
        ordered = sorted((progitempool[index] for index in positions), key=sparse_placement_rank, reverse=True)
        for index, item in zip(positions, ordered):
            progitempool[index] = item

    def fill_slot_data(self) -> dict:
        slot_data = {
            "effective_logic": self.effective_logic,
            'characters': [
                c.to_dict() for c in self.characters
            ],
            'shop_sanity_options': {
                "card_slots": self.options.shop_card_slots.value,
                "neutral_slots": self.options.shop_neutral_card_slots.value,
                "relic_slots": self.options.shop_relic_slots.value,
                "potion_slots": self.options.shop_potion_slots.value,
                "card_remove": self.options.shop_remove_slots != 0,
                "costs": self.options.shop_sanity_costs.value,
            },
            "shop_card_weights": self.shop_card_weights(),
            "shop_relic_weights": self.shop_relic_weights(),
            "shop_potion_weights": self.shop_potion_weights(),
            # Keep the wire key for clients; Archipelago loads world_version from archipelago.json.
            "mod_compat_version": self.world_version.as_simple_string(),
            "CompatFlag": self.compat_flag,
            "required_game_features": self.required_game_features(),
        }
        slot_data.update(self.options.as_dict(
            "lock_characters",
            "seeded",
            "run_modifiers",
            "boons",
            "enemy_hp_scaling",
            "enemy_damage_scaling",
            "dread_mode",
            "blitz_merchant_chance",
            "num_chars_goal",
            "shuffle_all_cards",
            "strict_card_rewards",
            "hidden_intents",
            "hidden_health",
            "hidden_piles",
            "hidden_map",
            "hidden_cards",
            "hidden_relics",
            "sight_bonuses",
            "include_floor_checks",
            "neow_sanity",
            "ancient_relic_location",
            "ancient_relic_pool",
            "relic_rewards_available_anytime",
            "remove_op_relics",
            "events_in_any_act",
            "draft_shop",
            "release_on_victory",
            "shop_sanity",
            "potion_sanity",
            "gold_sanity",
            "campfire_sanity",
            "progressive_starter_card",
            "progressive_starter_relic",
            "bonus_items",
            "death_link",
            "enable_death_fragments",
            "death_link_damage_percent",
        ))
        return slot_data

    def required_game_features(self) -> list[str]:
        """Game features this slot's settings need that only some supported game versions have.

        A client whose game build lacks one still connects, plays without that setting and
        tells the player. An option names its
        feature in a required_game_feature attribute, and counts while its value is set.
        """
        features = set()
        for option_name in self.options_dataclass.type_hints:
            option = getattr(self.options, option_name)
            feature = getattr(option, "required_game_feature", None)
            if feature and option.value:
                features.add(feature)
        return sorted(features)

    def shop_card_weights(self) -> dict[str, int]:
        """Weights for the kinds of card a random shop slot can hold."""
        return self.active_shop_weights(self.options.random_shop_cards, {
            "attack": self.options.shop_attack_weight.value,
            "skill": self.options.shop_skill_weight.value,
            "power": self.options.shop_power_weight.value,
            "common": self.options.shop_common_weight.value,
            "uncommon": self.options.shop_uncommon_weight.value,
            "rare": self.options.shop_rare_weight.value,
            "colorless": self.options.shop_colorless_weight.value,
            "event": self.options.shop_event_weight.value,
        })

    def shop_relic_weights(self) -> dict[str, int]:
        """Weights for the kinds of relic a random shop slot can hold."""
        return self.active_shop_weights(self.options.random_shop_relics, {
            "common": self.options.shop_relic_common_weight.value,
            "uncommon": self.options.shop_relic_uncommon_weight.value,
            "rare": self.options.shop_relic_rare_weight.value,
            "shop": self.options.shop_relic_shop_weight.value,
            "event": self.options.shop_relic_event_weight.value,
            "ancient": self.options.shop_relic_ancient_weight.value,
        })

    def shop_potion_weights(self) -> dict[str, int]:
        """Weights for the kinds of potion a random shop slot can hold."""
        return self.active_shop_weights(self.options.random_shop_potions, {
            "common": self.options.shop_potion_common_weight.value,
            "uncommon": self.options.shop_potion_uncommon_weight.value,
            "rare": self.options.shop_potion_rare_weight.value,
            "otherclass": self.options.shop_potion_other_class_weight.value,
            "event": self.options.shop_potion_event_weight.value,
        })

    @staticmethod
    def active_shop_weights(enabled: Any, weights: dict[str, int]) -> dict[str, int]:
        """Empty keeps the vanilla shop layout, including when the option is on but every
        weight is none."""
        return weights if enabled and any(weights.values()) else {}

    @staticmethod
    def interpret_slot_data(slot_data: dict[str, Any]) -> Any:
        return slot_data

    def _setup_ut(self, slot_data: dict[str, Any]) -> None:
        # Reconstruct the generated mode; do not rerun fallback selection on tracker input.
        self.effective_logic = slot_data.get("effective_logic", "new")
        self.logic_fallback_reason = FALLBACK_REASON if self.effective_logic == "old" else None
        self.options.lock_characters.value = slot_data['lock_characters']
        # Seeded Run changes Act 1 power checks.
        self.options.seeded.value = slot_data['seeded']
        self.options.shop_card_slots.value = slot_data["shop_sanity_options"]["card_slots"]
        self.options.shop_remove_slots.value = slot_data["shop_sanity_options"]["card_remove"]
        self.options.shop_neutral_card_slots.value = slot_data["shop_sanity_options"]["neutral_slots"]
        self.options.shop_relic_slots.value = slot_data["shop_sanity_options"]["relic_slots"]
        self.options.shop_potion_slots.value = slot_data["shop_sanity_options"]["potion_slots"]
        self.options.shop_sanity_costs.value = slot_data["shop_sanity_options"]["costs"]
        for char_dict in slot_data['characters']:
            config = CharacterConfig(
                char_dict['name'],
                char_dict['option_name'],
                char_dict['char_offset'],
                char_dict['mod_num'],
                char_dict['seed'],
                char_dict['locked'],
                ascension=char_dict['ascension'],
                ascension_down=char_dict['ascension_down'],
                progressive_starter_card=bool(slot_data['include_floor_checks']) and char_dict.get(
                    'progressive_starter_card', slot_data['progressive_starter_card']),
                progressive_starter_relic=bool(slot_data['include_floor_checks']) and char_dict.get(
                    'progressive_starter_relic', slot_data['progressive_starter_relic']),
            )
            self.characters.append(config)
            if char_dict['mod_num'] > 0:
                self.modded_chars.append(config)
        self.total_shop_items = (self.options.shop_card_slots.value + self.options.shop_neutral_card_slots.value +
                                 self.options.shop_relic_slots.value + self.options.shop_potion_slots.value)
        self.total_shop_locations = self.total_shop_items + (3 if self.options.shop_remove_slots else 0)
        if self.total_shop_locations <= 0:
            self.options.shop_sanity.value = 0
        self.options.shuffle_all_cards.value = slot_data['shuffle_all_cards']
        self.options.include_floor_checks.value = slot_data['include_floor_checks']
        self.options.neow_sanity.value = slot_data['neow_sanity']
        self.options.ancient_relic_location.value = slot_data['ancient_relic_location']
        self.options.ancient_relic_pool.value = slot_data['ancient_relic_pool']
        self.options.relic_rewards_available_anytime.value = slot_data['relic_rewards_available_anytime']
        self.options.draft_shop.value = slot_data.get('draft_shop', 0)
        # Tokens take filler slots too, and logic ignores them.
        self.options.draft_tokens.value = 0
        self.options.temporary_draft_tokens.value = 0
        self.options.release_on_victory.value = slot_data['release_on_victory']
        self.options.campfire_sanity.value = slot_data['campfire_sanity']
        self.options.progressive_starter_card.value = slot_data['progressive_starter_card']
        self.options.progressive_starter_relic.value = slot_data['progressive_starter_relic']
        self.options.bonus_items.value = deepcopy(slot_data.get('bonus_items', []))
        # Sight items take filler slots, so a YAML's values could exceed what the seed generated with.
        for _, _, hidden_option in SIGHTS:
            getattr(self.options, hidden_option).value = slot_data.get(hidden_option, 0)
        # Logic counts the Sight Bonuses a slot left on; slots from before the option have none.
        self.options.sight_bonuses.value = set(slot_data.get('sight_bonuses', []))
        if self.options.include_floor_checks.value == 0:
            self.options.progressive_starter_card.value = 0
            self.options.progressive_starter_relic.value = 0
        self.options.shop_sanity.value = slot_data['shop_sanity']
        self.options.gold_sanity.value = slot_data['gold_sanity']
        self.options.potion_sanity.value = slot_data['potion_sanity']
        self.options.num_chars_goal.value = slot_data['num_chars_goal']
        if self.effective_logic == 'old':
            rules_old.restore_tracker_scoring(self)
        self.modded_num = len(self.modded_chars)
        self.location_id_to_alias: dict[int, str] = {}
        configs_by_block = {config.char_offset: config for config in self.characters}
        for location_id, data in loc_ids_to_data.items():
            block = location_id // CHAR_OFFSET + 1
            config = configs_by_block.get(block)
            # Named characters already have useful AP names. Generic slots retain the saved
            # internal-ID alias, including old seeds that assigned known mods generic blocks.
            if config is not None and character_registry[block].internal_id is None:
                self.location_id_to_alias[location_id] = f"{config.official_name} {data.name}"
