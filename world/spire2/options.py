import typing
from dataclasses import dataclass

from Options import OptionSet, OptionList, Range, Toggle, Visibility, Choice, TextChoice, OptionDict, \
    PerGameCommonOptions, OptionGroup, DeathLink as ArchipelagoDeathLink

from schema import Schema, Optional, And, Or

from .bingo_squares import BINGO_SQUARES
from .characters import PREDEFINED_CHARACTERS, character_list, unique_character_ids
from .constants import NUM_CUSTOM, ASCENSIONS

# Vanilla and predefined characters, plus every registered generic Custom Character block.
MAX_ROSTER_SIZE = len(character_list) + len(PREDEFINED_CHARACTERS) + NUM_CUSTOM


class Characters(OptionSet):
    """Enter the list of characters to play as.  Valid characters are:
        'Ironclad'
        'Silent'
        'Defect'
        'Regent'
        'Necrobinder'
        'Fool' (game beta branch only)"""
    display_name = "Characters"
    valid_keys = character_list
    default = ["Ironclad"]
    valid_keys_casefold = False

class ModdedCharacters(OptionList):
    """Modded characters to include when Advanced Characters is disabled. Enter each character's
    internal ID or a predefined display name, such as Watcher, Guardian, or Tectonic.
    Predefined characters, with their internal IDs and mods, are listed at
    https://github.com/dlueben1/Slay-the-Spire-2-Archipelago/blob/setup-docs-do-not-delete/docs/predefined-characters.md
    Any number of predefined characters can be present in the generated character set, but at
    most 20 characters without a predefined name.
    Duplicate aliases and IDs are removed, keeping the first occurrence. Predefined characters use their
    display names; other selected characters are numbered consecutively in YAML order.
    A larger candidate list is allowed when Pick Number of Characters selects a subset.

    If using a modded character:
    Predefined display names and internal IDs are matched case-insensitively.
    Unrecognised characters still require their full internal ID.

    If you don't know the exact ID to enter with the mod installed go to
    `Archipelago Settings -> Archipelago` to view a list of installed modded character IDs.

    Every configured character must be installed with the matching internal ID. The client
    rejects the AP connection if a configured character cannot be loaded.
    """
    display_name = "Modded Characters"
    default = []

    def __init__(self, value):
        super().__init__(unique_character_ids(list(value)))

class GoalNumChar(Range):
    """How many characters you need to complete a run with before you goal. 0, or a number larger than the
    generated set of characters, means all characters."""
    display_name = "Number of Characters to Goal"
    range_start = 0
    range_end = MAX_ROSTER_SIZE
    default = 0

class Goal(Choice):
    """What you need to do to goal.
    characters: win runs with Number of Characters to Goal characters.
    bingo: complete lines on a bingo board of challenges instead of winning with characters. The
    board only has challenges your characters and settings allow."""
    display_name = "Goal"
    option_characters = 0
    option_bingo = 1
    default = 0

class BingoSize(Range):
    """Squares per side of the bingo board, from 3 (9 squares) to 6 (36 squares). Every square is a
    check. Only used with the bingo goal."""
    display_name = "Bingo Board Size"
    range_start = 3
    range_end = 6
    default = 5

class BingoLines(Range):
    """How many complete lines (rows, columns or diagonals) you need to goal with bingo. A board has
    2 x size + 2 lines; a larger number is lowered to that. Only used with the bingo goal."""
    display_name = "Bingo Lines Needed"
    range_start = 1
    range_end = 14
    default = 2

class BingoVeryEasyWeight(Range):
    """How often bingo squares are Very Easy, weighed against the other difficulty weights. Very
    Easy squares happen in most runs, such as "Have 200 gold at once". 0 leaves them out. Only used
    with the bingo goal."""
    display_name = "Bingo Very Easy Weight"
    range_start = 0
    range_end = 100
    default = 20

class BingoEasyWeight(Range):
    """How often bingo squares are Easy (need a little attention), weighed against the other
    difficulty weights. 0 leaves them out. Only used with the bingo goal."""
    display_name = "Bingo Easy Weight"
    range_start = 0
    range_end = 100
    default = 30

class BingoMediumWeight(Range):
    """How often bingo squares are Medium (steer a run toward them; plain wins are here), weighed
    against the other difficulty weights. 0 leaves them out. Only used with the bingo goal."""
    display_name = "Bingo Medium Weight"
    range_start = 0
    range_end = 100
    default = 30

class BingoHardWeight(Range):
    """How often bingo squares are Hard (need a dedicated build or a strong run), weighed against
    the other difficulty weights. 0 leaves them out. Only used with the bingo goal."""
    display_name = "Bingo Hard Weight"
    range_start = 0
    range_end = 100
    default = 15

class BingoVeryHardWeight(Range):
    """How often bingo squares are Very Hard (a specific build, a restricted win or real luck),
    weighed against the other difficulty weights. 0 leaves them out. If your characters and settings
    don't have enough squares of a difficulty, the board is filled from the nearest ones. Only used
    with the bingo goal."""
    display_name = "Bingo Very Hard Weight"
    range_start = 0
    range_end = 100
    default = 5

class BingoTestSquares(OptionList):
    """Developer testing only: square keys (such as C-IR-M6) placed on the bingo board first, row
    by row, ignoring the roster, difficulty weights and conflicts. Any cells left over are dealt as usual."""
    display_name = "Bingo Test Squares"
    visibility = Visibility.none
    valid_keys = [square.key for square in BINGO_SQUARES]
    default = []

class PickNumberCharacters(Range):
    """Randomly select this many of the configured characters to generate for.
    0, or a number at least as large as the configured list, uses every configured character.
    For example, if "character" is configured to be:
        characters:
            - Ironclad
            - Silent
            - Defect
    and pick_num_characters is 2, one possible generated set is Ironclad and Defect.
    """
    display_name = "Pick Number of Characters"
    range_start = 0
    range_end = MAX_ROSTER_SIZE
    default = 0

class LockCharacters(Choice):
    """Whether characters must be unlocked by "Unlock [Char]" items in a multi-character run.
    unlocked makes every character available from the start.
    locked_random starts you with one random character; the others are unlock items.
    locked_fixed starts you with unlocked_character; the others are unlock items."""
    display_name = "Lock Characters"
    option_unlocked = 0
    option_locked_random = 1
    option_locked_fixed = 2
    default = 1

