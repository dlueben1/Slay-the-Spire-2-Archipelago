/**
 * @file Declares wizard navigation, question copy, and standard control bindings.
 *
 * Add flow-level questions here, their persisted values in `WizardAnswers.ts`, and —
 * for standard controls — a declarative `control` descriptor rendered generically by
 * `components/wizard/core/WizardControl.vue`. Only bespoke interfaces (portrait grids,
 * relic tables, Ascension editors) still add custom markup in a step component.
 * This file must not know Archipelago option keys; `wizard/compiler` owns that
 * translation, and numeric bounds arrive through semantic names in `optionRanges.ts`.
 */

import { isBetaOnlyOption } from "./betaOnlyOptions";
import { MAX_GENERIC_CHARACTERS } from "./CharacterRoster";
import { includeFloorChecksTransition } from "./checksTransitions";
import {
  beKilledTransition,
  deathLinkEnabledTransition,
  receiveDamageTransition,
  receiveFragmentTransition,
} from "./deathLinkTransitions";
import { generatedRange } from "./optionRanges";
import type {
  WizardControlChoice,
  WizardControlDescriptor,
} from "./QuestionControl";
import { hasSecondSightCopy, SIGHTS, type SightCopies } from "./Sight";
import type { WizardAnswers } from "./WizardAnswers";
import { CHALLENGE_OPTION_KEYS } from "./WizardOptionKey";

export interface WizardQuestion {
  id: string;
  title?: string;
  description?: string;
  /** Extra guidance shown in the question's help area; resolved per render. */
  help?: string | ((answers: WizardAnswers) => string | null);
  isVisible?: (answers: WizardAnswers) => boolean;
  /** Keeps the question visible but grayed out until prerequisites are met. */
  isEnabled?: (answers: WizardAnswers) => boolean;
  /** Standard control rendered generically; omit for bespoke step markup. */
  control?: WizardControlDescriptor;
}

/** Answer sections addressable by wizard steps; the player name is document metadata. */
export type WizardSectionKey = Exclude<
  keyof WizardAnswers,
  "playerName" | "keptOptions"
>;

/** Prominent caution shown above a step's questions. */
export interface WizardStepWarning {
  title: string;
  description: string;
}

export interface WizardStep {
  id: string;
  title: string;
  description?: string;
  warning?: WizardStepWarning;
  /** Answer section owned by this step's questions; absent for Review and combined steps. */
  sectionKey?: WizardSectionKey;
  questions: WizardQuestion[];
  /**
   * Smaller steps shown together on this one, each with its own section and component.
   * The combined step's own `questions` stay empty.
   */
  parts?: WizardStep[];
}

/**
 * Checks whether random character selection needs its count prompt.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the random-count question should be shown.
 */
function usesRandomCharacterSelection(answers: WizardAnswers): boolean {
  // A count is irrelevant when every selected character is used.
  return answers.characters.selectionMode === "random";
}

/**
 * Checks whether character unlocking needs a fixed-start prompt.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the starting-character question should be shown.
 */
function usesFixedStartingCharacter(answers: WizardAnswers): boolean {
  // A named character is irrelevant for all-at-start and random-start modes.
  return answers.characters.availability === "fixed";
}

/**
 * Checks whether entered modded characters need their name-and-help table.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether at least one modded character row exists.
 */
function hasModdedCharacters(answers: WizardAnswers): boolean {
  // The table is mounted only after the Modded Characters portrait is toggled on.
  return answers.characters.moddedCharacters.length > 0;
}

/**
 * Checks whether one Ascension configuration applies to the complete roster.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the shared Ascension checklist should be shown.
 */
function usesSharedAscensions(answers: WizardAnswers): boolean {
  // Starter overrides can require advanced YAML even with shared Ascensions.
  return answers.characters.ascensionMode === "shared";
}

/**
 * Checks whether Shop Sanity's dependent configuration is meaningful.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether shop slot and cost questions should be shown.
 */
function usesShopSanity(answers: WizardAnswers): boolean {
  // Slot counts and pricing have no effect while Shop Sanity is disabled.
  return answers.shops.shop.enabled;
}

/**
 * Checks whether progressive Starting Equipment has its Floor Check prerequisite.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the Starting Equipment toggles should accept input.
 */
function usesFloorChecks(answers: WizardAnswers): boolean {
  // Progressive starter items occupy filler slots that only Floor Checks create.
  return answers.checks.types.includeFloorChecks;
}

/**
 * Provides the Starting Equipment prerequisite hint while it applies.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Guidance for enabling Floor Checks, or `null` once satisfied.
 */
function startingEquipmentHelp(answers: WizardAnswers): string | null {
  if (usesFloorChecks(answers)) {
    return null;
  }

  return "Enable Floor Checks above to use progressive Starting Equipment.";
}

/**
 * Checks whether Death Link's dependent behavior is meaningful.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether damage and fragment questions should be shown.
 */
function usesDeathLink(answers: WizardAnswers): boolean {
  // Received-link behavior has no effect while Death Link is disabled.
  return answers.deathLink.enabled;
}

/**
 * Checks whether received Death Link damage needs its percentage slider.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether nonlethal maximum-health damage is enabled and editable.
 */
