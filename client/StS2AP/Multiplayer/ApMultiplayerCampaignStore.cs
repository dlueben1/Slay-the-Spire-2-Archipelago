using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Runs;
using StS2AP.Extensions;
using StS2AP.Utils;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StS2AP.Multiplayer;

/// <summary>
/// Keeps floor recovery and AP checkpoint saves in a local campaign bank while leaving MegaCrit's
/// current_run_mp.save as the one active save consumed by the native load lobby. The bank lives in
/// the mod's data store; the active save is read and written through the game's own save store.
/// </summary>
public static class ApMultiplayerCampaignStore
{
    private const int MetadataSchemaVersion = 2;
    private const string MetadataFileName = "meta.json";
    private const string ActiveSaveFileName = "current_run_mp.save";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string? _selectedCampaignId;
    private static readonly SemaphoreSlim SaveLock = new(1, 1);

    public static bool IsStartingNewCampaign { get; private set; }

    internal enum CampaignStatus
    {
        Active,
        Completed,
        Archived,
    }

    internal enum SaveKind
    {
        FloorRecovery,
        ApCheckpoint,
    }

    internal sealed class CampaignSnapshot
    {
        public string FileName { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public DateTimeOffset SavedAtUtc { get; set; }
        public int Act { get; set; }
        public int CompletedFloorCount { get; set; }
    }

    internal sealed class CampaignMetadata
    {
        public int SchemaVersion { get; set; } = MetadataSchemaVersion;
        public string CampaignId { get; set; } = string.Empty;
        public Guid RunId { get; set; }
        public CampaignStatus Status { get; set; } = CampaignStatus.Active;
        public string ApRoomSeed { get; set; } = string.Empty;
        public int ApTeamId { get; set; }
        public int ApSlotId { get; set; }
        public string ApSlotName { get; set; } = string.Empty;
        public string HostCharacterId { get; set; } = string.Empty;
        public long? HostCharacterOffset { get; set; }
        public ulong HostNetId { get; set; }
        public List<CampaignRosterEntry> Roster { get; set; } = new();
        public DateTimeOffset CreatedAtUtc { get; set; }
        public DateTimeOffset LastSavedAtUtc { get; set; }
        public int Act { get; set; }
        public int CompletedFloorCount { get; set; }
        public CampaignSnapshot? FloorRecovery { get; set; }
        public CampaignSnapshot? ApCheckpoint { get; set; }
    }

    internal sealed class CampaignRosterEntry
    {
        public ulong NetId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string CharacterId { get; set; } = string.Empty;
        public ApParticipationKind Participation { get; set; }
        public string? ApRoomSeed { get; set; }
        public int? ApTeamId { get; set; }
        public int? ApSlotId { get; set; }
    }

    internal sealed record CampaignEntry(
        string CampaignId,
        CampaignMetadata? Metadata,
        string? Error)
    {
        public bool IsUsable => Metadata != null && Error == null;
    }

    public static void BeginNewCampaign()
    {
        _selectedCampaignId = null;
        IsStartingNewCampaign = true;
    }

    public static void CancelPendingNewCampaign() => IsStartingNewCampaign = false;

    /// <param name="verifyPayloads">
    /// Whether to read and checksum every active campaign's save files. Callers that only need
    /// identity metadata pass false and verify the few entries they act on.
    /// </param>
    internal static IReadOnlyList<CampaignEntry> ListCampaigns(bool verifyPayloads = true)
    {
        var result = new List<CampaignEntry>();
        foreach (string folder in EnumerateCampaignFolders())
        {
            try
            {
                CampaignMetadata metadata = ReadMetadataAt(folder, campaignId: null);
                string? error = ValidateStoredCampaign(
                    metadata,
                    requirePayload: verifyPayloads && metadata.Status == CampaignStatus.Active
                );
                result.Add(new CampaignEntry(metadata.CampaignId, metadata, error));
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or ArgumentException)
            {
                result.Add(new CampaignEntry(folder[(folder.LastIndexOf('/') + 1)..], null, ex.GetBaseException().Message));
            }
        }

        return result
            .OrderBy(entry => entry.Metadata?.Status != CampaignStatus.Active)
            .ThenByDescending(entry => entry.Metadata?.LastSavedAtUtc ?? DateTimeOffset.MinValue)
            .ToArray();
    }

