/**
 * @file Compiles the Boons step: the `boons` set and the Blitz merchant chance.
 *
 * Boons make runs easier, and logic accounts for neither. Unlike Challenges they need no
 * opt-in, so the answers always compile as they are.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import { BOONS } from "../Boon";
import { getOrderedOptionNames } from "../ModifierTableRow";
import type { BoonAnswers } from "../WizardAnswers";
import { BOON_OPTION_KEYS } from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";
import { requireAcceptedNames, requireCatalogOptions } from "./catalogChecks";

export function applyBoonOptions(
  target: CompiledOptions,
  answers: BoonAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, Object.values(BOON_OPTION_KEYS));

  const boons = getOrderedOptionNames(BOONS, answers.selected);
  requireAcceptedNames(catalog, BOON_OPTION_KEYS.boons, boons);

  target[BOON_OPTION_KEYS.boons] = boons;
  target[BOON_OPTION_KEYS.blitzMerchantChance] = answers.blitzMerchantChance;
}
