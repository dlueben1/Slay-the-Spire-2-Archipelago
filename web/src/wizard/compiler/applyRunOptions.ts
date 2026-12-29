/**
 * @file Compiles the Run Settings step: Relic availability, overpowered-relic removal,
 * victory release, seeded runs, and the two Progressive Ancient choices.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import type { OpRelicRemovalAnswers, RunAnswers } from "../WizardAnswers";
import {
  ANCIENT_OPTION_KEYS,
  OP_RELIC_CATEGORY_KEYS,
  RUN_OPTION_KEYS,
} from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";
import { requireAcceptedNames, requireCatalogOptions } from "./catalogChecks";

export function applyRunOptions(
  target: CompiledOptions,
  answers: RunAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, Object.values(RUN_OPTION_KEYS));
  requireCatalogOptions(catalog, Object.values(ANCIENT_OPTION_KEYS));
  requireAcceptedNames(
    catalog,
    RUN_OPTION_KEYS.removeOpRelics,
    Object.values(OP_RELIC_CATEGORY_KEYS),
  );

  // Empty means keep every relic, so the list stays in registry order.
  const removedCategories = Object.entries(OP_RELIC_CATEGORY_KEYS)
    .filter(
      ([field]) => answers.removeOpRelics[field as keyof OpRelicRemovalAnswers],
    )
    .map(([, category]) => category);

  target[RUN_OPTION_KEYS.relicRewardsAvailableAnytime] =
    answers.relicRewardsAvailableAnytime;
  target[RUN_OPTION_KEYS.removeOpRelics] = removedCategories;
  target[RUN_OPTION_KEYS.releaseOnVictory] = answers.releaseOnVictory;
  target[RUN_OPTION_KEYS.eventsInAnyAct] = answers.eventsInAnyAct;
  target[RUN_OPTION_KEYS.seeded] = answers.seeded;
  target[ANCIENT_OPTION_KEYS.relicLocation] = answers.ancients.relicLocation;
  target[ANCIENT_OPTION_KEYS.relicPool] = answers.ancients.relicPool;
}