    internal static bool IsCurrentApIdentity(CampaignMetadata metadata) =>
        IsCurrentApIdentity(metadata.ApRoomSeed, metadata.ApTeamId, metadata.ApSlotId);

    private static bool IsCurrentApIdentity(string? roomSeed, int? teamId, int? slotId) =>
        TryGetCurrentIdentity(out string currentRoomSeed, out int currentTeamId, out int currentSlotId)
        && string.Equals(roomSeed, currentRoomSeed, StringComparison.Ordinal)
        && teamId == currentTeamId
        && slotId == currentSlotId;

    internal static bool TryGetActiveCampaignForRoster(
        StartRunLobby lobby,
        out CampaignMetadata metadata)
    {
        IReadOnlyList<(ulong NetId, string CharacterId)> roster =
            lobby.Players.Select(player => (player.id, player.character.Id.Entry)).ToArray();
        metadata = ListCampaigns()
            .Where(entry => entry.IsUsable && entry.Metadata != null)
            .Select(entry => entry.Metadata!)
            .FirstOrDefault(candidate =>
                candidate.Status == CampaignStatus.Active
                && IsCurrentApIdentity(candidate)
                && HasSameRoster(candidate.Roster, roster))!;
        return metadata != null;
    }

    internal static void ActivateCampaign(CampaignMetadata metadata, SaveKind kind)
    {
        string? validationError = ValidateStoredCampaign(metadata, requirePayload: true);
        if (validationError != null)
            throw new InvalidDataException(validationError);
        if (metadata.Status != CampaignStatus.Active)
            throw new InvalidOperationException("Only active campaigns can be continued.");
        if (!IsCurrentApIdentity(metadata))
            throw new InvalidOperationException("This campaign belongs to a different Archipelago slot.");

        string? saveError = GetSnapshotError(metadata, kind);
        if (saveError != null)
            throw new InvalidDataException(saveError);
        CampaignSnapshot snapshot = GetSnapshot(metadata, kind)!;
        WriteActiveSave(ReadSnapshotText(metadata, snapshot));
        _selectedCampaignId = metadata.CampaignId;
        IsStartingNewCampaign = false;
        LogUtility.Info(
            $"Activated AP multiplayer campaign {metadata.CampaignId}: "
                + $"kind={kind}, act={snapshot.Act}, floors={snapshot.CompletedFloorCount}, "
                + $"character={metadata.HostCharacterId}, runId={metadata.RunId}"
        );
    }

    internal static string? GetCompatibilityError(CampaignMetadata metadata, SaveKind kind)
    {
        string? saveError = GetSnapshotError(metadata, kind);
        if (saveError != null)
            return saveError;
        CampaignSnapshot snapshot = GetSnapshot(metadata, kind)!;
        return ApCampaignCompatibility.GetError(
            ReadSnapshotText(metadata, snapshot),
            ModEntry.ModId, ApRunData.RunSchemaVersion, metadata.Roster.Select(player => player.NetId));
    }

    internal static string? GetActiveCompatibilityError(IEnumerable<ulong> playerIds) =>
        ApCampaignCompatibility.GetError(
            ReadActiveSave() ?? throw new FileNotFoundException("The game's multiplayer save is missing."),
            ModEntry.ModId, ApRunData.RunSchemaVersion, playerIds);

    internal static void ArchiveCampaign(string campaignId)
    {
        CampaignMetadata metadata = ReadMetadata(campaignId);
        metadata.Status = CampaignStatus.Archived;
        WriteMetadata(metadata);
        DeselectIfSelected(campaignId);
    }

    internal static void DeleteCampaign(CampaignMetadata campaign)
    {
        Store.DeleteFolder(GetCampaignFolder(campaign));
        DeselectIfSelected(campaign.CampaignId);
    }

    /// <summary>A selected campaign that goes away also takes the game's copy of its save with it.</summary>
    private static void DeselectIfSelected(string campaignId)
    {
        if (!string.Equals(_selectedCampaignId, campaignId, StringComparison.Ordinal))
            return;
        DeleteCanonicalSaveIfPresent();
        _selectedCampaignId = null;
    }