class UnlockedCharacter(TextChoice):
    """Which character you start with when lock_characters is set to locked_fixed.
    It must be one of your configured characters, and is always kept when Pick Number of
    Characters selects a subset. Defaults to Ironclad, so generation fails if you use locked_fixed
    without Ironclad and leave this unset. Enter "" to start with a random character.
    Can also enter a predefined display name or full internal ID for modded characters.
    Predefined characters, with their internal IDs and mods, are listed at
    https://github.com/dlueben1/Slay-the-Spire-2-Archipelago/blob/setup-docs-do-not-delete/docs/predefined-characters.md"""
    display_name = "Unlocked Character"
    default = 0
    # Choice's metaclass reads these attributes; keep UI indices separate from AP ID blocks.
    for _index, _name in enumerate(character_list):
        locals()[f"option_{_name.lower()}"] = _index
    del _index, _name

class Ascension(OptionSet):
    """Logic assumes Ascension 1 is enabled for relic checks. A single number N enables Ascensions 1 through N.
       When multiple values are supplied, each number enables only that numbered Ascension. You can also provide
       names which are shown below. Names are case-sensitive.

        The ascension names are as follows:
        - 'SwarmingElites'
        - 'WearyTraveler'
        - 'Poverty'
        - 'TightBelt'
        - 'AscendersBane'
        - 'Inflation'
        - 'Scarcity'
        - 'ToughEnemies'
        - 'DeadlyEnemies'
        - 'DoubleBoss'
    """
    def __init__(self, value: typing.Iterable[str], random_str: str | None = None):
        self.value = { str(x) for x in value }
        self.random_str = random_str
        super(OptionSet, self).__init__()

    display_name = "Ascension"
    valid_keys_casefold = False
    valid_keys = { *[str(i) for i in range(1,11)], *ASCENSIONS.keys() }
    default = list(ASCENSIONS.keys())[:1]

# class FinalAct(Toggle):
#     """Whether you will need to collect the 3 keys and beat the final act to complete the game."""
#     display_name = "Final Act"
#     default = 0

class NeowSanity(Toggle):
    """Adds Neow's starting Ancient Relic as a Progressive Ancient reward.

    With Anytime mode, Neow's relic choices appear in the Archipelago reward menu.
    """
    display_name = "Neow Sanity"
    default = 0


class AncientRelicLocation(Choice):
    """Controls when Progressive Ancient relic choices are offered.

    Start Of Act presents them through the normal Ancient encounter. Anytime presents
    them as linked choices in the Archipelago reward menu as soon as they are received.
    """
    display_name = "Ancient Relic Location"
    option_start_of_act = 0
    option_anytime = 1
    default = 1


class AncientRelicPool(Choice):
    """Controls which Ancient relics can appear in each three-choice reward.

    Balanced uses the natural Ancient rolled for that act. Chaos can use relics from
    any Ancient in the appropriate act. True Chaos combines the Act 2 and Act 3 pools for the
    Act 2 and Act 3 Progressive Ancient rewards. Neow's reward always uses Neow's Act 1 pool."""
    display_name = "Ancient Relic Pool"
    option_balanced = 0
    option_chaos = 1
    option_true_chaos = 2
    default = 0


class RelicRewardsAvailableAnytime(Range):
    """How many AP Relic items can be claimed via the AP Menu without fighting elites or visiting chests.
    Later AP Relic Items can only be 'claimed' by beating Elites or opening treasure chests.
    i.e. A value of 2 here and receiving 3 relics from AP means you get 2 relics in your AP menu and the 3rd 
    requires beating one elite or visiting one chest. 
    tldr; fight elites and go to chests to get more relics. Lower value = elites matter more so don't skip them
    """
    display_name = "Relic Rewards Available Anytime"
    range_start = 0
    range_end = 10
    default = 2


class EventsInAnyAct(Toggle):
    """Events can appear in any act instead of only their usual acts. Event fights and rewards
    are not adjusted for the act you meet them in. Singleplayer only: multiplayer runs keep the
    usual events."""
    display_name = "Events in Any Act"
    default = 0

class RemoveOPRelics(OptionSet):
    """Removes relics that are much stronger in Archipelago than in a normal run.
    Each category removes only the relics that the Archipelago mod lists for it, so the exact
    relics can change between mod versions. Leave this empty to keep every relic.

    - 'Ancient': Removes Pael's Growth and Glitter from Anytime Ancient rewards. Ancient rewards
      offered at the start of an act are unaffected.
    - 'Rare': Removes Prayer Wheel and White Star from every relic source. In multiplayer, one player
      choosing this removes them from the whole run.
    """
    display_name = "Remove Overpowered Relics"
    valid_keys = {"Ancient", "Rare"}
    valid_keys_casefold = False
    default = frozenset()


class ReleaseOnVictory(Toggle):
    """Release the winning character's remaining checks when their goal is recorded."""
    display_name = "Release Checks On Victory"
    default = 1


class ProgressiveStarterCard(Toggle):
    """Enables progressive special starter cards by default for every configured character.
    Advanced Characters can override this per character with progressive_starter_card.

    Requires Include Floor Checks. Each character gets two Progressive Starter Card items, which
    replace two floor-check filler items. With none received, the character
    starts without the special starter card that Archaic Tooth would transform (Bash, Neutralize, a compatible modded equivalent etc).
    The first item restores the normal card; the second applies its Archaic Tooth transformation.

    Characters without an Archaic Tooth transformation are left unchanged, although their two
    Progressive Starter Card items are still present in the multiworld."""
    display_name = "Progressive Starter Card"
    default = 0


class ProgressiveStarterRelic(Toggle):
    """Enables progressive starter relics by default for every configured character.
    Advanced Characters can override this per character with progressive_starter_relic.

    Requires Include Floor Checks. Each character gets two Progressive Starter Relic items, which
    replace two floor-check filler items. With none received, the character
    starts without the starter relic that Touch of Orobas would refine (such as Burning Blood, or a
    compatible modded equivalent).

    The first item restores the normal relic; the second applies its Touch of Orobas refinement.

    Characters without a Touch of Orobas refinement are left unchanged, although their two
    Progressive Starter Relic items are still present in the multiworld."""
    display_name = "Progressive Starter Relic"
    default = 0


class IncludeFloorChecks(Toggle):
    """Add locations for reaching new floors and fill the corresponding item-pool space with
    configurable filler. Ascension Down, Progressive Starter and Hidden options require these locations."""
    display_name = "Include Floor Checks"
    default = 1

