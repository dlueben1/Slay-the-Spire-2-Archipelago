from dataclasses import dataclass
from typing import List, Any, Sequence

from Options import OptionError

from .constants import (NUM_CUSTOM, VANILLA_CHARACTER_BLOCKS, GENERIC_CHARACTER_BLOCKS,
                        PREDEFINED_CHARACTER_BLOCKS)


@dataclass(frozen=True)
class StarterPower:
    # Missing-starter penalty, then second-receipt bonus above the normal loadout.
    card: tuple[float, float]
    relic: tuple[float, float]
    # Extra penalty, charged once, while either starter is missing. For a starter card and relic
    # that work as a pair, restoring both should match leaving the starters unshuffled.
    missing_pair: float = 0.0


# Close to the average of the reviewed vanilla characters below (card 1.2 / 3.9, relic 2.3 / 3.3);
# recheck it by hand after retuning them. It leaves out missing_pair, which only fits a known card
# and relic pair.
DEFAULT_STARTER_POWER = StarterPower(card=(1.0, 4.0), relic=(2.0, 3.5))


@dataclass(frozen=True)
class CharacterDefinition:
    name: str
    internal_id: str | None
    # Reviewed starter values; None uses DEFAULT_STARTER_POWER. Modded characters are assumed to
    # define Archaic Tooth and Touch of Orobas mappings, so the defaults fit them until reviewed.
    starter_power: StarterPower | None = None
    # A vanilla character that only the game's beta branch has. Generation can't know a player's
    # branch, so this only reaches the web builder, which labels the character. Clear it when the
    # main branch gets the character.
    beta_only: bool = False


# Append only: position within each list determines its permanent ID block.
VANILLA_CHARACTERS = (
    CharacterDefinition("Ironclad", "Ironclad", StarterPower((1.0, 4.5), (3.0, 2.5))),
    CharacterDefinition("Silent", "Silent", StarterPower((1.5, 4.5), (2.0, 3.5))),
    CharacterDefinition("Defect", "Defect", StarterPower((1.0, 3.0), (1.0, 3.0))),
    CharacterDefinition("Regent", "Regent", StarterPower((1.5, 5.0), (1.5, 2.5))),
    # Normal Necrobinder starts with both halves of a card/relic synergy.
    CharacterDefinition("Necrobinder", "Necrobinder", StarterPower((1.0, 2.5), (4.0, 5.0), missing_pair=0.5)),
    # Added in game 0.113.0. Its starter values (Foolish Shot to Divine Shot, Song Bow to
    # Storyteller) are not reviewed yet, so it uses the default profile.
    CharacterDefinition("Fool", "Fool", DEFAULT_STARTER_POWER, beta_only=True),
)

