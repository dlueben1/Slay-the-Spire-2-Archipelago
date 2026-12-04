using System.Collections.Concurrent;
using System.Text;
using Archipelago.MultiClient.Net.BounceFeatures.DeathLink;
using Archipelago.MultiClient.Net.MessageLog.Messages;
using Archipelago.MultiClient.Net.Models;
using MegaCrit.Sts2.Core.Models;
using StS2AP.Data;
using StS2AP.Multiplayer;
using static StS2AP.Data.ItemTable;

namespace StS2AP.Utils
{
    /// <summary>
    /// High-level API for displaying Archipelago notifications.
    /// </summary>
    public static class NotificationUtility
    {
        /// <summary>
        /// How long a message answering a click stays relevant while waiting for a free spot.
        /// </summary>
        internal const double ActionResponseStaleAfter = 5.0;

        private static readonly NotificationBoard _board = new();
        private static readonly ConcurrentQueue<string> _devQueue = new();

        /// <summary>
        /// Types of notifications.
        /// Not directly used now, but maybe useful for future styling or categorization of messages.
        /// </summary>
        public enum NotificationType
        {
            Info,
            ItemReceived,
            LocationCheck,
            Error,
            Warning,
        }

        public enum NotificationPriority
        {
            Normal,
            High,
        }

        #region Notification Queue

        /// <summary>
        /// Queues a notification to be displayed.
        ///
        /// It's best not to hit this directly, but to go through the functions in the "Display Notifications" region below,
        /// which will format messages appropriately for the user.
        /// </summary>
        private static void EnqueueNotification(
            string message,
            NotificationType type = NotificationType.Info,
            bool devConsoleOnly = false,
            double timeout = 3.0,
            NotificationPriority priority = NotificationPriority.Normal,
            bool includeInDevConsole = true,
            bool canSpeedUp = false,
            double? staleAfter = null
        )
        {
            if (!devConsoleOnly)
            {
                _board.Post(new ToastRequest(
                    message,
                    timeout,
                    Urgent: priority == NotificationPriority.High,
                    CanSpeedUp: canSpeedUp,
                    StaleAfter: staleAfter
                ));
            }
            if (includeInDevConsole)
            {
                _devQueue.Enqueue(message);
            }
            LogUtility.Debug($"Notification queued ({type}): {message}");
        }

        /// <summary>
        /// Moves the notification board forward and returns what should be on screen.
        /// </summary>
        internal static IReadOnlyList<VisibleToast> AdvanceToasts() => _board.Advance();

        /// <summary>
        /// Dequeues the next message for the dev console, or returns null if none are available.
        /// </summary>
        public static string? DequeueDevNotification()
        {
            return _devQueue.TryDequeue(out var result) ? result : null;
        }

        /// <summary>
        /// Clears all queued notifications.
        /// </summary>
        public static void ClearQueue()
        {
            _board.ClearWaiting();
            _devQueue.Clear();
            LogUtility.Info("Notification queue cleared");
        }

        #endregion

        #region Display Notifications

        /// <summary>
        /// Returns an icon for each AP item, if one exists; intended to be processes by godot
        /// </summary>
        /// <param name="item"></param>
        /// <returns></returns>
        private static string? GetItemIcon(ItemInfo item)
        {
            if (ArchipelagoIdCodec.IsUniversalItemId(item.ItemId))
                return null;

            switch (item.GetCharacterItemType())
            {
                case APItem.OneGold:
                case APItem.FiveGold:
                case APItem.BossGold:
                case APItem.CombatGold:
                case APItem.EliteGold:
                case APItem.ChestGold:
                    return @"[img]res://images/packed/sprite_fonts/gold_icon.png[/img]";
                case APItem.CardReward:
                case APItem.RareCardReward:
                    return @"[img]res://images/packed/sprite_fonts/card_icon.png[/img]";
                case APItem.Potion:
                    return @"[img]res://images/packed/sprite_fonts/potion_icon.png[/img]";
                case APItem.Unlock:
                    ArchipelagoSettings? settings = ArchipelagoClient.Settings;
                    if (settings == null)
                        return null;

                    var apCharacterNumber = item.GetAPCharacterNumber();
                    var config = settings.Characters.Values.FirstOrDefault(
                        candidate => candidate.CharOffset == apCharacterNumber
                    );
                    var character = ModelDb.AllCharacters.FirstOrDefault(candidate =>
                        string.Equals(
                            candidate.Id.Entry,
                            config?.OfficialName,
                            StringComparison.OrdinalIgnoreCase
                        )
                    );
                    var iconPath = character?.CardPool.EnergyIconPath;
                    if (iconPath == null)
                    {
                        return null;
                    }
                    return $"[img]{iconPath}[/img]";
            }
            return null;
        }

