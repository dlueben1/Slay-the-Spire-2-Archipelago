using StS2AP.Persistence;
using Xunit;

namespace StS2AP.RegressionTests;

public sealed class CampaignSaveTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "StS2AP-save-tests-" + Guid.NewGuid().ToString("N"));

    public CampaignSaveTests() => Directory.CreateDirectory(_directory);

    private const string Folder = "c";
    private DirectoryFileStore Files => new(_directory);
    private string FolderPath => Path.Combine(_directory, Folder);

    private (string FileName, string Hash) Store(string contents) =>
        CampaignSaveFiles.StoreBytes(Files, Folder, System.Text.Encoding.UTF8.GetBytes(contents));

    [Fact]
    public void NewRecoveryPayloadDoesNotOverwriteCheckpoint()
    {
        var checkpoint = Store("treasure checkpoint");
        var recovery = Store("next floor");
        Assert.NotEqual(checkpoint.FileName, recovery.FileName);
        Assert.Equal("treasure checkpoint", File.ReadAllText(Path.Combine(FolderPath, checkpoint.FileName)));
        Assert.Null(CampaignSaveFiles.Verify(Files, Folder, checkpoint.FileName, checkpoint.Hash));
        Assert.Null(CampaignSaveFiles.Verify(Files, Folder, recovery.FileName, recovery.Hash));
    }

    [Fact]
    public void IdenticalPayloadsShareImmutableBytesAndLeaveNoTemporaryFiles()
    {
        var first = Store("same payload");
        var second = Store("same payload");
        Assert.Equal(first, second);
        Assert.Single(Directory.GetFiles(FolderPath, "run-*.save"));
        Assert.Empty(Directory.GetFiles(FolderPath, "*.tmp"));
    }

    [Fact]
    public void CorruptRecoveryDoesNotInvalidateCheckpoint()
    {
        var checkpoint = Store("checkpoint");
        var recovery = Store("recovery");
        File.WriteAllText(Path.Combine(FolderPath, recovery.FileName), "corrupt");
        Assert.NotNull(CampaignSaveFiles.Verify(Files, Folder, recovery.FileName, recovery.Hash));
        Assert.Null(CampaignSaveFiles.Verify(Files, Folder, checkpoint.FileName, checkpoint.Hash));
    }

    [Fact]
    public void MissingSnapshotIsReported()
    {
        string hash = new('A', 64);
        Assert.NotNull(CampaignSaveFiles.Verify(Files, Folder, ApStorageLayout.SaveFileName(hash), hash));
    }

    [Theory]
    [InlineData("../outside.save")]
    [InlineData("..\\outside.save")]
    [InlineData("C:\\outside.save")]
    [InlineData("anything.save")]
    [InlineData("multiplayer_run.save")]
    public void SnapshotNamesCannotEscapeOrReplaceAnotherFile(string name) =>
        Assert.Throws<InvalidDataException>(() =>
            CampaignSaveFiles.GetName(Folder, name, new string('A', 64)));

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
