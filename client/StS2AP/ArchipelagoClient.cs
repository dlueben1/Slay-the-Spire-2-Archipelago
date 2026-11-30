using MegaCrit.Sts2.Core.Localization;
using Archipelago.MultiClient.Net;
using Archipelago.MultiClient.Net.BounceFeatures.DeathLink;
using Archipelago.MultiClient.Net.Enums;
using Archipelago.MultiClient.Net.Helpers;
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.Models;
using Archipelago.MultiClient.Net.Packets;
using Godot;
using MegaCrit.Sts2.Core.Models;
using Newtonsoft.Json.Linq;
using System.Text.Json;
using StS2AP.Bingo;
using StS2AP.Data;
using StS2AP.Persistence;
using StS2AP.Patches;
using StS2AP.UI;
using StS2AP.Utils;
using STS2RitsuLib;
using STS2RitsuLib.Data;

namespace StS2AP
{
    /// <summary>
    /// Represents the connection lifecycle of the Archipelago client.
    /// </summary>
    public enum ConnectionState
    {
        Disconnected,
        Connecting,
        Connected,
        Reconnecting,
    }

    /// <summary>
    /// Handles the state of our Archipelago Multiworld, including connection details and gameplay data
    /// </summary>
    public static class ArchipelagoClient
    {
        /// <summary>
        /// Compatibility marker emitted by APWorld releases. The marker is diagnostic rather
        /// than a symmetric protocol version: a newer APWorld may still support an older client.
        /// </summary>
        public const int SupportedCompatFlag = 3;

        private const string ModManifestResourceName = "StS2AP.Archipelago.json";
        private const string ApWorldManifestResourceName = "StS2AP.Spire2Archipelago.json";
        private static readonly Lazy<System.Version> ModManifestVersion =
            new(ReadModManifestVersion);
        private static readonly Lazy<System.Version> BundledApWorldManifestVersion =
            new(ReadBundledApWorldManifestVersion);

        /// <summary>
        /// The version of the Archipelago Mod (semantic version: major.minor.patch)
        /// </summary>
        public static string Version
        {
            get
            {
                System.Version version = GetClientSemanticVersion();
                return $"v{version.Major}.{version.Minor}.{version.Build}";
            }
        }

        #region Connection Info

        public static string ServerAddress { get; set; } = string.Empty;
        public static string ServerPassword { get; set; } = string.Empty;
        public static string PlayerName { get; set; } = string.Empty;
        public static string Seed { get; set; } = string.Empty;

        /// <summary>
        /// The name of the Game
        /// </summary>
        public const string Game = "Slay the Spire II";

        /// <summary>
        /// Minimum Archipelago Version that's supported by the mod.
        /// </summary>
        public const string APVersion = "0.6.7";

        /// <summary>
        /// The current connection state of the client.
        /// </summary>
        public static ConnectionState State { get; private set; } = ConnectionState.Disconnected;

        /// <summary>
        /// Convenience property: `true` when fully connected to the Archipelago server.
        /// </summary>
        public static bool IsConnected =>
            State == ConnectionState.Connected && Session?.Socket?.Connected == true;

        #endregion

        #region Session Information

        /// <summary>
        /// The local settings for the client, as configured by the player.
        ///
        /// This contains overrides for the server-provided settings, which are stored in <seealso cref="Settings"/>,
        /// and allows the player to customize their experience without affecting the server's authoritative configuration,
        /// changing non-YAML settings such as notification frequency, etc.
        /// </summary>
        public static ModDataStoreCache<ClientSettings> LocalSettings { get; set; } =
            RitsuLibFramework
                .GetDataStore(ModEntry.ModId)
                .CreateCache<ClientSettings>("apsettings");

        /// <summary>
        /// The Archipelago Slot's settings, returned from the Server and initially configured from the player's YAML.
        ///
        /// Unless overridden using local settings, this is the default source of truth for the session's settings.
        ///
        /// It should not be written to after initialization, as it represents the server's authoritative configuration for this slot,
        /// which we can't change.
        /// </summary>
        public static ArchipelagoSettings? Settings { get; private set; }

        // Retain YAML defaults even when multiplayer installs an effective settings snapshot.
        public static AncientRewardSettings AncientSlotDefaults { get; private set; } =
            new(AncientRelicLocation.StartOfAct, AncientRelicPoolMode.Balanced);

        /// <summary>Restores the fixed host's frozen settings on its own process.</summary>
        internal static void UseMultiplayerHostSettings(ArchipelagoSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);

            // RitsuLib's JSON round-trip does not preserve the comparer from the initialized
            // ConcurrentDictionary. Native character IDs are upper-case while AP slot-data keys
            // use title case, so normalize the map again whenever frozen settings are installed.
            // Missing character mods are not an error here: Defect stands in for them.
            settings.Characters = new System.Collections.Concurrent.ConcurrentDictionary<
                string,
                CharacterConfig
            >(
                settings.Characters,
                StringComparer.InvariantCultureIgnoreCase
            );

            Settings = settings;
        }

        internal static void RebuildUnlockedCharactersFromSettings()
        {
            Progress.UnlockedCharacters.Clear();
            SetupUnlockedCharacters();
        }

        /// <summary>
        /// The characters unlocked for this slot: those from slot data and received Unlock items,
        /// plus the stand-in for missing character mods. The stand-in is derived here instead of
        /// stored in <see cref="Progress"/>, because Progress is replaced when a run starts and
        /// only Unlock items are replayed into the new one.
        /// </summary>
        internal static IReadOnlyList<CharacterModel> UnlockedCharactersWithFallback
        {
            get
            {
                List<CharacterModel> unlocked = Progress.UnlockedCharacters;
                if (Settings is not { } settings || !MissingCharacterFallback.GetPlan(settings).IsActive)
                    return unlocked;

                CharacterModel fallback = MissingCharacterFallback.FallbackCharacter;
                return unlocked.Any(character => character.Id == fallback.Id) ? unlocked : [.. unlocked, fallback];
            }
        }

