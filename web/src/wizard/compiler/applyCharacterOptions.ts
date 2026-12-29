/**
 * @file Compiles the Character Setup step into Archipelago character options.
 *
 * Character Setup deliberately hides Archipelago's competing basic and advanced
 * character systems. This compiler validates one unified roster, applies the questions
 * shared by both systems, and then writes either the global Ascension arrays or the
 * per-character dictionary. Ignored fields are cleared so generated YAML cannot imply
 * that both systems are active. Generic schema checks remain in the validation layer.
 */

import type { OptionCatalog, OptionValue } from "../../generated/optionCatalog";
import {
  ASCENSION_MODIFIERS,
  isAscensionLevel,
  type AscensionLevel,
} from "../AscensionModifier";
import {
  characterIdentity,
  getConfiguredCharacterNames,
  getNamedModdedCharacters,
  getPredefinedDisplayNameError,
  usesGenericCharacterSlot,
} from "../CharacterRoster";
import type {
  AscensionConfigurationAnswers,
  CharacterAnswers,
  CharacterStarterOverrides,
} from "../WizardAnswers";
import { CHARACTER_OPTION_KEYS } from "../WizardOptionKey";
import { requireCatalogOptions } from "./catalogChecks";

export type CompiledOptions = Record<string, OptionValue>;

interface CompiledAscensionConfiguration {
  ascension: Array<string | number>;
  ascension_down: Array<string | number>;
  progressive_starter_card?: boolean;
  progressive_starter_relic?: boolean;
}

type CompiledStarterOverrides = Pick<
  CompiledAscensionConfiguration,
  "progressive_starter_card" | "progressive_starter_relic"
>;

function compileStarterOverrides(
  overrides: CharacterStarterOverrides | undefined,
  includeFloorChecks: boolean,
): CompiledStarterOverrides {
  const result: CompiledStarterOverrides = {};
  for (const [field, key] of [
    ["progressiveStarterCard", "progressive_starter_card"],
    ["progressiveStarterRelic", "progressive_starter_relic"],
  ] as const) {
    const value = overrides?.[field];
    if (value === undefined || value === "inherit") continue;
    if (value !== "enabled" && value !== "disabled") {
      throw new Error(
        `Unknown per-character starter setting '${String(value)}'.`,
      );
    }
    // Omission inherits the globals, which are also disabled without floor checks.
    if (includeFloorChecks) result[key] = value === "enabled";
  }
  return result;
}

/**
 * Python expands a lone numeric Ascension entry to every modifier below it, so an exact
 * A1-through-AN selection can be written as its maximum.
 */
function getSequentialAscensionMaximum(
  levels: ReadonlySet<AscensionLevel>,
): AscensionLevel | null {
  // An empty list has no numeric shorthand and must remain an empty YAML list.
  if (!levels.size) {
    return null;
  }

  for (let level = 1; level <= levels.size; level += 1) {
    if (!levels.has(level as AscensionLevel)) {
      return null;
    }
  }

  // Validated input cannot exceed A10, so the set size is a supported level here.
  return levels.size as AscensionLevel;
}

/**
 * Compiles explicit Ascension checkbox levels to generated canonical names, using the
 * numeric shorthand for character YAML when the selection allows it.
 */