    /// <summary>
    /// Called before slot folders are forgotten. Drops the selected campaign if it is in one of
    /// them, and deletes the game's current multiplayer save when it is one of those slots' AP run,
    /// so the next lobby cannot import it back. Returns whether that save was deleted.
    /// </summary>
    internal static bool ReleaseSlots(IReadOnlyCollection<string> slotFolders)
    {
        if (GameUtility.IsInRun || MultiplayerSupport.IsMultiplayerScope)
            throw new InvalidOperationException(
                "Local AP data cannot be forgotten during a run or multiplayer setup."
            );

        if (_selectedCampaignId is { } selected && slotFolders.Any(slot =>
                Store.Exists($"{ApStorageLayout.CampaignFolder(slot, selected)}/{MetadataFileName}")))
            _selectedCampaignId = null;
        IsStartingNewCampaign = false;

        bool deleteActiveSave = TryReadActiveSaveHostSlot(out string seed, out int team, out int slot)
            && slotFolders.Contains(ApStorageLayout.SlotFolder(seed, team, slot));
        if (deleteActiveSave)
            DeleteCanonicalSaveIfPresent();
        return deleteActiveSave;
    }

    /// <summary>The AP slot the local host played in the game's current multiplayer save, if any.</summary>
    private static bool TryReadActiveSaveHostSlot(out string roomSeed, out int teamId, out int slotId)
    {
        roomSeed = string.Empty;
        teamId = -1;
        slotId = -1;
        try
        {
            string? activeSave = ReadActiveSave();
            if (activeSave == null
                || !LocalApSaveDeletion.ContainsArchipelagoRunData(activeSave, ModEntry.ModId))
                return false;

            ReadSaveResult<SerializableRun> read = SaveManager.Instance
                .LoadAndCanonicalizeMultiplayerRunSave(PlatformUtil.GetLocalPlayerId(GetVanillaPlatform()));
            if (!read.Success || read.SaveData == null)
                return false;
            ulong localNetId = PlatformUtil.GetLocalPlayerId(read.SaveData.PlatformType);
            RunState run = RunState.FromSerializable(read.SaveData);
            if (!ApRunData.TryGetPlayerState(run, localNetId, out ApPlayerRunState hostState)
                || hostState.Participation != ApParticipationKind.OwnApSlot
                || string.IsNullOrWhiteSpace(hostState.ApRoomSeed)
                || hostState.ApTeamId is not int team
                || hostState.ApSlotId is not int slot)
                return false;

            roomSeed = hostState.ApRoomSeed;
            teamId = team;
            slotId = slot;
            return true;
        }
        catch (Exception ex)
        {
            LogUtility.Warn($"Could not read the current multiplayer save's AP slot: {ex.Message}");
            return false;
        }
    }

