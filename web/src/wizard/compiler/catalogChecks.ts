/**
 * @file Schema checks shared by the section compilers.
 *
 * A regenerated catalog can rename or remove an option the wizard writes. These checks
 * fail in the compiler, naming the option, rather than inside Archipelago's generator.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import { FILLER_WEIGHT_NAMES } from "../FillerItem";
import type { FillerWeightLevel } from "../WizardAnswers";

export function requireCatalogOptions(
  catalog: OptionCatalog,
  optionKeys: readonly string[],
): void {
  for (const optionKey of optionKeys) {
    if (!catalog.options[optionKey]) {
      throw new Error(`Generated option catalog is missing '${optionKey}'.`);
    }
  }
}

export function requireAcceptedNames(
  catalog: OptionCatalog,
  optionKey: string,
  names: readonly string[],
): void {
  const validKeys = catalog.options[optionKey]?.valid_keys ?? [];
  for (const name of names) {
    if (!validKeys.includes(name)) {
      throw new Error(
        `Generated option '${optionKey}' no longer accepts '${name}'.`,
      );
    }
  }
}

/** Filler and shop weight sliders store levels; the generated option stores choice names. */
export function getWeightChoiceName(
  catalog: OptionCatalog,
  optionKey: string,
  level: FillerWeightLevel,
): string {
  const choiceName = FILLER_WEIGHT_NAMES[level];
  const choices = catalog.options[optionKey]?.choices ?? [];
  if (
    choiceName === undefined ||
    !choices.some((choice) => choice.name === choiceName)
  ) {
    throw new Error(
      `Generated option '${optionKey}' has no choice for weight level ${String(level)}.`,
    );
  }
  return choiceName;
}
