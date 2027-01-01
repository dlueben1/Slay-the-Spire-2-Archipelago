/**
 * @file Builds player-facing review copy from wizard answers.
 *
 * Review text is derived from the same player intent sent to the compiler, but it does
 * not inspect or translate Archipelago options. Add summary builders here when adding
 * guided sections, then compose them in the review UI. This keeps prose generation out
 * of Vue templates and keeps the compiler focused on technical values.
 */

import type {
  AscensionConfigurationAnswers,
  AncientAnswers,
  BonusItemAnswer,
  BoonAnswers,
  ChallengeAnswers,
  CharacterAnswers,
  ChecksAnswers,
  CheckTypeAnswers,
  DeathLinkAnswers,
  FillerAnswers,
  ItemAnswers,
  ItemPoolAnswers,
  ProgressionAnswers,
  RunAnswers,
  ShopCardAnswers,
  ShopCardKindId,
  ShopPotionKindId,
  ShopRelicKindId,
  ShopStockAnswers,
  ShopAnswers,
  ShopsAnswers,
  StartingEquipmentAnswers,
  WizardAnswers,
} from "./WizardAnswers";
import {
  countSightItems,
  hasSecondSightCopy,
  SIGHTS,
  type SightCopies,
} from "./Sight";
import { itemName } from "./ItemNames";
import { optionCatalog } from "../generated/optionCatalog";
import {
  getBonusItemDisplayRows,
  type BonusItemDisplayRow,
} from "./BonusItemDisplay";
import {
  getConfiguredCharacterNames,
  getSelectedBetaOnlyCharacters,
} from "./CharacterRoster";
import { getActiveBetaOnlyChallenges } from "./betaOnlyOptions";
import { BOONS } from "./Boon";
import { RUN_MODIFIERS } from "./RunModifier";

export interface WizardReviewSection {
  title: string;
  summary: string;
  /** Optional structured rows rendered beneath the prose summary (Bonus Items). */
  items?: BonusItemDisplayRow[];
  /** Optional caution shown with the summary, such as challenges logic ignores. */
  warning?: string;
}

/** Joins names as English prose with an Oxford comma. */
function joinNames(names: readonly string[]): string {
  // Valid rosters are never empty; the fallback is defensive.
  if (names.length < 2) {
    return names[0] ?? "no characters";
  }

  if (names.length === 2) {
    return `${names[0]} and ${names[1]}`;
  }

  return `${names.slice(0, -1).join(", ")}, and ${names.at(-1)}`;
}

function countWord(count: number): string {
  return (
    [
      "zero",
      "one",
      "two",
      "three",
      "four",
      "five",
      "six",
      "seven",
      "eight",
      "nine",
      "ten",
    ][count] ?? String(count)
  );
}

function summarizeAscensionConfiguration(
  configuration: AscensionConfigurationAnswers,
): string {
  if (!configuration.enabled.length) {
    return "no active Ascensions";
  }

  const enabledLabels = configuration.enabled.map((level) => `A${level}`);
  const downLabels = configuration.ascensionDownsEnabled
    ? configuration.downs.map((level) => `A${level}`)
    : [];
  const downSummary = downLabels.length
    ? `; Downs for ${joinNames(downLabels)}`
    : "; no Ascension Downs";

  return `${joinNames(enabledLabels)}${downSummary}`;
}

function summarizeCharacterAscensions(answers: CharacterAnswers): string {
  if (answers.ascensionMode === "shared") {
    return `Every character uses ${summarizeAscensionConfiguration(answers.sharedAscensions)}.`;
  }

  const summaries: string[] = [];

  for (const character of answers.selectedCharacters) {
    const configuration = answers.individualAscensions[character];

    if (configuration) {
      summaries.push(
        `${character}: ${summarizeAscensionConfiguration(configuration)}`,
      );
    }
  }

  for (const moddedCharacter of answers.moddedCharacters) {
    const characterName =
      moddedCharacter.name.trim() || "unnamed modded character";
    summaries.push(
      `${characterName}: ${summarizeAscensionConfiguration(moddedCharacter.ascensions)}`,
    );
  }

  return `Ascensions are configured separately — ${summaries.join("; ")}.`;
}