    /// <summary>Imports the pre-feature canonical host save once so it is not stranded.</summary>
    internal static void ImportCanonicalSave()
    {
        string? activeSave = ReadActiveSave();
        if (activeSave == null)
            return;

        string? compatibilityError = GetActiveCompatibilityError(Array.Empty<ulong>());
        if (compatibilityError != null)
        {
            LogUtility.Warn($"Blocked AP campaign import: {compatibilityError}");
            NotificationUtility.ShowRawText(compatibilityError);
            return;
        }

        ReadSaveResult<SerializableRun> read = SaveManager.Instance
            .LoadAndCanonicalizeMultiplayerRunSave(PlatformUtil.GetLocalPlayerId(GetVanillaPlatform()));
        if (!read.Success || read.SaveData == null)
            return;

        ulong localNetId = PlatformUtil.GetLocalPlayerId(read.SaveData.PlatformType);
        RunState importedRun = RunState.FromSerializable(read.SaveData);
        Player? hostPlayer = importedRun.Players.FirstOrDefault(player => player.NetId == localNetId);
        SerializablePlayer? hostSave = read.SaveData.Players.FirstOrDefault(
            player => player.NetId == localNetId
        );
        if (hostPlayer == null || hostSave == null
            || !ApRunData.TryGetSharedState(importedRun, out ApRunSharedState shared)
            || !ApRunData.TryGetPlayerState(importedRun, localNetId, out ApPlayerRunState hostState)
            || hostState.Participation != ApParticipationKind.OwnApSlot
            || string.IsNullOrWhiteSpace(hostState.ApRoomSeed)
            || !hostState.ApTeamId.HasValue
            || !hostState.ApSlotId.HasValue)
        {
            LogUtility.Warn(
                "The existing multiplayer save was not imported because its embedded AP host identity could not be verified."
            );
            return;
        }

        string roomSeed = hostState.ApRoomSeed;
        int teamId = hostState.ApTeamId.Value;
        int slotId = hostState.ApSlotId.Value;
        string characterId = hostPlayer.getInternalName();
        List<CampaignRosterEntry> importedRoster = BuildRoster(
            importedRun,
            read.SaveData.PlatformType
        );
        CampaignMetadata? existing = ListCampaigns()
            .Where(entry => entry.Metadata != null)
            .Select(entry => entry.Metadata!)
            .FirstOrDefault(metadata =>
                shared.RunId != Guid.Empty
                    ? metadata.RunId == shared.RunId
                    : string.Equals(metadata.ApRoomSeed, roomSeed, StringComparison.Ordinal)
                        && metadata.ApTeamId == teamId
                        && metadata.ApSlotId == slotId
                        && HasSameRoster(metadata.Roster, importedRoster));
        if (existing != null)
        {
            if (existing.Status == CampaignStatus.Active)
                _selectedCampaignId = existing.CampaignId;
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        string campaignId = shared.RunId == Guid.Empty
            ? Guid.NewGuid().ToString("N")
            : shared.RunId.ToString("N");
        var metadata = new CampaignMetadata
        {
            CampaignId = campaignId,
            RunId = shared.RunId,
            Status = CampaignStatus.Active,
            ApRoomSeed = roomSeed,
            ApTeamId = teamId,
            ApSlotId = slotId,
            ApSlotName = IsCurrentApIdentity(roomSeed, teamId, slotId)
                ? ArchipelagoClient.PlayerName ?? $"AP Slot {slotId}"
                : $"AP Slot {slotId}",
            HostCharacterId = characterId,
            HostCharacterOffset = TryGetAPCharacterNumber(characterId),
            HostNetId = hostPlayer.NetId,
            Roster = importedRoster,
            CreatedAtUtc = now,
            LastSavedAtUtc = now,
            Act = read.SaveData.CurrentActIndex + 1,
            CompletedFloorCount = read.SaveData.MapPointHistory?.Sum(act => act.Count) ?? 0,
        };

        metadata.ApCheckpoint = StoreSnapshot(metadata, activeSave, now,
            metadata.Act, metadata.CompletedFloorCount);
        WriteMetadata(metadata);
        LogUtility.Info($"Imported existing multiplayer host save as AP campaign {campaignId}");
    }

    internal static async Task SaveHostSnapshot(
        RunSaveManager saves, SerializableRun snapshot, bool isApCheckpoint)
    {
        CampaignMetadata? captured = null;
        try
        {
            captured = CaptureSaveMetadata(snapshot);
        }
        catch (Exception ex)
        {
            LogCampaignSaveFailure(ex);
        }

        // Event saves can overlap travel saves. Keep the native write and its campaign copy
        // together so a later floor cannot be mistaken for an earlier AP checkpoint.
        await SaveLock.WaitAsync();
        try
        {
            await saves.SaveRun(snapshot, isMultiplayer: true);
            if (captured != null)
            {
                try { SyncSavedSnapshot(captured, isApCheckpoint); }
                catch (Exception ex) { LogCampaignSaveFailure(ex); }
            }
        }
        finally
        {
            SaveLock.Release();
        }
    }

    private static void LogCampaignSaveFailure(Exception ex)
    {
        LogUtility.Error($"Failed to update AP multiplayer campaign saves: {ex}");
        Callable.From(() => NotificationUtility.ShowRawText(
            "The AP campaign copy could not be updated. Check the log; the native save is kept separately."
        )).CallDeferred();
    }

    internal static void MarkCurrentCampaignCompleted()
    {
        if (string.IsNullOrWhiteSpace(_selectedCampaignId))
            return;

        try
        {
            CampaignMetadata metadata = ReadMetadata(_selectedCampaignId);
            metadata.Status = CampaignStatus.Completed;
            metadata.LastSavedAtUtc = DateTimeOffset.UtcNow;
            WriteMetadata(metadata);
            LogUtility.Info($"Completed AP multiplayer campaign {metadata.CampaignId}");
            _selectedCampaignId = null;
        }
        catch (Exception ex)
        {
            LogUtility.Error($"Failed to mark the AP multiplayer campaign completed: {ex}");
        }
    }

    internal static bool ValidateSelectedCampaignRoster(
        IReadOnlyCollection<ulong> connectedPlayerIds,
        out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(_selectedCampaignId))
            return true;

        CampaignMetadata metadata;
        try
        {
            metadata = ReadMetadata(_selectedCampaignId);
        }
        catch (Exception ex)
        {
            reason = $"The selected campaign metadata could not be read: {ex.GetBaseException().Message}";
            return false;
        }

        HashSet<ulong> originalIds = metadata.Roster.Select(player => player.NetId).ToHashSet();
        ulong[] replacements = connectedPlayerIds.Where(id => !originalIds.Contains(id)).ToArray();
        if (replacements.Length == 0)
            return true;

        reason = "This campaign only accepts its original STS multiplayer players. "
            + $"Unrecognized player IDs: {string.Join(", ", replacements)}";
        return false;
    }

