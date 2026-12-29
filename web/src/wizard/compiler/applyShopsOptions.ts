/**
 * @file Compiles the Shops step: Shop Sanity and what shops sell.
 *
 * Shop Sanity adds locations. The Random Shop Cards, Relics and Potions switches only
 * change what a shop sells, so they work with or without it.
 */

import type { OptionCatalog } from "../../generated/optionCatalog";
import { SHOP_CARD_KIND_DEFINITIONS } from "../ShopCardKind";
import {
  SHOP_POTION_KIND_DEFINITIONS,
  SHOP_RELIC_KIND_DEFINITIONS,
} from "../ShopStockKind";
import type { ShopsAnswers, ShopStockAnswers } from "../WizardAnswers";
import {
  SHOP_CARD_OPTION_KEY,
  SHOP_OPTION_KEYS,
  SHOP_POTION_OPTION_KEY,
  SHOP_RELIC_OPTION_KEY,
} from "../WizardOptionKey";
import type { CompiledOptions } from "./applyCharacterOptions";
import { getWeightChoiceName, requireCatalogOptions } from "./catalogChecks";

function applyShopWeightFamily<KindId extends string>(
  target: CompiledOptions,
  switchKey: string,
  definitions: readonly { id: KindId; optionKey: string }[],
  answers: ShopStockAnswers<KindId>,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, [switchKey]);
  target[switchKey] = answers.enabled;

  // Weights are written even while the switch is off, so turning it back on is lossless.
  for (const definition of definitions) {
    target[definition.optionKey] = getWeightChoiceName(
      catalog,
      definition.optionKey,
      answers.weights[definition.id],
    );
  }
}

export function applyShopsOptions(
  target: CompiledOptions,
  answers: ShopsAnswers,
  catalog: OptionCatalog,
): void {
  requireCatalogOptions(catalog, Object.values(SHOP_OPTION_KEYS));

  const { shop } = answers;
  const shopLocationCount =
    shop.cardSlots +
    shop.neutralCardSlots +
    shop.relicSlots +
    shop.potionSlots +
    (shop.removeSlots ? 3 : 0);

  // Reject 0-location Shop Sanity rather than letting the Python world silently turn it off.
  if (shop.enabled && shopLocationCount === 0) {
    throw new Error(
      "Enable at least one shop slot or progressive card-removal location.",
    );
  }

  target[SHOP_OPTION_KEYS.enabled] = shop.enabled;
  target[SHOP_OPTION_KEYS.cardSlots] = shop.cardSlots;
  target[SHOP_OPTION_KEYS.neutralCardSlots] = shop.neutralCardSlots;
  target[SHOP_OPTION_KEYS.relicSlots] = shop.relicSlots;
  target[SHOP_OPTION_KEYS.potionSlots] = shop.potionSlots;
  target[SHOP_OPTION_KEYS.removeSlots] = shop.removeSlots;
  target[SHOP_OPTION_KEYS.costs] = shop.costs;

  applyShopWeightFamily(
    target,
    SHOP_CARD_OPTION_KEY,
    SHOP_CARD_KIND_DEFINITIONS,
    answers.shopCards,
    catalog,
  );
  applyShopWeightFamily(
    target,
    SHOP_RELIC_OPTION_KEY,
    SHOP_RELIC_KIND_DEFINITIONS,
    answers.shopRelics,
    catalog,
  );
  applyShopWeightFamily(
    target,
    SHOP_POTION_OPTION_KEY,
    SHOP_POTION_KIND_DEFINITIONS,
    answers.shopPotions,
    catalog,
  );
}
