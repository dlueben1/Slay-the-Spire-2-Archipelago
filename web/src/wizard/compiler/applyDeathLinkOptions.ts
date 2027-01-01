/**
 * @file Compiles the Death Link step into generated multiplayer death options.
 *
 * Death Link itself controls whether deaths are shared. The wizard presents received
 * fragments, percentage damage, and immediate death as separate concepts even though
 * Python represents the last two with one 0-100 damage option. This compiler owns that
 * translation: no damage becomes 0, configured damage keeps its percentage, and lethal
 * mode becomes 100 while suppressing the mutually exclusive fragment effect.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import type { DeathLinkAnswers } from "../WizardAnswers";
import { DEATH_LINK_OPTION_KEYS } from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";
import { requireCatalogOptions } from "./catalogChecks";

export function applyDeathLinkOptions(
  target: CompiledOptions,
  answers: DeathLinkAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, Object.values(DEATH_LINK_OPTION_KEYS));

  // Validate the damage slider only while its nonlethal damage mode is active.
  if (
    answers.receiveDamage &&
    !answers.beKilled &&
    (!Number.isInteger(answers.damagePercent) ||
      answers.damagePercent < 1 ||
      answers.damagePercent > 100)
  ) {
    throw new Error("Death Link damage must be a whole number from 1 to 100.");
  }

  if (
    answers.enabled &&
    !answers.beKilled &&
    !answers.receiveFragment &&
    !answers.receiveDamage
  ) {
    throw new Error("Select at least one received Death Link effect.");
  }

  // Lethal mode maps to Python's documented 100% damage representation.
  const compiledDamagePercent = answers.beKilled
    ? 100
    : answers.receiveDamage
      ? answers.damagePercent
      : 0;

  // Store all preferences even while Death Link is disabled, so toggling it is lossless.
  target[DEATH_LINK_OPTION_KEYS.enabled] = answers.enabled;
  target[DEATH_LINK_OPTION_KEYS.enableFragments] =
    answers.receiveFragment && !answers.beKilled;
  target[DEATH_LINK_OPTION_KEYS.damagePercent] = compiledDamagePercent;
}
