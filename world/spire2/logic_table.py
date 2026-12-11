"""The numbers behind power logic, kept together so they are easy to read and tune.

Each region entrance checks the character's run against that region's row in REGIONS:

    card strength >= the row's minimum card strength
    power         >= the row's base power + the value of any support the run is missing

Card strength counts AP card rewards, the vanilla card rewards that half shuffle leaves in a
run, and an upgraded starter card. Power is card strength plus the relics a run can claim by
then and an upgraded starter relic. Support is what a normal run already has: its starting card and relic, rests, smiths,
card removals, Ancients and shop choices. While AP items have not restored a kind of shuffled
support, its value raises the requirement, so extra power can make up for it. Support that the
options leave unshuffled is never missing.

Each character's starter card and relic values live with its registration in characters.py.
"""
from dataclasses import dataclass


@dataclass(frozen=True)
class PowerCheck:
    """What a run needs to clear one region, and the support a normal run has by then."""
    act: int
    power: float
    # Combat card rewards a normal run has seen on entering the region. Not a requirement: with
    # half shuffle every other one stays vanilla and adds card strength (vanilla_card_strength),
    # and the Late rows count the fights behind normal_run_gold.
    card_rewards: int
    # Card strength needed however many relics the run has.
    minimum_cards: float
    rest: bool = False    # this act's rest tier
    # Smith tiers up to this act count, this act's own for this share of its value (one of the
    # SMITHS_* shares below); None when smiths do not count yet.
    smith: float | None = None
    remove: bool = False  # this act's card removal; without it, only earlier acts' removals
    shop: bool = False    # this act's shop choices
    # Power with Seeded Run, where every run replays one of a few fixed maps, when it differs.
    seeded_power: float | None = None

    def power_for(self, seeded: bool) -> float:
        return self.seeded_power if seeded and self.seeded_power is not None else self.power

    @property
    def vanilla_card_strength(self) -> float:
        """Card strength from the card rewards that half shuffle leaves vanilla."""
        return self.card_rewards * VANILLA_CARD_REWARD_SHARE * VANILLA_CARD_POWER

    @property
    def rest_tier(self) -> int:
        return self.act if self.rest else 0

    @property
    def smith_tiers(self) -> int:
        return self.act if self.smith is not None else 0

    @property
    def removal_tiers(self) -> int:
        return self.act if self.remove else self.act - 1

    @property
    def shop_scale(self) -> float:
        return SHOP_SCALE_BY_ACT[self.act - 1] if self.shop else 0


# --- Regions ---------------------------------------------------------------------------------

# Each act has two tracks. The path track (Early, Mid, Late, Boss) holds every check a run can
# reach while walking around elites: the map has no elites before row 6, where Mid begins, one
# chest on a fixed row inside Mid, and ? rooms never become elites. The elite track holds the
# later relic checks, one region per relic: each elite fight, and in Acts 2 and 3 the chest a run
# reaches after the previous act's elites. Each act's chest and first elite are entered from its
# Mid region and need the previous act's last elite; each later elite is entered from the one
# before, so relic counts add up across a run.
#
# Budget roughly seven combat card rewards per act: three before Mid, five before Late and
# seven before the boss. Each act expects its rest from Mid and its smiths as its rest sites pass
# (the SMITHS_* shares below), and earlier acts' smiths in full. Early Act 1
# needs only the character: Act 1 opens with three weak hallway fights. The Act 1 Hallway, between
# Early and Mid, holds the checks of the fourth fight, the first from the normal pool. It asks only
# for a normal start (starter card, starter relic and Neow), so a run without one needs power to
# make up for it. Elite track rows copy their act's Late row apart from power and smith share:
# chests take Mid power, and elites climb from about Mid power to Late power. Act 1's second elite
# asks for more than Late Act 1: two Act 1 elites take a stronger deck than walking around them
# to the boss. Its third asks for Mid Act 2's power: a run that strong takes extra Act 1 elites
# easily. The Act 2 boss and Early Act 3 split
# the climb to Act 3, where Early Act 3 also expects the third Ancient.
# Share of an act's rest sites a run has passed by each stage, from a port of the game's map
# generator: a path that seeks rest sites passes none before Mid, about two or three before the
# all-rest row in front of the boss, and that row. Upgrades add up only as a run passes rest sites,
# so an act's smith tier counts for this share of its value.

