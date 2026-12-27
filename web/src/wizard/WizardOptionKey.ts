/**
 * @file Declares which generated option keys belong to each guided wizard section.
 *
 * This is the technical registry between the player-facing answer model and the
 * generated Archipelago catalog. Components must not import these keys; section
 * compilers use them to write canonical options, while the review pipeline uses the
 * same registry to select guided YAML fields. Add a new key here when expanding a
 * section, then update that section's answers, component, compiler, and tests.
 */

import type { OptionCatalog } from "../generated/optionCatalog";

/** Generated option keys owned by the Character Setup compiler in both modes. */
export const CHARACTER_OPTION_KEYS = {
  characters: "characters",
  moddedCharacters: "modded_characters",
  pickNumCharacters: "pick_num_characters",
  numCharactersGoal: "num_chars_goal",
  lockCharacters: "lock_characters",
  unlockedCharacter: "unlocked_character",
  useAdvancedCharacters: "use_advanced_characters",
  advancedCharacters: "advanced_characters",
  ascension: "ascension",
  ascensionDown: "ascension_down",
} as const;

/** Generated option keys owned by the Run Settings compiler. */
export const RUN_OPTION_KEYS = {
  relicRewardsAvailableAnytime: "relic_rewards_available_anytime",
  removeOpRelics: "remove_op_relics",
  releaseOnVictory: "release_on_victory",
  eventsInAnyAct: "events_in_any_act",
  seeded: "seeded",
} as const;

/** Generated option keys owned by the Boons compiler. */
export const BOON_OPTION_KEYS = {
  boons: "boons",
  blitzMerchantChance: "blitz_merchant_chance",
  draftShop: "draft_shop",
  draftTokens: "draft_tokens",
  temporaryDraftTokens: "temporary_draft_tokens",
} as const;

/** Generated `remove_op_relics` category names keyed by their Run Settings answer field. */
export const OP_RELIC_CATEGORY_KEYS = {
  ancient: "Ancient",
  rare: "Rare",
} as const;

/** Generated option keys owned by the Challenges compiler. */
export const CHALLENGE_OPTION_KEYS = {
  runModifiers: "run_modifiers",
  enemyHpScaling: "enemy_hp_scaling",
  enemyDamageScaling: "enemy_damage_scaling",
  dreadMode: "dread_mode",
  hiddenIntents: "hidden_intents",
  hiddenHealth: "hidden_health",
  hiddenPiles: "hidden_piles",
  hiddenMap: "hidden_map",
  hiddenCards: "hidden_cards",
  hiddenRelics: "hidden_relics",
  sightBonuses: "sight_bonuses",
  strictCardRewards: "strict_card_rewards",
} as const;

/** Generated option keys owned by the Checks step's Starting Equipment subsection. */
export const STARTING_EQUIPMENT_OPTION_KEYS = {
  progressiveStarterCard: "progressive_starter_card",
  progressiveStarterRelic: "progressive_starter_relic",
} as const;

/** Generated option keys owned by the Ancient questions of Run Settings. */
export const ANCIENT_OPTION_KEYS = {
  relicLocation: "ancient_relic_location",
  relicPool: "ancient_relic_pool",
} as const;

/** Generated option keys owned by the Progression compiler. */
export const PROGRESSION_OPTION_KEYS = {
  progressionBalancing: "progression_balancing",
  accessibility: "accessibility",
} as const;

/** Generated option keys owned by the Checks step's check-types grid. */
export const CHECK_OPTION_KEYS = {
  neowSanity: "neow_sanity",
  includeFloorChecks: "include_floor_checks",
  campfireSanity: "campfire_sanity",
  goldSanity: "gold_sanity",
  potionSanity: "potion_sanity",
  shuffleAllCards: "shuffle_all_cards",
} as const;

/** Generated option keys owned by the Shop compiler. */
export const SHOP_OPTION_KEYS = {
  enabled: "shop_sanity",
  cardSlots: "shop_card_slots",
  neutralCardSlots: "shop_neutral_card_slots",
  relicSlots: "shop_relic_slots",
  potionSlots: "shop_potion_slots",
  removeSlots: "shop_remove_slots",
  costs: "shop_sanity_costs",
} as const;

/** Generated switch owned by the Shop Cards compiler; its weights live in `ShopCardKind.ts`. */
export const SHOP_CARD_OPTION_KEY = "random_shop_cards" as const;

/** Generated switch owned by the Shop Stock compiler; its weights live in `ShopStockKind.ts`. */
export const SHOP_RELIC_OPTION_KEY = "random_shop_relics" as const;

/** Generated switch owned by the Shop Stock compiler; its weights live in `ShopStockKind.ts`. */
export const SHOP_POTION_OPTION_KEY = "random_shop_potions" as const;

/** Generated option key owned by the Bonus Items compiler. */
export const BONUS_ITEM_OPTION_KEY = "bonus_items" as const;

/** Generated option keys owned by the Death Link compiler. */
/** Common Archipelago options owned by the Items & Hints step. */
export const ITEM_OPTION_KEYS = {
  startInventory: "start_inventory",
  startHints: "start_hints",
  localItems: "local_items",
  nonLocalItems: "non_local_items",
} as const;

export const DEATH_LINK_OPTION_KEYS = {
  enabled: "death_link",
  enableFragments: "enable_death_fragments",
  damagePercent: "death_link_damage_percent",
} as const;

export const TRAP_CHANCE_OPTION_KEY = "trap_chance" as const;

export interface GeneratedNumberRange {
  minimum: number;
  maximum: number;
}

/**
 * Reads required numeric bounds for a guided range control.
 *
 * @param catalog - Generated option catalog containing authoritative bounds.
 * @param optionKey - Generated range option whose bounds are required by the UI.
 * @returns Inclusive minimum and maximum values for the control.
 * @throws When the option is absent or does not expose both numeric bounds.
 */
export function getGeneratedNumberRange(
  catalog: OptionCatalog,
  optionKey: string,
): GeneratedNumberRange {
  // Locate the generated entry before inspecting its range metadata.
  const option = catalog.options[optionKey];

  if (!option) {
    throw new Error(`Generated option catalog is missing '${optionKey}'.`);
  }

  // Range-backed controls require both endpoints to remain schema-driven.
  if (option.minimum === undefined || option.maximum === undefined) {
    throw new Error(`Generated option '${optionKey}' has no numeric range.`);
  }

  // Return a small immutable-by-convention presentation model.
  return {
    minimum: option.minimum,
    maximum: option.maximum,
  };
}
