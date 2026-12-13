// Only games before 0.115.0, which have no ModStorage, and the tests use a plain folder.
#if !STS2_AT_LEAST_0_115_0
namespace StS2AP.Persistence;

/// <summary>
/// An <see cref="IApFileStore"/> in a plain folder, for games older than 0.115.0, which have no
/// ModStorage, and for the tests. It refuses the names ModStorage would refuse, so a layout that
/// works here also works there.
/// </summary>
internal sealed class DirectoryFileStore(string root) : IApFileStore
{
    // ModStorage's own temporary names, so a crash leaves nothing the other store would list.
    private const string TemporaryPrefix = ".";
    private const string TemporarySuffix = ".tmp";

    public string Root => root;

    public string? ReadText(string name)
    {
        string path = PathFor(name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public byte[]? ReadBytes(string name)
    {
        string path = PathFor(name);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public void WriteText(string name, string text) => Replace(name, temporary => File.WriteAllText(temporary, text));

    public void WriteBytes(string name, byte[] data) => Replace(name, temporary => File.WriteAllBytes(temporary, data));

    public bool Exists(string name) => File.Exists(PathFor(name));

    public IReadOnlyList<string> List(string folder)
    {
        string directory = PathFor(folder);
        if (!Directory.Exists(directory))
            return Array.Empty<string>();
        return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => !IsTemporary(Path.GetFileName(path)))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public void Delete(string name)
    {
        string path = PathFor(name);
        if (File.Exists(path))
            File.Delete(path);
    }

    public void DeleteFolder(string folder)
    {
        string directory = PathFor(folder);
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    private string PathFor(string name)
    {
        if (ApStorageLayout.CheckName(name) is { } reason)
            throw new ArgumentException($"Local AP data name '{name}' is invalid: {reason}.", nameof(name));
        return Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>Writes a temporary sibling, then moves it over the file, so a crash never leaves half a file.</summary>
    private void Replace(string name, Action<string> writeTemporary)
    {
        string destination = PathFor(name);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!,
            TemporaryPrefix + Path.GetFileName(destination) + TemporarySuffix);
        try
        {
            writeTemporary(temporary);
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static bool IsTemporary(string fileName) =>
        fileName.StartsWith(TemporaryPrefix, StringComparison.Ordinal)
        && fileName.EndsWith(TemporarySuffix, StringComparison.Ordinal);
}
#endif
