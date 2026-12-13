# Finding a modded character ID

Every modded character is entered by its full internal ID, in `modded_characters`, as an `advanced_characters` key, or in `unlocked_character`. [Predefined modded characters](https://github.com/dlueben1/Slay-the-Spire-2-Archipelago/blob/setup-docs-do-not-delete/world/spire2/docs/predefined_characters_en.md) lists the characters with their own Archipelago names, each with its internal ID, its mod and the mod's Steam Workshop page. Their display names, such as Watcher, are not accepted in a YAML: another Watcher mod's internal ID is `WATCHER`.

> [!NOTE]
> Alchemist, Runesmith, Witch, Tailor and Engineer use the IDs from those mods' beta-branch Workshop editions. If you play the main-branch edition and connecting reports that the character is not loaded, use the internal ID shown in-game instead of the listed one.

```yaml
modded_characters:
  - WATCHER-WATCHER
  - GUARDIAN-GUARDIAN
  - INTOTHESPIREVERSE-SHADOW_IRONCLAD
```

Basic mode keeps the first occurrence when an ID appears twice. Advanced mode rejects duplicate identities so conflicting per-character settings are not silently discarded.

A character's **internal ID** is **very likely to be different** from the name shown on their Steam Workshop page or in-game.

1. Start Slay the Spire II with the character mod and the Archipelago mod installed.
2. Open **Archipelago Settings** in the game.
3. Select **Archipelago**. Under **Installed Characters**, press **Copy**. This copies the ID of every installed modded character as a ready-made `modded_characters` list.
4. Open your finished YAML in a text editor and replace its `modded_characters` entry with what you copied. Delete any characters you don't want to play.

You can also type IDs into the modded character rows on the website.

> [!IMPORTANT]
> Character IDs are matched case-insensitively. Each row must use a unique ID, and the matching character mod must be installed when you play.

> [!CAUTION]
> While we strive to make modded character support as smooth as possible, some mods may be incompatible with the Slay the Spire II Archipelago mod - especially if the mod adds more than just a Character (like total conversion mods, characters with very advanced mechanics, etc.).
>
> Please use them at your own risk, and if you're playing with friends, run a test game with your modded characters before you get started to ensure the mod doesn't crash!

A generated roster can include every predefined character, but at most 20 characters without a predefined name. You can enter more candidates when using random character selection. Known characters use their display names in Archipelago items and hints. Other selected characters become Custom Character 1, 2, and so on in their YAML order; named characters do not consume these numbers.

If a character mod is missing or breaks after a game update, see the troubleshooting section of the [Modded Characters](/#/setup/modded-characters) page.