function usesDeathLinkDamage(answers: WizardAnswers): boolean {
  // Lethal mode owns the generated 100% value and disables nonlethal controls.
  return (
    answers.deathLink.enabled &&
    answers.deathLink.receiveDamage &&
    !answers.deathLink.beKilled
  );
}

/** Character Setup definition consumed by its component and wizard navigation. */
export const characterSetupStep: WizardStep = {
  id: "characters",
  title: "Character Setup",
  description:
    "Select which characters you want to play as, how they become available, and their Ascension settings.",
  sectionKey: "characters",
  questions: [
    {
      id: "characters",
      title: "Which characters do you want to play as?",
      description: `Choose at least one character. You can have a mix of Vanilla and Modded characters.`,
    },
    {
      id: "modded-characters",
      title: "Setup Modded Characters",
      description: `Enter each modded character's unique ID so that the Archipelago mod can find them and use them properly in-game. Each generated roster can include every predefined character, listed below, and up to ${MAX_GENERIC_CHARACTERS} other modded characters. Larger candidate lists require random selection. Predefined characters use their display names; other selected characters are numbered in table order.`,
      isVisible: hasModdedCharacters,
    },
    {
      id: "ascension-mode",
      title: "Should characters have different Ascension settings?",
      control: {
        kind: "radio",
        field: "ascensionMode",
        choices: [
          {
            label: "Use one setup for every character",
            description:
              "Every built-in and modded character uses the same Ascensions and Ascension Downs.",
            value: "shared",
          },
          {
            label: "Configure each character separately",
            description:
              "Give every selected character its own Ascensions and Ascension Down item pool.",
            value: "individual",
          },
        ],
      },
    },
    {
      id: "shared-ascensions",
      title: "Select your desired Ascensions",
      isVisible: usesSharedAscensions,
    },
    {
      id: "individual-ascensions",
      title: "Per-character settings",
      description:
        "Configure progressive starter overrides for each character here, alongside individual Ascensions when selected. Global starter settings are on the Checks step.",
    },
    {
      id: "selection",
      title: "Should every selected character be used?",
      control: {
        kind: "radio",
        field: "selectionMode",
        choices: [
          {
            label: "Use all selected characters",
            description:
              "Every character configured above will be included in your world.",
            value: "all",
          },
          {
            label: "Randomly select some",
            description:
              "The Archipelago Randomizer will choose a smaller roster from the characters you selected above.",
            value: "random",
          },
        ],
      },
    },
    {
      id: "random-count",
      title: "How many characters should be randomly selected?",
      isVisible: usesRandomCharacterSelection,
    },
    {
      id: "availability",
      title: "How should characters become available?",
      control: {
        kind: "radio",
        field: "availability",
        choices: [
          {
            label: "Start with all characters",
            description:
              "Your entire generated roster is immediately playable.",
            value: "all",
          },
          {
            label: "Start with one random character",
            description:
              "Begin with a random member of the roster and find unlocks for the rest.",
            value: "random",
          },
          {
            label: "Choose a starting character",
            description:
              "Pick who begins unlocked, then find the remaining character unlocks.",
            value: "fixed",
          },
        ],
      },
    },
    {
      id: "starting-character",
      title: "Which character should start unlocked?",
      isVisible: usesFixedStartingCharacter,
    },
    {
      id: "goal",
      title: "How many characters must complete a run to finish your goal?",
    },
  ],
};