        /// <summary>
        /// Handles the notification for an item being sent.
        /// This is the default way that item notifications are handled.
        /// </summary>
        /// <param name="msg">The log message containing information about the item being sent.</param>
        public static void HandleItemSend(ItemSendLogMessage msg)
        {
            if (!msg.IsRelatedToActivePlayer)
            {
                return;
            }
            if (msg.GetType() == typeof(HintItemSendLogMessage))
            {
                if (((HintItemSendLogMessage)msg).IsFound)
                {
                    return;
                }
            }
            var result = ToColoredString(msg);
            NotificationType type = NotificationType.Info;
            if (msg.GetType() != typeof(HintItemSendLogMessage))
            {
                if (msg.IsReceiverTheActivePlayer)
                {
                    type = NotificationType.ItemReceived;
                }
                else if (msg.IsSenderTheActivePlayer)
                {
                    type = NotificationType.LocationCheck;
                }
            }
            EnqueueNotification(
                result,
                type,
                devConsoleOnly: AnnouncedWhenReceiptIsQueued(msg),
                canSpeedUp: true
            );
        }

        /// <summary>
        /// A buff or trap from another player gets its own notice from the combat effect queue,
        /// which says what happens next, so a bubble for the send itself would only repeat it.
        /// In multiplayer some buffs become gold instead and never reach that queue.
        /// </summary>
        private static bool AnnouncedWhenReceiptIsQueued(ItemSendLogMessage msg)
        {
            if (msg is HintItemSendLogMessage || !msg.IsReceiverTheActivePlayer || msg.IsSenderTheActivePlayer)
                return false;

            long itemId = msg.Item.ItemId;
            return (IsUniversalTrap(itemId) || IsUniversalCombatBuff(itemId))
                && !(MultiplayerSupport.IsMultiplayerScope && IsMultiplayerBuffGoldFallback(itemId));
        }

        public static void HandleOtherAPMessages(
            LogMessage message,
            bool devConsoleOnly = false,
            double timeout = 3.0
        )
        {
            var result = ToColoredString(message, null);
            EnqueueNotification(result, NotificationType.Info, devConsoleOnly, timeout);
        }

        private static String ToColoredString(ItemSendLogMessage msg)
        {
            ItemInfo info = msg.Item;
            LogUtility.Debug(
                $"ItemInfo: Item Game: {info.ItemGame} Location Game: {info.LocationGame}"
            );
            return ToColoredString(msg, info);
        }

        private static String ToColoredString(LogMessage msg, ItemInfo? info)
        {
            StringBuilder sb = new StringBuilder();
            string? itemIcon = null;

            if (info?.ItemGame == ArchipelagoClient.Game)
            {
                itemIcon = GetItemIcon(info);
            }
            LogUtility.Debug($"Got item icon: {itemIcon}");

            foreach (var part in msg.Parts)
            {
                var colorWord = ToColorWord(part.Color);
                if (part.Type == Archipelago.MultiClient.Net.MessageLog.Parts.MessagePartType.Item)
                {
                    if (itemIcon != null)
                    {
                        sb.Append(itemIcon.Replace("  ", " ")).Append(' ');
                    }
                    sb.Append("[sine]");
                }
                if (colorWord != null)
                {
                    sb.Append($"[color={colorWord}]");
                }
                sb.Append(part.Text?.Replace("[", "[lb]"));
                if (colorWord != null)
                {
                    sb.Append($"[/color]");
                }
                if (part.Type == Archipelago.MultiClient.Net.MessageLog.Parts.MessagePartType.Item)
                {
                    sb.Append("[/sine]");
                }
            }
            return sb.ToString();
        }