# Fill these in with their known starter power once people know them better
# These currently take up an entire block of locationIDs which bloat up the datapackage
# For now I've added popular character mods but this isn't something to add willy nilly
# It's a way of making it easier to add modded characters to YAML's and also better location names
# And thus easier to hint, read, etc
# In the future when dynamic datapackages come out, this like definition of characters is still
# Very useful.
PREDEFINED_CHARACTERS = (
    CharacterDefinition("Tectonic", "INTOTHESPIREVERSE-SHADOW_IRONCLAD"),
    CharacterDefinition("Captain", "INTOTHESPIREVERSE-SHADOW_REGENT"),
    CharacterDefinition("Acolyte", "INTOTHESPIREVERSE-SHADOW_SILENT"),
    # Downfall - Classic Characters. Starter power read from Downfall 0.1.23's Orobas mappings,
    # not yet playtested.
    # Archaic Tooth turns Tackle into a placeholder card weaker than Tackle, and an AP item can't
    # lower power, so its upgrade adds nothing.
    CharacterDefinition("Slime Boss", "SLIMEBOSS-SLIME_BOSS", StarterPower((1.5, 0.0), (2.5, 2.5))),
    CharacterDefinition("Guardian", "GUARDIAN-GUARDIAN", StarterPower((1.0, 4.5), (1.5, 3.0))),
    CharacterDefinition("Hexaghost", "HEXAGHOST-HEXAGHOST", StarterPower((1.0, 4.5), (1.5, 2.5))),
    # Execute is the only Finisher in Champ's starting deck.
    CharacterDefinition("Champ", "CHAMP-CHAMP", StarterPower((1.5, 4.0), (2.0, 4.0))),
    CharacterDefinition("Automaton", "AUTOMATON-AUTOMATON", StarterPower((1.0, 3.5), (2.0, 4.5))),
    CharacterDefinition("Snecko", "SNECKO-SNECKO", StarterPower((1.0, 2.5), (1.0, 2.0))),
    CharacterDefinition("Hermit", "HERMIT-HERMIT", StarterPower((1.0, 3.0), (1.0, 4.0))),
    CharacterDefinition("Awakened One", "AWAKENED-AWAKENED", StarterPower((1.0, 3.5), (1.5, 5.0))),
    # Watcher by Lamali
    CharacterDefinition("Watcher", "WATCHER-WATCHER"),
    CharacterDefinition("Hornet", "HORNET_MOD_CHARACTER_HORNET_MOD_CHARACTER"),
    # Slugcat the Spirell
    CharacterDefinition("Slugcat Survivor", "SLUGCAT_THE_SPIRE_II_CHARACTER_RAINWORLD_LIVER"),
    CharacterDefinition("Slugcat Hunter", "SLUGCAT_THE_SPIRE_II_CHARACTER_RAINWORLD_REDCAT"),
    CharacterDefinition("Slugcat Rivulet", "SLUGCAT_THE_SPIRE_II_CHARACTER_RAINWORLD_RIVER"),
    # IDs from each mod's beta-branch Workshop edition; main-branch editions are separate items.
    CharacterDefinition("Alchemist", "ALCHEMIST-ALCHEMIST"),
    CharacterDefinition("Runesmith", "RUNESMITH2-RUNESMITH2"),
    CharacterDefinition("Witch", "THEWITCH-WITCH"),
    CharacterDefinition("Tailor", "THETAILOR-THE_TAILOR"),
    CharacterDefinition("Engineer", "THEENGINEER-THE_ENGINEER"),
    CharacterDefinition("Kakarot", "KAKAROTMOD-KAKAROT"),
    CharacterDefinition("Fae Sorceress", "FAESORCERESS-FAE_SORCERESS"),
)


def create_character_registry(
        vanilla: Sequence[CharacterDefinition] = VANILLA_CHARACTERS,
        predefined: Sequence[CharacterDefinition] = PREDEFINED_CHARACTERS,
) -> dict[int, CharacterDefinition]:
    """Return character definitions keyed by their one-based AP ID block number.

    The integer key is the slot-data ``char_offset``, not a YAML roster position
    or a complete item/location ID. Items use block * CHAR_OFFSET + base ID;
    locations use (block - 1) * CHAR_OFFSET + base ID.
    """
    if len(vanilla) > len(VANILLA_CHARACTER_BLOCKS) or len(predefined) > len(PREDEFINED_CHARACTER_BLOCKS):
        raise ValueError("Character registry exceeds its reserved ID range")
    if NUM_CUSTOM > len(GENERIC_CHARACTER_BLOCKS):
        raise ValueError("Custom character limit exceeds its reserved ID range")
    registry = dict(zip(VANILLA_CHARACTER_BLOCKS, vanilla))
    registry.update({block: CharacterDefinition(f"Custom Character {index}", None)
                     for index, block in enumerate(GENERIC_CHARACTER_BLOCKS[:NUM_CUSTOM], start=1)})
    registry.update(zip(PREDEFINED_CHARACTER_BLOCKS, predefined))
    names = [definition.name for definition in registry.values()]
    internal_ids = [definition.internal_id.casefold() for definition in registry.values()
                    if definition.internal_id is not None]
    if len(set(names)) != len(names) or len(set(internal_ids)) != len(internal_ids):
        raise ValueError("Character registry contains duplicate names or internal IDs")
    # A display name is rejected in YAML, so it must not spell an internal ID that someone could enter.
    for definition in predefined:
        if definition.name.casefold() in internal_ids:
            raise ValueError(f"Character registry has a display name that spells an internal ID: {definition.name}")
    return registry


