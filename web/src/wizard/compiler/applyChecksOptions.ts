/**
 * @file Compiles the Checks step: Starting Equipment and the check-types grid.
 *
 * Starting Equipment lives here because its progressive items fill slots that only Floor
 * Checks create. Python forces both off without Floor Checks, so this compiler does too,
 * even when stale UI state still says on.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import type { ChecksAnswers } from "../WizardAnswers";
import {
  CHECK_OPTION_KEYS,
  STARTING_EQUIPMENT_OPTION_KEYS,
} from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";
import { requireCatalogOptions } from "./catalogChecks";

export function applyChecksOptions(
  target: CompiledOptions,
  answers: ChecksAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, Object.values(STARTING_EQUIPMENT_OPTION_KEYS));
  requireCatalogOptions(catalog, Object.values(CHECK_OPTION_KEYS));

  const { includeFloorChecks } = answers.types;
  target[STARTING_EQUIPMENT_OPTION_KEYS.progressiveStarterCard] =
    includeFloorChecks && answers.startingEquipment.progressiveStarterCard;
  target[STARTING_EQUIPMENT_OPTION_KEYS.progressiveStarterRelic] =
    includeFloorChecks && answers.startingEquipment.progressiveStarterRelic;

  target[CHECK_OPTION_KEYS.neowSanity] = answers.types.neowSanity;
  target[CHECK_OPTION_KEYS.includeFloorChecks] = includeFloorChecks;
  target[CHECK_OPTION_KEYS.campfireSanity] = answers.types.campfireSanity;
  target[CHECK_OPTION_KEYS.goldSanity] = answers.types.goldSanity;
  target[CHECK_OPTION_KEYS.potionSanity] = answers.types.potionSanity;
  target[CHECK_OPTION_KEYS.shuffleAllCards] = answers.types.shuffleAllCards;
}
