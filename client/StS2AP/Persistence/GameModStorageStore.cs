#if STS2_AT_LEAST_0_115_0
using MegaCrit.Sts2.Core.Modding;

namespace StS2AP.Persistence;

/// <summary>
/// The game's own storage for the mod, from 0.115.0. ModStorage logs the reason for anything it
/// refuses and returns false; this turns those into exceptions, so a failed save is reported the
/// same way as with <see cref="DirectoryFileStore"/>.
/// </summary>
internal sealed class GameModStorageStore(ModStorage storage) : IApFileStore
{
    public ModStorage Storage => storage;

    public string? ReadText(string name) => storage.ReadText(name);

    public byte[]? ReadBytes(string name) => storage.ReadBytes(name);

    public void WriteText(string name, string text) => Require(storage.WriteText(name, text), "write", name);

    public void WriteBytes(string name, byte[] data) => Require(storage.WriteBytes(name, data), "write", name);

    public bool Exists(string name) => storage.Exists(name);

    public IReadOnlyList<string> List(string folder) => storage.List(folder);

    public void Delete(string name) => Require(storage.Delete(name), "delete", name);

    public void DeleteFolder(string folder) => Require(storage.DeleteFolder(folder), "delete", folder);

    private static void Require(bool succeeded, string action, string name)
    {
        if (!succeeded)
            throw new IOException($"The game's mod storage could not {action} {name}; its reason is in the game log.");
    }
}
#endif
