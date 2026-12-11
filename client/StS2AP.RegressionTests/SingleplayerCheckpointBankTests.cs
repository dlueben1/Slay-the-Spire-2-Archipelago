using StS2AP.Persistence;
using Xunit;

namespace StS2AP.RegressionTests;

public sealed class SingleplayerCheckpointBankTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ap-checkpoint-bank-" + Guid.NewGuid().ToString("N"));
    private readonly SingleplayerCheckpointBank.BankKey _key = new(new("seed", 0, 1), "IRONCLAD");
    private SingleplayerCheckpointBank Store => new(new DirectoryFileStore(_root));
    private string BankDirectory => Path.Combine(_root, SingleplayerCheckpointBank.FolderFor(_key));
    private int BankCount => Directory.GetFiles(_root, "meta.json", SearchOption.AllDirectories).Length;

    [Fact]
    public void FreshAttemptUsesSamePositionsAndOnlyOverwritesReachedBoundary()
    {
        foreach (string key in SingleplayerCheckpointBank.Milestones)
            Store.Save(_key, key, "old " + key, 1);
        // A new attempt/restart reconstructs the key; there is no playthrough identity.
        var nextAttempt = new SingleplayerCheckpointBank.BankKey(new("seed", 0, 1), "IRONCLAD");
        var restarted = new SingleplayerCheckpointBank(new DirectoryFileStore(_root));
        Assert.Equal(SingleplayerCheckpointBank.Milestones.Length, restarted.Read(nextAttempt).Checkpoints.Count);
        restarted.Save(nextAttempt, "1-ancient", "new start", 0);
        Assert.Equal("new start", Store.Load(_key, "1-ancient").Payload);
        Assert.Equal("old 1-boss", Store.Load(_key, "1-boss").Payload);
        Assert.Equal("old 3-treasure", Store.Load(_key, "3-treasure").Payload);
        Assert.Equal("old 3-campfire", Store.Load(_key, "3-campfire").Payload);
        Assert.Equal(1, BankCount);
        Assert.Equal(SingleplayerCheckpointBank.Milestones.Length, Directory.GetFiles(BankDirectory, "run-*.save").Length);
    }

    [Fact]
    public void LoadingEarlierCheckpointDoesNotWriteOrRemoveLaterPositions()
    {
        Store.Save(_key, "1-boss", "early", 17);
        Store.Save(_key, "3-treasure", "late", 40);
        string manifest = Path.Combine(BankDirectory, "meta.json");
        string before = File.ReadAllText(manifest);
        Assert.Equal("early", Store.Load(_key, "1-boss").Payload);
        Assert.Equal(before, File.ReadAllText(manifest));
        Store.Save(_key, "1-boss", "replayed", 17);
        Assert.Equal("replayed", Store.Load(_key, "1-boss").Payload);
        Assert.Equal("late", Store.Load(_key, "3-treasure").Payload);
    }

    [Fact]
    public void SeedTeamSlotAndCharacterEachHaveIndependentBanks()
    {
        Store.Save(_key, "1-boss", "original", 17);
        var others = new[]
        {
            _key with { Owner = _key.Owner with { Seed = "other" } },
            _key with { Owner = _key.Owner with { Team = 1 } },
            _key with { Owner = _key.Owner with { Slot = 2 } },
            _key with { Character = "SILENT" },
        };
        foreach (var other in others)
        {
            Assert.Empty(Store.Read(other).Checkpoints);
            Assert.Throws<InvalidDataException>(() => Store.Load(other, "1-boss"));
            Store.Save(other, "1-boss", "other", 17);
        }
        Assert.Equal(5, BankCount);
        Assert.Equal("original", Store.Load(_key, "1-boss").Payload);
    }

    [Theory]
    [InlineData(" ", 0, 1)]
    [InlineData("seed", -1, 1)]
    [InlineData("seed", 0, -1)]
    public void InvalidIdentityCannotCreateCheckpoint(string seed, int team, int slot)
    {
        var invalid = new SingleplayerCheckpointBank.BankKey(new(seed, team, slot), "IRONCLAD");
        Assert.Throws<InvalidDataException>(() => Store.Save(invalid, "1-boss", "invalid", 17));
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void MissingBankReadCreatesNothingAndNativeSaveRemainsUntouched()
    {
        Assert.Empty(Store.Read(_key).Checkpoints);
        Assert.False(Directory.Exists(_root));
        Directory.CreateDirectory(_root);
        string native = Path.Combine(_root, "current_run.save");
        File.WriteAllText(native, "unrelated modded save");
        Store.Save(_key, "1-boss", "AP", 17);
        Assert.Equal("unrelated modded save", File.ReadAllText(native));
    }

    [Fact]
    public void CorruptCheckpointDoesNotDamageOtherPositions()
    {
        Store.Save(_key, "1-boss", "boss", 17);
        Store.Save(_key, "1-treasure", "treasure", 8);
        var snapshot = Store.Read(_key).Checkpoints["1-boss"];
        File.WriteAllText(Path.Combine(BankDirectory, snapshot.FileName), "broken");
        Assert.Throws<InvalidDataException>(() => Store.Load(_key, "1-boss"));
        Assert.Equal("treasure", Store.Load(_key, "1-treasure").Payload);
    }

    [Fact]
    public void CorruptManifestCannotBeSilentlyReplacedByNextAttempt()
    {
        Store.Save(_key, "1-boss", "boss", 17);
        var snapshot = Store.Read(_key).Checkpoints["1-boss"];
        string manifest = Path.Combine(BankDirectory, "meta.json");
        File.WriteAllText(manifest, "{");
        Assert.Throws<System.Text.Json.JsonException>(() => Store.Save(_key, "1-ancient", "new", 0));
        Assert.Equal("{", File.ReadAllText(manifest));
        Assert.Equal("boss", File.ReadAllText(Path.Combine(BankDirectory, snapshot.FileName)));
    }

    [Theory]
    [InlineData("1-ancient", true)]
    [InlineData("1-campfire", true)]
    [InlineData("1-boss", true)]
    [InlineData("2-treasure", true)]
    [InlineData("2-campfire", true)]
    [InlineData("2-boss", true)]
    [InlineData("3-treasure", true)]
    [InlineData("3-campfire", true)]
    [InlineData("2-ancient", false)]
    [InlineData("3-ancient", false)]
    [InlineData("3-boss", false)]
    public void MilestonesPreserveBossPriority(string key, bool expected) =>
        Assert.Equal(expected, SingleplayerCheckpointBank.Milestones.Contains(key));

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }
}