    private static CampaignMetadata CaptureSaveMetadata(SerializableRun snapshot)
    {
        if (RunManager.Instance.NetService.Type != NetGameType.Host
            || RunManager.Instance.DebugOnlyGetState() is not RunState runState
            || !ApRunData.TryGetSharedState(runState, out ApRunSharedState shared)
            || shared.RunId == Guid.Empty
            || !TryGetCurrentIdentity(out string roomSeed, out int teamId, out int slotId))
        {
            throw new InvalidOperationException("The authoritative AP host run identity is unavailable.");
        }

        ulong hostNetId = RunManager.Instance.NetService.NetId;
        Player host = runState.Players.FirstOrDefault(player => player.NetId == hostNetId)
            ?? throw new InvalidOperationException("The host player is not present in the run snapshot.");
        string characterId = host.getInternalName();

        CampaignMetadata? selected = null;
        if (!string.IsNullOrWhiteSpace(_selectedCampaignId))
        {
            // Do not replace unreadable metadata with a new record and lose its other save slot.
            selected = ReadMetadata(_selectedCampaignId);
        }

        string campaignId = selected != null
            && selected.Status == CampaignStatus.Active
            && IsCurrentApIdentity(selected)
            && selected.RunId == shared.RunId
                ? selected.CampaignId
                : shared.RunId.ToString("N");
        return new CampaignMetadata
        {
            CampaignId = campaignId,
            RunId = shared.RunId,
            ApRoomSeed = roomSeed,
            ApTeamId = teamId,
            ApSlotId = slotId,
            ApSlotName = ArchipelagoClient.PlayerName ?? string.Empty,
            HostCharacterId = characterId,
            HostCharacterOffset = GameUtility.CurrentConfig?.CharOffset ?? TryGetAPCharacterNumber(characterId),
            HostNetId = hostNetId,
            Roster = BuildRoster(runState, RunManager.Instance.NetService.Platform),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            LastSavedAtUtc = DateTimeOffset.UtcNow,
            Act = snapshot.CurrentActIndex + 1,
            CompletedFloorCount = snapshot.MapPointHistory?.Sum(act => act.Count) ?? 0,
        };
    }

