/**
 * @file Compiles Bonus Item rows into the generated `bonus_items` option.
 *
 * Each row becomes one ordered entry keyed by its bonus item type, with exactly one
 * selector: a specific `Value` (relic ID, enchantment name, card or Max HP amount) or a
 * non-empty `Pools` list. The Python `BonusItems` schema accepts that shape verbatim, so
 * this compiler validates answers against the relic, enchantment and card source data and
 * keeps the player's row order. Capacity against filler slots is deliberately not checked;
 * generation-time enforcement lives in the Python world.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import {
  findBonusEnchantment,
  isBonusEnchantmentTier,
} from "../BonusEnchantmentData";
import { formatBonusCardPool, parseBonusCardPool } from "../BonusCardData";
import { isBonusRelicPool, isEligibleSpecificRelicId } from "../BonusRelicData";
import { isEnchantmentBonusItem, type BonusItemAnswer } from "../WizardAnswers";
import { BONUS_ITEM_OPTION_KEY } from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";

type CompiledBonusItem = Record<
  string,
  Record<string, string | number | string[]>
>;
type CompiledBonusItems = CompiledBonusItem[];

export const BONUS_MAX_HP_DEFAULT = 6;
/** Largest Max HP bonus accepted by the APWorld (`BONUS_MAX_HP_LIMIT` in items.py). */
export const BONUS_MAX_HP_LIMIT = 50;

function requireKnownPools(
  pools: readonly string[],
  isKnown: (pool: string) => boolean,
  poolName: string,
  shortName: string,
  context: string,
): void {
  if (!Array.isArray(pools) || pools.length === 0) {
    throw new Error(`${context} must select at least one ${poolName}.`);
  }
  const seenPools = new Set<string>();
  for (const pool of pools) {
    if (!isKnown(pool)) {
      throw new Error(`${context} selects unknown ${poolName} '${pool}'.`);
    }
    if (seenPools.has(pool)) {
      throw new Error(
        `${context} selects ${shortName} '${pool}' more than once.`,
      );
    }
    seenPools.add(pool);
  }
}

function compileEnchantmentItem(
  item: Extract<BonusItemAnswer, { kind: "ENCHANTMENT" | "ENCHANTED_CARDS" }>,
  context: string,
): CompiledBonusItem {
  if (item.mode === "specific") {
    const enchantment = findBonusEnchantment(item.enchantment);
    if (!enchantment) {
      throw new Error(
        `${context} selects '${item.enchantment}', which is not an enchantment bonus items can give.`,
      );
    }
    return { [item.kind]: { Value: enchantment.name } };
  }

  requireKnownPools(
    item.tiers,
    isBonusEnchantmentTier,
    "enchantment tier",
    "tier",
    context,
  );
  return { [item.kind]: { Pools: [...item.tiers] } };
}

function compileCardsItem(
  item: Extract<BonusItemAnswer, { kind: "CARDS" }>,
  context: string,
): CompiledBonusItem {
  if (item.mode === "specific") {
    const card = item.card.trim();
    if (!card) {
      throw new Error(`${context} must name a card.`);
    }
    return { CARDS: { Value: card } };
  }

  if (!Array.isArray(item.pools) || item.pools.length === 0) {
    throw new Error(`${context} must have at least one card pool.`);
  }
  const pools: string[] = [];
  for (const pool of item.pools) {
    const parts = parseBonusCardPool(pool);
    if ("error" in parts) {
      throw new Error(
        `${context} has card pool '${pool}', which is not valid: ${parts.error}.`,
      );
    }
    const canonical = formatBonusCardPool(parts);
    if (pools.includes(canonical)) {
      throw new Error(
        `${context} has card pool '${canonical}' more than once.`,
      );
    }
    pools.push(canonical);
  }
  return { CARDS: { Pools: pools } };
}

function compileBonusItem(
  item: BonusItemAnswer,
  index: number,
): CompiledBonusItem {
  const context = `Bonus Item ${index + 1}`;

  if (item.kind === "MAX_HP") {
    if (
      !Number.isInteger(item.amount) ||
      item.amount < 1 ||
      item.amount > BONUS_MAX_HP_LIMIT
    ) {
      throw new Error(
        `${context} must give between 1 and ${BONUS_MAX_HP_LIMIT} Max HP.`,
      );
    }
    return { MAX_HP: { Value: item.amount } };
  }

  if (isEnchantmentBonusItem(item)) {
    return compileEnchantmentItem(item, context);
  }

  if (item.kind === "CARDS") {
    return compileCardsItem(item, context);
  }

  // The types rule this out, but answers restored from browser storage keep their rows
  // whole, so a saved row can still carry a kind the builder no longer has.
  if (item.kind !== "WAX_RELIC" && item.kind !== "RELIC") {
    throw new Error(
      `${context} uses unsupported type '${String((item as BonusItemAnswer).kind)}'.`,
    );
  }

  if (item.mode === "specific") {
    if (!isEligibleSpecificRelicId(item.relicId, item.kind)) {
      throw new Error(
        `${context} selects '${item.relicId}', which is not an eligible bonus relic. It may be a pickup effect on a Wax Relic, or outside the valid pools.`,
      );
    }

    return { [item.kind]: { Value: item.relicId } };
  }

  if (item.mode === "random") {
    requireKnownPools(
      item.pools,
      isBonusRelicPool,
      "relic pool",
      "pool",
      context,
    );
    return { [item.kind]: { Pools: [...item.pools] } };
  }

  throw new Error(
    `${context} must be either a specific relic or a randomized pool selection.`,
  );
}

export function applyBonusItemOptions(
  target: CompiledOptions,
  answers: BonusItemAnswer[],
  catalog: OptionCatalog,
): void {
  const option = catalog.options[BONUS_ITEM_OPTION_KEY];
  if (!option) {
    throw new Error(
      `Generated option catalog is missing '${BONUS_ITEM_OPTION_KEY}'.`,
    );
  }
  if (option.kind !== "list") {
    throw new Error(
      `Generated option '${BONUS_ITEM_OPTION_KEY}' must be a list, got '${option.kind}'.`,
    );
  }

  const compiled: CompiledBonusItems = answers.map(compileBonusItem);
  target[BONUS_ITEM_OPTION_KEY] = compiled;
}