class CampfireSanity(Toggle):
    """Whether to shuffle being able to rest and smith at each campsite per act.  Also adds
    new locations at campsites per act."""
    display_name = "Campfire Sanity"
    default = 1

class ShopSanity(Toggle):
    """Move the configured shop slots to a separate AP shop page as purchasable location checks and
    shuffle items that progressively restore the corresponding slots on the normal shop page.
    Shop Sanity is turned off if every slot count below is 0 and Shop Remove Slots is off."""
    display_name = "Shop Sanity"
    option_true = 1
    option_false = 0
    default = 1

class ShopCardSlots(Range):
    """When shop_sanity is enabled, the number of colored card slots to shuffle."""
    display_name = "Shop Card Slots"
    range_start = 0
    range_end = 5
    default = 2

class ShopNeutralSlots(Range):
    """When shop_sanity is enabled, the number of neutral card slots to shuffle."""
    display_name = "Shop Neutral Card Slots"
    range_start = 0
    range_end = 2
    default = 1

class ShopRelicSlots(Range):
    """When shop_sanity is enabled, the number of relic slots to shuffle."""
    display_name = "Shop Relic Slots"
    range_start = 0
    range_end = 3
    default = 2

class ShopPotionSlots(Range):
    """When shop_sanity is enabled, the number of potion slots to shuffle"""
    display_name = "Shop Potion Slots"
    range_start = 0
    range_end = 3
    default = 2

class ShopRemoveSlots(Toggle):
    """When shop_sanity is enabled, whether to shuffle the ability to remove cards at the shop.
    Progressive based on Act; i.e. you'll gain the ability to remove cards per Act, starting from Act 1.
    Act 4 will be treated as Act 3."""
    display_name = "Shop Remove Slots"
    default = 0

class ShopSanityCosts(Choice):
    """Controls the price paid for location checks on the AP shop page. Normal shop-item prices are
    unaffected. Tiered modes start from the item's card-style baseline, in any slot: 150 gold for
    progression, 75 for useful, 50 for filler or traps.

    Fixed: 15 gold per AP check.
    Super Discount Tiered: 20 percent of the calculated baseline.
    Discount Tiered: 50 percent of the calculated baseline.
    Tiered: the full calculated baseline.

    Somewhat accounted for in logic."""
    display_name = "Shop Sanity Costs"
    option_Fixed = 0
    option_Super_Discount_Tiered = 1
    option_Discount_Tiered = 2
    option_Tiered = 3
    default = 2

class RandomShopCards(Toggle):
    """Each of the shop's 7 card slots holds a random kind of card, picked with the weights below,
    instead of 2 Attacks, 2 Skills, a Power and 2 colorless cards.
    If every weight is none, the shop keeps its usual cards."""
    display_name = "Custom Shop Cards"
    default = 0

class ShopCardWeight(Choice):
    option_none = 0
    option_low = 1
    option_medium = 3
    option_high = 5
    default = option_medium

class ShopAttackWeight(ShopCardWeight):
    """How often a random shop card slot holds an Attack."""
    display_name = "Shop Attack Weight"

class ShopSkillWeight(ShopCardWeight):
    """How often a random shop card slot holds a Skill."""
    display_name = "Shop Skill Weight"

class ShopPowerWeight(ShopCardWeight):
    """How often a random shop card slot holds a Power."""
    display_name = "Shop Power Weight"

class ShopCommonWeight(ShopCardWeight):
    """How often a random shop card slot holds a Common card."""
    display_name = "Shop Common Weight"

class ShopUncommonWeight(ShopCardWeight):
    """How often a random shop card slot holds an Uncommon card."""
    display_name = "Shop Uncommon Weight"

class ShopRareWeight(ShopCardWeight):
    """How often a random shop card slot holds a Rare card."""
    display_name = "Shop Rare Weight"

class ShopColorlessWeight(ShopCardWeight):
    """How often a random shop card slot holds a colorless card, Uncommon or Rare."""
    display_name = "Shop Colorless Weight"

class ShopEventWeight(ShopCardWeight):
    """How often a random shop card slot holds an Event card."""
    display_name = "Shop Event Weight"
    default = ShopCardWeight.option_low

class RandomShopRelics(Toggle):
    """If enabled, allows you to override the default shop relics randomness."""
    display_name = "Custom Shop Relics"
    default = 0

class ShopRelicCommonWeight(ShopCardWeight):
    """How often a random shop relic slot holds a Common relic."""
    display_name = "Shop Relic Common Weight"

class ShopRelicUncommonWeight(ShopCardWeight):
    """How often a random shop relic slot holds an Uncommon relic."""
    display_name = "Shop Relic Uncommon Weight"

class ShopRelicRareWeight(ShopCardWeight):
    """How often a random shop relic slot holds a Rare relic."""
    display_name = "Shop Relic Rare Weight"

class ShopRelicShopWeight(ShopCardWeight):
    """How often a random shop relic slot holds a Shop relic."""
    display_name = "Shop Relic Shop Weight"

class ShopRelicEventWeight(ShopCardWeight):
    """How often a random shop relic slot holds an Event relic."""
    display_name = "Shop Relic Event Weight"
    default = ShopCardWeight.option_low

class ShopRelicAncientWeight(ShopCardWeight):
    """How often a random shop relic slot holds an Ancient relic."""
    display_name = "Shop Relic Ancient Weight"
    default = ShopCardWeight.option_low

class RandomShopPotions(Toggle):
    """If enabled, allows you to override the default shop potions randomness."""
    display_name = "Custom Shop Potions"
    default = 0

class ShopPotionCommonWeight(ShopCardWeight):
    """How often a random shop potion slot holds a Common potion."""
    display_name = "Shop Potion Common Weight"

class ShopPotionUncommonWeight(ShopCardWeight):
    """How often a random shop potion slot holds an Uncommon potion."""
    display_name = "Shop Potion Uncommon Weight"

class ShopPotionRareWeight(ShopCardWeight):
    """How often a random shop potion slot holds a Rare potion."""
    display_name = "Shop Potion Rare Weight"

class ShopPotionOtherClassWeight(ShopCardWeight):
    """How often a random shop potion slot holds a potion from another class."""
    display_name = "Shop Potion Other Class Weight"

class ShopPotionEventWeight(ShopCardWeight):
    """How often a random shop potion slot holds an Event potion."""
    display_name = "Shop Potion Event Weight"
    default = ShopCardWeight.option_low