/** Run Settings definition consumed by its component and wizard navigation. */
export const runSetupStep: WizardStep = {
  id: "run",
  title: "Run Settings",
  description:
    "Configure your experience, how Archipelago Rewards are handled, and what gets randomized.",
  sectionKey: "run",
  questions: [
    {
      id: "seeded",
      title: "Should each run be unique or use a fixed seed?",
      description: "In the Vanilla game, runs are randomized.",
      control: {
        kind: "checkbox",
        field: "seeded",
        label: "Use fixed seeds",
        description:
          "Each generated character receives a repeatable seed for climbing the Spire.",
      },
    },
    {
      id: "release-on-victory",
      title: "Should undiscovered checks be released when a character wins?",
      description:
        "When enabled, beating the final boss with a character releases any remaining checks they had not discovered.",
      control: {
        kind: "checkbox",
        field: "releaseOnVictory",
        label: "Release remaining checks on victory",
        description:
          "Release the winning character's unfinished checks as soon as their goal is recorded.",
      },
    },
    {
      id: "relic-rewards-available-anytime",
      title: "How many Relic rewards should be available immediately?",
      description:
        "This number controls how many Relic Rewards can be claimed in the Archipelago Loot menu at anytime (including the beginning of the run). Subsequent Relic Rewards must be found in their original locations in the Spire once unlocked.",
      help: "Note: Relics will always be shuffled into the Multiworld, this setting just controls how many Relics can be claimed from the Loot Menu versus a Vanilla location.",
      control: {
        kind: "number",
        field: "relicRewardsAvailableAnytime",
        range: generatedRange("relicRewardsAvailableAnytime"),
      },
    },
    {
      id: "remove-op-relics",
      title: "Should overpowered relics be removed?",
      description:
        "Some relics are much stronger in Archipelago than in a normal run. Leave both unchecked to keep every relic.",
      help: "The Archipelago mod decides the exact relics in each category, so the list can change between mod versions.",
      control: {
        kind: "checkbox-grid",
        items: [
          {
            field: "removeOpRelics.ancient",
            label: "Ancient Relics",
            description:
              "Remove Pael's Growth and Glitter from Ancient rewards claimed Anytime. Ancient rewards at the start of an act still offer them.",
          },
          {
            field: "removeOpRelics.rare",
            label: "Rare Relics",
            description:
              "Remove Prayer Wheel and White Star from every relic source.",
          },
        ],
      },
    },
    {
      id: "events-in-any-act",
      title: "Should events appear in any act?",
      description:
        "Normally each event appears only in certain acts. Event fights and rewards are not adjusted for the act you meet them in.",
      help: "Singleplayer only: multiplayer runs keep the usual events.",
      control: {
        kind: "checkbox",
        field: "eventsInAnyAct",
        label: "Events in any act",
        description:
          "Any event can appear in any act, as long as its other conditions are met.",
      },
    },
    {
      id: "ancient-location",
      title: "When should Progressive Ancient rewards be available?",
      control: {
        kind: "radio",
        field: "ancients.relicLocation",
        choices: [
          {
            label: "At the start of each act",
            description:
              "Claim the reward through that act's normal Ancient encounter.",
            value: "start_of_act",
          },
          {
            label: "As soon as it arrives",
            description:
              "Claim linked choices from the Archipelago reward menu at any time.",
            value: "anytime",
          },
        ],
      },
    },
    {
      id: "ancient-pool",
      title: "Which Ancient relics may appear in each reward?",
      control: {
        kind: "radio",
        field: "ancients.relicPool",
        choices: [
          {
            label: "Vanilla",
            description:
              "Use the base game behavior: Visiting an Ancient provides relics from their own relic pool.",
            value: "balanced",
          },
          {
            label: "Chaos",
            description:
              "Ancient Relic Rewards are comprised of any relic an Ancient from that Act can give you.",
            value: "chaos",
          },
          {
            label: "True Chaos",
            description:
              "Ancient Relic Rewards are comprised of any relic from any Ancient in the game, regardless of Act (except Neow)",
            value: "true_chaos",
          },
        ],
      },
    },
  ],
};

/**
 * Explains Dread Mode's game-branch requirement while the APWorld still marks it beta-only.
 *
 * @returns The note for the question's help area, or nothing once every branch has Dread.
 */
function describeDreadModeRequirements(): string | null {
  return isBetaOnlyOption(CHALLENGE_OPTION_KEYS.dreadMode)
    ? "Beta branch only. On the game's main branch the mod says so when connecting, and runs are standard runs."
    : null;
}

/**
 * Checks whether the player opted in to challenges.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the challenge questions should be shown.
 */
function usesChallenges(answers: WizardAnswers): boolean {
  // While the switch is off, the questions are hidden and compile to defaults.
  return answers.challenges.enabled;
}

/**
 * Checks whether any hidden-information challenge has a second Sight item for its bonus.
 *
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the Sight Bonuses question applies.
 */
function hasSightBonusCopies(answers: WizardAnswers): boolean {
  return (
    usesChallenges(answers) &&
    SIGHTS.some((sight) => hasSecondSightCopy(answers.challenges, sight))
  );
}

/**
 * Builds the Off / one to four choices of a hidden-information challenge.
 *
 * @param itemName - Display name of the challenge's Sight item.
 * @param offDescription - What the player sees with the challenge off.
 * @returns Radio choices whose values are `SightCopies`.
 */
function sightCopyChoices(
  itemName: string,
  offDescription: string,
): WizardControlChoice[] {
  return [
    {
      label: "Off",
      description: offDescription,
      value: "off" satisfies SightCopies,
    },
    {
      label: `One ${itemName}`,
      description: `Adds one ${itemName} to the item pool.`,
      value: "one" satisfies SightCopies,
    },
    {
      label: `Two ${itemName}s`,
      description:
        "Adds two to the item pool. The first one undoes the challenge, and the second adds its Sight Bonus.",
      value: "two" satisfies SightCopies,
    },
    {
      label: `Three ${itemName}s`,
      description:
        "Adds three, so the first two turn up sooner. The first undoes the challenge, and the second adds its Sight Bonus.",
      value: "three" satisfies SightCopies,
    },
    {
      label: `Four ${itemName}s`,
      description:
        "Adds four, so the first two turn up sooner still. The first undoes the challenge, and the second adds its Sight Bonus.",
      value: "four" satisfies SightCopies,
    },
  ];
}