function compileAscensionConfiguration(
  configuration: AscensionConfigurationAnswers,
  catalog: OptionCatalog,
): CompiledAscensionConfiguration {
  const validAscensions = new Set(catalog.options.ascension?.valid_keys);
  const validAscensionDowns = new Set(
    catalog.options.ascension_down?.valid_keys,
  );
  const enabledLevels = new Set<AscensionLevel>();
  const downLevels = new Set<AscensionLevel>();

  for (const level of configuration.enabled) {
    if (!isAscensionLevel(level)) {
      throw new Error(
        `Ascension level '${String(level)}' must be from 1 through 10.`,
      );
    }

    enabledLevels.add(level);
  }

  // A disabled Ascension Down section compiles as empty even if stale state is injected.
  const configuredDowns = configuration.ascensionDownsEnabled
    ? configuration.downs
    : [];

  // Ascension Downs can disable only modifiers that are part of the same setup.
  for (const level of configuredDowns) {
    if (!isAscensionLevel(level)) {
      throw new Error(
        `Ascension Down level '${String(level)}' must be from 1 through 10.`,
      );
    }

    if (!enabledLevels.has(level)) {
      throw new Error(
        `Ascension Down A${level} requires Ascension A${level} to be enabled.`,
      );
    }

    downLevels.add(level);
  }

  // Emit names in level order regardless of the order controls were toggled.
  let ascension: Array<string | number> = [];
  let ascensionDown: Array<string | number> = [];

  for (const modifier of ASCENSION_MODIFIERS) {
    if (!validAscensions.has(modifier.optionName)) {
      throw new Error(
        `Generated Ascension does not accept '${modifier.optionName}'.`,
      );
    }

    if (!validAscensionDowns.has(modifier.optionName)) {
      throw new Error(
        `Generated Ascension Down does not accept '${modifier.optionName}'.`,
      );
    }

    if (enabledLevels.has(modifier.level)) {
      ascension.push(modifier.optionName);
    }

    if (downLevels.has(modifier.level)) {
      ascensionDown.push(modifier.optionName);
    }
  }

  const sequentialMaximum = getSequentialAscensionMaximum(enabledLevels);

  if (
    sequentialMaximum !== null &&
    validAscensions.has(String(sequentialMaximum))
  ) {
    ascension = [sequentialMaximum];
  }

  // Python reads a lone numeric Ascension Down as the highest N active modifiers. Every
  // Down belongs to an enabled Ascension, so equal sizes mean they are the same set.
  if (
    downLevels.size > 0 &&
    downLevels.size === enabledLevels.size &&
    validAscensionDowns.has(String(downLevels.size))
  ) {
    ascensionDown = [downLevels.size];
  }

  return {
    ascension,
    ascension_down: ascensionDown,
  };
}

/** Returns the complete ordered roster, with modded character IDs trimmed. */
function validateCharacterRoster(
  answers: CharacterAnswers,
  catalog: OptionCatalog,
): string[] {
  if (!answers.selectedCharacters.length && !answers.moddedCharacters.length) {
    throw new Error("Select at least one character.");
  }

  for (const moddedCharacter of answers.moddedCharacters) {
    if (!moddedCharacter.name.trim()) {
      throw new Error("Enter an internal ID for every modded character row.");
    }

    const displayNameError = getPredefinedDisplayNameError(
      moddedCharacter.name,
      catalog,
    );
    if (displayNameError) {
      throw new Error(displayNameError);
    }
  }

  // Built-in names remain strictly constrained by the generated character set.
  const available = catalog.options.characters?.valid_keys ?? [];
  const unknown = answers.selectedCharacters.filter(
    (character) => !available.includes(character),
  );

  if (unknown.length) {
    throw new Error(`Unknown character selection: ${unknown.join(", ")}.`);
  }

  // The APWorld rejects two entries for one character, comparing IDs without letter case.
  const roster = getConfiguredCharacterNames(answers);
  const identities = new Set<string>();

  for (const character of roster) {
    const identity = characterIdentity(character);

    if (identities.has(identity)) {
      throw new Error(
        `Character names must be unique; found '${character}' twice.`,
      );
    }

    identities.add(identity);
  }

  return roster;
}