class GoldSanity(Toggle):
    """Whether to replace combat, elite, and boss gold rewards with AP locations. Adds 22 locations per character.
    """
    display_name = "Gold Sanity"
    default = 1

class PotionSanity(Toggle):
    """Whether to replace potion rewards with AP locations. Adds 9 locations per character."""
    display_name = "Potion Sanity"
    default = 1

class CardReward(Toggle):
    """Whether every card reward is shuffled.  If false, then every other card reward is shuffled
    """
    display_name = "Shuffle All Card Rewards"
    default = False

class StrictCardRewards(Toggle):
    """You can no longer look through every Card Reward in the AP Menu before picking.
    Opening one reveals its cards and locks the other Card Rewards until you take a card or Discard it,
    like a card reward after a fight. Skip, the map, the deck and closing the menu keep the revealed
    reward for later. With Pael's Wing, its Sacrifice replaces Discard.
    In singleplayer, a Card Reward you have not opened yet depends on what you took from the ones before it,
    so loading a checkpoint and picking differently changes it.
    Does not change logic. The mod's settings can override this.
    """
    display_name = "Strict Card Rewards"
    default = 0

class HiddenIntents(Range):
    """Enemy intents are hidden, like Runic Dome in the first game, and so is the Intent Graph 
    mod's overlay.
    The value is how many Intent Sight items are added to the item pool, and 0 turns it off. Finding
    any one of them shows intents again for every character, with their numbers and the Intent Graph overlay, and
    a second one adds its Sight Bonus, which logic counts.
    """
    display_name = "Hidden Intents"
    range_start = 0
    range_end = 4
    default = 0

class HiddenHealth(Range):
    """Health is hidden. Health bars stay full and show no numbers, the top bar shows no HP, and the
    poison and doom previews on health bars are hidden. Block is still shown. The value is how many Health Sight
    items are added to the item pool, and 0 turns it off. Finding any one of them shows everyone's health again
    for every character, and a second one adds its Sight Bonus, which logic counts.
    """
    display_name = "Hidden Health"
    range_start = 0
    range_end = 4
    default = 0

class HiddenPiles(Range):
    """The draw, discard and exhaust piles show "?" instead of a card count
    and can't be opened. The value is how many Pile Sight items are added to the item pool, and 0 turns it off.
    Finding any one of them shows the piles again for every character, and a second one adds its Sight Bonus,
    which logic counts.
    """
    display_name = "Hidden Piles"
    range_start = 0
    range_end = 4
    default = 0

class HiddenMap(Range):
    """The map only shows the rooms you can move to next. Rooms further ahead show a closed eye 
    until you can reach them.
    The value is how many Map Sight items are added to the item pool, and 0 turns it off. Finding any one of them
    shows the whole map again for every character, and a second one adds its Sight Bonus, which logic counts.
    """
    display_name = "Hidden Map"
    range_start = 0
    range_end = 4
    default = 0

class HiddenCards(Range):
    """Cards are unknown: their name, text and energy cost are hidden, their art is blurred and they
    show no tooltips.
    The value is how many Card Sight items are added to the item pool, and 0 turns it off. Finding any one of them
    shows cards again for every character, and a second one adds its Sight Bonus, which logic counts.
    """
    display_name = "Hidden Cards"
    range_start = 0
    range_end = 4
    default = 0

class HiddenRelics(Range):
    """Relics are unknown: their name, text and art are hidden, wherever they are offered or owned (Ancient
    relics keep their art), and counters show "?". They still flash and play their sound when they trigger, so
    you can work out what they are.
    The value is how many Relic Sight items are added to the item pool, and 0 turns it off. Finding any one of them
    shows relics again for every character, and a second one adds its Sight Bonus, which logic counts.
    """
    display_name = "Hidden Relics"
    range_start = 0
    range_end = 4
    default = 0

class SightBonuses(OptionSet):
    """Sight items whose second copy adds a bonus. A Sight left out stops at undoing its Hidden
    option. Names are case-sensitive.

    - 'IntentSight': Start each combat with Forewarned: for each enemy whose attacks your Block stops
      completely on its turn, draw 1 more card next turn.
    - 'HealthSight': Gain Aged Cheese: after defeating an Elite or a boss, raise your Max HP by 3.
    - 'PileSight': Gain Frozen Eye: the draw pile shows cards in the order you will draw them.
    - 'MapSight': The map shows your next 2 fights, your next elite and what your next 2 ? rooms will be.
    - 'CardSight': Card rewards offer 1 more card, and Act 1 card rewards can be upgraded.
    - 'RelicSight': Relic rewards offer 2 relics to choose from. The one you leave goes back into the relic pool.

    Logic counts each bonus as extra power in Act 3. The Intent, Health, Card and Relic Sight bonuses are
    singleplayer only, but logic still counts them."""
    display_name = "Sight Bonuses"
    valid_keys_casefold = False
    valid_keys = {
        "IntentSight",
        "HealthSight",
        "PileSight",
        "MapSight",
        "CardSight",
        "RelicSight",
    }
    default = frozenset(valid_keys)

class SeededRun(Toggle):
    """Whether each character should have a fixed seed to climb the spire with or not."""
    display_name = "Seeded Run"
    default = 0

class AdvancedChar(Toggle):
    """Whether to use the advanced characters feature. Characters, Modded Characters, Ascension and Ascension Down
    are ignored; Pick Number of Characters, Lock Characters, Unlocked Character and Number of Characters to Goal
    still apply. Global progressive starter options remain defaults unless overridden for a character.
    See the "advanced_characters" option.
    """
    visibility = Visibility.template
    display_name = "Advanced Characters"
    option_true = 1
    option_false = 0
    default = 0

