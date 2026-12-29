/** @file Compiles the Progression step into Archipelago's common options. */

import type { OptionCatalog } from "../../generated/optionCatalog";
import type { ProgressionAnswers } from "../WizardAnswers";
import { PROGRESSION_OPTION_KEYS } from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";
import { requireCatalogOptions } from "./catalogChecks";

export function applyProgressionOptions(
  target: CompiledOptions,
  answers: ProgressionAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, Object.values(PROGRESSION_OPTION_KEYS));

  target[PROGRESSION_OPTION_KEYS.progressionBalancing] =
    answers.progressionBalancing;
  target[PROGRESSION_OPTION_KEYS.accessibility] = answers.accessibility;
}