# These are values from 0 to 1, tweak as you see fit.
SMITHS_EARLY = 0.0
SMITHS_MID = 0.25
SMITHS_FIRST_ELITE = 0.4
SMITHS_LATE = 0.6
SMITHS_BOSS = 1.0

REGIONS: dict[str, PowerCheck] = {
    #                        act  power  card rewards  min cards
    # This is the 1st 'hard' combat in act 1 and having an entry here makes it have requirements
    # That you need power equivalent to neow's bonus and all starter relics. Otherwise a full
    # sanities run is too difficult with literally 0 support or you get very lucky with events
    "Act 1 Hallway":    PowerCheck(1,  0.0,   3,  0.0),
    #                        act  power  card rewards  min cards
    # Seeded Run replays one of three fixed maps, so a forced elite is likelier than in an
    # unseeded run but rarer than with a single map: its power sits between the two.
    "Mid Act 1":        PowerCheck(1,  2.5,   3,  1.0, rest=True, smith=SMITHS_MID, seeded_power=3.25),
    "Late Act 1":       PowerCheck(1,  7.0,   5,  1.0, rest=True, smith=SMITHS_LATE, shop=True, seeded_power=8.5),
    "Act 1 Elite 1":    PowerCheck(1,  5.0,   5,  1.0, rest=True, smith=SMITHS_FIRST_ELITE, shop=True),
    "Act 1 Elite 2":    PowerCheck(1,  8.0,   5,  1.0, rest=True, smith=SMITHS_LATE, shop=True),
    "Act 1 Elite 3":    PowerCheck(1, 14.0,   5,  1.0, rest=True, smith=SMITHS_LATE, shop=True),
    "Act 1 Boss Arena": PowerCheck(1, 11.5,   7,  3.0, rest=True, smith=SMITHS_BOSS, remove=True, shop=True),
    "Early Act 2":      PowerCheck(2, 12.0,   7,  3.0, smith=SMITHS_EARLY, shop=True),
    "Mid Act 2":        PowerCheck(2, 14.0,  10,  3.0, rest=True, smith=SMITHS_MID, shop=True),
    "Late Act 2":       PowerCheck(2, 18.0,  12,  3.0, rest=True, smith=SMITHS_LATE, shop=True),
    "Act 2 Chest":      PowerCheck(2, 14.0,  12,  3.0, rest=True, smith=SMITHS_MID, shop=True),
    "Act 2 Elite 1":    PowerCheck(2, 15.5,  12,  3.0, rest=True, smith=SMITHS_FIRST_ELITE, shop=True),
    "Act 2 Elite 2":    PowerCheck(2, 17.0,  12,  3.0, rest=True, smith=SMITHS_LATE, shop=True),
    "Act 2 Boss Arena": PowerCheck(2, 22.0,  14,  4.0, rest=True, smith=SMITHS_BOSS, remove=True, shop=True),
    "Early Act 3":      PowerCheck(3, 23.0,  14,  5.0, smith=SMITHS_EARLY, shop=True),
    "Mid Act 3":        PowerCheck(3, 25.5,  17,  5.0, rest=True, smith=SMITHS_MID, shop=True),
    "Late Act 3":       PowerCheck(3, 27.0,  19,  5.0, rest=True, smith=SMITHS_LATE, shop=True),
    "Act 3 Chest":      PowerCheck(3, 25.5,  19,  5.0, rest=True, smith=SMITHS_MID, shop=True),
    "Act 3 Elite 1":    PowerCheck(3, 26.0,  19,  5.0, rest=True, smith=SMITHS_FIRST_ELITE, shop=True),
    "Act 3 Elite 2":    PowerCheck(3, 27.0,  19,  5.0, rest=True, smith=SMITHS_LATE, shop=True),
    "Act 3 Boss Arena": PowerCheck(3, 30.0,  21,  7.0, rest=True, smith=SMITHS_BOSS, remove=True, shop=True),
}

