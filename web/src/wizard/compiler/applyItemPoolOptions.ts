/**
 * @file Compiles the Item Pool step: Bonus Items, filler weights and traps.
 *
 * All three share the filler slots the Python world creates. Bonus Items take slots
 * first, and traps replace some of the filler that remains.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import { FILLER_ITEM_DEFINITIONS } from "../FillerItem";
import type {
  FillerAnswers,
  FillerWeightLevel,
  ItemPoolAnswers,
} from "../WizardAnswers";
import {
  TRAP_ITEM_DEFINITIONS,
  TRAP_WEIGHTS,
  type TrapAnswers,
} from "../TrapItem";
import { TRAP_CHANCE_OPTION_KEY } from "../WizardOptionKey";
import { applyBonusItemOptions } from "./applyBonusItemOptions";
import type { CompiledOptions } from "./applyCharacterOptions";
import { getWeightChoiceName, requireCatalogOptions } from "./catalogChecks";

/** Slider state can be edited by hand, so both the integer shape and the bounds matter. */
function isFillerWeightLevel(value: number): value is FillerWeightLevel {
  return Number.isInteger(value) && value >= 0 && value <= 3;
}

function applyFillerWeights(
  target: CompiledOptions,
  answers: FillerAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(
    catalog,
    FILLER_ITEM_DEFINITIONS.map((definition) => definition.optionKey),
  );
  for (const definition of FILLER_ITEM_DEFINITIONS) {
    const level = answers.weights[definition.id];
    if (!isFillerWeightLevel(level)) {
      throw new Error(
        `Filler weight '${definition.id}' must be an integer from 0 through 3.`,
      );
    }
    target[definition.optionKey] = getWeightChoiceName(
      catalog,
      definition.optionKey,
      level,
    );
  }
}

function applyTrapWeights(target: CompiledOptions, answers: TrapAnswers): void {
  target[TRAP_CHANCE_OPTION_KEY] = answers.chance;
  let enabled = false;
  for (const item of TRAP_ITEM_DEFINITIONS) {
    const weight = answers.weights[item.id];
    if (!TRAP_WEIGHTS.includes(weight)) {
      throw new Error(`Invalid weight for '${item.id}'.`);
    }
    target[item.optionKey] = weight;
    enabled ||= weight !== "none";
  }
  if (answers.chance > 0 && !enabled) {
    throw new Error("Enable at least one trap type or set Trap Chance to 0%.");
  }
}

export function applyItemPoolOptions(
  target: CompiledOptions,
  answers: ItemPoolAnswers,
  catalog: OptionCatalog,
): void {
  applyBonusItemOptions(target, answers.bonusItems, catalog);
  applyFillerWeights(target, answers.filler, catalog);
  applyTrapWeights(target, answers.traps);
}