class CharacterOptions(OptionDict):
    """The configuration for advanced characters.  Each character's options can be configured
    independently of each other.  No validation is done on the character name, so use carefully.
    Format is:
        <char name>:
            ascension:
                - <string or number>
            ascension_down:
                - <string or number>
            progressive_starter_card: <true or false>
            progressive_starter_relic: <true or false>

    Ascension names are not validated here either: a misspelled name is ignored, so check them
    against the list in the Ascension option.

    Omitted progressive starter options inherit their global settings. Explicit true/false
    values override them for that character. Both still require Include Floor Checks.

    If using a modded character:
    Enter its full internal ID or a predefined display name, such as Watcher.
    Predefined characters, with their internal IDs and mods, are listed at
    https://github.com/dlueben1/Slay-the-Spire-2-Archipelago/blob/setup-docs-do-not-delete/docs/predefined-characters.md
    Do not include both an alias and its full ID as separate entries.

    If you don't know the exact ID to enter with the mod installed go to
    `Archipelago Settings -> Archipelago` to view a list of installed modded character IDs.

    Every configured character must be installed with the matching internal ID. The client
    rejects the AP connection if a configured character cannot be loaded.
    """
    # For those wondering why on earth there's an advanced character option
    # it's to support modded characters.
    visibility = Visibility.template
    default = {
        "ironclad": {
            "ascension": [1],
            # "final_act": 1,
            "ascension_down": [],
        }
    }
    schema = Schema({
        str: {
            Optional("ascension", default=[1]): [And(int,lambda n: 1 <= n <= 10), str],
            # Optional("final_act", default=0): And(int, lambda n: 0 <= n <= 1),
            Optional("ascension_down", default=[]): [And(int,lambda n: 1 <= n <= 10), str],
            Optional("progressive_starter_card"): bool,
            Optional("progressive_starter_relic"): bool,
        }
    })



class BonusItems(OptionList):
    """Add a number of Bonus Items to the item pool.
    These items make the game easier to complete, and are not accounted for in logic.
    Once found, each one can be claimed once in every run, from the Archipelago reward menu.

    Each entry creates one bonus item and gives either a list of Pools to roll from or
    one specific Value. Entries of the same kind are handed out in a random order.

    - WAX_RELIC: a relic that melts after a few combats. Pools are relic pools such as Common
      or Ancient. Relics with an "Upon pickup" effect can't be wax.
    - RELIC: a relic that stays for the whole run, from the same Pools or Value. These can
      have an "Upon pickup" effect.
    - ENCHANTMENT: choose a card to enchant. Pools: Common, Uncommon, Rare; or name an
      enchantment as the Value.
    - ENCHANTED_CARDS: a card reward whose cards are all enchanted, from the same Pools or Value.
    - MAX_HP: gain this much max HP. Value only.
    - CARDS: choose 1 of 3 cards. Each Pool can name a source (a character, Other, Colorless, Event
      or Ancient; your own character if left out), a type (Attack, Skill, Power) and a rarity
      (Common, Uncommon, Rare), such as 'Regent Attack' or 'Colorless Rare'. Add 'Upgraded' for
      upgraded cards; 'Random' mixes sources card by card. Fool pools need game version 0.113 and
      are skipped on older ones. Or name one card as the Value.

    For example:

        bonus_items:
            - WAX_RELIC:
                Pools: [Common, Uncommon]
            - RELIC:
                Value: Orichalcum
            - ENCHANTMENT:
                Pools: [Common]
            - ENCHANTED_CARDS:
                Value: Swift
            - MAX_HP:
                Value: 6
            - CARDS:
                Pools: [Regent Attack, Colorless Rare]


    Generation fails if more bonus items are configured than there are filler slots.

    It's HIGHLY recommended to use the YAML Builder on our website to easily generate this option, which you can find at https://sts2ap.terairk.dev/#/builder (or https://sts2ap.net)
    """
    display_name = "Bonus Items"
    visibility = Visibility.template
    default = []

    @staticmethod
    def _has_exactly_one_selector(entry: dict) -> bool:
        if len(entry) != 1:
            return False

        reward = next(iter(entry.values()))
        has_pools = "Pools" in reward
        has_value = "Value" in reward
        return has_pools != has_value and (
            not has_pools or bool(reward["Pools"])
        )

    schema = Schema([
        And(
            Schema({
                str: {
                    Optional("Pools"): [And(str, len)],
                    # MAX_HP takes a number; the other types take a name.
                    Optional("Value"): Or(And(str, len), And(int, lambda value: value > 0)),
                }
            }),
            _has_exactly_one_selector,
        )
    ])

class AscensionDown(OptionSet):
    """Ascension Down items to add for each character.
    Only enabled Ascensions can receive a corresponding Ascension Down.

    A single number N selects the highest N enabled Ascensions. When multiple values are supplied, each
    number selects only that numbered Ascension. Names are case-sensitive.
    Supports both numbers and names.

    - 'SwarmingElites'
    - 'WearyTraveler'
    - 'Poverty'
    - 'TightBelt'
    - 'AscendersBane'
    - 'Inflation'
    - 'Scarcity'
    - 'ToughEnemies'
    - 'DeadlyEnemies'
    - 'DoubleBoss'

    Logic does not account for receiving these items."""
    def __init__(self, value: typing.Iterable[str], random_str: str | None = None):
        self.value = { str(x) for x in value }
        self.random_str = random_str
        super(OptionSet, self).__init__()

    display_name = "Ascension Down"
    valid_keys_casefold = False
    valid_keys = { *[str(i) for i in range(1,11)], *ASCENSIONS.keys() }
    default = list()


class RunModifiers(OptionSet):
    """Extra difficulty modifiers for every run, on top of Ascension. Logic does not account for them.
    Most leave Act 1 as it is and grow harder in Acts 2 and 3. Names are case-sensitive. In
    multiplayer, the host's modifiers apply to the whole run.

    - 'RisingStrength': Elites and bosses start each combat with 1 Strength in Act 2 and 2 in Act 3.
    - 'EscalatingBuffs': Enemies start combat with one random buff in Act 2 and two different ones in
      Act 3, from 1 Strength, 4 Plating, 2 Thorns, 1 Artifact, 3 Regen, 4 Curl Up, 4 Vigor and
      1 Slippery.
    - 'ShrinkingRests': Resting heals 25% of max HP in Act 2 and 20% in Act 3, instead of 30%.
    - 'MountingCurses': Gain a random curse at the start of Act 2 and of Act 3.
    - 'MountingBanes': Gain an Ascender's Bane, which cannot be removed, at the start of Act 2 and
      of Act 3.
    - 'CursedRun': Gain a random curse at the start of every act, including Act 1 (the base game's
      Cursed Run). Stacks with 'MountingCurses'.
    - 'ExtraAscendersBane': Start each run with an extra Ascender's Bane. Stacks with
      'MountingBanes'.
    - 'SlowStart': Draw 1 fewer card on the first turn of each combat, in every act.
    - 'FrailStart': Start each run with 10% less max HP.
    - 'DangerousUnknowns': ? rooms lean towards fights. Combat starts at 20% and rises 15% each
      time a ? room is not a fight; elites start at 0% and rise 4%; chests start and rise at 1%.
      Shops are unchanged. The chances reset each act, with no cap. Juzu Bracelet never appears.
      The extra fights and elites reach combat and relic checks sooner than logic expects.

    Easiest to set up in the YAML Builder: https://sts2ap.terairk.dev/#/builder"""
    display_name = "Run Modifiers"
    valid_keys_casefold = False
    valid_keys = {
        "RisingStrength",
        "EscalatingBuffs",
        "ShrinkingRests",
        "MountingCurses",
        "MountingBanes",
        "CursedRun",
        "ExtraAscendersBane",
        "SlowStart",
        "FrailStart",
        "DangerousUnknowns",
    }
    default = frozenset()