/** Challenges definition consumed by its component and wizard navigation. */
export const challengeSetupStep: WizardStep = {
  id: "challenges",
  title: "Challenges",
  description:
    "Optional ways to make every run harder, on top of Ascension. Everything here is off by default.",
  warning: {
    title: "Only turn these on if you know what you're doing.",
    description:
      "Logic doesn't account for any challenge. Each one makes runs harder, and turning on several can make runs too hard to win. Then the checks your seed needs stay out of reach and the seed gets stuck. If you aren't confident, leave every challenge off.",
  },
  sectionKey: "challenges",
  questions: [
    {
      // Rendered by ChallengeOptIn.vue, which asks three times before turning challenges on.
      id: "challenges-enabled",
    },
    {
      id: "run-modifiers",
      isVisible: usesChallenges,
      title: "Which run modifiers should apply?",
      description:
        "Most leave Act 1 as it is and grow harder in Acts 2 and 3. In multiplayer, the host's modifiers apply to the whole run.",
    },
    {
      id: "enemy-hp-scaling",
      isVisible: usesChallenges,
      title: "How much extra max HP should enemies have after Act 1?",
      description:
        "Enemies get this much extra max HP in Acts 2 and 3. Stacks with Ascension. In multiplayer, the host's value applies to the whole run.",
      help: "0% leaves enemy HP unchanged.",
      control: {
        kind: "slider",
        field: "enemyHpScaling",
        range: generatedRange("enemyHpScaling"),
        unit: "%",
        ariaLabel: "Enemy HP scaling percent",
      },
    },
    {
      id: "enemy-damage-scaling",
      isVisible: usesChallenges,
      title: "How much extra damage should enemies deal after Act 1?",
      description:
        "Enemies deal this much extra damage in Acts 2 and 3. Stacks with Ascension. In multiplayer, the host's value applies to the whole run.",
      help: "0% leaves enemy damage unchanged.",
      control: {
        kind: "slider",
        field: "enemyDamageScaling",
        range: generatedRange("enemyDamageScaling"),
        unit: "%",
        ariaLabel: "Enemy damage scaling percent",
      },
    },
    {
      id: "dread-mode",
      isVisible: usesChallenges,
      title: "Should runs be Dread runs?",
      description:
        "Dread is a harder game mode from the base game. Each act has a Dominion, an extra combat rule set by that act's boss. Bosses are stronger, and you gain an Ascender's Bane at the start of Act 2 and of Act 3. In multiplayer, the host's setting applies to the whole run.",
      help: describeDreadModeRequirements,
      control: {
        kind: "checkbox",
        field: "dreadMode",
        label: "Dread Mode",
        description:
          "Your Ascensions and Ascension Down items from Character Setup still apply. The base game only plays Dread at Ascension 10, so turn on all ten Ascensions for the same challenge.",
      },
    },
    {
      id: "hidden-intents",
      isVisible: usesChallenges,
      title: "Should enemy intents be hidden?",
      description:
        "Hidden Intents hides enemy intents and the Intent Graph overlay until an Intent Sight is found. Finding one shows intents again, with their numbers, for every character.",
      control: {
        kind: "radio",
        field: "hiddenIntents",
        choices: sightCopyChoices(
          "Intent Sight",
          "Intents are shown as normal.",
        ),
      },
    },
    {
      id: "hidden-health",
      isVisible: usesChallenges,
      title: "Should health be hidden?",
      description:
        "Hidden Health keeps health bars full and shows no HP numbers until a Health Sight is found. Block is still shown. Finding one shows everyone's health again, for every character.",
      control: {
        kind: "radio",
        field: "hiddenHealth",
        choices: sightCopyChoices("Health Sight", "Health is shown as normal."),
      },
    },
    {
      id: "hidden-piles",
      isVisible: usesChallenges,
      title: "Should your combat piles be hidden?",
      description:
        'Hidden Piles shows "?" on the draw, discard and exhaust piles and stops them opening until a Pile Sight is found. Finding one shows the piles again, for every character.',
      control: {
        kind: "radio",
        field: "hiddenPiles",
        choices: sightCopyChoices("Pile Sight", "Piles are shown as normal."),
      },
    },
    {
      id: "hidden-map",
      isVisible: usesChallenges,
      title: "Should the map be hidden?",
      description:
        "Hidden Map only shows the rooms you can move to next. Rooms further ahead show a closed eye until a Map Sight is found. Finding one shows the whole map again, for every character.",
      control: {
        kind: "radio",
        field: "hiddenMap",
        choices: sightCopyChoices("Map Sight", "The map is shown as normal."),
      },
    },
    {
      id: "hidden-cards",
      isVisible: usesChallenges,
      title: "Should cards be hidden?",
      description:
        "Hidden Cards makes every card unknown: its name, text and energy cost are hidden, its art is blurred and it shows no tooltips, until a Card Sight is found. Finding one shows cards again, for every character.",
      control: {
        kind: "radio",
        field: "hiddenCards",
        choices: sightCopyChoices("Card Sight", "Cards are shown as normal."),
      },
    },
    {
      id: "hidden-relics",
      isVisible: usesChallenges,
      title: "Should relics be hidden?",
      description:
        "Hidden Relics makes every relic unknown: its name, text and art are hidden (Ancient relics keep their art) and its counter shows \"?\", until a Relic Sight is found. Relics still flash when they trigger, so you can work out what they are. Finding one shows relics again, for every character.",
      control: {
        kind: "radio",
        field: "hiddenRelics",
        choices: sightCopyChoices("Relic Sight", "Relics are shown as normal."),
      },
    },
    {
      id: "sight-bonuses",
      isVisible: hasSightBonusCopies,
      title: "Which Sights should add a bonus with their second copy?",
      description:
        "A Sight left unticked stops at undoing its challenge, however many copies there are. The Intent, Health, Card and Relic Sight bonuses are singleplayer only.",
      control: {
        kind: "checkbox-grid",
        items: SIGHTS.map((sight) => ({
          field: `sightBonuses.${sight.bonusField}`,
          label: sight.bonusLabel,
          description: sight.bonusEffect,
        })),
      },
    },
    {
      id: "strict-card-rewards",
      isVisible: usesChallenges,
      title: "Should Card Rewards in the AP Menu be picked one at a time?",
      description:
        "Normally you can look through every Card Reward in the AP Menu before picking.",
      help: "The mod's own settings can override this.",
      control: {
        kind: "checkbox",
        field: "strictCardRewards",
        label: "Strict Card Rewards",
        description:
          "Opening a Card Reward reveals its cards and locks the others until you take a card or discard it, like a card reward after a fight.",
      },
    },
  ],
};

