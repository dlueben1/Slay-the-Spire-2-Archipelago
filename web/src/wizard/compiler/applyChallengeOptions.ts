/**
 * @file Compiles the Challenges step: difficulty options that make runs harder without
 * changing logic. These are the Run Modifiers, per-act enemy scaling, the Sight item
 * counts and Sight Bonuses of the hidden-information challenges, Dread mode, and Strict
 * Card Rewards.
 *
 * Challenges are opt-in. While the switch is off, the catalog defaults written by the root
 * compiler stay in place, even if challenges were ticked earlier, so the answers survive.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import { getOrderedOptionNames } from "../ModifierTableRow";
import { RUN_MODIFIERS } from "../RunModifier";
import { getSightBonusNames, SIGHT_COPY_COUNTS, SIGHTS } from "../Sight";
import type { ChallengeAnswers } from "../WizardAnswers";
import { CHALLENGE_OPTION_KEYS } from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";
import { requireAcceptedNames, requireCatalogOptions } from "./catalogChecks";

export function applyChallengeOptions(
  target: CompiledOptions,
  answers: ChallengeAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, Object.values(CHALLENGE_OPTION_KEYS));

  if (!answers.enabled) {
    return;
  }

  const runModifiers = getOrderedOptionNames(
    RUN_MODIFIERS,
    answers.runModifiers,
  );
  requireAcceptedNames(
    catalog,
    CHALLENGE_OPTION_KEYS.runModifiers,
    runModifiers,
  );
  const sightBonuses = getSightBonusNames(answers.sightBonuses);
  requireAcceptedNames(
    catalog,
    CHALLENGE_OPTION_KEYS.sightBonuses,
    sightBonuses,
  );

  target[CHALLENGE_OPTION_KEYS.runModifiers] = runModifiers;
  target[CHALLENGE_OPTION_KEYS.enemyHpScaling] = answers.enemyHpScaling;
  target[CHALLENGE_OPTION_KEYS.enemyDamageScaling] = answers.enemyDamageScaling;
  target[CHALLENGE_OPTION_KEYS.dreadMode] = answers.dreadMode;
  for (const sight of SIGHTS) {
    target[CHALLENGE_OPTION_KEYS[sight.copiesField]] =
      SIGHT_COPY_COUNTS[answers[sight.copiesField]];
  }
  target[CHALLENGE_OPTION_KEYS.sightBonuses] = sightBonuses;
  target[CHALLENGE_OPTION_KEYS.strictCardRewards] = answers.strictCardRewards;
}
