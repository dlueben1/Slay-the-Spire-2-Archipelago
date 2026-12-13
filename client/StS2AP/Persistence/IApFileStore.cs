namespace StS2AP.Persistence;

/// <summary>
/// The mod's own data files, addressed by short relative names such as <c>s/&lt;slot&gt;/slot.json</c>
/// (see <see cref="ApStorageLayout"/>). From game version 0.115.0 the game's ModStorage holds them;
/// older games and the tests use <see cref="DirectoryFileStore"/>, which follows the same naming
/// rules. Reads return null for a missing file; failed writes and deletes throw.
/// </summary>
internal interface IApFileStore
{
    string? ReadText(string name);

    byte[]? ReadBytes(string name);

    /// <summary>Replaces the file whole: a crash leaves the old contents or the new, never part of either.</summary>
    void WriteText(string name, string text);

    /// <inheritdoc cref="WriteText"/>
    void WriteBytes(string name, byte[] data);

    bool Exists(string name);

    /// <summary>Every file under <paramref name="folder"/> and its subfolders, as full names, sorted.</summary>
    IReadOnlyList<string> List(string folder);

    /// <summary>Deletes a file. A file that is already gone is not an error.</summary>
    void Delete(string name);

    /// <summary>Deletes a folder and everything in it. A folder that is already gone is not an error.</summary>
    void DeleteFolder(string folder);
}