# Chests and elites count separately: Chest Relic N is the run's Nth chest, and Elite Relic N its
# Nth elite; Black Star's extra relic stays a normal relic with no check. Elite-ready runs are
# expected to fight three elites in Act 1 and two in Acts 2 and 3, which makes the seven Elite
# Relic checks.
# A strong run takes extra Act 1 elites easily, while Act 3 is the final act, where losing costs
# the whole run, so runs tend to dodge its elites. A port of the game's map generator, with the
# Swarming Elites that the relic checks assume, finds a path past three elites in 98%, 96% and
# 90% of Act 1, 2 and 3 maps, but past four in only 34%, 17% and 15%.
# Each act's elite rows in REGIONS must match these counts.
ELITES_PER_ACT = (3, 2, 2)

# The main goal of RELIC Regions is so you can have '2 tracks' where you can dodge elites i.e
# get a lot of floor checks
# until you get strong enough to where you can fight elites. In practice this has worked pretty well
# especially with relic 2 and relic 3 which felt too hard at times to logically get
#
# Each relic reward of a run that fights every elite in ELITES_PER_ACT, in the order it takes them.
# Relic 1 is the Act 1 chest, which every path passes in Mid Act 1. Only that run opens the Act 2
# chest as its 5th relic and the Act 3 chest as its 8th, so those chests have their own regions on
# the elite track. Claimable relics count along this order.
RELIC_REGIONS = {
    1: "Mid Act 1",
    2: "Act 1 Elite 1", 3: "Act 1 Elite 2", 4: "Act 1 Elite 3",
    5: "Act 2 Chest",   6: "Act 2 Elite 1", 7: "Act 2 Elite 2",
    8: "Act 3 Chest",   9: "Act 3 Elite 1", 10: "Act 3 Elite 2",
}

# Each Chest Relic and Elite Relic location's region. Chest Relic N is the run's Nth chest and
# Elite Relic N its Nth elite.
RELIC_LOCATIONS = {
    "Chest Relic 1": "Mid Act 1", "Chest Relic 2": "Act 2 Chest", "Chest Relic 3": "Act 3 Chest",
    "Elite Relic 1": "Act 1 Elite 1", "Elite Relic 2": "Act 1 Elite 2", "Elite Relic 3": "Act 1 Elite 3",
    "Elite Relic 4": "Act 2 Elite 1", "Elite Relic 5": "Act 2 Elite 2",
    "Elite Relic 6": "Act 3 Elite 1", "Elite Relic 7": "Act 3 Elite 2",
}

# Each expected elite also sends a bonus Elite Gold check, on top of the Combat Gold check its gold
# reward already is, so Elite Gold N shares its region with Elite Relic N. The item pool keeps its
# gold, and filler fills the extra locations.
ELITE_GOLD_REGIONS = {
    1: "Act 1 Elite 1", 2: "Act 1 Elite 2", 3: "Act 1 Elite 3",
    4: "Act 2 Elite 1", 5: "Act 2 Elite 2",
    6: "Act 3 Elite 1", 7: "Act 3 Elite 2",
}


def last_elite(act: int) -> str:
    """The elite track region of an act's last expected elite."""
    return f"Act {act} Elite {ELITES_PER_ACT[act - 1]}"

# --- Claimable relics ------------------------------------------------------------------------

# How many relic rewards a run has taken by each region, which caps the AP Relic items that count
# towards its power. A run reaches the same chest with very different counts: Mid Act 3 is 3 for a
# run that walked around every elite (one chest per act), while Act 3 Elite 1 is 8 for a run that
# fought all of them.
#
# Path regions count the relics from chests alone: each act's chest from its Mid region on.
# Doesn't take into account the small chance to get chests from events.
# A chest region counts the chests before it; fighting earlier elites adds to that
# (ELITE_RELIC_REWARDS). An elite region counts the relics before its own, Relic N - 1: the fight
# is still ahead on entering.
PATH_RELIC_REWARDS = {
    "Act 1 Hallway": 0, "Mid Act 1": 1, "Late Act 1": 1, "Act 1 Boss Arena": 1,
    "Early Act 2": 1,   "Mid Act 2": 2, "Late Act 2": 2, "Act 2 Boss Arena": 2,
    "Early Act 3": 2,   "Mid Act 3": 3, "Late Act 3": 3, "Act 3 Boss Arena": 3,

    "Act 1 Elite 1": 1, "Act 1 Elite 2": 2, "Act 1 Elite 3": 3,
    "Act 2 Chest": 1,   "Act 2 Elite 1": 5, "Act 2 Elite 2": 6,
    "Act 3 Chest": 2,   "Act 3 Elite 1": 8, "Act 3 Elite 2": 9,
}