export function describeBetaOnlyCharacters(
  answers: CharacterAnswers,
): string | undefined {
  const names = getSelectedBetaOnlyCharacters(answers);

  if (!names.length) {
    return undefined;
  }

  const verb = names.length === 1 ? "is" : "are";

  return `${joinNames(names)} ${verb} only in the game's beta branch, so this YAML needs Slay the Spire II on the beta branch.`;
}

function summarizeStarterOverrides(
  answers: CharacterAnswers,
  includeFloorChecks: boolean,
): string {
  const characters = [
    ...answers.selectedCharacters.map((name) => ({
      name,
      overrides: answers.individualStarterOverrides?.[name],
    })),
    ...answers.moddedCharacters.map((character) => ({
      name: character.name.trim(),
      overrides: character.starterOverrides,
    })),
  ];
  const starters: string[] = [];

  for (const { name, overrides } of characters) {
    for (const [key, label] of [
      ["progressiveStarterCard", "starter card"],
      ["progressiveStarterRelic", "starter relic"],
    ] as const) {
      const value = overrides?.[key];
      if (value === "enabled" || value === "disabled") {
        starters.push(`${name}: progressive ${label} ${value}`);
      }
    }
  }

  if (!starters.length) {
    return "";
  }

  return includeFloorChecks
    ? ` Per-character overrides: ${starters.join("; ")}. Other starter settings inherit the global defaults.`
    : " Saved per-character starter overrides are inactive because Floor Checks are off.";
}

/**
 * Summarizes Character Setup choices in gameplay language.
 *
 * @remarks Compile and validate before displaying this summary so impossible answer
 * combinations cannot be presented as if they were valid.
 */
export function summarizeCharacterAnswers(
  answers: CharacterAnswers,
  includeFloorChecks = true,
): string {
  const roster = getConfiguredCharacterNames(answers);

  const count =
    answers.selectionMode === "random"
      ? answers.randomCharacterCount
      : roster.length;

  const selection =
    answers.selectionMode === "random"
      ? `${countWord(count)} of ${joinNames(roster)} will be randomly selected.`
      : `You will play ${joinNames(roster)}.`;

  const availability =
    answers.availability === "all"
      ? "All generated characters will be available from the start."
      : answers.availability === "random"
        ? "You will begin with one random character and unlock the rest through the multiworld."
        : `You will begin with ${answers.startingCharacter ?? "your chosen character"} and unlock the rest through the multiworld.`;

  const goalCount = answers.goal === "all" ? count : answers.goal;

  const goal =
    goalCount === count
      ? `${count === 1 ? "That character" : "All of them"} must complete a run to reach your goal.`
      : `${countWord(goalCount)} ${goalCount === 1 ? "character" : "characters"} must complete a run to reach your goal.`;

  const ascensions = summarizeCharacterAscensions(answers);
  const starters = summarizeStarterOverrides(answers, includeFloorChecks);

  return `${selection} ${availability} ${goal} ${ascensions}${starters}`;
}

/** Describes relative odds rather than promising exact percentages. */
export function summarizeFillerAnswers(answers: FillerAnswers): string {
  const levels = Object.values(answers.weights);
  const countAt = (level: number): number =>
    levels.filter((chosen) => chosen === level).length;

  return `Your filler pool enables ${levels.length - countAt(0)} of ${levels.length} reward types: ${countAt(1)} at low odds, ${countAt(2)} at medium odds, and ${countAt(3)} at high odds.`;
}

/** Plural labels for the review sentence, in option order. */
const SHOP_CARD_KIND_LABELS: readonly [ShopCardKindId, string][] = [
  ["attack", "Attacks"],
  ["skill", "Skills"],
  ["power", "Powers"],
  ["common", "Commons"],
  ["uncommon", "Uncommons"],
  ["rare", "Rares"],
  ["colorless", "colorless cards"],
  ["event", "Event cards"],
];

/** Plural labels for the review sentence, in option order. */
const SHOP_RELIC_KIND_LABELS: readonly [ShopRelicKindId, string][] = [
  ["common", "Commons"],
  ["uncommon", "Uncommons"],
  ["rare", "Rares"],
  ["shop", "Shop relics"],
  ["event", "Event relics"],
  ["ancient", "Ancient relics"],
];