export function applyCharacterOptions(
  target: CompiledOptions,
  answers: CharacterAnswers,
  catalog: OptionCatalog,
  includeFloorChecks: boolean,
): void {
  requireCatalogOptions(catalog, Object.values(CHARACTER_OPTION_KEYS));

  const roster = validateCharacterRoster(answers, catalog);
  const moddedCharacterNames = getNamedModdedCharacters(answers);

  // Reject corrupted state instead of treating every unknown value as advanced mode.
  if (
    answers.ascensionMode !== "shared" &&
    answers.ascensionMode !== "individual"
  ) {
    throw new Error(
      `Unknown character Ascension mode '${answers.ascensionMode}'.`,
    );
  }

  const count =
    answers.selectionMode === "random"
      ? answers.randomCharacterCount
      : roster.length;

  if (count < 1 || count > roster.length) {
    throw new Error(
      "The random character count must be between 1 and the number selected.",
    );
  }

  // Only characters without a predefined name use the limited generic slots. Larger
  // candidate lists are valid when random selection can fill the remainder with
  // built-in or predefined characters, matching the APWorld's substitution.
  const genericLimit = catalog.characters.generic_character_limit;
  const namedCount =
    answers.selectedCharacters.length +
    moddedCharacterNames.filter(
      (name) => !usesGenericCharacterSlot(name, catalog),
    ).length;

  if (count > namedCount + genericLimit) {
    throw new Error(
      `Select no more than ${genericLimit} characters without a predefined name per generated roster; reduce the random character count.`,
    );
  }

  if (answers.goal !== "all" && (answers.goal < 1 || answers.goal > count)) {
    throw new Error(
      "The goal count must be between 1 and the number of generated characters.",
    );
  }

  // Fixed unlock mode requires the otherwise-conditional starting answer.
  if (answers.availability === "fixed" && !answers.startingCharacter) {
    throw new Error("Choose a starting character.");
  }

  // Prevent stale fixed-start answers after a character is deselected.
  if (
    answers.startingCharacter &&
    !roster.includes(answers.startingCharacter)
  ) {
    throw new Error(
      "The starting character must be one of the selected characters.",
    );
  }

  // The catalog stores the canonical choice name, while the UI keeps the display name.
  const fixedChoiceName = catalog.options.unlocked_character!.choices?.find(
    (choice) => choice.display_name === answers.startingCharacter,
  )?.name;

  target[CHARACTER_OPTION_KEYS.pickNumCharacters] =
    answers.selectionMode === "all" ? 0 : count;
  target[CHARACTER_OPTION_KEYS.numCharactersGoal] =
    answers.goal === "all" ? 0 : answers.goal;
  target[CHARACTER_OPTION_KEYS.lockCharacters] = {
    all: "unlocked",
    random: "locked_random",
    fixed: "locked_fixed",
  }[answers.availability];

  target[CHARACTER_OPTION_KEYS.unlockedCharacter] =
    answers.availability === "fixed"
      ? (fixedChoiceName ?? answers.startingCharacter ?? "")
      : "";

  const starterOverrides = new Map(
    answers.selectedCharacters.map((character) => [
      character,
      compileStarterOverrides(
        answers.individualStarterOverrides?.[character],
        includeFloorChecks,
      ),
    ]),
  );
  for (const character of answers.moddedCharacters) {
    starterOverrides.set(
      character.name.trim(),
      compileStarterOverrides(character.starterOverrides, includeFloorChecks),
    );
  }
  const hasStarterOverrides = [...starterOverrides.values()].some(
    (value) => Object.keys(value).length > 0,
  );

  // Shared Ascensions can still require advanced YAML for starter overrides.
  if (answers.ascensionMode === "shared" && !hasStarterOverrides) {
    const sharedAscensions = compileAscensionConfiguration(
      answers.sharedAscensions,
      catalog,
    );

    target[CHARACTER_OPTION_KEYS.characters] = [...answers.selectedCharacters];
    target[CHARACTER_OPTION_KEYS.moddedCharacters] = moddedCharacterNames;
    target[CHARACTER_OPTION_KEYS.useAdvancedCharacters] = false;
    target[CHARACTER_OPTION_KEYS.advancedCharacters] = {};
    target[CHARACTER_OPTION_KEYS.ascension] = sharedAscensions.ascension;
    target[CHARACTER_OPTION_KEYS.ascensionDown] =
      sharedAscensions.ascension_down;
    return;
  }

  const advancedCharacters: Record<string, CompiledAscensionConfiguration> = {};

  for (const character of answers.selectedCharacters) {
    const configuration =
      answers.ascensionMode === "shared"
        ? answers.sharedAscensions
        : answers.individualAscensions[character];

    if (!configuration) {
      throw new Error(
        `Missing individual Ascension settings for '${character}'.`,
      );
    }

    advancedCharacters[character] = {
      ...compileAscensionConfiguration(configuration, catalog),
      ...starterOverrides.get(character),
    };
  }

  for (const moddedCharacter of answers.moddedCharacters) {
    const characterName = moddedCharacter.name.trim();
    advancedCharacters[characterName] = {
      ...compileAscensionConfiguration(
        answers.ascensionMode === "shared"
          ? answers.sharedAscensions
          : moddedCharacter.ascensions,
        catalog,
      ),
      ...starterOverrides.get(characterName),
    };
  }

  // Clear the four ignored basic fields so complete output reflects one active system.
  target[CHARACTER_OPTION_KEYS.characters] = [];
  target[CHARACTER_OPTION_KEYS.moddedCharacters] = [];
  target[CHARACTER_OPTION_KEYS.useAdvancedCharacters] = true;
  target[CHARACTER_OPTION_KEYS.advancedCharacters] = advancedCharacters;
  target[CHARACTER_OPTION_KEYS.ascension] = [];
  target[CHARACTER_OPTION_KEYS.ascensionDown] = [];
}