    private static void SyncSavedSnapshot(CampaignMetadata metadata, bool isApCheckpoint)
    {
        string campaignId = metadata.CampaignId;
        string folder = GetCampaignFolder(metadata);
        CampaignMetadata? previous = Store.Exists($"{folder}/{MetadataFileName}")
            ? ReadMetadataAt(folder, campaignId) : null;
        if (previous != null)
        {
            if (previous.RunId != metadata.RunId
                || previous.ApRoomSeed != metadata.ApRoomSeed
                || previous.ApTeamId != metadata.ApTeamId || previous.ApSlotId != metadata.ApSlotId)
                throw new InvalidDataException("The saved campaign identity changed during the native save.");
            // An asynchronous save completing after run cleanup must not reactivate history.
            if (previous.Status != CampaignStatus.Active)
                return;
            metadata.CreatedAtUtc = previous.CreatedAtUtc;
            metadata.ApCheckpoint = previous.ApCheckpoint;
        }
        CampaignSnapshot? previousRecovery = previous?.FloorRecovery;
        CampaignSnapshot? previousCheckpoint = previous?.ApCheckpoint;

        string activeSave = ReadActiveSave()
            ?? throw new FileNotFoundException("The game's multiplayer save is missing after saving.");
        CampaignSnapshot snapshot = StoreSnapshot(metadata, activeSave, metadata.LastSavedAtUtc,
            metadata.Act, metadata.CompletedFloorCount);
        metadata.FloorRecovery = snapshot;
        if (isApCheckpoint)
            metadata.ApCheckpoint = snapshot;
        WriteMetadata(metadata);
        DeleteSupersededSnapshot(metadata, previousRecovery);
        DeleteSupersededSnapshot(metadata, previousCheckpoint);
        // This runs on every floor save. Match identities from metadata first, then verify
        // only the matching campaigns' save files instead of checksumming every campaign.
        foreach (CampaignMetadata conflict in ListCampaigns(verifyPayloads: false)
            .Where(entry => entry.IsUsable && entry.Metadata != null)
            .Select(entry => entry.Metadata!)
            .Where(other => other.Status == CampaignStatus.Active
                && other.CampaignId != campaignId
                && other.ApRoomSeed == metadata.ApRoomSeed
                && other.ApTeamId == metadata.ApTeamId && other.ApSlotId == metadata.ApSlotId
                && HasSameRoster(other.Roster, metadata.Roster)
                && ValidateStoredCampaign(other, requirePayload: true) == null))
        {
            conflict.Status = CampaignStatus.Archived;
            WriteMetadata(conflict);
        }
        _selectedCampaignId = campaignId;
        IsStartingNewCampaign = false;
        LogUtility.Info(
            $"Updated AP multiplayer campaign {campaignId}: character={metadata.HostCharacterId}, "
                + $"act={metadata.Act}, floors={metadata.CompletedFloorCount}, roster={metadata.Roster.Count}, "
                + $"floorRecovery=updated, apCheckpoint={(isApCheckpoint ? "updated" : "preserved")}"
        );
    }

    private static bool HasSameRoster(
        IReadOnlyCollection<CampaignRosterEntry> savedRoster,
        IReadOnlyCollection<(ulong NetId, string CharacterId)> candidateRoster)
    {
        if (savedRoster.Count != candidateRoster.Count)
            return false;

        Dictionary<ulong, string> candidateByNetId = candidateRoster
            .ToDictionary(player => player.NetId, player => player.CharacterId);
        return savedRoster.All(saved =>
            candidateByNetId.TryGetValue(saved.NetId, out string? characterId)
            && string.Equals(
                saved.CharacterId,
                characterId,
                StringComparison.OrdinalIgnoreCase
            )
        );
    }

    private static bool HasSameRoster(
        IReadOnlyCollection<CampaignRosterEntry> first,
        IReadOnlyCollection<CampaignRosterEntry> second) =>
        HasSameRoster(
            first,
            second.Select(player => (player.NetId, player.CharacterId)).ToArray()
        );

    /// <summary>The run's players, named through <paramref name="platform"/>'s player names.</summary>
    private static List<CampaignRosterEntry> BuildRoster(
        RunState runState,
        PlatformType platform)
    {
        var roster = new List<CampaignRosterEntry>();
        foreach (Player player in runState.Players)
        {
            ApRunData.TryGetPlayerState(runState, player.NetId, out ApPlayerRunState state);
            roster.Add(new CampaignRosterEntry
            {
                NetId = player.NetId,
                DisplayName = ResolvePlayerName(platform, player.NetId),
                CharacterId = player.getInternalName(),
                Participation = state?.Participation ?? ApParticipationKind.VanillaGuest,
                ApRoomSeed = state?.ApRoomSeed,
                ApTeamId = state?.ApTeamId,
                ApSlotId = state?.ApSlotId,
            });
        }
        return roster;
    }

    private static string ResolvePlayerName(PlatformType platform, ulong netId)
    {
        try
        {
            string name = PlatformUtil.GetPlayerName(platform, netId);
            return string.IsNullOrWhiteSpace(name) ? netId.ToString() : name;
        }
        catch
        {
            return netId.ToString();
        }
    }

    private static long? TryGetAPCharacterNumber(string characterId)
    {
        if (ArchipelagoClient.Settings?.TryGetCharacterConfig(characterId, out CharacterConfig? config) == true)
            return config.CharOffset;
        return null;
    }