/** Plural labels for the review sentence, in option order. */
const SHOP_POTION_KIND_LABELS: readonly [ShopPotionKindId, string][] = [
  ["common", "Commons"],
  ["uncommon", "Uncommons"],
  ["rare", "Rares"],
  ["otherClass", "other classes' potions"],
  ["event", "Event potions"],
];

function summarizeShopStock<KindId extends string>(
  answers: ShopStockAnswers<KindId>,
  labels: readonly [KindId, string][],
  noun: "card" | "relic" | "potion",
): string {
  const kinds = labels
    .filter(([id]) => answers.weights[id] > 0)
    .map(([, label]) => label);
  if (!answers.enabled || kinds.length === 0) {
    return `Shops sell their usual ${noun}s.`;
  }
  return `Each shop ${noun} slot holds a random kind of ${noun}: ${kinds.join(", ")}.`;
}

export function summarizeShopCardAnswers(answers: ShopCardAnswers): string {
  return summarizeShopStock(answers, SHOP_CARD_KIND_LABELS, "card");
}

export function summarizeShopRelicAnswers(
  answers: ShopStockAnswers<ShopRelicKindId>,
): string {
  return summarizeShopStock(answers, SHOP_RELIC_KIND_LABELS, "relic");
}

export function summarizeShopPotionAnswers(
  answers: ShopStockAnswers<ShopPotionKindId>,
): string {
  return summarizeShopStock(answers, SHOP_POTION_KIND_LABELS, "potion");
}

export function summarizeRunAnswers(answers: RunAnswers): string {
  const immediateRelics =
    answers.relicRewardsAvailableAnytime === 0
      ? "Every Archipelago Relic item requires an earned in-run relic reward before it can be claimed."
      : `The first ${countWord(
          answers.relicRewardsAvailableAnytime,
        )} Archipelago Relic ${
          answers.relicRewardsAvailableAnytime === 1 ? "item is" : "items are"
        } available immediately.`;
  const removedCategories: string[] = [];
  if (answers.removeOpRelics.ancient) {
    removedCategories.push("Anytime Ancient");
  }
  if (answers.removeOpRelics.rare) {
    removedCategories.push("Rare");
  }
  const opRelics = removedCategories.length
    ? `Overpowered ${removedCategories.join(" and ")} relics are removed.`
    : "Every relic can appear.";
  const victoryRelease = answers.releaseOnVictory
    ? "A winning character's remaining checks are released when their goal is recorded."
    : "A winning character's remaining checks are not released automatically.";
  const eventActs = answers.eventsInAnyAct
    ? "In singleplayer, events can appear in any act."
    : "Events appear only in their usual acts.";
  const seeded = answers.seeded
    ? "Each character uses a fixed seed."
    : "Runs are not assigned fixed seeds.";

  const ancients = summarizeAncientAnswers(answers.ancients);

  return `${immediateRelics} ${opRelics} ${victoryRelease} ${eventActs} ${seeded} ${ancients}`;
}

export function summarizeBoonAnswers(answers: BoonAnswers): string {
  const names = BOONS.filter((boon) =>
    answers.selected.includes(boon.optionName),
  ).map((boon) => boon.name);
  const boons = names.length
    ? `${joinNames(names)} ${names.length === 1 ? "applies" : "apply"} to every run; logic ignores ${names.length === 1 ? "it" : "them"}.`
    : "No Boons are selected.";
  const blitzMerchants = answers.blitzMerchantChance
    ? ` ${answers.blitzMerchantChance}% of shops are Blitz merchants. They are very strong and logic ignores them; they need the game's beta branch.`
    : "";

  const draftShop = answers.draftShop
    ? ` A Draft Shop opens at the start of every singleplayer run, with ${answers.draftTokens} Draft and ${answers.temporaryDraftTokens} Temporary Draft Tokens in the item pool.`
    : "";

  return `${boons}${blitzMerchants}${draftShop}`;
}

