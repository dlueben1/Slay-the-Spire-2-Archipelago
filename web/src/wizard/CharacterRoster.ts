/**
 * @file Provides semantic helpers for Character Setup's combined roster.
 *
 * Built-in portraits and player-entered modded character IDs are stored separately
 * because Archipelago's standard YAML uses two option arrays. The wizard treats them
 * as one roster for random selection, unlocks, and goal counts. These helpers keep that
 * player-facing behavior consistent across Vue components, review copy, and compilers
 * without exposing generated option keys.
 */

import {
  optionCatalog,
  type OptionCatalog,
  type PredefinedCharacter,
} from "../generated/optionCatalog";
import type {
  AscensionConfigurationAnswers,
  CharacterAnswers,
} from "./WizardAnswers";

/**
 * Maximum characters without a predefined name in one generated roster.
 *
 * @remarks Built-in and predefined modded characters have their own Archipelago ID
 * blocks; only the remaining characters use the limited generic Custom Character slots.
 */
export const MAX_GENERIC_CHARACTERS =
  optionCatalog.characters.generic_character_limit;

/**
 * Finds the predefined modded character a roster entry names.
 *
 * @param name - Modded internal ID, in any letter case.
 * @param catalog - Generated registry of predefined modded characters.
 * @returns The predefined character, or `undefined` for any other entry.
 * @remarks Only internal IDs count, as in the APWorld; see
 * {@link getPredefinedDisplayNameError}.
 */
export function findPredefinedCharacter(
  name: string,
  catalog: OptionCatalog,
): PredefinedCharacter | undefined {
  const key = characterIdentity(name);
  return catalog.characters.predefined.find(
    (character) => character.internal_id.toLowerCase() === key,
  );
}

/**
 * Explains why a predefined character's display name can't be a roster entry.
 *
 * @param name - Roster entry as the player typed it.
 * @param catalog - Generated registry of predefined modded characters.
 * @returns The APWorld's error for an exact display name, or `null` for any other entry.
 * @remarks Display names used to work as aliases, but another mod's internal ID can
 * differ from one only by case, as `WATCHER` does from Watcher (`WATCHER-WATCHER`).
 */
export function getPredefinedDisplayNameError(
  name: string,
  catalog: OptionCatalog,
): string | null {
  const trimmed = name.trim();
  const predefined = catalog.characters.predefined.find(
    (character) => character.name === trimmed,
  );
  return predefined
    ? `'${trimmed}' is the display name of a predefined modded character; enter its internal ID ${predefined.internal_id} instead.`
    : null;
}

/**
 * Compares two characters the way the Python world's `character_identity` does.
 *
 * @param name - Built-in name or modded internal ID.
 * @returns The entry without surrounding spaces, ignoring letter case.
 */
export function characterIdentity(name: string): string {
  return name.trim().toLowerCase();
}

/**
 * Checks whether a character needs one of the limited generic Custom Character slots.
 *
 * @param name - Built-in name, predefined display name, or modded internal ID.
 * @param catalog - Generated schema supplying built-in and predefined characters.
 * @returns Whether the APWorld will number this character as a Custom Character.
 * @remarks Built-in names ignore case; predefined characters match as in
 * {@link findPredefinedCharacter}.
 */
export function usesGenericCharacterSlot(
  name: string,
  catalog: OptionCatalog,
): boolean {
  const key = name.trim().toLowerCase();
  const builtIns = catalog.options.characters?.valid_keys ?? [];

  if (builtIns.some((builtIn) => builtIn.toLowerCase() === key)) {
    return false;
  }

  return findPredefinedCharacter(name, catalog) === undefined;
}

/**
 * Lists selected built-in characters that only the game's beta branch has.
 *
 * @param answers - Current Character Setup answer model.
 * @param catalog - Generated schema naming the beta-only characters.
 * @returns Their display names, in portrait order.
 * @remarks The APWorld can't know which game branch a player runs, so the wizard is
 * where a player learns that the main branch can't play such a character.
 */
export function getSelectedBetaOnlyCharacters(
  answers: CharacterAnswers,
  catalog: OptionCatalog = optionCatalog,
): string[] {
  return answers.selectedCharacters.filter((character) =>
    catalog.characters.beta_only.includes(character),
  );
}

/**
 * Copies an Ascension configuration for immutable answer-model updates.
 *
 * @param configuration - Existing Ascension, Ascension Down mode, and selections.
 * @returns A deep-enough copy with the mode preserved and new checkbox arrays.
 */
export function copyAscensionConfiguration(
  configuration: AscensionConfigurationAnswers,
): AscensionConfigurationAnswers {
  // Clone both arrays because Vue controls replace, sort, and filter them independently.
  return {
    enabled: [...configuration.enabled],
    ascensionDownsEnabled: configuration.ascensionDownsEnabled,
    downs: [...configuration.downs],
  };
}

/**
 * Lists complete modded character IDs currently entered by the player.
 *
 * @param answers - Current Character Setup answer model.
 * @returns Trimmed non-empty IDs in their visible table order.
 * @remarks Empty rows remain in persistent form state but are excluded from derived
 * dropdowns until the player supplies the required internal character ID.
 */
export function getNamedModdedCharacters(answers: CharacterAnswers): string[] {
  // Preserve row order while excluding incomplete names from dependent controls.
  const names: string[] = [];

  for (const moddedCharacter of answers.moddedCharacters) {
    const name = moddedCharacter.name.trim();

    if (name) {
      names.push(name);
    }
  }

  return names;
}

/**
 * Builds the unified built-in and modded roster used by shared character questions.
 *
 * @param answers - Current Character Setup answer model.
 * @returns Built-in display names followed by complete modded character IDs.
 */
export function getConfiguredCharacterNames(
  answers: CharacterAnswers,
): string[] {
  // Begin with built-in portraits in generated schema order.
  const names = [...answers.selectedCharacters];

  // Append named modded rows so they participate in selection and unlock behavior.
  names.push(...getNamedModdedCharacters(answers));

  return names;
}

/**
 * Checks whether one built-in portrait may be deselected without removing every slot.
 *
 * @param answers - Current Character Setup answer model.
 * @param character - Built-in character the player is attempting to deselect.
 * @returns Whether another built-in selection or allocated modded-character slot remains.
 * @remarks A blank modded row counts as an allocated slot here because its table is
 * already mounted and can be completed immediately after the built-in is removed.
 * Compilation continues to require every allocated modded row to have a valid name.
 */
export function canDeselectBuiltInCharacter(
  answers: CharacterAnswers,
  character: string,
): boolean {
  // Count selected built-ins other than the portrait being removed.
  let remainingBuiltInCount = 0;

  for (const selectedCharacter of answers.selectedCharacters) {
    if (selectedCharacter !== character) {
      remainingBuiltInCount += 1;
    }
  }

  // Any allocated modded row is a viable replacement even before its name is entered.
  return remainingBuiltInCount > 0 || answers.moddedCharacters.length > 0;
}