/** Checks definition consumed by its component and navigation. */
export const checkSetupStep: WizardStep = {
  id: "checks",
  title: "Checks",
  description:
    "Select which locations (checks) are in your world and which rewards are shuffled into the Multiworld.",
  sectionKey: "checks",
  questions: [
    {
      id: "check-types",
      title: "Which additional checks and rewards should be shuffled?",
      help: "Each enabled option adds or changes locations and items for every generated character.",
      control: {
        kind: "checkbox-grid",
        // Add a new card here only after its semantic answer, generated-key registry,
        // compiler assignment, and generated schema entry have also been added.
        items: [
          {
            field: "types.neowSanity",
            label: "Neow's Blessing",
            description:
              "Include Neow's Blessing as a third Progressive Ancient reward.",
          },
          {
            field: "types.includeFloorChecks",
            label: "Floor Checks",
            description:
              "Make reaching new floors into locations and add helpful filler items to fill them.",
            // Disabling Floor Checks also clears dependent Starting Equipment.
            applyChange: includeFloorChecksTransition,
          },
          {
            field: "types.campfireSanity",
            label: "Campfire Actions",
            description:
              "Shuffle Progressive Rest and Smith items into the Multiworld, per character, per Act.",
          },
          {
            field: "types.goldSanity",
            label: "Gold Rewards",
            description:
              "Move combat, elite, and boss gold rewards into the Multiworld.",
          },
          {
            field: "types.potionSanity",
            label: "Potion Drops",
            description: "Move potion rewards into the Multiworld.",
          },
          {
            field: "types.shuffleAllCards",
            label: "All Card Rewards",
            description:
              "Shuffle every card reward instead of the default behavior of shuffling every other reward.",
          },
        ],
      },
    },
    {
      id: "starting-equipment",
      title: "Which starting equipment should be progressive?",
      description:
        "These global defaults require Floor Checks and add two progressive items per enabled character. Override them for individual characters in Character Setup.",
      help: startingEquipmentHelp,
      isEnabled: usesFloorChecks,
      control: {
        kind: "checkbox-grid",
        items: [
          {
            field: "startingEquipment.progressiveStarterCard",
            label: "Progressive Starter Card",
            description:
              "Add two items per character that restore, then transform, their compatible special starter card(s). For example, the Ironclad would first unlock Bash, then transform it into Break.",
          },
          {
            field: "startingEquipment.progressiveStarterRelic",
            label: "Progressive Starter Relic",
            description:
              "Add two items per character that restore, then upgrade, their compatible starter relic. For example, the Ironclad would first unlock Burning Blood, then upgrade it to Black Blood.",
          },
        ],
      },
    },
  ],
};