export function hasActiveChallenges(answers: ChallengeAnswers): boolean {
  return (
    answers.enabled &&
    (answers.runModifiers.length > 0 ||
      answers.enemyHpScaling > 0 ||
      answers.enemyDamageScaling > 0 ||
      answers.dreadMode ||
      countSightItems(answers) > 0 ||
      answers.strictCardRewards)
  );
}

export function describeChallengeWarnings(
  answers: ChallengeAnswers,
): string | undefined {
  if (!hasActiveChallenges(answers)) {
    return undefined;
  }

  const warnings = [
    "Challenges are on. Logic doesn't account for them, so a seed can get stuck if runs become too hard to win.",
  ];
  const betaOnly = getActiveBetaOnlyChallenges(answers);

  if (betaOnly.length) {
    const verb = betaOnly.length === 1 ? "is" : "are";
    const pronoun = betaOnly.length === 1 ? "it" : "them";
    warnings.push(
      `${joinNames(betaOnly)} ${verb} only in the game's beta branch. On the main branch the slot plays without ${pronoun}.`,
    );
  }

  return warnings.join(" ");
}

function describeSightItems(
  copies: Exclude<SightCopies, "off">,
  itemName: string,
): string {
  if (copies === "one") {
    return itemName;
  }
  return copies === "two"
    ? `either of two ${itemName}s`
    : `any of ${copies} ${itemName}s`;
}

function describeSightBonuses(answers: ChallengeAnswers): string {
  const names = SIGHTS.filter(
    (sight) =>
      answers.sightBonuses[sight.bonusField] &&
      hasSecondSightCopy(answers, sight),
  ).map((sight) => sight.itemName);
  if (!names.length) {
    return "";
  }
  return names.length === 1
    ? `A second ${names[0]} adds its Sight Bonus.`
    : `Second copies of ${joinNames(names)} add their Sight Bonuses.`;
}

export function summarizeChallengeAnswers(answers: ChallengeAnswers): string {
  if (!hasActiveChallenges(answers)) {
    return "No challenges are on.";
  }

  const sentences: string[] = [];

  if (answers.runModifiers.length) {
    const names = RUN_MODIFIERS.filter((modifier) =>
      answers.runModifiers.includes(modifier.optionName),
    ).map((modifier) => modifier.name);
    sentences.push(`Run Modifiers: ${joinNames(names)}.`);
  }

  if (answers.enemyHpScaling > 0) {
    sentences.push(
      `Enemies have ${answers.enemyHpScaling}% more max HP in Acts 2 and 3.`,
    );
  }

  if (answers.enemyDamageScaling > 0) {
    sentences.push(
      `Enemies deal ${answers.enemyDamageScaling}% more damage in Acts 2 and 3.`,
    );
  }

  if (answers.dreadMode) {
    sentences.push(
      "Runs are Dread runs, with the Ascensions from Character Setup.",
    );
  }

  for (const sight of SIGHTS) {
    const copies = answers[sight.copiesField];
    if (copies !== "off") {
      sentences.push(
        `${sight.hiddenSummary} until ${describeSightItems(copies, sight.itemName)} is found.`,
      );
    }
  }

  const sightBonuses = describeSightBonuses(answers);
  if (sightBonuses) {
    sentences.push(sightBonuses);
  }

  if (answers.strictCardRewards) {
    sentences.push("Card Rewards in the AP Menu are picked one at a time.");
  }

  return sentences.join(" ");
}

export function summarizeStartingEquipmentAnswers(
  answers: StartingEquipmentAnswers,
  includeFloorChecks: boolean,
): string {
  // Match compilation and Python normalization when Floor Checks are unavailable.
  if (!includeFloorChecks) {
    return "Progressive Starting Equipment is disabled because Floor Checks are off.";
  }

  const enabled: string[] = [];

  if (answers.progressiveStarterCard) {
    enabled.push("starter cards");
  }

  if (answers.progressiveStarterRelic) {
    enabled.push("starter relics");
  }

  if (!enabled.length) {
    return "Progressive Starting Equipment is disabled by default.";
  }

  return `Progressive ${joinNames(enabled)} are enabled by default.`;
}