        private static string? ToColorWord(Archipelago.MultiClient.Net.Models.Color? color)
        {
            if (color == null)
            {
                return null;
            }
            if (Archipelago.MultiClient.Net.Models.Color.Red == color)
                return "red";
            else if (Archipelago.MultiClient.Net.Models.Color.Green == color)
                return "green";
            else if (Archipelago.MultiClient.Net.Models.Color.Yellow == color)
                return "yellow";
            else if (Archipelago.MultiClient.Net.Models.Color.Blue == color)
                return "blue";
            else if (Archipelago.MultiClient.Net.Models.Color.Magenta == color)
                return "magenta";
            else if (Archipelago.MultiClient.Net.Models.Color.Cyan == color)
                return "cyan";
            else if (Archipelago.MultiClient.Net.Models.Color.Black == color)
                return "black";
            // No one likes the color white
            //else if (Archipelago.MultiClient.Net.Models.Color.White == color)
            //    return "white";
            else if (Archipelago.MultiClient.Net.Models.Color.SlateBlue == color)
                return "slateblue";
            else if (Archipelago.MultiClient.Net.Models.Color.Salmon == color)
                return "salmon";
            else if (Archipelago.MultiClient.Net.Models.Color.Plum == color)
                return "plum";
            return null;
        }

        /// <summary>
        /// Displays a notification as-is
        /// </summary>
        /// <param name="msg">The message to display</param>
        public static void ShowRawText(
            string msg,
            double timeout = 3.0,
            NotificationPriority priority = NotificationPriority.Normal,
            bool includeInDevConsole = true,
            double? staleAfter = null
        )
        {
            EnqueueNotification(
                msg,
                NotificationType.Info,
                timeout: timeout,
                priority: priority,
                includeInDevConsole: includeInDevConsole,
                staleAfter: staleAfter
            );
        }

        /// <summary>
        /// Displays a notification about a death link trigger in the multiworld
        /// </summary>
        /// <param name="death">Information about the Death Link event</param>
        public static void ShowDeathLink(DeathLink death)
        {
            // If somehow we got here and Death Link is disabled, then back out
            if (!DeathLinkUtility.IsDeathLinkEnabled)
                return;

            // If the cause is valid, display that, otherwise use a generic message
            string cause = string.IsNullOrEmpty(death.Cause)
                ? $"{death.Source} has died!"
                : death.Cause;

            // Wrap the entire message in red color and sine animation BBcode tags
            string message = $"[sine][color=red]{cause}[/color][/sine]";
            EnqueueNotification(message, NotificationType.Info);
        }

        /// <summary>
        /// Displays a notification when a trap is queued from another player in the multiworld
        /// </summary>
        public static void ShowTrapReceived(ItemInfo? info)
        {
            if (info == null || info.Player.Name == ArchipelagoClient.PlayerName)
                return;
            EnqueueNotification(
                $"[color=magenta]{info.Player}[/color] sent [color=red]{info.ItemDisplayName}[/color]. Trap queued!",
                NotificationType.ItemReceived,
                canSpeedUp: true);
        }

        public static void ShowBuffReceived(ItemInfo? info)
        {
            // Ignore if null
            if (info == null)
                return;

            // Ignore if self (we don't want two messages for receiving a single check)
            if (info.Player.Name == ArchipelagoClient.PlayerName)
                return;

            // Buffs wait in receipt order and only one applies per combat, so a new buff can
            // sit behind others rather than arriving next turn or next combat.
            string message =
                $"[color=magenta]{info.Player}[/color] provides you [sine][color=yellow]{info.ItemDisplayName}[/color][/sine]! "
                    + "Buffs are queued and apply one per combat.";
            EnqueueNotification(message, NotificationType.ItemReceived, canSpeedUp: true);
        }

        #endregion
    }
}