class Boons(OptionSet):
    """Helpful modifiers for every run. Logic does not account for them. Names are case-sensitive.
    Wayfinder, SecondWind, EmberEnchanting, SpringCleaning and CampfireBrewing are singleplayer only
    and multiplayer runs leave them out; for the rest, the host's choice applies to the whole run.

    - 'Wayfinder': Three times per run, travel to any room in the next row, ignoring the paths.
    - 'SecondWind': Once per run, survive a killing blow and heal 35% of your max HP.
    - 'EmberEnchanting': Campfires let you enchant a card with a random enchantment. This uses up
      the campfire and needs the same Progressive Smith as upgrading.
    - 'CompoundInterest': At the start of Act 2 and of Act 3, gain 20% of the gold you hold, up to
      100.
    - 'Gilded': Gain 30% more gold, including gold from Archipelago items.
    - 'SpringCleaning': After the Act 1 and Act 2 bosses, get one of these at random: remove a
      card, transform a card, or upgrade 2 random cards.
    - 'LoyalCustomer': Each purchase makes the rest of that shop 15% cheaper, up to 45%.
      Archipelago checks in the shop count and get the discount too.
    - 'CampfireBrewing': Once per campfire, brew a random potion. You can still rest or upgrade
      afterwards.
    - 'EndlessUpgrades': Cards can be upgraded any number of times. Each upgrade adds the card's
      upgrade bonus again; upgrades that only add or remove a keyword do nothing after the first.
    - 'InkBottle': Every time you play 10 cards, draw 1 card.
    - 'MedicalKit': Status cards can be played for 0 energy and Exhaust when played.
    - 'BlueCandle': Curses can be played for 0 energy; playing one costs 1 HP and Exhausts it.
    - 'PreservedInsect': Enemies in Elite fights have 25% less HP.
    - 'Torii': Unblocked attack damage of 5 or less is reduced to 1.
    - 'Turnip': You can't become Frail.
    - 'Amphorae': At the start of each act, fill all empty potion slots with random potions.
    - 'CursedKettle': The first time you draw a Curse each turn, draw 1 card."""
    display_name = "Boons"
    valid_keys_casefold = False
    valid_keys = {
        "Wayfinder",
        "SecondWind",
        "EmberEnchanting",
        "CompoundInterest",
        "Gilded",
        "SpringCleaning",
        "LoyalCustomer",
        "CampfireBrewing",
        "EndlessUpgrades",
        "InkBottle",
        "MedicalKit",
        "BlueCandle",
        "PreservedInsect",
        "Torii",
        "Turnip",
        "Amphorae",
        "CursedKettle",
    }
    default = frozenset()


class EnemyHpScaling(Range):
    """Extra max HP for every enemy in Acts 2 and 3, as a percentage. Act 1 is unchanged. Stacks with
    Ascension. Logic does not account for it. In multiplayer, the host's value applies to the whole
    run. Easiest to set up in the YAML Builder: https://sts2ap.terairk.dev/#/builder"""
    display_name = "Enemy HP Scaling"
    range_start = 0
    range_end = 15
    default = 0


class EnemyDamageScaling(Range):
    """Extra damage from every enemy in Acts 2 and 3, as a percentage. Act 1 is unchanged. Stacks with
    Ascension. Logic does not account for it. In multiplayer, the host's value applies to the whole
    run. Easiest to set up in the YAML Builder: https://sts2ap.terairk.dev/#/builder"""
    display_name = "Enemy Damage Scaling"
    range_start = 0
    range_end = 15
    default = 0

class DreadMode(Toggle):
    """Every run is a Dread run, the game's Dread mode. Each act has a Dominion, an extra combat rule
    set by that act's boss. Bosses are stronger, and you gain an Ascender's Bane at the start of Act 2
    and of Act 3. Your Ascension and Ascension Down settings apply as usual; the base game plays
    Dread at Ascension 10. Needs the game's beta branch; on the main branch runs are standard runs.
    Logic does not account for it. In multiplayer, the host's setting applies to the whole run.
    """
    display_name = "Dread Mode"
    default = 0
    # Only some supported game versions have Dread. A set option sends this name in the slot's
    # required_game_features. A client without the feature plays without the setting and says
    # so when connecting, and the builder labels the option.
    required_game_feature = "dread"

class BlitzMerchantChance(Range):
    """Chance, in percent, for each shop to be a Blitz merchant instead: six offers and three free
    picks in place of a shop's stock. Shop Sanity checks are still sold there. Very strong, and
    logic ignores it entirely; at high values gold has little use. Pair it with harder Challenges.
    In multiplayer, the host's chance applies. Needs the game's beta branch; on the main branch
    every shop is normal.
    """
    display_name = "Blitz Merchant Chance"
    range_start = 0
    range_end = 100
    default = 0
    # Needed whenever the option is above 0; see DreadMode.required_game_feature.
    required_game_feature = "blitz_merchant"

# Death Link Options

class DeathLink(ArchipelagoDeathLink):
    """Share deaths with other Death Link players. Dying sends a Death Link. Receiving one while in
    a run damages the current character by Death Link Damage Percent of maximum health and can add a
    Death Fragment if the character survives. Local client settings can override these slot settings."""


class EnableDeathFragments(Toggle):
    """When Death Link is enabled, add a permanent Death Fragment curse after receiving a Death Link
    while in a run, provided the character survives the configured damage. If received during combat,
    another copy is also added to that combat's draw pile."""
    display_name = "Enable Death Fragments"
    default = 1

class DeathLinkDamagePercent(Range):
    """If Death Link is enabled, this setting determines how much damage you take when you receive a Death Link, 
    as a percentage of your max health. 
    If you do not want to take any damage, set this to 0. 
    If you want to be killed whenever you receive a Death Link, set this to 100."""
    display_name = "Death Link Damage Percent"
    range_start = 0
    range_end = 100
    default = 0