# A path or chest region's higher relic count once the run can reach an elite track region: that
# elite's relic number plus the chests passed since. Helper table to better handle relics
# available anytime. Late and Boss regions also credit their own act's elites; Early, Chest and Mid
# only earlier acts', and Early and Chest have not passed their own act's chest yet.
# Each act's elites count from the second on. Two elites an act is what an elite-ready run takes;
# Act 1's third asks for far more power, so a run that can fight only two Act 1 elites still
# claims their relics.
ELITE_RELIC_REWARDS = {
    "Late Act 1":       {"Act 1 Elite 2": 3, "Act 1 Elite 3": 4},
    "Act 1 Boss Arena": {"Act 1 Elite 2": 3, "Act 1 Elite 3": 4},
    "Early Act 2":      {"Act 1 Elite 2": 3, "Act 1 Elite 3": 4},
    "Act 2 Chest":      {"Act 1 Elite 2": 3, "Act 1 Elite 3": 4},
    "Mid Act 2":        {"Act 1 Elite 2": 4, "Act 1 Elite 3": 5},
    "Late Act 2":       {"Act 1 Elite 2": 4, "Act 1 Elite 3": 5, "Act 2 Elite 2": 7},
    "Act 2 Boss Arena": {"Act 1 Elite 2": 4, "Act 1 Elite 3": 5, "Act 2 Elite 2": 7},
    "Early Act 3":      {"Act 1 Elite 2": 4, "Act 1 Elite 3": 5, "Act 2 Elite 2": 7},
    "Act 3 Chest":      {"Act 1 Elite 2": 4, "Act 1 Elite 3": 5, "Act 2 Elite 2": 7},
    "Mid Act 3":        {"Act 1 Elite 2": 5, "Act 1 Elite 3": 6, "Act 2 Elite 2": 8},
    "Late Act 3":       {"Act 1 Elite 2": 5, "Act 1 Elite 3": 6, "Act 2 Elite 2": 8, "Act 3 Elite 2": 10},
    "Act 3 Boss Arena": {"Act 1 Elite 2": 5, "Act 1 Elite 3": 6, "Act 2 Elite 2": 8, "Act 3 Elite 2": 10},
}

# The tables above are written out by hand, so check them against each other.
_EXPECTED_ELITES = [f"Act {act} Elite {number}" for act, elites in enumerate(ELITES_PER_ACT, start=1)
                    for number in range(1, elites + 1)]
assert list(RELIC_REGIONS) == list(range(1, 11)), "the client counts ten relic rewards"
assert [region for region in RELIC_REGIONS.values() if " Elite " in region] == _EXPECTED_ELITES, \
    "RELIC_REGIONS needs one row per elite in ELITES_PER_ACT"
assert ({region for region in REGIONS if " Elite " in region} == set(_EXPECTED_ELITES)), \
    "REGIONS needs exactly one elite row per elite in ELITES_PER_ACT"
assert sorted(RELIC_LOCATIONS.values()) == sorted(RELIC_REGIONS.values()), \
    "each relic reward needs exactly one Chest Relic or Elite Relic location"
assert [RELIC_LOCATIONS[f"Elite Relic {number}"] for number in range(1, 8)] == _EXPECTED_ELITES, \
    "the client counts seven Elite Relic checks, one per expected elite"
assert [RELIC_LOCATIONS[f"Chest Relic {number}"] for number in range(1, 4)] == \
    ["Mid Act 1", "Act 2 Chest", "Act 3 Chest"], "the client counts three Chest Relic checks"