character_registry = create_character_registry()
character_list = [definition.name for definition in VANILLA_CHARACTERS]
vanilla_by_name = {definition.name: definition for definition in VANILLA_CHARACTERS}
vanilla_character_ids = {
    name.casefold()
    for definition in VANILLA_CHARACTERS
    for name in (definition.name, definition.internal_id)
    if name is not None
}
# Vanilla display names are their internal IDs. Internal IDs ignore case, as the client does when
# it finds the installed character.
registered_character_blocks = {
    definition.internal_id.casefold(): block
    for block, definition in character_registry.items() if definition.internal_id is not None
}
_predefined_ids_by_name = {definition.name: definition.internal_id for definition in PREDEFINED_CHARACTERS}


def character_identity(value: str) -> str:
    """The key that identifies a configured character, raising for a predefined display name.

    Modded characters must be entered by their full internal ID. Display names used to work as
    aliases, but another mod's internal ID can differ from one only by case, as WATCHER does from
    Watcher (WATCHER-WATCHER). Only an exact display name is rejected, so WATCHER stays valid.
    """
    value = value.strip()
    internal_id = _predefined_ids_by_name.get(value)
    if internal_id is not None:
        raise OptionError(f"'{value}' is the display name of a predefined modded character; "
                          f"enter its internal ID {internal_id} instead")
    return value.casefold()


def needs_generic_block(value: str) -> bool:
    """Whether a character has no vanilla or predefined block and must take a Custom Character slot."""
    return character_identity(value) not in registered_character_blocks


def unique_character_ids(values: Sequence[str]) -> list[str]:
    """Keep the first occurrence of each character, ignoring case.
    In the future I could see us removing this function to allow multiple of the same character
    The blocker is figuring out how to handle this in the client and be ergonomic"""
    result = []
    seen = set()
    for value in values:
        if not isinstance(value, str) or not value.strip():
            raise ValueError("Character IDs must be non-empty strings")
        value = value.strip()
        identity = character_identity(value)
        if identity not in seen:
            result.append(value)
            seen.add(identity)
    return result


class CharacterConfig:

    def __init__(self, name: str, option_name: str, char_offset: int, mod_num: int, seed: str, locked: bool, **kwargs):
        self.name: str = name
        self.option_name: str = option_name
        self.mod_num = mod_num
        self.char_offset: int = char_offset
        if self.mod_num == 0:
            self.official_name: str = vanilla_by_name[name].internal_id
        else:
            definition = character_registry.get(char_offset)
            self.official_name = (definition.internal_id if definition is not None
                                  and definition.name == name and definition.internal_id is not None
                                  else option_name)
        self.seed: str = seed
        self.locked: bool = locked
        self.progressive_starter_card: bool = bool(kwargs.get('progressive_starter_card', False))
        self.progressive_starter_relic: bool = bool(kwargs.get('progressive_starter_relic', False))
        self.ascension: List[str] = kwargs['ascension']
        # Doesn't need to make it to the mod
        if 'ascension_down' in kwargs:
            self.ascension_down: List[str] = kwargs['ascension_down']
        else:
            self.ascension_down = []

    def to_dict(self) -> dict[str, Any]:
        return {
            'name': self.name,
            'option_name': self.option_name,
            'char_offset': self.char_offset,
            'official_name': self.official_name,
            'seed': self.seed,
            'locked': self.locked,
            'mod_num': self.mod_num,
            'ascension': self.ascension,
            'ascension_down': self.ascension_down,
            'progressive_starter_card': self.progressive_starter_card,
            'progressive_starter_relic': self.progressive_starter_relic,
        }

    def __repr__(self):
        return self.to_dict().__repr__()