export function summarizeAncientAnswers(answers: AncientAnswers): string {
  const timing =
    answers.relicLocation === "anytime"
      ? "Progressive Ancient rewards can be claimed as soon as they arrive."
      : "Progressive Ancient rewards wait for the normal start-of-act encounter.";

  const pool = {
    balanced: "Ancient choices use each act's natural pool.",
    chaos: "Ancient choices may come from any appropriate Ancient in that act.",
    true_chaos:
      "Act 2 and Act 3 Ancient pools are combined for both progressive rewards.",
  }[answers.relicPool];

  return `${timing} ${pool}`;
}

export function summarizeProgressionAnswers(
  answers: ProgressionAnswers,
): string {
  const progression = `Progression balancing is set to ${answers.progressionBalancing}.`;
  const accessibility =
    answers.accessibility === "full"
      ? "All locations must remain reachable."
      : "Only goal-required locations must remain reachable.";
  return `${progression} ${accessibility}`;
}

export function summarizeCheckAnswers(answers: CheckTypeAnswers): string {
  const enabled: string[] = [];

  if (answers.neowSanity) {
    enabled.push("Neow's Blessing");
  }

  if (answers.includeFloorChecks) {
    enabled.push("floor checks");
  }

  if (answers.campfireSanity) {
    enabled.push("campfire actions");
  }

  if (answers.goldSanity) {
    enabled.push("gold rewards");
  }

  if (answers.potionSanity) {
    enabled.push("potion drops");
  }

  if (answers.shuffleAllCards) {
    enabled.push("every card reward");
  }

  if (!enabled.length) {
    return "No optional check or reward categories are enabled.";
  }

  return `The multiworld also shuffles ${joinNames(enabled)}.`;
}

export function summarizeShopAnswers(answers: ShopAnswers): string {
  if (!answers.enabled) {
    return "Shop Sanity is disabled; shop inventory and card removal remain vanilla.";
  }

  const slots = `${answers.cardSlots} colored card, ${answers.neutralCardSlots} neutral card, ${answers.relicSlots} relic, and ${answers.potionSlots} potion slots are shuffled.`;
  const removal = answers.removeSlots
    ? "Card removal is a three-stage progressive unlock."
    : "Card removal remains available normally.";

  const costs = {
    Fixed: "Every AP shop purchase costs 15 gold.",
    Super_Discount_Tiered:
      "AP shop purchases use super-discount tiered prices.",
    Discount_Tiered: "AP shop purchases use discount tiered prices.",
    Tiered: "AP shop purchases use ordinary tiered prices.",
  }[answers.costs];

  return `${slots} ${removal} ${costs}`;
}

export function summarizeBonusItemAnswers(answers: BonusItemAnswer[]): string {
  if (!answers.length) {
    return "No Bonus Items are added to the item pool.";
  }

  // Rows are listed individually beneath this summary, so the prose stays compact.
  return `${countWord(answers.length)} Bonus ${
    answers.length === 1 ? "Item is" : "Items are"
  } added to the item pool before any filler.`;
}

export function summarizeChecksAnswers(answers: ChecksAnswers): string {
  const startingEquipment = summarizeStartingEquipmentAnswers(
    answers.startingEquipment,
    answers.types.includeFloorChecks,
  );
  const checks = summarizeCheckAnswers(answers.types);
  return `${checks} ${startingEquipment}`;
}

export function summarizeShopsAnswers(answers: ShopsAnswers): string {
  const shop = summarizeShopAnswers(answers.shop);
  const shopCards = summarizeShopCardAnswers(answers.shopCards);
  const shopRelics = summarizeShopRelicAnswers(answers.shopRelics);
  const shopPotions = summarizeShopPotionAnswers(answers.shopPotions);
  return `${shop} ${shopCards} ${shopRelics} ${shopPotions}`;
}

export function summarizeItemPoolAnswers(answers: ItemPoolAnswers): string {
  const bonusItems = summarizeBonusItemAnswers(answers.bonusItems);
  const filler = summarizeFillerAnswers(answers.filler);
  const traps =
    answers.traps.chance === 0
      ? "Traps are disabled."
      : `${answers.traps.chance}% of filler slots become traps, with ${Object.values(answers.traps.weights).filter((weight) => weight !== "none").length} trap types enabled. At most one queued trap applies per player per turn.`;
  return `${bonusItems} ${filler} ${traps}`;
}