/** Shops definition consumed by its component and navigation. */
export const shopSetupStep: WizardStep = {
  id: "shops",
  title: "Shops",
  description:
    "Choose whether shop slots become checks, and change what shops sell.",
  sectionKey: "shops",
  questions: [
    {
      id: "shop-sanity",
      title: "Should parts of the shop be shuffled into the Multiworld?",
      control: {
        kind: "checkbox",
        field: "shop.enabled",
        label: "Shop Slots",
        description:
          "Shuffled slots move to a separate Archipelago shop page as checks you buy. Items in the Multiworld unlock them again on the normal shop page.",
      },
    },
    {
      id: "shop-slots",
      title: "How many slots of each type should be shuffled?",
      help: "Each count controls how many slots of that type are unavailable until their corresponding AP items arrive.",
      isVisible: usesShopSanity,
      control: {
        kind: "number-grid",
        fields: [
          {
            field: "shop.cardSlots",
            label: "Colored card slots",
            range: generatedRange("shopCardSlots"),
          },
          {
            field: "shop.neutralCardSlots",
            label: "Neutral card slots",
            range: generatedRange("shopNeutralCardSlots"),
          },
          {
            field: "shop.relicSlots",
            label: "Relic slots",
            range: generatedRange("shopRelicSlots"),
          },
          {
            field: "shop.potionSlots",
            label: "Potion slots",
            range: generatedRange("shopPotionSlots"),
          },
        ],
      },
    },
    {
      id: "shop-removal",
      title: "Should card removal become a progressive unlock?",
      isVisible: usesShopSanity,
      control: {
        kind: "checkbox",
        field: "shop.removeSlots",
        label: "Shuffle Card Removal",
        description:
          "If enabled, you can only remove a card at a shop if you've unlocked enough Progressive Card Removal Unlocks for that Act.",
      },
    },
    {
      id: "shop-costs",
      title: "How expensive should shuffled shop slots be?",
      description:
        "Logic does not account for these prices, so high costs can make an unlucky shop less convenient.",
      isVisible: usesShopSanity,
      control: {
        kind: "radio",
        field: "shop.costs",
        choices: [
          {
            label: "Fixed",
            description: "Every shuffled shop purchase costs 15 gold.",
            value: "Fixed",
          },
          {
            label: "Super-discount tiered",
            description: "Use 20% of the usual rarity-based shop price.",
            value: "Super_Discount_Tiered",
          },
          {
            label: "Discount tiered",
            description: "Use 50% of the usual rarity-based shop price.",
            value: "Discount_Tiered",
          },
          {
            label: "Tiered",
            description: "Use the ordinary rarity-based price for each slot.",
            value: "Tiered",
          },
        ],
      },
    },
    {
      id: "random-shop-cards",
      title: "Do you want to customize which cards shops sell?",
      description:
        "By default, a shop sells 2 Attacks, 2 Skills, a Power and 2 colorless cards.",
      help: "Works with or without Shop Slots.",
      control: {
        kind: "checkbox",
        field: "shopCards.enabled",
        label: "Custom Shop Cards",
        description:
          "Choose how often each of the 7 card slots holds each kind of card.",
      },
    },
    {
      id: "shop-card-weights",
      title: "How often should a shop card slot hold each kind of card?",
      isVisible: (answers) => answers.shops.shopCards.enabled,
    },
    {
      id: "random-shop-relics",
      title: "Do you want to customize which relics shops sell?",
      description: "By default, a shop sells 2 random relics and a Shop relic.",
      help: "Works with or without Shop Slots.",
      control: {
        kind: "checkbox",
        field: "shopRelics.enabled",
        label: "Custom Shop Relics",
        description:
          "Choose how often each of the 3 relic slots holds each kind of relic. Event and Ancient relics can appear.",
      },
    },
    {
      id: "shop-relic-weights",
      title: "How often should a shop relic slot hold each kind of relic?",
      isVisible: (answers) => answers.shops.shopRelics.enabled,
    },
    {
      id: "random-shop-potions",
      title: "Do you want to customize which potions shops sell?",
      description:
        "By default, a shop sells 3 random potions from your class and the shared pool.",
      help: "Works with or without Shop Slots.",
      control: {
        kind: "checkbox",
        field: "shopPotions.enabled",
        label: "Custom Shop Potions",
        description:
          "Choose how often each of the 3 potion slots holds each kind of potion. Potions from other classes and from events can appear.",
      },
    },
    {
      id: "shop-potion-weights",
      title: "How often should a shop potion slot hold each kind of potion?",
      isVisible: (answers) => answers.shops.shopPotions.enabled,
    },
  ],
};

/** Item Pool definition consumed by its component and navigation. */
export const itemPoolSetupStep: WizardStep = {
  id: "item-pool",
  title: "Item Pool",
  description:
    "Choose what fills the item pool besides the items your world needs: Bonus Items, filler and traps.",
  sectionKey: "itemPool",
  questions: [
    {
      id: "bonus-items",
      title: "Which Bonus Items should be added to the item pool?",
      description: "Additional Items to help you Slay the Spire.",
    },
    {
      id: "filler-weights",
      title: "How often should each filler item appear?",
    },
    {
      id: "trap-chance",
      title: "How often should filler items become traps?",
      help: "0% disables traps. Received traps apply at most once per player per turn; extras stay queued.",
      control: {
        kind: "slider",
        field: "traps.chance",
        range: generatedRange("trapChance"),
        unit: "%",
        ariaLabel: "Trap chance",
      },
    },
    {
      id: "trap-weights",
      title: "Which traps should appear?",
      isVisible: (answers) => answers.itemPool.traps.chance > 0,
    },
  ],
};

