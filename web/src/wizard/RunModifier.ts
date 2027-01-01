/**
 * @file Defines the player-facing Run Modifier catalog for the Challenges step.
 *
 * Each row pairs the canonical `run_modifiers` name accepted by the generated schema
 * with short display copy, the act in which the modifier first changes a run, and the
 * table group it is listed under. The effect summaries condense the option description
 * in `world/spire2/options.py`; the generated `valid_keys` remain authoritative, and the
 * Challenges compiler rejects any name the regenerated schema no longer accepts.
 */

import type { ModifierTableRow } from "./ModifierTableRow";

export type RunModifierGroup = "combat" | "deck" | "resources";

export interface RunModifier {
  optionName: string;
  name: string;
  effect: string;
  /** First act whose runs this modifier changes. */
  startsInAct: 1 | 2;
  group: RunModifierGroup;
}

/** Table group headings in display order. */
export const RUN_MODIFIER_GROUPS: readonly {
  id: RunModifierGroup;
  title: string;
}[] = [
  { id: "combat", title: "Combat" },
  { id: "deck", title: "Deck" },
  { id: "resources", title: "Resources and map" },
];

/** Ordered Run Modifier rows; within each group, Act 2 modifiers come first. */
export const RUN_MODIFIERS: readonly RunModifier[] = [
  {
    optionName: "RisingStrength",
    name: "Rising Strength",
    effect:
      "Elites and bosses start each combat with 1 Strength in Act 2 and 2 in Act 3.",
    startsInAct: 2,
    group: "combat",
  },
  {
    optionName: "EscalatingBuffs",
    name: "Escalating Buffs",
    effect:
      "Enemies start combat with one random buff in Act 2 and two different ones in Act 3.",
    startsInAct: 2,
    group: "combat",
  },
  {
    optionName: "SlowStart",
    name: "Slow Start",
    effect: "Draw 1 fewer card on the first turn of each combat.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "LitteredDeck",
    name: "Littered Deck",
    effect:
      "Start each combat with 1 Dazed in your discard pile, 2 in Act 2 and 3 in Act 3.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "MessyShuffle",
    name: "Messy Shuffle",
    effect: "Shuffling your draw pile adds 1 Dazed to it, 2 in Act 3.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "OffBalance",
    name: "Off Balance",
    effect: "Start each combat with 1 Weak and 1 Frail, 2 of each in Act 3.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "Hunger",
    name: "Hunger",
    effect:
      "The first card you play each combat is Exhausted, and the first 2 in Act 3. Powers do not count.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "Grip",
    name: "Grip",
    effect:
      "Lose 1 energy for every 6 cards you play in a turn; every 5 in Act 2, every 4 in Act 3.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "Overexertion",
    name: "Overexertion",
    effect: "Lose 1 HP for each card you play in a turn after the 6th.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "Rattled",
    name: "Rattled",
    effect:
      "The first time an attack costs you HP each combat, you can't draw extra cards on your next turn.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "FullPrice",
    name: "Full Price",
    effect:
      "Cards from your deck cost at least 1 energy. X-cost cards are unaffected.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "DelayedGratification",
    name: "Delayed Gratification",
    effect:
      "Extra cards you draw and energy you gain during your turn arrive on your next turn instead.",
    startsInAct: 1,
    group: "combat",
  },
  {
    optionName: "MountingCurses",
    name: "Mounting Curses",
    effect: "Gain a random curse at the start of Act 2 and of Act 3.",
    startsInAct: 2,
    group: "deck",
  },
  {
    optionName: "MountingBanes",
    name: "Mounting Banes",
    effect:
      "Gain an Ascender's Bane, which cannot be removed, at the start of Act 2 and of Act 3.",
    startsInAct: 2,
    group: "deck",
  },
  {
    optionName: "CursedRun",
    name: "Cursed Run",
    effect:
      "Gain a random curse at the start of every act, including Act 1. Stacks with Mounting Curses.",
    startsInAct: 1,
    group: "deck",
  },
  {
    optionName: "ExtraAscendersBane",
    name: "Extra Ascender's Bane",
    effect:
      "Start each run with an extra Ascender's Bane. Stacks with Mounting Banes.",
    startsInAct: 1,
    group: "deck",
  },
  {
    optionName: "SlimPickings",
    name: "Slim Pickings",
    effect: "Card rewards show 1 fewer card.",
    startsInAct: 1,
    group: "deck",
  },
  {
    optionName: "ShrinkingRests",
    name: "Shrinking Rests",
    effect:
      "Resting heals 25% of max HP in Act 2 and 20% in Act 3, instead of 30%.",
    startsInAct: 2,
    group: "resources",
  },
  {
    optionName: "FrailStart",
    name: "Frail Start",
    effect: "Start each run with 10% less max HP.",
    startsInAct: 1,
    group: "resources",
  },
  {
    optionName: "DangerousUnknowns",
    name: "Dangerous Unknowns",
    effect:
      "? rooms lean towards fights and elites, more so each time one is not a fight. Resets each act.",
    startsInAct: 1,
    group: "resources",
  },
];

/** Run Modifier rows for `ModifierTable.vue`, badged with their starting act. */
export const RUN_MODIFIER_TABLE_ROWS: readonly ModifierTableRow<RunModifierGroup>[] =
  RUN_MODIFIERS.map((modifier) => ({
    optionName: modifier.optionName,
    name: modifier.name,
    effect: modifier.effect,
    badge: `Act ${modifier.startsInAct}+`,
    group: modifier.group,
  }));
