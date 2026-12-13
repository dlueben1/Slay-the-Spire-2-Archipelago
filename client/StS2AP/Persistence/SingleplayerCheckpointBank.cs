using System.Text;
using System.Text.Json;

namespace StS2AP.Persistence;

/// <summary>One checkpoint bank per AP slot and character, shared across all attempts.</summary>
/// <param name="store">The local data store; each bank lives in its slot's folder (see <see cref="ApStorageLayout"/>).</param>
internal sealed class SingleplayerCheckpointBank(IApFileStore store)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    internal sealed record Identity(string Seed, int Team, int Slot);
    internal sealed record BankKey(Identity Owner, string Character);
    internal sealed record Snapshot(string Key, string FileName, string Hash, DateTimeOffset SavedAt,
        int Floor);
    internal sealed class Bank
    {
        public int Version { get; set; } = 1;
        public BankKey Identity { get; set; } = new(new("", -1, -1), "");
        public Dictionary<string, Snapshot> Checkpoints { get; set; } = new();
    }

    internal static readonly string[] Milestones =
        ["1-ancient", "1-treasure", "1-campfire", "1-boss", "2-treasure", "2-campfire", "2-boss", "3-treasure", "3-campfire"];

    // The manifest's identity is still checked on every read, so a folder name can never hand
    // one slot's or character's checkpoints to another.
    internal static string FolderFor(BankKey key) => ApStorageLayout.CheckpointFolder(
        ApStorageLayout.SlotFolder(key.Owner.Seed, key.Owner.Team, key.Owner.Slot), key.Character);
    private static string Manifest(BankKey key) => FolderFor(key) + "/meta.json";

    public Bank Read(BankKey key)
    {
        if (key.Owner == null || string.IsNullOrWhiteSpace(key.Owner.Seed)
            || key.Owner.Team < 0 || key.Owner.Slot < 0
            || string.IsNullOrWhiteSpace(key.Character))
            throw new InvalidDataException("Invalid AP checkpoint bank identity.");
        string? json = store.ReadText(Manifest(key));
        if (json == null) return new() { Identity = key };
        Bank bank = JsonSerializer.Deserialize<Bank>(json, Options)
            ?? throw new InvalidDataException("Empty AP checkpoint metadata.");
        if (bank.Version != 1 || bank.Identity != key || bank.Checkpoints == null
            || bank.Checkpoints.Any(pair => pair.Value == null || pair.Key != pair.Value.Key
                || !Milestones.Contains(pair.Key)))
            throw new InvalidDataException("Invalid or unsupported AP checkpoint metadata.");
        return bank;
    }

    public void Save(BankKey bank, string key, string payload, int floor)
    {
        if (!Milestones.Contains(key)) throw new ArgumentException("Unknown AP checkpoint.", nameof(key));
        // Re-read the shared bank, even for a new attempt. Only the reached milestone changes.
        Bank next = Read(bank);
        var stored = CampaignSaveFiles.StoreBytes(store, FolderFor(bank), Encoding.UTF8.GetBytes(payload));
        next.Checkpoints.TryGetValue(key, out Snapshot? previous);
        next.Checkpoints[key] = new(key, stored.FileName, stored.Hash, DateTimeOffset.UtcNow, floor);
        Write(next);
        // Only prune after metadata publication. A failed write never removes an older payload.
        if (previous != null && next.Checkpoints.Values.All(s => s.FileName != previous.FileName))
        {
            try { store.Delete(CampaignSaveFiles.GetName(FolderFor(bank), previous.FileName, previous.Hash)); }
            catch (IOException) { /* An orphan is preferable to failing a published save. */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    public (string Payload, Snapshot Snapshot) Load(BankKey bank, string key)
    {
        Bank saved = Read(bank);
        if (!saved.Checkpoints.TryGetValue(key, out Snapshot? snapshot))
            throw new InvalidDataException("The checkpoint is missing.");
        byte[] bytes = CampaignSaveFiles.ReadVerified(store, FolderFor(bank), snapshot.FileName, snapshot.Hash);
        return (Encoding.UTF8.GetString(bytes), snapshot);
    }

    private void Write(Bank bank) =>
        store.WriteText(Manifest(bank.Identity), JsonSerializer.Serialize(bank, Options));
}