/** Boons definition consumed by its component and navigation. */
export const boonSetupStep: WizardStep = {
  id: "boons",
  title: "Boons",
  description:
    "Optional ways to make every run easier. Logic doesn't account for any of them. Everything here is off by default.",
  sectionKey: "boons",
  questions: [
    {
      id: "boons",
      title: "Which Boons should apply?",
      description:
        "Boons marked Solo only are left out of multiplayer runs. In multiplayer, the host's Boons apply to the whole run.",
    },
    {
      id: "blitz-merchant-chance",
      title: "How many shops should be Blitz merchants?",
      description:
        "A Blitz merchant comes from the base game's Blitz mode. It replaces a shop's cards, relics and potions with six offers, such as a rare card reward, a relic, a card removal or a full heal with extra max HP (some come with a curse), and you take three of them for free. Shop Sanity checks are still sold on the shop's AP page.",
      help: "This is very strong, and logic doesn't account for it at all. Three free picks are worth far more than a normal shop visit, and at high percentages there is little left to spend gold on, so gold becomes much less useful. Pair it with harder settings from the Challenges step, such as Run Modifiers, Enemy HP and Damage Scaling, or Dread Mode. 0% leaves every shop normal. In multiplayer, the host's chance applies to everyone. Beta branch only: on the game's main branch every shop stays normal.",
      control: {
        kind: "slider",
        field: "blitzMerchantChance",
        range: generatedRange("blitzMerchantChance"),
        unit: "%",
        ariaLabel: "Blitz merchant chance percent",
      },
    },
    {
      id: "draft-shop",
      title: "Should runs start with a Draft Shop?",
      description:
        "A merchant opens after Neow and sells small boons for draft tokens: gold, potions, cards, relics and lasting effects. The best ones cost a curse or a debuff that lasts all run instead, and taking a harsher debuff pays tokens.",
      help: "The further your last run got, the more tokens you have: 1 for every 15 floors, 1 for every 2 Elites and 1 for each boss, up to 8. Draft Token items give more. Your first run may have none. Singleplayer only.",
      control: {
        kind: "checkbox",
        field: "draftShop",
        label: "Draft Shop",
        description: "Open the Draft Shop at the start of every run.",
      },
    },
    {
      id: "draft-tokens",
      title: "How many draft tokens should be in the item pool?",
      description:
        "A Draft Token gives 1 more token in every run. A Temporary Draft Token gives 1 token to spend once, kept until you do. Buying everything in the shop takes about 24 tokens.",
      isVisible: (answers) => answers.boons.draftShop,
      control: {
        kind: "number-grid",
        fields: [
          {
            field: "draftTokens",
            label: "Draft Tokens",
            range: generatedRange("draftTokens"),
          },
          {
            field: "temporaryDraftTokens",
            label: "Temporary Draft Tokens",
            range: generatedRange("temporaryDraftTokens"),
          },
        ],
      },
    },
  ],
};

/** Death Link definition consumed by its component and wizard navigation. */
export const deathLinkSetupStep: WizardStep = {
  id: "death-link",
  title: "Death Link",
  description:
    "Choose whether deaths are shared and what happens when another player dies.",
  sectionKey: "deathLink",
  questions: [
    {
      id: "death-link-enabled",
      control: {
        kind: "checkbox",
        field: "enabled",
        label: "Enable Death Link",
        description:
          "Your deaths affect other participating players, and their deaths affect you.",
        // Enabling must also leave one received effect selected; the rule is pure.
        applyChange: deathLinkEnabledTransition,
      },
    },
    {
      id: "death-link-effects",
      title: "What should happen when a Death Link is received?",
      help: "Select one or both nonlethal effects, or choose Die to replace them.",
      isVisible: usesDeathLink,
      control: {
        kind: "checkbox-grid",
        layout: "stack",
        items: [
          {
            field: "receiveFragment",
            label: "Receive a Death Fragment",
            description:
              "Add a Curse card to your run when another linked player dies.",
            applyChange: receiveFragmentTransition,
          },
          {
            field: "receiveDamage",
            label: "Take Max HP damage",
            description:
              "Lose a configurable percentage of your maximum health.",
            applyChange: receiveDamageTransition,
          },
          {
            field: "beKilled",
            label: "Die",
            description:
              "Die immediately when another linked player dies. (Not Recommended)",
            applyChange: beKilledTransition,
          },
        ],
      },
    },
    {
      id: "death-link-damage",
      title:
        "How much maximum-health damage should a received Death Link deal?",
      help: "Choose a whole percentage from 1% through 100%. This damage is not the same as the explicit Be killed mode above.",
      isVisible: usesDeathLinkDamage,
      control: {
        kind: "slider",
        field: "damagePercent",
        // Keep nonlethal damage inside the 1-100 UX range within schema bounds.
        range: generatedRange("deathLinkDamagePercent", {
          minimum: 1,
          maximum: 100,
        }),
        unit: "%",
        ariaLabel: "Received Death Link maximum-health damage percentage",
      },
    },
  ],
};

/** Progression definition consumed by its component and wizard navigation. */
export const progressionSetupStep: WizardStep = {
  id: "progression",
  title: "Progression",
  description: "Choose progression balancing and accessibility.",
  sectionKey: "progression",
  questions: [
    {
      id: "progression-balancing",
      title: "How strongly should Archipelago balance progression items?",
      description:
        "Lower values permit more early-game droughts. Higher values move progression earlier; 0 disables balancing, 50 is normal, and 99 is extreme.",
      control: {
        kind: "slider",
        field: "progressionBalancing",
        // Present the documented 0-99 scale even if schema bounds ever widen.
        range: generatedRange("progressionBalancing", {
          minimum: 0,
          maximum: 99,
        }),
        // Named shortcuts are presentation only; any whole value stays valid.
        presets: [
          { label: "Extreme", value: 99 },
          { label: "Normal", value: 50 },
          { label: "Disabled", value: 0 },
        ],
        ariaLabel: "Progression balancing value",
      },
    },
    {
      id: "accessibility",
      title: "Which locations must be reachable?",
      control: {
        kind: "radio",
        field: "accessibility",
        choices: [
          {
            label: "Full",
            description:
              "Require every location and item in the world to remain reachable.",
            value: "full",
          },
          {
            label: "Minimal",
            description:
              "Require only the items and locations needed to complete the goal to remain reachable.",
            value: "minimal",
          },
        ],
      },
    },
  ],
};