    private static string? ValidateStoredCampaign(CampaignMetadata metadata, bool requirePayload)
    {
        if (metadata.SchemaVersion != MetadataSchemaVersion)
            return $"Unsupported campaign metadata schema {metadata.SchemaVersion}.";
        if (!Guid.TryParseExact(metadata.CampaignId, "N", out _))
            return "Campaign ID is invalid.";
        if (string.IsNullOrWhiteSpace(metadata.ApRoomSeed)
            || string.IsNullOrWhiteSpace(metadata.HostCharacterId)
            || metadata.Roster is not { Count: > 0 })
            return "Campaign identity metadata is incomplete.";
        if (requirePayload
            && GetSnapshotError(metadata, SaveKind.FloorRecovery) is string recoveryError
            && GetSnapshotError(metadata, SaveKind.ApCheckpoint) is string checkpointError)
        {
            return $"Floor recovery: {recoveryError} AP checkpoint: {checkpointError}";
        }
        return null;
    }

    private static IApFileStore Store => ApLocalStorage.Store;

    private static CampaignMetadata ReadMetadata(string campaignId) =>
        ReadMetadataAt(GetCampaignFolder(campaignId), campaignId);

    /// <param name="campaignId">The campaign expected there, or null to accept the one the folder holds.</param>
    private static CampaignMetadata ReadMetadataAt(string folder, string? campaignId)
    {
        if (campaignId != null)
            ValidateCampaignId(campaignId);
        string json = Store.ReadText($"{folder}/{MetadataFileName}")
            ?? throw new FileNotFoundException("Campaign metadata is missing.");
        CampaignMetadata metadata = JsonSerializer.Deserialize<CampaignMetadata>(json, JsonOptions)
            ?? throw new InvalidDataException("Campaign metadata was empty.");
        ValidateCampaignId(metadata.CampaignId);
        if ((campaignId != null && !string.Equals(metadata.CampaignId, campaignId, StringComparison.Ordinal))
            || !folder.EndsWith("/" + ApStorageLayout.CampaignFolderName(metadata.CampaignId), StringComparison.Ordinal))
            throw new InvalidDataException("Campaign folder and metadata IDs do not match.");
        if (metadata.SchemaVersion != MetadataSchemaVersion)
            throw new InvalidDataException($"Unsupported campaign metadata schema {metadata.SchemaVersion}.");
        return metadata;
    }

    private static void WriteMetadata(CampaignMetadata metadata)
    {
        ValidateCampaignId(metadata.CampaignId);
        Store.WriteText($"{GetCampaignFolder(metadata)}/{MetadataFileName}",
            JsonSerializer.Serialize(metadata, JsonOptions));
    }

    private static bool TryGetCurrentIdentity(out string roomSeed, out int teamId, out int slotId)
    {
        roomSeed = MultiplayerSupport.PreparedApRoomSeed ?? string.Empty;
        teamId = MultiplayerSupport.PreparedApTeamId ?? -1;
        slotId = MultiplayerSupport.PreparedApSlotId ?? -1;
        return !string.IsNullOrWhiteSpace(roomSeed) && teamId >= 0 && slotId >= 0;
    }

    /// <summary>Every campaign folder that holds metadata, across the slot folders.</summary>
    private static IEnumerable<string> EnumerateCampaignFolders() =>
        ApStorageLayout.ListSlotFolders(Store)
            .SelectMany(slot => Store.List(ApStorageLayout.CampaignsFolder(slot)))
            .Where(name => name.EndsWith("/" + MetadataFileName, StringComparison.Ordinal))
            .Select(name => name[..^(MetadataFileName.Length + 1)])
            .ToArray();

    /// <summary>An existing campaign's folder, found by ID in whichever slot holds it.</summary>
    private static string GetCampaignFolder(string campaignId)
    {
        ValidateCampaignId(campaignId);
        return ApStorageLayout.ListSlotFolders(Store)
            .Select(slot => ApStorageLayout.CampaignFolder(slot, campaignId))
            .FirstOrDefault(folder => Store.Exists($"{folder}/{MetadataFileName}"))
            ?? throw new DirectoryNotFoundException($"AP campaign {campaignId} was not found.");
    }