export function summarizeDeathLinkAnswers(answers: DeathLinkAnswers): string {
  if (!answers.enabled) {
    return "Death Link is disabled.";
  }

  // Lethal mode replaces both preserved nonlethal preferences in the compiler.
  if (answers.beKilled) {
    return "A received Death Link kills you by dealing 100% of your maximum health in damage; nonlethal effects are disabled.";
  }

  const effects: string[] = [];

  if (answers.receiveFragment) {
    effects.push("adds a Death Fragment Curse card");
  }

  if (answers.receiveDamage) {
    effects.push(
      `deals ${answers.damagePercent}% of your maximum health in damage`,
    );
  }

  if (!effects.length) {
    return "Death Link is enabled, but a received death has no additional effect.";
  }

  return `A received Death Link ${joinNames(effects)}.`;
}

export function summarizeItemAnswers(answers: ItemAnswers): string {
  const sentences: string[] = [];

  if (answers.startingInventory.length) {
    const stacks = answers.startingInventory.map((stack) => {
      const name = itemName(stack.character, stack.item);
      return stack.count === 1 ? name : `${stack.count}× ${name}`;
    });
    sentences.push(`You start with ${joinNames(stacks)}.`);
  } else {
    sentences.push("You start with no extra items.");
  }
  if (answers.startHints.length) {
    sentences.push(
      `${joinNames(answers.startHints)} ${answers.startHints.length === 1 ? "is" : "are"} hinted from the start.`,
    );
  }
  if (answers.localItems.length) {
    sentences.push(`${joinNames(answers.localItems)} stay in your world.`);
  }
  if (answers.nonLocalItems.length) {
    sentences.push(
      `${joinNames(answers.nonLocalItems)} go to other players' worlds.`,
    );
  }
  return sentences.join(" ");
}

/** Returns null when nothing was kept. */
export function summarizeKeptOptions(
  keptOptions: Readonly<Record<string, unknown>>,
): string | null {
  const names = Object.keys(keptOptions).map(
    (key) => optionCatalog.options[key]?.display_name ?? key,
  );
  if (!names.length) {
    return null;
  }
  return `Your imported YAML's ${joinNames(names)} ${names.length === 1 ? "is" : "are"} kept as written. The builder doesn't ask about ${names.length === 1 ? "it" : "them"}; edit the downloaded YAML to change ${names.length === 1 ? "it" : "them"}.`;
}

export function buildWizardReviewSections(
  answers: WizardAnswers,
): WizardReviewSection[] {
  const sections: WizardReviewSection[] = [
    {
      title: "Character Setup",
      summary: summarizeCharacterAnswers(
        answers.characters,
        answers.checks.types.includeFloorChecks,
      ),
      warning: describeBetaOnlyCharacters(answers.characters),
    },
    { title: "Run Settings", summary: summarizeRunAnswers(answers.run) },
    { title: "Checks", summary: summarizeChecksAnswers(answers.checks) },
    { title: "Shops", summary: summarizeShopsAnswers(answers.shops) },
    {
      title: "Item Pool",
      summary: summarizeItemPoolAnswers(answers.itemPool),
      items: getBonusItemDisplayRows(answers.itemPool.bonusItems),
    },
    { title: "Boons", summary: summarizeBoonAnswers(answers.boons) },
    {
      title: "Challenges",
      summary: summarizeChallengeAnswers(answers.challenges),
      warning: describeChallengeWarnings(answers.challenges),
    },
    {
      title: "Death Link",
      summary: summarizeDeathLinkAnswers(answers.deathLink),
    },
    {
      title: "Progression",
      summary: summarizeProgressionAnswers(answers.progression),
    },
    { title: "Items & Hints", summary: summarizeItemAnswers(answers.items) },
  ];

  const kept = summarizeKeptOptions(answers.keptOptions);
  if (kept !== null) {
    sections.push({ title: "Kept From Your YAML", summary: kept });
  }

  return sections;
}