assert list(ELITE_GOLD_REGIONS.values()) == _EXPECTED_ELITES, "the client counts seven Elite Gold checks"
assert all(PATH_RELIC_REWARDS[region] == number - 1 for number, region in RELIC_REGIONS.items()
           if " Elite " in region), "an elite region counts the relic rewards before its own"


# --- Card strength and power from AP items ---------------------------------------------------

# Total card strength from ordinary AP Card Rewards, by how many the run holds (index 0 is none).
# The first rewards are worth a full card each, until a lean deck has most of the cards it keeps.
# After that, extra rewards add choice rather than cards, and each adds less than the one before,
# as a simple card draft model suggested. Half shuffle reaches that point sooner because its
# vanilla card rewards also add cards. Keep a full pool's total (8.5 and 17.3) unless the region
# power is retuned too. Past the end of a table, each extra reward adds the table's last step.
# Basically have diminishing returns on card rewards. Tweak as you see fit
CARD_REWARD_STRENGTH = (0, 1, 2, 3, 4, 5, 5.9, 6.7, 7.4, 8.0, 8.5)
CARD_REWARD_STRENGTH_ALL_SHUFFLED = (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10,
                                     11, 11.95, 12.85, 13.65, 14.4, 15.1, 15.75, 16.3, 16.8, 17.3)
RARE_CARD_POWER = 1.5
RELIC_POWER = 1.5
# Power from a Sight item's second copy (its Sight Bonus). The values are the user's (2026-11-16).
# They count only from SIGHT_BONUS_FIRST_ACT: Sights should stay a surprise that logic barely
# leans on, and Aged Cheese's Max HP has built up by then. Intent, Health and Card bonuses only
# work in singleplayer; logic counts them anyway, as it ignores ascension.
SIGHT_BONUS_FIRST_ACT = 3
SIGHT_BONUS_POWER = {
    "Intent Sight": 1.5,
    "Health Sight": 2.0,
    "Pile Sight": 1.5,
    "Map Sight": 1.0,
    "Card Sight": 2.0,
    "Relic Sight": 1.5,
}
# Half shuffle leaves every other combat card reward vanilla.
VANILLA_CARD_REWARD_SHARE = 0.5
# Card strength of each vanilla card reward. Vanilla rewards arrive one at a time, so early ones
# are often survival picks; every AP Card Reward can be compared at the start of a run.
# note worthy that its less than a normal card reward since once its skipped: its skipped forever
VANILLA_CARD_POWER = 0.85


def card_reward_table(all_shuffled: bool) -> tuple[float, ...]:
    return CARD_REWARD_STRENGTH_ALL_SHUFFLED if all_shuffled else CARD_REWARD_STRENGTH


def card_reward_strength(table: tuple[float, ...], rewards: int) -> float:
    """Card strength from this many ordinary card rewards, extending the table by its last step."""
    if rewards < len(table):
        return table[rewards]
    return table[-1] + (rewards - len(table) + 1) * (table[-1] - table[-2])


def card_rewards_needed(table: tuple[float, ...], strength: float) -> int:
    """The fewest ordinary card rewards whose card strength reaches the given amount."""
    for rewards in range(len(table) + 100):
        if card_reward_strength(table, rewards) >= strength:
            return rewards
    raise ValueError(f"Card rewards cannot reach card strength {strength:g}")


# --- Missing support: requirement added until AP items restore it ----------------------------

REST_POWER_BY_ACT = (3.0, 3.5, 4.0)    # this act's rest tier

# A rest site offers one action. A run that can smith but not rest in this act smiths at each rest
# site instead, so its missing rest tier costs only this share. Missing smiths keep their full
# value: upgrades last the whole run, while the extra heals are rarely needed.
# Basically if you have both options, rests are only currently half as effective
REST_SHARE_WHILE_SMITHING = 0.5
# About one power per upgrade: a run that seeks rest sites upgrades two or three times an act.
# Act 3 upgrades matter less, because the best cards are already upgraded by then.
SMITH_POWER_BY_TIER = (2.5, 2.5, 1.25)
# Removal matters more as the deck grows. These values are a rough estimate.
SHOP_REMOVE_POWER_BY_TIER = (1.0, 1.5, 2.0)
# Neow, then the Act 2 and Act 3 Ancients.
ANCIENT_POWER_BY_TIER = (2.0, 4.5, 4.5)