    /// <summary>The campaign's folder inside the AP slot its metadata names.</summary>
    private static string GetCampaignFolder(CampaignMetadata metadata)
    {
        ValidateCampaignId(metadata.CampaignId);
        return ApStorageLayout.CampaignFolder(ApStorageLayout.SlotFolder(
            metadata.ApRoomSeed, metadata.ApTeamId, metadata.ApSlotId), metadata.CampaignId);
    }

    internal static CampaignSnapshot? GetSnapshot(CampaignMetadata metadata, SaveKind kind) =>
        kind == SaveKind.FloorRecovery ? metadata.FloorRecovery : metadata.ApCheckpoint;

    internal static string? GetSnapshotError(CampaignMetadata metadata, SaveKind kind)
    {
        CampaignSnapshot? snapshot = GetSnapshot(metadata, kind);
        if (snapshot == null)
            return "No save has been recorded yet.";
        try
        {
            return CampaignSaveFiles.Verify(Store, GetCampaignFolder(metadata),
                snapshot.FileName, snapshot.Sha256);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return ex.Message;
        }
    }

    /// <summary>A save's run JSON, for showing what it holds; null when it is missing or does not verify.</summary>
    internal static string? TryReadSnapshotJson(CampaignMetadata metadata, SaveKind kind)
    {
        CampaignSnapshot? snapshot = GetSnapshot(metadata, kind);
        if (snapshot == null || GetSnapshotError(metadata, kind) != null)
            return null;
        try
        {
            return ReadSnapshotText(metadata, snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static string ReadSnapshotText(CampaignMetadata metadata, CampaignSnapshot snapshot) =>
        Encoding.UTF8.GetString(CampaignSaveFiles.ReadVerified(Store, GetCampaignFolder(metadata),
            snapshot.FileName, snapshot.Sha256));

    private static CampaignSnapshot StoreSnapshot(
        CampaignMetadata metadata, string saveJson, DateTimeOffset savedAt, int act, int floors)
    {
        var stored = CampaignSaveFiles.StoreBytes(Store, GetCampaignFolder(metadata), Encoding.UTF8.GetBytes(saveJson));
        return new CampaignSnapshot
        {
            FileName = stored.FileName,
            Sha256 = stored.Hash,
            SavedAtUtc = savedAt,
            Act = act,
            CompletedFloorCount = floors,
        };
    }

    private static void DeleteSupersededSnapshot(CampaignMetadata metadata, CampaignSnapshot? old)
    {
        if (old == null || old.FileName == metadata.FloorRecovery?.FileName
            || old.FileName == metadata.ApCheckpoint?.FileName)
            return;
        try
        {
            Store.Delete(CampaignSaveFiles.GetName(GetCampaignFolder(metadata), old.FileName, old.Sha256));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LogUtility.Warn($"Could not remove superseded campaign save: {ex.Message}");
        }
    }

    private static void ValidateCampaignId(string campaignId)
    {
        if (!Guid.TryParseExact(campaignId, "N", out _))
            throw new ArgumentException("Campaign ID must be a 32-digit GUID.", nameof(campaignId));
    }

    /// <summary>The game's current multiplayer save, as its save store names it.</summary>
    private static string ActiveSaveName =>
        GameApiCompat.GetRunSavePath(SaveManager.Instance.CurrentProfileId, ActiveSaveFileName);

    private static ISaveStore GameSaveStore => SaveManager.Instance._saveStore
        ?? throw new InvalidOperationException("The game's save store is unavailable.");

    /// <summary>The game's current multiplayer save, or null when there is none.</summary>
    private static string? ReadActiveSave()
    {
        string name = ActiveSaveName;
        return GameSaveStore.FileExists(name) ? GameSaveStore.ReadFile(name) : null;
    }

    private static void WriteActiveSave(string saveJson) => GameSaveStore.WriteFile(ActiveSaveName, saveJson);

    private static PlatformType GetVanillaPlatform() =>
        SteamInitializer.Initialized && !CommandLineHelper.HasArg("fastmp")
            ? (PlatformType)1
            : (PlatformType)0;

    private static void DeleteCanonicalSaveIfPresent()
    {
        if (SaveManager.Instance.HasMultiplayerRunSave)
        {
            SaveManager.Instance.DeleteCurrentMultiplayerRun();
            return;
        }

        if (GameSaveStore.FileExists(ActiveSaveName))
            GameSaveStore.DeleteFile(ActiveSaveName);
    }

}
