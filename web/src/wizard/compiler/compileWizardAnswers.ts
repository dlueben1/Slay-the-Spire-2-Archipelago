/**
 * @file Compiles the guided answers into one complete Archipelago option object.
 *
 * Each call starts from catalog defaults so stale values cannot survive an edit, then
 * lets each section compiler replace only the options it owns. Validation runs last,
 * on the finished object rather than on the player's intent.
 */

import type { OptionCatalog, OptionValue } from "../../generated/optionCatalog";
import type { WizardAnswers } from "../WizardAnswers";
import { validateFillerBudget } from "../fillerBudget";
import { validateOptions } from "../validation/validateOptions";
import { applyBoonOptions } from "./applyBoonOptions";
import { applyChallengeOptions } from "./applyChallengeOptions";
import { applyChecksOptions } from "./applyChecksOptions";
import {
  applyCharacterOptions,
  type CompiledOptions,
} from "./applyCharacterOptions";
import { applyDeathLinkOptions } from "./applyDeathLinkOptions";
import { applyItemOptions } from "./applyItemOptions";
import { applyItemPoolOptions } from "./applyItemPoolOptions";
import { applyProgressionOptions } from "./applyProgressionOptions";
import { applyRunOptions } from "./applyRunOptions";
import { applyShopsOptions } from "./applyShopsOptions";

/**
 * Builds a complete option object holding every catalog default, in catalog order. YAML
 * import starts from the same baseline, so the two directions cannot disagree on it.
 */
export function createDefaultOptions(catalog: OptionCatalog): CompiledOptions {
  const options: CompiledOptions = {};

  for (const key of catalog.option_order) {
    const option = catalog.options[key];

    if (!option) {
      throw new Error(`Generated option catalog is missing '${key}'.`);
    }

    // Clone collection defaults so compiled output never mutates imported JSON.
    options[key] = structuredClone(option.default as OptionValue);
  }

  return options;
}

/**
 * Compiles all guided answers into a complete Archipelago option configuration.
 *
 * Callers must rerun this from all answers after every UI change and must not keep
 * mutating a previous result, because each call returns a new snapshot.
 *
 * @throws When the catalog is incomplete, a section cannot express the answers, or the
 * final configuration fails schema validation.
 */
export function compileWizardAnswers(
  answers: WizardAnswers,
  catalog: OptionCatalog,
): CompiledOptions {
  const options = createDefaultOptions(catalog);

  applyCharacterOptions(
    options,
    answers.characters,
    catalog,
    answers.checks.types.includeFloorChecks,
  );
  applyRunOptions(options, answers.run, catalog);
  applyChecksOptions(options, answers.checks, catalog);
  applyShopsOptions(options, answers.shops, catalog);
  applyItemPoolOptions(options, answers.itemPool, catalog);
  applyBoonOptions(options, answers.boons, catalog);
  applyChallengeOptions(options, answers.challenges, catalog);
  applyDeathLinkOptions(options, answers.deathLink, catalog);
  applyProgressionOptions(options, answers.progression, catalog);
  applyItemOptions(options, answers.items, answers.characters, catalog);

  validateOptions(options, catalog);
  // Generation fails in world/spire2/world.py when Bonus Items, Sight items and draft
  // tokens outnumber the free filler slots.
  validateFillerBudget(answers);

  return options;
}
