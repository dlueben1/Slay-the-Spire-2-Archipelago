using System.Security.Cryptography;

namespace StS2AP.Persistence;

/// <summary>
/// Stores save payloads under a name made from their checksum, so publishing new metadata never
/// damages an older save. Metadata keeps the full SHA-256, which every read checks.
/// </summary>
internal static class CampaignSaveFiles
{
    public static string GetName(string folder, string fileName, string hash)
    {
        bool validHash = hash is { Length: 64 } && hash.All(Uri.IsHexDigit);
        if (!validHash || fileName != ApStorageLayout.SaveFileName(hash))
            throw new InvalidDataException("Campaign save filename is invalid.");
        return $"{folder}/{fileName}";
    }

    public static string? Verify(IApFileStore store, string folder, string fileName, string hash)
    {
        byte[]? bytes = store.ReadBytes(GetName(folder, fileName, hash));
        if (bytes == null)
            return "Save file is missing.";
        if (!string.Equals(hash, ComputeHash(bytes), StringComparison.OrdinalIgnoreCase))
            return "Save checksum does not match its metadata.";
        return null;
    }

    /// <summary>The payload, after checking it against its metadata's checksum.</summary>
    public static byte[] ReadVerified(IApFileStore store, string folder, string fileName, string hash)
    {
        byte[] bytes = store.ReadBytes(GetName(folder, fileName, hash))
            ?? throw new InvalidDataException("Save file is missing.");
        if (!string.Equals(hash, ComputeHash(bytes), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Save checksum does not match its metadata.");
        return bytes;
    }

    public static (string FileName, string Hash) StoreBytes(IApFileStore store, string folder, byte[] bytes)
    {
        string hash = ComputeHash(bytes);
        string fileName = ApStorageLayout.SaveFileName(hash);
        if (Verify(store, folder, fileName, hash) != null)
            store.WriteBytes(GetName(folder, fileName, hash), bytes);
        return (fileName, hash);
    }

    private static string ComputeHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