class TrapChance(Range):
    """Chance for filler item to be replaced by a trap."""
    display_name = "Trap Chance"
    range_start = 0
    range_end = 100
    default = 0


class TrapWeight(Choice):
    option_none = 0
    option_low = 1
    option_medium = 3
    option_high = 5
    default = option_low


class WeakTrapWeight(TrapWeight):
    """Applies 3 Weak, reducing damage dealt by the player for 3 turns."""
    display_name = "Weak Trap Weight"
    default = TrapWeight.option_high


class FrailTrapWeight(TrapWeight):
    """Applies 3 Frail, reducing Block gained for 3 turns."""
    display_name = "Frail Trap Weight"
    default = TrapWeight.option_high


class VulnerableTrapWeight(TrapWeight):
    """Applies 3 Vulnerable, increasing attack damage taken for 3 turns."""
    display_name = "Vulnerable Trap Weight"
    default = TrapWeight.option_high


class NoDrawTrapWeight(TrapWeight):
    """Blocks extra card draws for this turn and the next."""
    display_name = "No Draw Trap Weight"
    default = TrapWeight.option_medium


class TangledTrapWeight(TrapWeight):
    """Attack cards cost 1 more energy for this turn and the next."""
    display_name = "Tangled Trap Weight"
    default = TrapWeight.option_medium


class VakuuTrapWeight(TrapWeight):
    """Vakuu plays your hand on one additional turn, no earlier than turn two."""
    display_name = "Vakuu Trap Weight"
    default = TrapWeight.option_medium


class ConfusedTrapWeight(TrapWeight):
    """Randomizes card energy costs when drawn for the rest of combat."""
    display_name = "Confused Trap Weight"
    default = TrapWeight.option_low


class SlothTrapWeight(TrapWeight):
    """Applies a four-card limit per turn for the rest of combat."""
    display_name = "Sloth Trap Weight"
    default = TrapWeight.option_low


class DazedTrapWeight(TrapWeight):
    """Shuffles four Dazed into your combat draw pile."""
    display_name = "Dazed Trap Weight"
    default = TrapWeight.option_medium


# Filler Item Weight Options

class FillerWeight(Choice):
    option_none = 0
    option_low = 1
    option_medium = 3
    option_high = 5
    default = option_low

# Character-specific filler items
class OneGoldFillerWeight(FillerWeight):
    """Weight for One Gold filler items. Grants one gold to its associated character. If every filler weight is None, the generator
    uses that character's One Gold as the required safe fallback."""

    display_name = "One Gold Filler Weight"
    default = FillerWeight.option_none


class FiveGoldFillerWeight(FillerWeight):
    """Weight for Five Gold filler items. Grants five gold to its associated character."""

    display_name = "Five Gold Filler Weight"
    default = FillerWeight.option_high

# Universal filler items
class FreeAttackFillerWeight(FillerWeight):
    """Weight for Free Attack filler items. At the start of the next player combat turn, makes the next Attack played cost zero energy."""

    display_name = "Free Attack Filler Weight"
    default = FillerWeight.option_high


class FreePowerFillerWeight(FillerWeight):
    """Weight for Free Power filler items. At the start of the next player combat turn, makes the next Power played cost zero energy."""

    display_name = "Free Power Filler Weight"
    default = FillerWeight.option_high


class FreeSkillFillerWeight(FillerWeight):
    """Weight for Free Skill filler items. At the start of the next player combat turn, makes the next Skill played cost zero energy."""

    display_name = "Free Skill Filler Weight"
    default = FillerWeight.option_high


class VigorFillerWeight(FillerWeight):
    """Weight for Vigor filler items. Applies Vigor at the start of the next player combat turn."""

    display_name = "Vigor Filler Weight"
    default = FillerWeight.option_high


class ArtifactFillerWeight(FillerWeight):
    """Weight for Artifact filler items. Applies Artifact at the start of the next player combat turn."""

    display_name = "Artifact Filler Weight"
    default = FillerWeight.option_high


class ThornsFillerWeight(FillerWeight):
    """Weight for Thorns filler items. Applies Thorns at the start of the next player combat turn."""

    display_name = "Thorns Filler Weight"
    default = FillerWeight.option_high


class DexterityFillerWeight(FillerWeight):
    """Weight for Dexterity filler items. Applies Dexterity at the start of the next player combat turn."""

    display_name = "Dexterity Filler Weight"
    default = FillerWeight.option_medium


class StrengthFillerWeight(FillerWeight):
    """Weight for Strength filler items. Applies Strength at the start of the next player combat turn."""

    display_name = "Strength Filler Weight"
    default = FillerWeight.option_medium


class PlatingFillerWeight(FillerWeight):
    """Weight for Plating filler items. Applies Plating at the start of the next player combat turn."""

    display_name = "Plating Filler Weight"
    default = FillerWeight.option_medium


class BufferFillerWeight(FillerWeight):
    """Weight for Buffer filler items. Applies Buffer at the start of the next player combat turn."""

    display_name = "Buffer Filler Weight"
    default = FillerWeight.option_low


class FriendshipFillerWeight(FillerWeight):
    """Weight for Friendship filler items. Applies Friendship at the start of the next player combat turn, raising maximum energy by one."""

    display_name = "Friendship Filler Weight"
    default = FillerWeight.option_medium


class PostCombatCardUpgradeFillerWeight(FillerWeight):
    """Weight for Post-Combat Card Upgrade filler items. At the start of the next player combat turn, applies a buff that upgrades a random deck card after combat."""

    display_name = "Post-Combat Card Upgrade Filler Weight"
    default = FillerWeight.option_low


class PostCombatCardRemovalFillerWeight(FillerWeight):
    """Weight for Post-Combat Card Removal filler items. At the start of the next player combat turn, applies a buff that lets you remove a deck card after combat."""

    display_name = "Post-Combat Card Removal Filler Weight"
    default = FillerWeight.option_low


class AdditionalCardRewardFillerWeight(FillerWeight):
    """Weight for Additional Card Reward filler items. At the start of the next player combat turn, applies a buff that adds a card reward after combat."""

    display_name = "Additional Card Reward Filler Weight"
    default = FillerWeight.option_low


class SingleColorlessCardFillerWeight(FillerWeight):
    """Weight for Single Colorless Card filler items. Grants a one-time card reward containing one random colorless card."""

    display_name = "Single Colorless Card Filler Weight"
    default = FillerWeight.option_medium