# Slots a normal shop offers, valued in the order the client restores them: from the end of the
# page, so the first one back is the Power or rare neutral card. The first useful choices matter
# more than a full page. Colored cards and relics total 1.5 each, neutral cards 0.5, potions 1.
SHOP_SLOT_VALUES = (
    ("Shop Card Slot", (0.625, 0.375, 0.25, 0.125, 0.125)),
    ("Shop Colorless Card Slot", (0.375, 0.125)),
    ("Shop Relic Slot", (0.75, 0.5, 0.25)),
    ("Shop Potion Slot", (0.5, 0.375, 0.125)),
)
# Missing shop choices count for more in each act, because purchases stay for the run: about 330
# vanilla gold per act buys roughly two items besides a card removal, and removals add up the same
# way. A page missing every slot costs 1.5, 3 and 4.5.
SHOP_SCALE_BY_ACT = (1 / 3, 2 / 3, 1)
FULL_SHOP_PAGE_VALUE = sum(sum(values) for _, values in SHOP_SLOT_VALUES)


# --- Shop gold (Gold Sanity with Shop Sanity) ------------------------------------------------

# Each act's shop asks for gold from Combat, Elite and Boss Gold items, and the amount grows by act
# because a run spends its gold at earlier shops. Only Act 1 can lean on starting gold (99): it
# covers several Fixed or Super Discount checks, so those shops ask for nothing in Act 1. A check
# costs the same in every slot, by the item it holds; progression is dearest (150 at full price).
# With Discount prices the amounts buy about two progression checks at every act's shop in one
# run; with Tiered prices, about one. Act 3's 300 is about 60% of the gold pool (503).
#
# Gold amounts keep a conservative allowance for Poverty (x0.75). Each act's chest is on every
# path and gives 42-52 gold.
COMBAT_GOLD = 11        # a vanilla fight's gold or a Combat Gold item, with the Poverty allowance
ELITE_GOLD = 30
BOSS_GOLD = 75
STARTING_GOLD = 99
CHEST_GOLD = 31
CHEST_GOLD_ITEM = 35    # a Chest Gold item (47 gold) with the Poverty allowance
# Gold from gold items each act's shop needs, by Shop Sanity Costs.
SHOP_GOLD_BY_COST_MODE = (
    (0, 30, 60),        # Fixed: 15 per check
    (0, 50, 100),       # Super Discount Tiered
    (75, 175, 300),     # Discount Tiered
    (75, 175, 300),     # Tiered
)


# --- Gold for shop choices (Gold Sanity) -----------------------------------------------------

# A shop turns gold into power. With Gold Sanity, whose checks replace vanilla fight gold, shop
# choices count only as far as a run's gold reaches a normal run's by that act's Late region,
# walking around elites. A run counts its starting gold, the Elite, Chest and Boss Gold it holds,
# and every Combat Gold: Combat Gold is small and plentiful, and counting it would make 16 more
# items per character progression in worlds without Shop Sanity.
COMBAT_GOLD_ITEMS = 16  # in a Gold Sanity item pool
CHEST_GOLD_ITEMS = 3    # one per Chest Gold location


def normal_run_gold(act: int) -> int:
    """Gold a normal run has by an act's Late region, walking around elites."""
    fights = REGIONS[f"Late Act {act}"].card_rewards
    return STARTING_GOLD + COMBAT_GOLD * fights + CHEST_GOLD * act + BOSS_GOLD * (act - 1)


def gold_sanity_run_gold(elite_gold_items: int, chest_gold_items: int, boss_gold_items: int) -> int:
    """Gold a Gold Sanity run has for its shops, with every Combat Gold assumed held."""
    return (STARTING_GOLD + COMBAT_GOLD * COMBAT_GOLD_ITEMS + ELITE_GOLD * elite_gold_items
            + CHEST_GOLD_ITEM * chest_gold_items + BOSS_GOLD * boss_gold_items)