        /// <summary>
        /// Validates a character against the current slot rather than the reused native
        /// character-select button state.
        /// </summary>
        internal static bool CanSelectCharacter(CharacterModel character, out string reason)
        {
            if (Settings?.Characters == null)
            {
                reason = "The Archipelago slot has not finished preparing its characters.";
                return false;
            }

            if (!Settings.TryGetCharacterConfig(character.Id.Entry, out _))
            {
                reason = $"Character {character.Id.Entry} is not configured for this AP slot.";
                return false;
            }

            if (!UnlockedCharactersWithFallback.Any(unlocked => unlocked.Id == character.Id))
            {
                reason = $"Character {character.Id.Entry} is not unlocked for this AP slot.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        public static ArchipelagoSession? Session { get; set; }

        /// <summary>
        /// Progress of the player through their Archipelago game.
        /// Some of this data resets every run.
        /// </summary>
        public static ArchipelagoProgress Progress { get; set; } = new();

        /// <summary>
        /// Represents how caught up we are with Archipelago's sent items
        /// </summary>
        private static int Index;

        public static Dictionary<string, object> SlotData { get; set; } = new();

        /// <summary>
        /// Archipelago Item Locations that we've already found so far, collected by their Location ID
        /// </summary>
        // The SDK may publish its initial checked locations before login preparation runs.
        public static HashSet<long> CheckedLocations { get; set; } = new();

        /// <summary>
        /// Location IDs belonging to the authenticated AP slot. Unlike scouting data, this
        /// remains available while a live run waits for an automatic reconnect.
        /// </summary>
        internal static IReadOnlySet<long> SlotLocationIds { get; private set; } = new HashSet<long>();

        internal static bool HasAuthenticatedSlot => PendingCheckUtility.HasAuthenticatedSlot;

        #endregion

        /// <summary>
        /// Spinlock for processing incoming items to ensure that we don't have multiple threads trying to process items at the same time
        /// </summary>
        private static readonly object _itemLock = new();

        // RitsuLib polls top-bar counts every frame. Cache the derived reward count and only
        // re-enumerate item history when one of its inexpensive inputs changes.
        private static ArchipelagoProgress? _rewardCountProgress;
        private static long? _rewardCountCharacterOffset;
        private static long _rewardCountItemRevision = -1;
        private static int _rewardCountGoldRemaining = int.MinValue;
        private static int _rewardCountRelicChoiceAssignments = -1;
        private static int _rewardCountRelicsAvailableAnytime = -1;
        private static int _rewardCountDeferredMultiplayerItems = -1;
        private static int _cachedAvailableRewardCount;

        /// <summary>
        /// Safely reads whether a character has enough of the requested progressive campfire item
        /// for the supplied one-based Act. Incoming AP items may be processed off the Godot main
        /// thread, so top-bar UI reads share the item-processing lock.
        /// TODO: @Platando: if/once there's clear separation between consumption and producing:
        /// this lock will stay here but most likely can be removed later
        /// </summary>
        internal static bool HasProgressiveCampfireAccess(long characterOffset, int act, bool smith)
        {
            lock (_itemLock)
            {
                var source = smith ? Progress.ProgressiveSmiths : Progress.ProgressiveRests;
                return source.TryGetValue(characterOffset, out var maxAct) && maxAct >= act;
            }
        }

        /// <summary>
        /// Returns the number shown on the RitsuLib Archipelago Rewards button. RitsuLib polls
        /// this from the Godot main thread while incoming items may be processed in the background.
        /// @Platando same with this stuff as above, lock can probably be removed in the future
        /// </summary>
        internal static int GetAvailableRewardCount()
        {
            // TODO: doesn't this depend on what type of guest you are:
            if (MultiplayerSupport.IsLocalGuest)
                return 0;

            lock (_itemLock)
            {
                long? characterOffset = GameUtility.CurrentConfig?.CharOffset;
                long itemRevision = Progress.Items.Revision;
                int goldRemaining = Progress.GoldRemaining;
                int relicChoiceAssignments = Progress.RelicChoiceAssignments.Count;
                int relicsAvailableAnytime = Progress.RelicRewardsAvailableAnytimeForRun;
                int deferredMultiplayerItems =
                    MultiplayerSupport.PendingUnsupportedItems.Count(item =>
                        ArchipelagoIdCodec.IsUniversalItemId(item.Item.ItemId)
                        || item.Item.GetAPCharacterNumber() == characterOffset
                    );

                if (ReferenceEquals(_rewardCountProgress, Progress) &&
                    _rewardCountCharacterOffset == characterOffset &&
                    _rewardCountItemRevision == itemRevision &&
                    _rewardCountGoldRemaining == goldRemaining &&
                    _rewardCountRelicChoiceAssignments == relicChoiceAssignments &&
                    _rewardCountRelicsAvailableAnytime == relicsAvailableAnytime &&
                    _rewardCountDeferredMultiplayerItems == deferredMultiplayerItems)
                {
                    return _cachedAvailableRewardCount;
                }

                int count = Progress.UnusedItemCount;
                if (goldRemaining > 0)
                    count++;
                count += deferredMultiplayerItems;

                _rewardCountProgress = Progress;
                _rewardCountCharacterOffset = characterOffset;
                _rewardCountItemRevision = itemRevision;
                _rewardCountGoldRemaining = goldRemaining;
                _rewardCountRelicChoiceAssignments = relicChoiceAssignments;
                _rewardCountRelicsAvailableAnytime = relicsAvailableAnytime;
                _rewardCountDeferredMultiplayerItems = deferredMultiplayerItems;
                _cachedAvailableRewardCount = count;
                return _cachedAvailableRewardCount;
            }
        }

        /// <summary>
        /// Fires when the connection state changes
        /// </summary>
        public static event Action<ConnectionState>? ConnectionStateChanged;

        /// <summary>
        /// Pre-scouted location data. Key is location ID, value is a tuple of (ItemName, PlayerName).
        /// Populated on connection to avoid async calls during gameplay.
        /// </summary>
        public static Dictionary<long, ScoutedItemInfo> ScoutedLocations { get; set; } = new();

        #region Death Link Information

        /// <summary>
        /// Handles Death Link functionality, which allows players to share deaths across the multiworld.
        /// </summary>
        public static DeathLinkService? DeathLinkController { get; set; }

        /// <summary>
        /// A cache of the last Death Link message received, which will be loaded into a clone of the Death Link Curse after it
        /// goes from "canonical" to "mutable" (i.e. instanced)
        /// </summary>
        public static string? LastDeathLinkMessage { get; set; }

        private static DateTime? _lastDeathLinkReceivedAt;
        // Locking because we're reading/writing across threads, and caching can happen
        private static readonly object _deathLinkLock = new();
        /// <summary>
        /// The UTC timestamp of the most recently received Death Link.
        ///
        /// Used to suppress re-triggering a Death Link when the player dies
        /// as a direct result of receiving one.
        ///
        /// Null if no Death Link has been received this session,
        /// or if we're in Curse mode (which doesn't warrant suppression).
        /// </summary>
        public static DateTime? LastDeathLinkReceivedAt { get {
            lock(_deathLinkLock)
            {
                return _lastDeathLinkReceivedAt;
            }
        } set {
            lock(_deathLinkLock)
            {
                _lastDeathLinkReceivedAt = value;
            }
        } }

        #endregion

        #region Networking

        private static readonly TimeSpan SocketOpenTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan DataPackageTimeout = TimeSpan.FromMinutes(3);
        private static readonly TimeSpan LoginTimeout = TimeSpan.FromSeconds(60);

        /// <summary>
        /// A game name no world uses, requested after the SDK's data package requests so its empty
        /// reply marks the end of the download. An empty list would ask for nothing on stock
        /// servers, but some hosts (seen on trackz.dev) answer it with every game in the room.
        /// </summary>
        private const string EndOfDownloadMarker = "StS2AP end of download";

        private static ReaderWriterLock ConnectionLock { get; } = new ReaderWriterLock();
        private static TaskCompletionSource<bool>? _pendingConnectionWarning;
        private static readonly object _connectionStateLock = new();
        private static bool _currentAttemptIsAutomaticReconnect;
        private static SessionCallbacks? _sessionCallbacks;
        // Cancelled by Disconnect, so Cancel ends a login that is still waiting on the server.
        private static CancellationTokenSource? _loginCancellation;

        /// <summary>
        /// Whether the room was generated in race mode, from the server's read-only
        /// "_read_race_mode" key. Null until that read succeeds; cheat-like debug commands
        /// treat an unknown room as a race.
        /// </summary>
        internal static bool? IsRaceMode { get; private set; }

        private static async Task ReadRaceModeAsync(ArchipelagoSession session)
        {
            try
            {
                int? raceMode = await session.DataStorage["_read_race_mode"].GetAsync<int?>();
                if (raceMode == null)
                {
                    LogUtility.Warn("The server did not report its race mode; AP debug commands stay disabled.");
                    return;
                }
                RunForSession(session, () => IsRaceMode = raceMode != 0);
            }
            catch (Exception ex)
            {
                LogUtility.Warn($"Could not read the room's race mode; AP debug commands stay disabled: {ex.Message}");
            }
        }

        /// <summary>Runs session callbacks on Godot's thread only while their owner is current.</summary>
        internal static void RunForSession(ArchipelagoSession session, Action action) =>
            Callable.From(() =>
            {
                if (ReferenceEquals(Session, session))
                    action();
            }).CallDeferred();

        private static void PublishConnectionState()
        {
            var session = Session;
            var state = State;
            Callable.From(() =>
            {
                if (ReferenceEquals(Session, session) && State == state)
                    ConnectionStateChanged?.Invoke(state);
            }).CallDeferred();
        }

        /// <summary>Only the home screen can discard a slot; live runs retain their AP identity.</summary>
        internal static bool CanLeaveSlot =>
            MenuUtility.MainMenu is { } menu
            && GodotObject.IsInstanceValid(menu) && menu.IsInsideTree() && menu.IsVisibleInTree()
            && !menu.SubmenuStack.SubmenusOpen
            && !MegaCrit.Sts2.Core.Runs.RunManager.Instance.IsInProgress
            && !GameUtility.IsInRun && !MultiplayerSupport.IsRealMultiplayerRun
            && !MultiplayerSupport.TryGetObservedStartLobby(out _);

        internal static bool HasSlotConnection =>
            State != ConnectionState.Disconnected || Settings != null || ApReconnectController.IsActive;

        /// <summary>Intentional home-screen departure, distinct from a recoverable socket loss.</summary>
        internal static bool TryLeaveSlot()
        {
            if (!CanLeaveSlot)
            {
                LogUtility.Warn("[AP Session] Refused slot switch outside the home screen");
                return false;
            }
            if (!PendingCheckUtility.PreserveForSlotSwitch())
                return false;

            LogUtility.Info($"[AP Session] Leaving slot {PlayerName}, seed {Seed}; saved runs are preserved");
            ApReconnectController.Stop();
            Disconnect(showMultiplayerNotice: false);
            ResetSlotState();
            ArchipelagoConnectionUI.CancelPendingAttempt();
            ArchipelagoRewardUI.RemoveUI();
            ArchipelagoCharTrackerUI.RemoveUI();
            ArchipelagoGoalTrackerUI.RemoveUI();
            ArchipelagoNotificationUI.RemoveUI();
            PublishConnectionState();
            return true;
        }

        private static void ResetSlotState()
        {
            // The item callback checks its session under this same lock. An old callback
            // cannot repopulate the queue after this reset, even if it was already in flight.
            lock (_itemLock)
            {
                Patches_ItemProcessor.ClearQueue();
                Index = 0;
                Progress = new ArchipelagoProgress();
            }
            Settings = null;
            IsRaceMode = null;
            SlotData = new();
            CheckedLocations = new();
            SlotLocationIds = new HashSet<long>();
            ScoutedLocations = new();
            Seed = string.Empty;
            PendingCheckUtility.ClearSlotBinding();
            DeathLinkController = null;
            LastDeathLinkMessage = null;
            LastDeathLinkReceivedAt = null;
            _rewardCountProgress = null;
            BuffUtility.ResetSlotState();
            NotificationUtility.ClearQueue();
            GameUtility.ResetSlotState();
            BingoState.ResetSlotState();
            MultiplayerSupport.ForgetApSession();
            LogUtility.Info("[AP Session] Cleared slot caches and receipt indexes");
        }

        /// <summary>
        /// Attempts to connect to an Archipelago room
        /// </summary>
        public static void Connect()
        {
            ApReconnectController.Stop();
            BeginConnect(isAutomaticReconnect: false);
        }

        internal static void ConnectForAutomaticRetry()
        {
            if (!ApReconnectController.IsActive)
                return;
            BeginConnect(isAutomaticReconnect: true);
        }

        private static void BeginConnect(bool isAutomaticReconnect)
        {
            lock (_connectionStateLock)
            {
                // Ignore if we're already connected or connecting
                if (State != ConnectionState.Disconnected)
                    return;
                State = isAutomaticReconnect
                    ? ConnectionState.Reconnecting
                    : ConnectionState.Connecting;
                _currentAttemptIsAutomaticReconnect = isAutomaticReconnect;
            }

            // A live run can continue earning checks during asynchronous reconnection.
            // Retain its location cache until login validates the replacement session.
            // Intentional slot departure already clears these caches in ResetSlotState.

            // Attempt to create the AP Session
            ArchipelagoSession connectionSession;
            try
            {
                connectionSession = ArchipelagoSessionFactory.CreateSession(ServerAddress);
            }
            catch (Exception e)
            {
                LogUtility.Error($"Failed to create Archipelago session: {e.Message}");
                Disconnect(showMultiplayerNotice: !isAutomaticReconnect);
                if (isAutomaticReconnect)
                    ApReconnectController.OnAttemptFailed();
                return;
            }

            var loginCancellation = new CancellationTokenSource();
            lock (_connectionStateLock)
            {
                if (State is not ConnectionState.Connecting and not ConnectionState.Reconnecting)
                {
                    LogUtility.Debug("Discarding an Archipelago session after connection was cancelled");
                    _ = Task.Run(() => connectionSession.Socket.DisconnectAsync());
                    return;
                }
                Session = connectionSession;
                _loginCancellation = loginCancellation;
            }

            DeathLinkController = connectionSession.CreateDeathLinkService();
            _sessionCallbacks = new SessionCallbacks(connectionSession, DeathLinkController);
            PublishConnectionState();
            string playerName = PlayerName;
            string password = ServerPassword;

            // Login is blocking in the SDK. Keep it off Godot's thread so the home-screen
            // Cancel action remains usable, but hold incoming receipts until preparation
            // has completed on the main thread (the same ordering as the original login).
            try
            {
                _ = Task.Run(() =>
                    {
                        if (!ReferenceEquals(Session, connectionSession))
                            return;
                        try
                        {
                            ConnectionLock.AcquireWriterLock(30000);
                            try
                            {
                                if (!ReferenceEquals(Session, connectionSession))
                                    return;
                                LoginResult loginResult;
                                try
                                {
                                    loginResult = ConnectAndLoginAfterDownload(
                                        connectionSession,
                                        playerName,
                                        password,
                                        loginCancellation.Token
                                    );
                                }
                                catch (Exception ex)
                                {
                                    loginResult = new LoginFailure(ex.ToString());
                                }

                                var prepared = new TaskCompletionSource(
                                    TaskCreationOptions.RunContinuationsAsynchronously);
                                Callable.From((Action)(async () =>
                                {
                                    try
                                    {
                                        await HandleConnectResult(connectionSession, loginResult);
                                    }
                                    catch (Exception ex)
                                    {
                                        LogUtility.Error($"Failed to prepare Archipelago connection: {ex}");
                                        if (ReferenceEquals(Session, connectionSession))
                                        {
                                            ApReconnectController.Stop();
                                            Disconnect();
                                        }
                                    }
                                    finally
                                    {
                                        prepared.TrySetResult();
                                    }
                                })).CallDeferred();
                                prepared.Task.GetAwaiter().GetResult();
                            }
                            finally
                            {
                                ConnectionLock.ReleaseWriterLock();
                            }
                        }
                        catch (Exception ex)
                        {
                            RunForSession(connectionSession, () => _ = HandleConnectResult(
                                connectionSession, new LoginFailure(ex.ToString())));
                        }
                    });
            }
            catch (Exception e)
            {
                Callable
                    .From(() =>
                        _ = HandleConnectResult(connectionSession, new LoginFailure(e.ToString()))
                    )
                    .CallDeferred();
            }
        }

        /// <summary>
        /// Replaces TryConnectAndLogin, whose 4 second login timer also covers the data package
        /// download because the server answers each client in order. That timer also gives up on
        /// a busy server that is slow to answer the login, so this waits for the answer itself.
        /// Blocks rather than awaits: the caller holds ConnectionLock, which belongs to its thread.
        /// Disconnect cancels <paramref name="cancellation"/>, which ends the wait at once so a
        /// cancelled attempt releases the lock before the player's next attempt needs it.
        /// </summary>
        private static LoginResult ConnectAndLoginAfterDownload(
            ArchipelagoSession session,
            string playerName,
            string password,
            CancellationToken cancellation
        )
        {
            const string CancelledMessage = "The connection attempt was cancelled.";
            var roomInfoReceived = new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var downloadEnded = new TaskCompletionSource<LoginFailure?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var loginAnswered = new TaskCompletionSource<LoginResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            // Games whose data package the SDK asked for, counted from the socket's send thread.
            int gamesRequested = 0;
            // Written only by OnPacket, which the SDK calls from one thread; also read when sending.
            int gamesReceived = 0;
            // Set once the end marker has been written. The SDK queues its requests before the
            // marker, so from then on gamesRequested is final.
            bool markerSent = false;

            void Fail(string message)
            {
                var failure = new LoginFailure(message);
                downloadEnded.TrySetResult(failure);
                loginAnswered.TrySetResult(failure);
            }
            void ShowProgress(string status) =>
                RunForSession(session, () => ArchipelagoConnectionUI.ShowConnectProgress(status));
            // Every game the SDK asked for has arrived, so the download is over even if the
            // marker's reply never comes. Called from both the receive and the send thread, as
            // the marker's send can be reported after the last reply has arrived.
            void EndDownloadIfAllReceived()
            {
                if (Volatile.Read(ref markerSent)
                    && Volatile.Read(ref gamesReceived) >= Volatile.Read(ref gamesRequested))
                    downloadEnded.TrySetResult(null);
            }
            void OnPacket(ArchipelagoPacketBase packet)
            {
                switch (packet)
                {
                    case RoomInfoPacket:
                        roomInfoReceived.TrySetResult();
                        // The SDK subscribed first and has queued its GetDataPackage requests by
                        // now, so the marker is written after them. MultiServer finishes each
                        // command before reading that client's next one, so the marker's empty
                        // reply follows the real ones. The protocol docs don't promise that order;
                        // a server that breaks it only makes us send the login before the download
                        // ends.
                        _ = session.Socket.SendPacketAsync(
                            new GetDataPackagePacket { Games = new[] { EndOfDownloadMarker } });
                        break;
                    case DataPackagePacket { DataPackage.Games.Count: 0 }:
                        downloadEnded.TrySetResult(null);
                        break;
                    case DataPackagePacket { DataPackage.Games: { } games }:
                        // A server that answers the marker with real games could send more after
                        // the download has ended; don't let them replace "Logging in...".
                        if (downloadEnded.Task.IsCompleted)
                            break;
                        Volatile.Write(ref gamesReceived, gamesReceived + games.Count);
                        EndDownloadIfAllReceived();
                        if (downloadEnded.Task.IsCompleted)
                            break;
                        // The SDK's sends are reported after they are written, so a reply can
                        // arrive first; never show more received than requested.
                        int requested = Math.Max(Volatile.Read(ref gamesRequested), gamesReceived);
                        ShowProgress($"Downloading game data ({gamesReceived} of {requested})...");
                        break;
                    case ConnectedPacket or ConnectionRefusedPacket:
                        loginAnswered.TrySetResult(LoginResult.FromPacket(packet));
                        break;
                }
            }
            void OnPacketsSent(ArchipelagoPacketBase[] packets)
            {
                foreach (var packet in packets)
                {
                    if (packet is not GetDataPackagePacket { Games: { } games })
                        continue;
                    // Our own end marker is not a game the SDK downloads.
                    Interlocked.Add(ref gamesRequested, games.Count(game => game != EndOfDownloadMarker));
                    if (games.Contains(EndOfDownloadMarker))
                        Volatile.Write(ref markerSent, true);
                }
                EndDownloadIfAllReceived();
            }
            void OnClosed(string reason) => Fail("The Archipelago connection closed during login.");
            // A failed read may report only this error, but a bad packet leaves the socket usable.
            void OnError(Exception error, string message)
            {
                if (!session.Socket.Connected)
                    Fail($"The Archipelago connection closed during login: {message}");
            }

            session.Socket.PacketReceived += OnPacket;
            session.Socket.PacketsSent += OnPacketsSent;
            session.Socket.SocketClosed += OnClosed;
            session.Socket.ErrorReceived += OnError;
            using var cancelRegistration = cancellation.Register(() => Fail(CancelledMessage));
            try
            {
                Task socketOpened = session.Socket.ConnectAsync();
                Task.WaitAny(socketOpened, Task.Delay(SocketOpenTimeout, cancellation));
                if (!socketOpened.IsCompleted || cancellation.IsCancellationRequested)
                {
                    CloseSocketOnceOpen(session, socketOpened);
                    return new LoginFailure(cancellation.IsCancellationRequested
                        ? CancelledMessage
                        : "Connection timed out.");
                }
                socketOpened.Wait(); // Rethrows a failed open.

                if (!downloadEnded.Task.Wait(DataPackageTimeout))
                {
                    // Without RoomInfo the SDK refuses to send the login, so don't wait for it.
                    if (!roomInfoReceived.Task.IsCompleted)
                        return new LoginFailure("The Archipelago server did not send its room information.");
                    LogUtility.Warn("No data package completion reply; attempting login anyway.");
                }
                else if (downloadEnded.Task.Result is { } problem)
                    return problem;

                ShowProgress("Logging in...");
                // LoginAsync's own result gives up after 4 seconds, so send the login with it but
                // wait for OnPacket instead. If the socket has just closed, the SDK's send never
                // completes and the call blocks forever. That only holds this pool thread, not
                // the caller or ConnectionLock.
                _ = Task.Run(() => session.LoginAsync(
                    Game,
                    playerName,
                    ItemsHandlingFlags.AllItems,
                    new Version(APVersion),
                    password: password,
                    requestSlotData: true
                )).ContinueWith(
                    login => Fail(login.Exception!.GetBaseException().Message),
                    TaskContinuationOptions.OnlyOnFaulted);
                return loginAnswered.Task.Wait(LoginTimeout)
                    ? loginAnswered.Task.Result
                    : new LoginFailure("The Archipelago server did not answer the login.");
            }
            catch (AggregateException e)
            {
                return new LoginFailure(e.GetBaseException().Message);
            }
            finally
            {
                session.Socket.PacketReceived -= OnPacket;
                session.Socket.PacketsSent -= OnPacketsSent;
                session.Socket.SocketClosed -= OnClosed;
                session.Socket.ErrorReceived -= OnError;
            }
        }

        /// <summary>
        /// Closes the socket of a login attempt that nothing is waiting for any more. A
        /// ClientWebSocket refuses to close while it is still opening, so Disconnect can't close
        /// it then; without this it would open later and stay connected to the slot.
        /// </summary>
        private static void CloseSocketOnceOpen(ArchipelagoSession session, Task socketOpened) =>
            socketOpened.ContinueWith(opened =>
            {
                _ = opened.Exception; // A failed open has nothing to close.
                if (opened.Status == TaskStatus.RanToCompletion)
                    CloseAbandonedSocket(session);
            }, TaskScheduler.Default);

        private static void CloseAbandonedSocket(ArchipelagoSession session)
        {
            if (!session.Socket.Connected)
                return;
            _ = session.Socket.DisconnectAsync().ContinueWith(
                closing => _ = closing.Exception,
                TaskContinuationOptions.OnlyOnFaulted);
        }

        /// <summary>
        /// Handle the outcome of a connection attempt
        /// </summary>
        private static async Task HandleConnectResult(
            ArchipelagoSession connectionSession,
            LoginResult result
        )
        {
            if (result.Successful && !connectionSession.Socket.Connected)
                result = new LoginFailure("The Archipelago connection closed during login.");
            bool wasAutomaticReconnect;
            lock (_connectionStateLock)
            {
                if (
                    State is not ConnectionState.Connecting and not ConnectionState.Reconnecting
                    || !ReferenceEquals(Session, connectionSession)
                )
                {
                    LogUtility.Debug("Ignoring a stale Archipelago login result");
                    // A cancelled attempt can still log in if its socket opened after Disconnect
                    // tried to close it. Don't leave that connection on the slot.
                    if (!ReferenceEquals(Session, connectionSession))
                        CloseAbandonedSocket(connectionSession);
                    return;
                }

                wasAutomaticReconnect = _currentAttemptIsAutomaticReconnect;

                if (result.Successful)
                {
                    State = ConnectionState.Connected;
                }
            }

            if (result.Successful)
            {
                var success = (LoginSuccessful)result;

                int apTeamId = connectionSession.ConnectionInfo.Team;
                int apSlotId = connectionSession.ConnectionInfo.Slot;
                if (!MultiplayerSupport.ValidateApSessionIdentity(
                        connectionSession.RoomState.Seed,
                        apTeamId,
                        apSlotId,
                        out string identityError))
                {
                    LogUtility.Error($"Refusing Archipelago reconnect: {identityError}");
                    ApReconnectController.Stop(identityError);
                    Disconnect();
                    NotificationUtility.ShowRawText(
                        "Archipelago connected to a different room or slot. Leave the current slot before switching worlds."
                    );
                    return;
                }

                // Validate ownership before replacing the active run's authenticated identity.
                SlotData = success.SlotData;
                Seed = connectionSession.RoomState.Seed;

                // Log all slot data
                LogUtility.Info("Dumping Slot Data:");
                foreach (var kvp in SlotData)
                    LogUtility.Info($"SLOT {kvp.Key}: {kvp.Value ?? "<null>"}");

                if (!TryReadApWorldCompatibility(
                        out System.Version apWorldVersion,
                        out int? apWorldCompatFlag,
                        out string compatibilityError
                    ))
                {
                    RejectIncompatibleConnection(compatibilityError, wasAutomaticReconnect);
                    return;
                }

                System.Version bundledApWorldVersion = BundledApWorldManifestVersion.Value;
                LogUtility.Info($"APWorld Version: v{apWorldVersion}");
                LogUtility.Info($"Bundled APWorld Version: v{bundledApWorldVersion}");
                LogUtility.Info($"Client Version: {Version}");
                LogUtility.Info(
                    $"APWorld CompatFlag: {apWorldCompatFlag?.ToString() ?? "unavailable"}; "
                        + $"client CompatFlag: {SupportedCompatFlag}"
                );

                ArchipelagoSettings preparedSettings;
                try
                {
                    preparedSettings = GetPlayerSettings(apWorldVersion);
                }
                catch (Exception ex)
                {
                    RejectIncompatibleConnection($"Invalid AP player settings: {ex.Message}", wasAutomaticReconnect);
                    return;
                }

                // A setting that needs a game feature this build lacks is left off. Such settings
                // change no checks, so the slot still plays; say so once, so the easier run is
                // not a surprise.
                IReadOnlyList<string> missingGameFeatures = GameFeatures.FindMissing(
                    ApSlotData.ReadRequiredGameFeatures(ApSlotData.Normalize(SlotData)),
                    GameFeatures.Supported
                );
                if (missingGameFeatures.Count > 0)
                {
                    string missingFeaturesNote = GameFeatures.DescribeMissing(missingGameFeatures);
                    LogUtility.Warn(missingFeaturesNote);
                    if (!wasAutomaticReconnect)
                        NotificationUtility.ShowRawText(missingFeaturesNote);
                }

                // These metadata fields cannot predict whether this client understands every
                // enabled item and location. Treat discrepancies as visible diagnostics and let
                // the concrete runtime behavior decide whether the combination actually works.
                bool apWorldMajorMinorDiffers =
                    apWorldVersion.Major != bundledApWorldVersion.Major
                    || apWorldVersion.Minor != bundledApWorldVersion.Minor;
                bool compatFlagDiffers = apWorldCompatFlag != SupportedCompatFlag;
                if (apWorldMajorMinorDiffers || compatFlagDiffers)
                {
                    LogUtility.Warn(
                        "Allowing an unverified APWorld/client combination: "
                            + $"clientVersion={Version}, "
                            + $"bundledApWorldVersion=v{bundledApWorldVersion}, "
                            + $"serverApWorldVersion=v{apWorldVersion}, "
                            + $"clientCompatFlag={SupportedCompatFlag}, "
                            + $"serverCompatFlag={apWorldCompatFlag?.ToString() ?? "unavailable"}."
                    );

                    if (!wasAutomaticReconnect)
                    {
                        var warningBody = new LocString("main_menu_ui", "APWORLD_MISMATCH.body");
                        warningBody.Add("server", $"v{apWorldVersion}");
                        warningBody.Add("bundled", $"v{bundledApWorldVersion}");
                        warningBody.Add("server_flag", apWorldCompatFlag?.ToString() ?? "unavailable");
                        warningBody.Add("client_flag", SupportedCompatFlag.ToString());
                        bool? continueConnecting = await ConfirmConnectionWarningAsync(
                            connectionSession,
                            new LocString("main_menu_ui", "APWORLD_MISMATCH.header"),
                            warningBody
                        );
                        if (continueConnecting == null)
                            return;
                        if (continueConnecting == false)
                        {
                            CancelConnectionAfterWarning(
                                "APWorld compatibility warning declined",
                                "Connection cancelled. Update the APWorld or client before trying again."
                            );
                            return;
                        }
                    }
                }

                // Missing character mods no longer block the slot: Defect stands in for them.
                MissingCharacterFallbackPlan fallbackPlan = MissingCharacterFallback.GetPlan(preparedSettings);
                if (fallbackPlan.IsActive && !wasAutomaticReconnect)
                {
                    var warningBody = new LocString(
                        "main_menu_ui",
                        fallbackPlan.BorrowedCharacter == null
                            ? "MISSING_CHARACTERS.body_own"
                            : "MISSING_CHARACTERS.body_borrowed"
                    );
                    warningBody.Add("missing", MissingCharacterFallback.DescribeMissingCharacters(preparedSettings));
                    warningBody.Add("borrowed", MissingCharacterFallback.DescribeBorrowedCharacter(preparedSettings));
                    bool? continueConnecting = await ConfirmConnectionWarningAsync(
                        connectionSession,
                        new LocString("main_menu_ui", "MISSING_CHARACTERS.header"),
                        warningBody
                    );
                    if (continueConnecting == null)
                        return;
                    if (continueConnecting == false)
                    {
                        CancelConnectionAfterWarning(
                            "Missing character mods warning declined",
                            "Connection cancelled. Enable the missing characters' mods or switch to the game branch that has them, or connect again and play Defect in their place."
                        );
                        return;
                    }
                }

                Settings = preparedSettings;
                OnConnected();
            }
            else
            {
                // Log the error
                var failure = (LoginFailure)result;
                string outText = $"Failed to connect to {ServerAddress} as {PlayerName}.";
                outText = failure.Errors.Aggregate(
                    outText,
                    (current, error) => current + $"\n    {error}"
                );
                LogUtility.Error(outText);

                // End the connection
                Disconnect(showMultiplayerNotice: !wasAutomaticReconnect);
                if (wasAutomaticReconnect)
                    ApReconnectController.OnAttemptFailed();
            }
        }

        /// <summary>
        /// Shows a connect-anyway warning while login waits. Returns null when the session ended
        /// or changed while the popup was open, in which case the caller must stop quietly.
        /// </summary>
        private static async Task<bool?> ConfirmConnectionWarningAsync(
            ArchipelagoSession connectionSession,
            LocString header,
            LocString body)
        {
            var confirmation = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            _pendingConnectionWarning = confirmation;
            var popup = new ConfirmPopup
            {
                Header = header,
                Body = body,
                ButtonPressed = accepted => confirmation.TrySetResult(accepted),
            };

            ArchipelagoConnectionUI.Hide();
            popup.Show();
            bool continueConnecting = await confirmation.Task;
            if (ReferenceEquals(_pendingConnectionWarning, confirmation))
                _pendingConnectionWarning = null;
            // A popup can outlive its socket or a deliberate session change.
            if (!ReferenceEquals(Session, connectionSession) || !IsConnected)
                return null;
            return continueConnecting;
        }

        private static void CancelConnectionAfterWarning(string reconnectStopReason, string status)
        {
            ApReconnectController.Stop(reconnectStopReason);
            Disconnect(showMultiplayerNotice: false);
            ArchipelagoConnectionUI.Show();
            ArchipelagoConnectionUI.SetConnectButtonEnabled(true);
            ArchipelagoConnectionUI.SetCloseButtonEnabled(CanLeaveSlot);
            ArchipelagoConnectionUI.SetStatus(status);
        }

        private static bool TryReadApWorldCompatibility(
            out System.Version apWorldVersion,
            out int? compatFlag,
            out string error
        )
        {
            apWorldVersion = new System.Version(0, 0, 0);
            compatFlag = null;
            error = string.Empty;

            if (!SlotData.TryGetValue("mod_compat_version", out object? versionValue)
                || !System.Version.TryParse(
                    Convert.ToString(versionValue)?.TrimStart('v', 'V'),
                    out System.Version? parsedVersion
                )
                || parsedVersion == null)
            {
                error = "The APWorld did not provide a valid semantic version.";
                return false;
            }
            apWorldVersion = parsedVersion;

            if (!SlotData.TryGetValue("CompatFlag", out object? compatValue))
            {
                LogUtility.Warn(
                    "APWorld omitted CompatFlag; treating the connection as unverified."
                );
                return true;
            }

            try
            {
                compatFlag = Convert.ToInt32(compatValue);
                if (compatFlag < 1)
                    throw new InvalidDataException("CompatFlag must be a positive integer.");
                return true;
            }
            catch (Exception ex)
            {
                LogUtility.Warn(
                    $"APWorld supplied an invalid CompatFlag ('{Convert.ToString(compatValue)}'): "
                        + $"{ex.Message} Treating the connection as unverified."
                );
                compatFlag = null;
                return true;
            }
        }

        private static System.Version GetClientSemanticVersion() => ModManifestVersion.Value;

        private static System.Version ReadModManifestVersion() => ReadEmbeddedSemanticVersion(
            ModManifestResourceName,
            "version",
            "mod manifest"
        );

        private static System.Version ReadBundledApWorldManifestVersion() =>
            ReadEmbeddedSemanticVersion(
                ApWorldManifestResourceName,
                "world_version",
                "bundled APWorld manifest"
            );

        private static System.Version ReadEmbeddedSemanticVersion(
            string resourceName,
            string propertyName,
            string manifestLabel
        )
        {
            using Stream stream = typeof(ArchipelagoClient).Assembly.GetManifestResourceStream(
                resourceName
            ) ?? throw new InvalidDataException(
                $"Embedded {manifestLabel} '{resourceName}' was not found."
            );
            using JsonDocument manifest = JsonDocument.Parse(stream);
            if (!manifest.RootElement.TryGetProperty(propertyName, out JsonElement versionElement))
            {
                throw new InvalidDataException(
                    $"Embedded {manifestLabel} has no {propertyName} field."
                );
            }

            string? versionText = versionElement.GetString();
            string semanticCore = versionText?.Split(
                ['-', '+'],
                2,
                StringSplitOptions.None
            )[0] ?? string.Empty;
            if (!System.Version.TryParse(semanticCore, out System.Version? version)
                || version.Build < 0)
            {
                throw new InvalidDataException(
                    $"Embedded {manifestLabel} version '{versionText}' is not semantic X.Y.Z."
                );
            }
            return version;
        }

        private static void RejectIncompatibleConnection(
            string reason,
            bool wasAutomaticReconnect = false
        )
        {
            LogUtility.Error($"Archipelago compatibility check failed: {reason}");
            ApReconnectController.Stop(reason);
            if (wasAutomaticReconnect)
            {
                Disconnect(showMultiplayerNotice: false);
                NotificationUtility.ShowRawText(
                    reason,
                    timeout: 8.0,
                    priority: NotificationUtility.NotificationPriority.High
                );
                return;
            }

            ArchipelagoConnectionUI.Show();
            Disconnect(showMultiplayerNotice: false);
            ArchipelagoConnectionUI.SetConnectButtonEnabled(true);
            ArchipelagoConnectionUI.SetCloseButtonEnabled(true);
            ArchipelagoConnectionUI.SetStatus(reason);
            NotificationUtility.ShowRawText(
                reason,
                timeout: 8.0,
                priority: NotificationUtility.NotificationPriority.High
            );
        }

        /// <summary>
        /// Initializes the character-select unlock state from authoritative slot data.
        /// This must happen before the initial received-item queue is allowed to run.
        /// </summary>
        private static void SetupUnlockedCharacters()
        {
            ArchipelagoSettings? settings = Settings;
            if (settings == null)
            {
                LogUtility.Error("Cannot set up unlocked characters without AP slot settings.");
                return;
            }

            var characters = settings.Characters;
            var ids = new HashSet<string>(
                Progress.UnlockedCharacters.Select(c => c.Id.Entry),
                StringComparer.InvariantCultureIgnoreCase
            );

            // Initial item callbacks are blocked by ConnectionLock until OnConnected
            // completes, so the starting Unlock item has not been processed yet. Use
            // the authoritative slot-data flag to initialize every starting character.
            foreach (var config in characters.Values.Where(config => !config.Locked))
            {
                // The character may already be present after a reconnect or save restore.
                if (ids.Contains(config.OfficialName))
                {
                    continue;
                }

                // ModelDb should also work for modded characters to register here
                var model = ModelDb.AllCharacters.FirstOrDefault(character =>
                    string.Equals(
                        character.Id.Entry,
                        config.OfficialName,
                        StringComparison.InvariantCultureIgnoreCase
                    )
                );
                if (model == null)
                {
                    LogUtility.Warn(
                        $"Could not resolve starting AP character '{config.OfficialName}'"
                    );
                    continue;
                }

                Progress.UnlockedCharacters.Add(model);
                ids.Add(model.Id.Entry);
                LogUtility.Info($"Unlocking starting character {model.Id.Entry} from slot data");
            }

            // While any character mod is missing, the stand-in is always selectable; see
            // UnlockedCharactersWithFallback.
            bool someoneUnlocked = MissingCharacterFallback.GetPlan(settings).IsActive
                || ids.Any(id => settings.TryGetCharacterConfig(id, out _));
            if (!someoneUnlocked)
            {
                // A configured starting character could not be resolved, most likely
                // because a modded character ID is wrong or its mod is not loaded.
                // Keep the existing fail-safe so the character screen is still usable.
                foreach (var c in ModelDb.AllCharacters)
                {
                    if (characters.ContainsKey(c.Id.Entry))
                    {
                        Progress.UnlockedCharacters.Add(c);
                        break;
                    }
                }
                if (Progress.UnlockedCharacters.Count == 0)
                {
                    LogUtility.Error(
                        $"No valid AP characters found to unlock!  Valid characters: {string.Join(",", characters.Keys)}; Existing: {
                        string.Join(",", ModelDb.AllCharacters.Select(c => c.Id.Entry))}"
                    );
                }
                else
                {
                    LogUtility.Info(
                        $"Force unlocking character {Progress.UnlockedCharacters.First().Id.Entry}"
                    );
                }
            }
        }

        /// <summary>
        /// Fires on a successful Archipelago connection.
        /// </summary>
        public static void OnConnected()
        {
            LogUtility.Success("Successfully Connected to Archipelago Server");
            ArchipelagoSession? session = Session;
            ArchipelagoSettings? settings = Settings;
            DeathLinkService? deathLinkController = DeathLinkController;
            if (session == null || settings == null || deathLinkController == null)
            {
                string reason = "The Archipelago connection completed without a fully initialized "
                    + "session, slot settings, and Death Link service.";
                LogUtility.Error(reason);
                ApReconnectController.Stop(reason);
                Disconnect();
                ArchipelagoConnectionUI.SetConnectButtonEnabled(true);
                ArchipelagoConnectionUI.SetCloseButtonEnabled(true);
                ArchipelagoConnectionUI.SetStatus(reason);
                return;
            }

            int apTeamId = session.ConnectionInfo.Team;
            int apSlotId = session.ConnectionInfo.Slot;
            MultiplayerSupport.NoteApSessionConnected(Seed, apTeamId, apSlotId);

            SlotLocationIds = new HashSet<long>(session.Locations.AllLocations);

            // Bind durable external effects only after login has authenticated the exact room,
            // team, and slot represented by this session.
            PendingCheckUtility.BindAuthenticatedSession(session, ServerAddress, Seed);
            ApLocalStorage.NoteSlotPlayed(Seed, apTeamId, apSlotId, PlayerName, ServerAddress);

            // Restore checked locations from server so "Claimed" state survives restarts
            CheckedLocations = session.Locations.AllLocationsChecked.ToHashSet();
            LogUtility.Info(
                $"Restored {CheckedLocations.Count} previously checked location(s) from server."
            );

            // A fresh session's checked-location list is authoritative, so this is the safe
            // point to discard confirmed outbox entries and replay anything still missing.
            PendingCheckUtility.ReconcileAndSend();

            try
            {
                // Enable/Disable the Death Link Service based on user settings
                LogUtility.Info(
                    $"SLOT - Is Death Link Enabled: {settings.IsDeathLinkEnabled.ToString()}"
                );
                LogUtility.Info(
                    $"SLOT - Death Link Damage Percentage: {settings.DeathLinkDamagePercent.ToString()}%"
                );
                LogUtility.Info(
                    $"SLOT - Death Link Curse Enabled: {settings.EnableDeathFragments.ToString()}"
                );
                LogUtility.Info(
                    $"LOCAL - Death Link Settings Override: {LocalSettings.Value.OverrideDeathLinkOptions.ToString()}"
                );
                LogUtility.Info(
                    $"LOCAL - Opt-In to Death Link: {LocalSettings.Value.EnableDeathLink.ToString()}"
                );
                LogUtility.Info(
                    $"LOCAL - Death Link Override Damage Percentage: {LocalSettings.Value.DeathLinkPercentDamage.ToString()}%"
                );
                LogUtility.Info(
                    $"LOCAL - Death Link Override Curse Enabled: {LocalSettings.Value.EnableDeathFragments.ToString()}"
                );
                if (DeathLinkUtility.IsDeathLinkEnabled)
                {
                    deathLinkController.EnableDeathLink();
                }
                else
                {
                    deathLinkController.DisableDeathLink();
                }
            }
            catch (Exception ex)
            {
                LogUtility.Error($"Failed to load player settings: {ex.Message}");
                ApReconnectController.Stop("AP slot settings could not be prepared");
                Disconnect();
                ArchipelagoConnectionUI.SetConnectButtonEnabled(true);
                ArchipelagoConnectionUI.SetCloseButtonEnabled(true);
                ArchipelagoConnectionUI.SetStatus($"Failed to load settings: {ex.Message}");
                return;
            }

            if (MultiplayerSupport.IsMultiplayerScope)
            {
                if (!TryPrepareCurrentMultiplayerSession(out string preparationError))
                {
                    LogUtility.Error($"AP multiplayer preparation failed: {preparationError}");
                    ApReconnectController.Stop(preparationError);
                    Disconnect();
                    ArchipelagoConnectionUI.SetConnectButtonEnabled(true);
                    ArchipelagoConnectionUI.SetCloseButtonEnabled(true);
                    ArchipelagoConnectionUI.SetStatus(preparationError);
                    return;
                }
            }
            else
            {
                SetupUnlockedCharacters();
                // Disconnect cleared the combat-effect queues, and the SDK's replay of receipts
                // at or below the item index is ignored, so restore those still unconsumed.
                // Receipts still waiting in the item processor are queued when it reaches them.
                BuffUtility.RequeueAnnouncedReceipts(
                    session.Items.AllItemsReceived,
                    Patches_ItemProcessor.LastIndexHandled
                );
            }

            // Pre-scout all locations so we have item info available for notifications
            ThreadPool.QueueUserWorkItem(_ => PreScoutAllLocations(session));

            // Restore goaled characters from DataStorage so cross-session goal tracking works
            _ = GameUtility.RestoreGoaledCharsFromStorage();
            GameUtility.SendVictoryAwaitingReconnect();

            // Squares checked while offline, by other clients on this slot or by !collect can
            // complete the bingo goal before this client completes another square.
            BingoState.Evaluate();

            _ = ReadRaceModeAsync(session);

            // Load the set of already-consumed buff indices from DataStorage before item processing begins.
            _ = BuffUtility.LoadFromStorageAsync();

            // Let the game know that we've connected
            PublishConnectionState();
            if (ApReconnectController.IsActive)
            {
                ApReconnectController.OnConnected();
                if (!MultiplayerSupport.IsMultiplayerScope)
                    NotificationUtility.ShowRawText("Reconnected to Archipelago.");
            }
        }

        /// <summary>
        /// Rebuilds the approved multiplayer receipt profile from authoritative SDK history,
        /// then advances both callback watermarks so the SDK's initial replay cannot double-count it.
        /// </summary>
        internal static bool TryPrepareCurrentMultiplayerSession(out string reason)
        {
            reason = string.Empty;
            if (!IsConnected || Session == null)
            {
                reason = "Archipelago is not connected.";
                return false;
            }

            // The SDK adds each item to its history before OnItemReceived runs. Holding the
            // receipt lock from the snapshot to the watermark means a concurrent receipt is either
            // in the snapshot (and then ignored by OnItemReceived) or queued after the watermark,
            // never cleared from the queue unprocessed or counted twice.
            lock (_itemLock)
            {
                IReadOnlyList<ItemInfo> receivedItems = Session.Items.AllItemsReceived;
                // A different AP owner may have used this process previously. Rebuild the
                // selectable set only from this slot's settings and authoritative history.
                RebuildUnlockedCharactersFromSettings();
                if (!MultiplayerSupport.PrepareApSession(
                        Seed,
                        Session.ConnectionInfo.Team,
                        Session.ConnectionInfo.Slot,
                        receivedItems,
                        out reason))
                {
                    return false;
                }

                Patches_ItemProcessor.ClearQueue();
                Index = receivedItems.Count;
                Patches_ItemProcessor.LastIndexHandled = Index;
            }
            MultiplayerSupport.RestoreFrozenHostSettingsForActiveRun();
            AscensionMultiplayer.QueueReconnectReconciliation();
            return true;
        }

        /// <summary>
        /// Pre-scouts all locations in the game and stores the results.
        /// This gives us the ability to show item and player names in location/check notifications without having to make async calls during gameplay.
        /// This runs on a background thread, triggered on connection before gameplay starts.
        /// </summary>
        private static void PreScoutAllLocations(ArchipelagoSession session)
        {
            try
            {
                if (!ReferenceEquals(Session, session))
                {
                    LogUtility.Debug("Ignoring scouting for a departed Archipelago session");
                    return;
                }

                // Get all location IDs for our game
                var allLocationIds = session.Locations.AllLocations.ToArray();

                if (allLocationIds.Length == 0)
                {
                    LogUtility.Warn("No locations found to scout");
                    return;
                }

                LogUtility.Info($"Pre-scouting {allLocationIds.Length} locations...");

                // Scout all locations at once (blocking call on this thread)
                var scoutTask = session.Locations.ScoutLocationsAsync(allLocationIds);
                scoutTask.Wait(); // Block until complete. Async doesn't play well with Harmony Patches
                var scoutedLocations = scoutTask.Result;

                // Add all scouted locations to the game's localization tables so they can be shown as rewards (which require `LocString`)
                Dictionary<string, string> locationLocalizations = new();
                foreach (var loc in scoutedLocations)
                {
                    // Add the Item at this location to the localization table with the keys "AP_LOC_{LocationID}"
                    string locKey = $"AP_LOC_{loc.Key}";
                    string locText = $"{loc.Value.ItemDisplayName} for {loc.Value.Player.Name}";
                    locationLocalizations.Add(locKey, locText);
                }
                RunForSession(session, () =>
                {
                    ScoutedLocations = scoutedLocations;
                    TextUtility.RegisterLocTableAtRuntime("ap", locationLocalizations);
                    LogUtility.Success($"Pre-scouted {ScoutedLocations.Count} locations successfully");
                });
            }
            catch (Exception ex)
            {
                LogUtility.Error($"Failed to pre-scout locations: {ex.Message}");
            }
        }

        /// <summary>
        /// Cleans up our Session with Archipelago
        /// </summary>
        public static void Disconnect(bool showMultiplayerNotice = true)
        {
            ArchipelagoSession? session;
            CancellationTokenSource? loginCancellation;
            lock (_connectionStateLock)
            {
                if (State == ConnectionState.Disconnected)
                {
                    LogUtility.Debug("Ignoring duplicate Archipelago disconnect request");
                    return;
                }

                LogUtility.Debug("Disconnecting from Archipelago...");
                session = Session;
                Session = null;
                State = ConnectionState.Disconnected;
                _currentAttemptIsAutomaticReconnect = false;
                loginCancellation = _loginCancellation;
                _loginCancellation = null;
            }
            loginCancellation?.Cancel();

            _pendingConnectionWarning?.TrySetResult(false);
            _pendingConnectionWarning = null;

            if (session != null)
            {
                // Stop the socket-close callback from re-entering this workflow after an
                // intentional disconnect, and release the other session event handlers.
                _sessionCallbacks?.Dispose();
                _sessionCallbacks = null;
                Task.Run(() => session.Socket.DisconnectAsync());
            }

            // Clear session queues so stale entries don't carry over after reconnecting
            BuffUtility.ClearQueue();
            NotificationUtility.ClearQueue();
            MultiplayerSupport.OnApDisconnected();

            // Let the game know that we've disconnected
            PublishConnectionState();

            // An already-received AP item remains authoritative. The experimental multiplayer
            // slice may therefore claim banked gold while AP itself is offline. MegaCrit restores
            // an absent peer from the host's rejoin snapshot; permanent claim invalidation is
            // reserved for an actual unrecoverable binding or grant failure.
            if (MultiplayerSupport.IsMultiplayerScope)
            {
                if (showMultiplayerNotice)
                {
                    string message = MultiplayerSupport.IsRealMultiplayerRun
                        ? "Disconnected from Archipelago. Already received rewards remain available."
                        : "Disconnected from Archipelago. Embark is disabled until reconnection completes.";
                    Callable.From(() => NotificationUtility.ShowRawText(message)).CallDeferred();
                }
            }
            else if (showMultiplayerNotice)
            {
                // Existing singleplayer behavior prompts the user to leave or recover the run.
                Callable.From(GameUtility.ShowOptionsOnLostConnection).CallDeferred();
            }
        }

        /// <summary>
        /// Log errors to the console and handle connection-terminating errors
        /// </summary>
        private static void OnErrorReceived(Exception? e, string message)
        {
            LogUtility.Error($"Archipelago Error: {message}");
            if (e != null)
            {
                LogUtility.Error($"Exception: {e.Message}");
            }

            // Check if this is a connection-terminating error that requires manual cleanup
            if (IsConnectionTerminatingError(e, message))
            {
                LogUtility.Warn("Connection-terminating error detected. Initiating disconnect...");
                HandleUnexpectedDisconnect();
            }
        }

        /// <summary>
        /// Determines if an error represents a connection-terminating condition.
        /// These errors indicate the WebSocket connection is irreversibly broken and requires cleanup.
        ///
        /// I wrote this function because apparently, if the AP Server *abruptly* disconnects (e.g. server crash, force quit, network loss),
        /// only `OnErrorReceived` gets called and not `OnSocketSessionEnd`.
        /// This check allows us to know if we need to trigger the disconnection workflow or not.
        ///
        /// And yeah, there are probably more elegant ways to check this - feel free to refactor in the future :)
        /// </summary>
        private static bool IsConnectionTerminatingError(Exception? e, string message)
        {
            if (e == null || string.IsNullOrEmpty(message))
                return false;

            // Only disconnect if we're actually connected
            if (State != ConnectionState.Connected)
                return false;

            // Check for WebSocket protocol errors that indicate connection loss
            string errorLower = message.ToLower();

            return errorLower.Contains("closed the websocket connection")
                || errorLower.Contains("connection closed")
                || errorLower.Contains("connection reset")
                || e.GetType().Name == "WebSocketException"
                || e.GetType().Name == "OperationCanceledException"
                    && message.Contains("WebSocket");
        }

        /// <summary>
        /// When we end our Session, disconnect from the Archipelago server
        /// </summary>
        private static void OnSocketSessionEnd(string reason)
        {
            LogUtility.Warn($"Socket session ended: {reason}");
            HandleUnexpectedDisconnect();
        }

        private static void HandleUnexpectedDisconnect()
        {
            bool shouldReconnect;
            bool keepSingleplayerSlot;
            lock (_connectionStateLock)
            {
                // SocketClosed can arrive after an intentional Disconnect, and ErrorReceived
                // plus SocketClosed may describe the same failure. Claim the transition once.
                if (State == ConnectionState.Disconnected)
                    return;

                // A singleplayer run continues offline: checks wait in the durable outbox and
                // the retained item index lets the next login resume receipts where they stopped.
                keepSingleplayerSlot = !MultiplayerSupport.IsMultiplayerScope && HasAuthenticatedSlot;
                shouldReconnect = keepSingleplayerSlot
                    || (MultiplayerSupport.IsMultiplayerScope
                        && MultiplayerSupport.PreparedApRoomSeed != null);
                Disconnect(showMultiplayerNotice: !keepSingleplayerSlot);
            }

            if (keepSingleplayerSlot)
            {
                NotificationUtility.ShowRawText(
                    "Lost connection to Archipelago. Reconnecting for up to five minutes; "
                        + "checks you make are saved and sent once it reconnects.",
                    timeout: 6.0,
                    priority: NotificationUtility.NotificationPriority.High
                );
            }
            if (shouldReconnect)
                ApReconnectController.Begin();
        }

        /// <summary>
        /// Gives up on a singleplayer reconnect that has not succeeded within five minutes and
        /// returns any run to the menu. Checkpoints and the pending-check outbox are kept for
        /// the next manual connection.
        /// </summary>
        internal static void AbandonSingleplayerReconnect()
        {
            ApReconnectController.Stop("no connection after five minutes");
            Disconnect(showMultiplayerNotice: false);
            NotificationUtility.ShowRawText(
                "Could not reconnect to Archipelago within five minutes.",
                timeout: 6.0,
                priority: NotificationUtility.NotificationPriority.High
            );
            GameUtility.ShowOptionsOnLostConnection();
        }

        /// <summary>
        /// Handle incoming items that come from Archipelago
        /// </summary>
        private static void OnItemReceived(ArchipelagoSession session, ReceivedItemsHelper helper)
        {
            // A compatibility popup may stay open indefinitely; receipts wait for its decision.
            ConnectionLock.AcquireReaderLock(Timeout.Infinite);

            try
            {
                // Deal with this Item
                lock (_itemLock)
                {
                    if (!ReferenceEquals(Session, session))
                        return;
                    var receipt = new IndexedItemInfo(helper.DequeueItem(), helper.Index);

                    // Ignore if this item is an old message
                    if (receipt.Index <= Index)
                        return;

                    // Process on Godot main thread
                    Patches_ItemProcessor.AddToQueue(receipt);

                    Index = receipt.Index;
                }
            }
            finally
            {
                ConnectionLock.ReleaseReaderLock();
            }
        }

        private static void OnMessageReceived(LogMessage message)
        {
            LogUtility.Debug($"Got PrintJson packet {message.GetType().Name} {message.ToString()}");
            switch (message)
            {
                case ItemSendLogMessage itemSend:
                    NotificationUtility.HandleItemSend(itemSend);
                    break;
                case CountdownLogMessage:
                    NotificationUtility.HandleOtherAPMessages(message, false, 0.5);
                    break;
                // This caused the result messages to not come through, probably because the say packets get echoed
                //case PlayerSpecificLogMessage:
                //    NotificationUtility.HandleOtherAPMessages(message, true);
                //    break;
                case CommandResultLogMessage:
                case AdminCommandResultLogMessage:
                    NotificationUtility.HandleOtherAPMessages(message, true, 3.0);
                    break;
                default:
                    return;
            }
        }

        /// <summary>Owns and detaches every callback for one SDK session.</summary>
        private sealed class SessionCallbacks : IDisposable
        {
            private readonly ArchipelagoSession _session;
            private readonly DeathLinkService _deathLink;

            public SessionCallbacks(ArchipelagoSession session, DeathLinkService deathLink)
            {
                _session = session;
                _deathLink = deathLink;
                session.Items.ItemReceived += ItemReceived;
                session.Socket.ErrorReceived += ErrorReceived;
                session.Socket.SocketClosed += SocketClosed;
                session.MessageLog.OnMessageReceived += MessageReceived;
                session.Locations.CheckedLocationsUpdated += LocationsUpdated;
                deathLink.OnDeathLinkReceived += DeathLinkReceived;
            }

            private void ItemReceived(ReceivedItemsHelper helper) => OnItemReceived(_session, helper);
            private void ErrorReceived(Exception error, string message) =>
                RunForSession(_session, () => OnErrorReceived(error, message));
            private void SocketClosed(string reason) =>
                RunForSession(_session, () =>
                {
                    // Login owns failure/retry scheduling until preparation finishes.
                    // Racing its result here would discard OnAttemptFailed and stall retries.
                    if (State == ConnectionState.Connected)
                        OnSocketSessionEnd(reason);
                });
            private void MessageReceived(LogMessage message) =>
                RunForSession(_session, () => OnMessageReceived(message));
            private void DeathLinkReceived(DeathLink deathLink) =>
                RunForSession(_session, () => DeathLinkUtility.OnDeathLinkReceived(deathLink));
            private void LocationsUpdated(System.Collections.ObjectModel.ReadOnlyCollection<long> locations)
            {
                long[] ids = locations.ToArray();
                RunForSession(_session, () =>
                {
                    CheckedLocations.UnionWith(ids);
                    BingoState.Evaluate();
                    // This SDK event also includes optimistic local checks. Do not use it
                    // to acknowledge durable outbox entries; fresh login still owns that.
                    int previousCampfireCount = Progress.CheckedCampfireLocationIds.Count;
                    Progress.RefreshCheckedCampfiresFromClient();
                    int addedCampfires = Progress.CheckedCampfireLocationIds.Count - previousCampfireCount;
                    if (addedCampfires > 0
                        && MultiplayerSupport.IsRealMultiplayerRun
                        && MultiplayerSupport.IsLocalOwnApSlot
                        && GameUtility.CurrentPlayer is { } player)
                    {
                        // !collect bypasses the local check writer. Publish its campfire
                        // changes so every replica builds options from the updated owner state.
                        if (!MultiplayerLocationChecks.PublishEffectiveCheckProgress(player))
                        {
                            LogUtility.Error(
                                $"AP location update added {addedCampfires} campfire check(s), "
                                    + $"but progress for player {player.NetId} could not be published"
                            );
                        }
                        else
                        {
                            LogUtility.Info(
                                $"Published {addedCampfires} campfire check(s) from an AP location "
                                    + $"update for player {player.NetId}"
                            );
                        }
                    }
                });
            }

            public void Dispose()
            {
                _session.Items.ItemReceived -= ItemReceived;
                _session.Socket.ErrorReceived -= ErrorReceived;
                _session.Socket.SocketClosed -= SocketClosed;
                _session.MessageLog.OnMessageReceived -= MessageReceived;
                _session.Locations.CheckedLocationsUpdated -= LocationsUpdated;
                _deathLink.OnDeathLinkReceived -= DeathLinkReceived;
            }
        }

        #endregion

        #region Slot Information

        /// <summary>
        /// Get all of the Player's Settings for their Archipelago Slot
        /// </summary>
        private static ArchipelagoSettings GetPlayerSettings(System.Version apWorldVersion)
        {
            // Use the SlotData that was already retrieved during login
            // instead of calling Session.DataStorage.GetSlotData() which performs
            // a synchronous network call that can deadlock/timeout when the websocket
            // thread is busy processing incoming item packets (e.g. on reconnect).
            var slotData = SlotData;
            if (slotData == null || slotData.Count == 0)
            {
                LogUtility.Error("No slot data found for this player!");
                throw new InvalidDataException("No slot data found for this player!");
            }
            slotData = ApSlotData.Normalize(slotData);
            JArray playerCharacters = ApSlotData.ReadCharacters(slotData);
            ArchipelagoSettings settings = new()
            {
                APWorldVersion = apWorldVersion,
            };

            // Apply all found settings
            if (slotData.ContainsKey("seeded"))
                settings.IsSeeded = Convert.ToBoolean(slotData["seeded"]);
            if (slotData.ContainsKey("death_link"))
                settings.IsDeathLinkEnabled = Convert.ToBoolean(slotData["death_link"]);
            if (slotData.ContainsKey("shuffle_all_cards"))
                settings.ShouldShuffleAllCards = Convert.ToBoolean(slotData["shuffle_all_cards"]);
            // Older APWorlds omit this key; their slots keep free card reward browsing.
            if (slotData.ContainsKey("strict_card_rewards"))
                settings.StrictCardRewards = Convert.ToBoolean(slotData["strict_card_rewards"]);
            // Older APWorlds omit these keys, so nothing is hidden on their slots. The values are
            // Sight copies in the pool, and 0 turns the challenge off.
            if (slotData.ContainsKey("hidden_intents"))
                settings.HiddenIntents = Convert.ToInt32(slotData["hidden_intents"]) > 0;
            if (slotData.ContainsKey("hidden_health"))
                settings.HiddenHealth = Convert.ToInt32(slotData["hidden_health"]) > 0;
            if (slotData.ContainsKey("hidden_piles"))
                settings.HiddenPiles = Convert.ToInt32(slotData["hidden_piles"]) > 0;
            if (slotData.ContainsKey("hidden_map"))
                settings.HiddenMap = Convert.ToInt32(slotData["hidden_map"]) > 0;
            if (slotData.ContainsKey("hidden_cards"))
                settings.HiddenCards = Convert.ToInt32(slotData["hidden_cards"]) > 0;
            if (slotData.ContainsKey("hidden_relics"))
                settings.HiddenRelics = Convert.ToInt32(slotData["hidden_relics"]) > 0;
            if (slotData.TryGetValue("sight_bonuses", out object? sightBonusesValue)
                && sightBonusesValue is Newtonsoft.Json.Linq.JArray sightBonuses)
            {
                settings.SightBonuses = sightBonuses.Select(token => token.ToString()).ToHashSet();
                LogUtility.Info($"SLOT - Sight Bonuses: [{string.Join(",", settings.SightBonuses)}]");
            }
            else
            {
                // APWorlds from before Sight Bonuses omit the key (newer ones always send it, empty
                // when every bonus is turned off). Their slots get every bonus, so a second copy
                // already in their pool is no longer a dead item.
                settings.SightBonuses = ChallengeSightItems.AllBonusNames.ToHashSet();
            }
            if (slotData.ContainsKey("lock_characters"))
                settings.NoCharactersLocked = Convert.ToInt32(slotData["lock_characters"]) == 0;
            if (slotData.ContainsKey("enable_death_fragments"))
                settings.EnableDeathFragments =
                    Convert.ToInt32(slotData["enable_death_fragments"]) == 1;
            if (slotData.ContainsKey("death_link_damage_percent"))
                settings.DeathLinkDamagePercent = Convert.ToInt32(
                    slotData["death_link_damage_percent"]
                );
            if (slotData.ContainsKey("num_chars_goal"))
                settings.NumCharsGoal = Convert.ToInt32(slotData["num_chars_goal"]);
            // Older APWorlds omit the goal key; their slots use the characters goal.
            if (slotData.ContainsKey("goal"))
            {
                int goalValue = Convert.ToInt32(slotData["goal"]);
                if (!Enum.IsDefined(typeof(SlotGoal), goalValue))
                    throw new InvalidDataException($"The AP slot has an unknown goal {goalValue}.");
                settings.Goal = (SlotGoal)goalValue;
            }
            if (settings.Goal == SlotGoal.Bingo)
            {
                settings.Bingo = BingoBoard.Parse(slotData.GetValueOrDefault("bingo"));
                LogUtility.Info(
                    $"SLOT - Goal: bingo, {settings.Bingo.Size}x{settings.Bingo.Size} board, {settings.Bingo.Lines} line(s) needed");
            }
            if (playerCharacters is System.Collections.IList charsList)
            {
                // Grab the total number of characters
                settings.TotalCharacters = charsList.Count;

                // Go through each character and add it to the list of Characters in our settings.
                // Slot data from Archipelago.MultiClient.Net is deserialized via Newtonsoft.Json,
                // so each entry arrives as a JObject, NOT a Dictionary<string, object>.
                foreach (var charData in charsList)
                {
                    if (charData is JObject characterData)
                    {
                        var config = CharacterConfig.fromJObject(
                            characterData,
                            settings.APWorldVersion
                        );
                        if (config != null)
                        {
                            settings.Characters.Add(config.OfficialName, config);
                        }
                    }
                }

            }

            if (slotData.ContainsKey("neow_sanity"))
                settings.NeowSanity = Convert.ToInt32(slotData["neow_sanity"]) != 0;

            if(slotData.ContainsKey("ancient_relic_location"))
                settings.AncientRelicLocation = (AncientRelicLocation)Convert.ToInt32(slotData["ancient_relic_location"]);
            if(slotData.ContainsKey("ancient_relic_pool"))
                settings.AncientRelicPool = (AncientRelicPoolMode)Convert.ToInt32(slotData["ancient_relic_pool"]);
            AncientSlotDefaults = new(settings.AncientRelicLocation, settings.AncientRelicPool);
            // These keys are one APWorld/client contract. Missing values should reject the slot
            // instead of silently changing the run's reward rules.
            if(slotData.ContainsKey("relic_rewards_available_anytime"))
                settings.RelicRewardsAvailableAnytime = Convert.ToInt32(slotData["relic_rewards_available_anytime"]);
            if(slotData.ContainsKey("release_on_victory"))
                settings.ReleaseOnVictory = Convert.ToBoolean(slotData["release_on_victory"]);
            // Older APWorlds omit this key; their slots keep every relic.
            if (slotData.GetValueOrDefault("remove_op_relics") is JArray categoryNames)
            {
                settings.RemovedOpRelics = OpRelicCategoryNames.Parse(
                    categoryNames.Select(name => name.Type == JTokenType.String ? (string?)name : name.ToString()),
                    unknown => LogUtility.Warn($"SLOT - Ignoring unknown remove_op_relics category '{unknown}'")
                );
                LogUtility.Info($"SLOT - Removed overpowered relic categories: {settings.RemovedOpRelics}");
            }

            // Older APWorlds omit this key; their slots keep events in their usual acts.
            if (slotData.ContainsKey("events_in_any_act"))
                settings.EventsInAnyAct = Convert.ToBoolean(slotData["events_in_any_act"]);

            if (slotData.TryGetValue("bonus_items", out object? bonusItemsValue))
            {
                settings.BonusItems = BonusItemDefinition.ParseAll(bonusItemsValue);
                LogUtility.Info($"SLOT - Bonus Items configured: {settings.BonusItems.Count}");
            }

            if (slotData.TryGetValue("run_modifiers", out object? runModifiersValue)
                && runModifiersValue is Newtonsoft.Json.Linq.JArray runModifiers)
            {
                settings.RunModifiers = runModifiers.Select(token => token.ToString()).ToList();
                LogUtility.Info($"SLOT - Run Modifiers: [{string.Join(",", settings.RunModifiers)}]");
            }
            if (slotData.TryGetValue("boons", out object? boonsValue)
                && boonsValue is Newtonsoft.Json.Linq.JArray boons)
            {
                settings.Boons = boons.Select(token => token.ToString()).ToList();
                LogUtility.Info($"SLOT - Boons: [{string.Join(",", settings.Boons)}]");
            }
            if (slotData.ContainsKey("enemy_hp_scaling"))
                settings.EnemyHpScaling = Convert.ToInt32(slotData["enemy_hp_scaling"]);
            if (slotData.ContainsKey("enemy_damage_scaling"))
                settings.EnemyDamageScaling = Convert.ToInt32(slotData["enemy_damage_scaling"]);
            // Older APWorlds omit this key; their slots play standard runs.
            if (slotData.ContainsKey("dread_mode"))
                settings.DreadMode = Convert.ToInt32(slotData["dread_mode"]) != 0;
            if (slotData.ContainsKey("blitz_merchant_chance"))
                settings.BlitzMerchantChance = Convert.ToInt32(slotData["blitz_merchant_chance"]);

            if (slotData.ContainsKey("campfire_sanity"))
                settings.CampfireSanity = Convert.ToInt32(slotData["campfire_sanity"]) != 0;

            if (slotData.ContainsKey("gold_sanity"))
                settings.GoldSanity = Convert.ToInt32(slotData["gold_sanity"]) != 0;

            if (slotData.ContainsKey("potion_sanity"))
                settings.PotionSanity = Convert.ToInt32(slotData["potion_sanity"]) != 0;

            if (slotData.ContainsKey("include_floor_checks"))
                settings.Floorsanity = Convert.ToInt32(slotData["include_floor_checks"]) != 0;

            if(slotData.ContainsKey("progressive_starter_card"))
                settings.ProgressiveStarterCard =
                    Convert.ToInt32(slotData["progressive_starter_card"]) != 0;
            if(slotData.ContainsKey("progressive_starter_relic"))
                settings.ProgressiveStarterRelic =
                    Convert.ToInt32(slotData["progressive_starter_relic"]) != 0;

            if (slotData.ContainsKey("shop_sanity"))
                settings.ShopSanity = Convert.ToInt32(slotData["shop_sanity"]) != 0;
                
            if (slotData.ContainsKey("shop_sanity_options") && slotData["shop_sanity_options"] is Newtonsoft.Json.Linq.JObject shopOptions)
            {
                if (shopOptions.TryGetValue("card_slots", out var cardSlotsToken))
                    settings.ShopCardSlots = Convert.ToInt32(cardSlotsToken);

                if (shopOptions.TryGetValue("neutral_slots", out var neutralSlotsToken))
                    settings.ShopNeutralSlots = Convert.ToInt32(neutralSlotsToken);

                if (shopOptions.TryGetValue("relic_slots", out var relicSlotsToken))
                    settings.ShopRelicSlots = Convert.ToInt32(relicSlotsToken);

                if (shopOptions.TryGetValue("potion_slots", out var potionSlotsToken))
                    settings.ShopPotionSlots = Convert.ToInt32(potionSlotsToken);

                if (shopOptions.TryGetValue("card_remove", out var cardRemoveToken))
                    settings.ShopRemoveSlots = Convert.ToBoolean(cardRemoveToken);

                if (shopOptions.TryGetValue("costs", out var costsToken))
                    settings.ShopSanityCosts = Convert.ToInt32(costsToken);
            }
            else if (settings.ShopSanity)
            {
                LogUtility.Warn("ShopSanity is enabled but 'shop_sanity_options' was missing or not the expected object shape — all shop slots will read as unlocked.");
            }
            settings.ShopCardWeights = ReadShopWeights("shop_card_weights", "Random Shop Cards");
            settings.ShopRelicWeights = ReadShopWeights("shop_relic_weights", "Random Shop Relics");
            settings.ShopPotionWeights = ReadShopWeights("shop_potion_weights", "Random Shop Potions");

            // Older APWorlds omit these keys, and an empty object means the vanilla layout.
            Dictionary<string, int> ReadShopWeights(string key, string optionName)
            {
                if (slotData.GetValueOrDefault(key) is not JObject weightsToken)
                    return new Dictionary<string, int>();

                var weights = weightsToken.Properties()
                    .ToDictionary(property => property.Name, property => Convert.ToInt32(property.Value));
                if (weights.Count > 0)
                    LogUtility.Info($"SLOT - {optionName}: {string.Join(", ", weights.Select(pair => $"{pair.Key}={pair.Value}"))}");
                return weights;
            }

            // And return it
            return settings;
        }

        #endregion
    }
}