# Filler Items Option Group
filler_item_options = OptionGroup(
    "Filler Items",
    [
        OneGoldFillerWeight,
        FiveGoldFillerWeight,
        FreeAttackFillerWeight,
        FreePowerFillerWeight,
        FreeSkillFillerWeight,
        DexterityFillerWeight,
        StrengthFillerWeight,
        PlatingFillerWeight,
        FriendshipFillerWeight,
        ThornsFillerWeight,
        ArtifactFillerWeight,
        BufferFillerWeight,
        VigorFillerWeight,
        PostCombatCardUpgradeFillerWeight,
        PostCombatCardRemovalFillerWeight,
        AdditionalCardRewardFillerWeight,
        #SingleColorlessCardFillerWeight,
    ]
)




@dataclass
class Spire2Options(PerGameCommonOptions):
    # Character options
    characters: Characters
    modded_characters: ModdedCharacters
    pick_num_characters: PickNumberCharacters
    num_chars_goal: GoalNumChar
    goal: Goal
    bingo_size: BingoSize
    bingo_lines: BingoLines
    bingo_very_easy_weight: BingoVeryEasyWeight
    bingo_easy_weight: BingoEasyWeight
    bingo_medium_weight: BingoMediumWeight
    bingo_hard_weight: BingoHardWeight
    bingo_very_hard_weight: BingoVeryHardWeight
    bingo_test_squares: BingoTestSquares
    lock_characters: LockCharacters
    unlocked_character: UnlockedCharacter
    # final_act: FinalAct
    ascension: Ascension
    ascension_down: AscensionDown

    # Main game flow
    ancient_relic_location: AncientRelicLocation
    ancient_relic_pool: AncientRelicPool
    relic_rewards_available_anytime: RelicRewardsAvailableAnytime
    remove_op_relics: RemoveOPRelics
    events_in_any_act: EventsInAnyAct
    progressive_starter_card: ProgressiveStarterCard
    progressive_starter_relic: ProgressiveStarterRelic
    shuffle_all_cards: CardReward

    # Bonus items
    bonus_items: BonusItems

    # Sanities
    include_floor_checks: IncludeFloorChecks
    neow_sanity: NeowSanity
    campfire_sanity: CampfireSanity
    gold_sanity: GoldSanity
    potion_sanity: PotionSanity
    shop_sanity: ShopSanity
    shop_card_slots: ShopCardSlots
    shop_neutral_card_slots: ShopNeutralSlots
    shop_relic_slots: ShopRelicSlots
    shop_potion_slots: ShopPotionSlots
    shop_remove_slots: ShopRemoveSlots
    shop_sanity_costs: ShopSanityCosts

    # Shop cards
    random_shop_cards: RandomShopCards
    shop_attack_weight: ShopAttackWeight
    shop_skill_weight: ShopSkillWeight
    shop_power_weight: ShopPowerWeight
    shop_common_weight: ShopCommonWeight
    shop_uncommon_weight: ShopUncommonWeight
    shop_rare_weight: ShopRareWeight
    shop_colorless_weight: ShopColorlessWeight
    shop_event_weight: ShopEventWeight

    # Shop relics
    random_shop_relics: RandomShopRelics
    shop_relic_common_weight: ShopRelicCommonWeight
    shop_relic_uncommon_weight: ShopRelicUncommonWeight
    shop_relic_rare_weight: ShopRelicRareWeight
    shop_relic_shop_weight: ShopRelicShopWeight
    shop_relic_event_weight: ShopRelicEventWeight
    shop_relic_ancient_weight: ShopRelicAncientWeight

    # Shop potions
    random_shop_potions: RandomShopPotions
    shop_potion_common_weight: ShopPotionCommonWeight
    shop_potion_uncommon_weight: ShopPotionUncommonWeight
    shop_potion_rare_weight: ShopPotionRareWeight
    shop_potion_other_class_weight: ShopPotionOtherClassWeight
    shop_potion_event_weight: ShopPotionEventWeight

    # Death Link
    death_link: DeathLink
    enable_death_fragments: EnableDeathFragments
    death_link_damage_percent: DeathLinkDamagePercent

    # Advanced options
    release_on_victory: ReleaseOnVictory
    seeded: SeededRun
    use_advanced_characters: AdvancedChar
    advanced_characters: CharacterOptions

    # Filler item weights
    one_gold_filler_weight: OneGoldFillerWeight
    five_gold_filler_weight: FiveGoldFillerWeight
    free_attack_filler_weight: FreeAttackFillerWeight
    free_power_filler_weight: FreePowerFillerWeight
    free_skill_filler_weight: FreeSkillFillerWeight
    vigor_filler_weight: VigorFillerWeight
    artifact_filler_weight: ArtifactFillerWeight
    thorns_filler_weight: ThornsFillerWeight
    buffer_filler_weight: BufferFillerWeight
    dexterity_filler_weight: DexterityFillerWeight
    strength_filler_weight: StrengthFillerWeight
    plating_filler_weight: PlatingFillerWeight
    friendship_filler_weight: FriendshipFillerWeight
    post_combat_card_upgrade_filler_weight: PostCombatCardUpgradeFillerWeight
    post_combat_card_removal_filler_weight: PostCombatCardRemovalFillerWeight
    additional_card_reward_filler_weight: AdditionalCardRewardFillerWeight
    #single_colorless_card_filler_weight: SingleColorlessCardFillerWeight
    # Traps
    trap_chance: TrapChance
    weak_trap_weight: WeakTrapWeight
    frail_trap_weight: FrailTrapWeight
    vulnerable_trap_weight: VulnerableTrapWeight
    no_draw_trap_weight: NoDrawTrapWeight
    tangled_trap_weight: TangledTrapWeight
    vakuu_trap_weight: VakuuTrapWeight
    confused_trap_weight: ConfusedTrapWeight
    sloth_trap_weight: SlothTrapWeight
    dazed_trap_weight: DazedTrapWeight

    boons: Boons

    # Challenges
    run_modifiers: RunModifiers
    enemy_hp_scaling: EnemyHpScaling
    enemy_damage_scaling: EnemyDamageScaling
    dread_mode: DreadMode
    blitz_merchant_chance: BlitzMerchantChance
    hidden_intents: HiddenIntents
    hidden_health: HiddenHealth
    hidden_piles: HiddenPiles
    hidden_map: HiddenMap
    hidden_cards: HiddenCards
    hidden_relics: HiddenRelics
    sight_bonuses: SightBonuses
    strict_card_rewards: StrictCardRewards