/** Starting items, starting hints, and where items may be placed. */
export const itemsSetupStep: WizardStep = {
  id: "items",
  title: "Items & Hints",
  description:
    "Choose items to start with, items to know the location of from the start, and items to keep in or out of your world.",
  sectionKey: "items",
  questions: [
    {
      id: "starting-inventory",
      title: "Which items should you start with?",
      description:
        "You receive these when you connect, on top of the items in the Multiworld. Modded characters without a predefined name aren't listed, because their item names depend on the roster Archipelago generates.",
    },
    {
      id: "start-hints",
      title: "Which items should be hinted from the start?",
      description:
        "Archipelago tells you where these items are as soon as the game starts, without spending hint points.",
    },
    {
      id: "local-items",
      title: "Which items should stay in your own world?",
      description: "These items are only placed at your own locations.",
    },
    {
      id: "non-local-items",
      title: "Which items should go to other players' worlds?",
      description:
        "These items are only placed at other players' locations. An item can't be in both lists.",
    },
  ],
};

/** Death Link, Progression, and Items & Hints, shown together because each is short. */
export const multiworldSetupStep: WizardStep = {
  id: "multiworld",
  title: "Multiworld",
  description:
    "Choose whether deaths are shared with other players, how Archipelago places your items, and what you start with.",
  questions: [],
  parts: [deathLinkSetupStep, progressionSetupStep, itemsSetupStep],
};

/** Declarative step and question ordering for the guided wizard. */
export const wizardSteps: WizardStep[] = [
  characterSetupStep,
  runSetupStep,
  checkSetupStep,
  shopSetupStep,
  itemPoolSetupStep,
  boonSetupStep,
  challengeSetupStep,
  multiworldSetupStep,
  {
    id: "review",
    title: "Review",
    questions: [],
  },
];

/**
 * Resolves one declarative question definition by its stable identifier.
 *
 * @param step - Declarative step that owns the question.
 * @param questionId - Stable identifier declared in this file.
 * @returns The matching question definition.
 * @throws When the identifier is unknown, so template typos fail loudly in tests.
 */
export function getQuestionById(
  step: WizardStep,
  questionId: string,
): WizardQuestion {
  const question = step.questions.find(
    (candidate) => candidate.id === questionId,
  );

  if (!question) {
    throw new Error(
      `Step '${step.id}' does not declare question '${questionId}'.`,
    );
  }

  return question;
}

/**
 * Checks whether one question applies to the current answers.
 *
 * @param question - Declarative question definition under consideration.
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the question should be rendered.
 * @remarks Questions without an explicit predicate are always visible. This evaluates
 * presentation flow only; it does not validate or compile.
 */
export function isQuestionVisible(
  question: WizardQuestion,
  answers: WizardAnswers,
): boolean {
  return question.isVisible?.(answers) ?? true;
}

/**
 * Checks whether one visible question's controls should accept input.
 *
 * @param question - Declarative question definition under consideration.
 * @param answers - Current player-facing wizard answers.
 * @returns Whether the question's controls are interactive.
 * @remarks Distinct from visibility: a disabled question stays on screen, grayed out,
 * so players can see what a prerequisite (such as Floor Checks) would unlock.
 */
export function isQuestionEnabled(
  question: WizardQuestion,
  answers: WizardAnswers,
): boolean {
  return question.isEnabled?.(answers) ?? true;
}

/**
 * Resolves a question's optional help copy for the current answers.
 *
 * @param question - Declarative question definition under consideration.
 * @param answers - Current player-facing wizard answers.
 * @returns Help text to render, or `null` when none applies right now.
 */
export function resolveQuestionHelp(
  question: WizardQuestion,
  answers: WizardAnswers,
): string | null {
  // Conditional help (such as an unmet-prerequisite hint) is a function of answers.
  if (typeof question.help === "function") {
    return question.help(answers);
  }

  return question.help ?? null;
}

/**
 * Lists one step's questions applicable to the current answers.
 *
 * @param step - Declarative step whose questions should be filtered.
 * @param answers - Current player-facing wizard answers.
 * @returns Visible question definitions in display order.
 */
export function getVisibleQuestions(
  step: WizardStep,
  answers: WizardAnswers,
): WizardQuestion[] {
  return step.questions.filter((question) =>
    isQuestionVisible(question, answers),
  );
}

/**
 * Lists one step's visible question identifiers for flow assertions.
 *
 * @param step - Declarative step whose questions should be filtered.
 * @param answers - Current player-facing wizard answers.
 * @returns Visible question identifiers in display order.
 * @remarks Exposes stable identifiers instead of mutable definition objects.
 */
export function getVisibleQuestionIds(
  step: WizardStep,
  answers: WizardAnswers,
): string[] {
  return getVisibleQuestions(step, answers).map((question) => question.id);
}
