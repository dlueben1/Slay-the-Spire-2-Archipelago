using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Rooms;
using StS2AP.Persistence;
using StS2AP.UI.RunGraph;
using StS2AP.Utils;
using static StS2AP.UI.ApCampaignUi;
using static StS2AP.UI.RunGraph.RunGraphStyle;

namespace StS2AP.UI;

/// <summary>Character selection opens its nine shared checkpoint positions directly.</summary>
public sealed partial class ApSingleplayerCheckpointPicker : Control, IScreenContext
{
    private const float CheckpointHeight = 128f;
    private const float SeedCardHeight = 112f;

    /// <summary>One checkpoint position: what is saved there, if anything.</summary>
    internal sealed record CheckpointChoice(
        string Key,
        SingleplayerCheckpointBank.Snapshot? Snapshot,
        ApSaveSummary? Summary);

    /// <summary>The character's checkpoint bank as the picker shows it, or why it could not be read.</summary>
    internal sealed record CheckpointList(
        SingleplayerCheckpointBank.BankKey? BankKey,
        IReadOnlyList<CheckpointChoice> Choices,
        string? Error);

    private NCharacterSelectScreen _screen = null!;
    private string _character = "";
    private CheckpointList _list = null!;
    // Seeded Run's seeds for this character; empty when the slot is not seeded.
    private IReadOnlyList<string> _seeds = Array.Empty<string>();
    private bool _loading;
    private Control? _defaultFocus;
    public Control? DefaultFocusedControl => _defaultFocus;

    public static void Show(NCharacterSelectScreen screen, string character) =>
        Show(screen, character, ReadCheckpoints(character));

    internal static void Show(NCharacterSelectScreen screen, string character, CheckpointList list)
    {
        var picker = new ApSingleplayerCheckpointPicker
        {
            _screen = screen,
            _character = character,
            _list = list,
            _seeds = ApSeededRun.SeedsFor(character),
        };
        picker.Build();
        var container = NModalContainer.Instance
            ?? throw new InvalidOperationException("The modal container is unavailable.");
        container.Clear();
        container.Add(picker, true);
        // Escape closes the picker rather than leaving character select underneath it.
        ApOverlayLayer.BindBack(picker, picker.Cancel);
    }

    private static CheckpointList ReadCheckpoints(string character)
    {
        SingleplayerCheckpointBank.BankKey? bankKey = null;
        try
        {
            bankKey = new SingleplayerCheckpointBank.BankKey(ApSingleplayerSaves.CurrentIdentity(), character);
            var bank = ApSingleplayerSaves.Bank;
            var saved = bank.Read(bankKey);
            var choices = SingleplayerCheckpointBank.Milestones.Select(key =>
            {
                saved.Checkpoints.TryGetValue(key, out var snapshot);
                return new CheckpointChoice(key, snapshot, snapshot == null ? null : ReadSummary(bank, bankKey, key));
            }).ToList();
            return new CheckpointList(bankKey, choices, null);
        }
        catch (Exception ex)
        {
            // A damaged local bank still leaves the remote save to load.
            return new CheckpointList(bankKey, Array.Empty<CheckpointChoice>(), ex.Message);
        }
    }

    /// <summary>What a checkpoint holds, for its card. A card without it still loads.</summary>
    internal static ApSaveSummary? ReadSummary(
        SingleplayerCheckpointBank bank, SingleplayerCheckpointBank.BankKey bankKey, string key)
    {
        try
        {
            return ApSaveSummary.FromCheckpoint(bank.Load(bankKey, key).Payload);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Build()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        // Both AP trackers live in separate layer-0 canvases. A higher canvas
        // layer keeps the picker above them regardless of scene insertion order.
        // Keep it owned by the modal so clearing the picker also frees its canvas.
        var canvas = new CanvasLayer { Name = "ApCheckpointPickerLayer", Layer = 1 };
        AddChild(canvas);
        var overlay = new Control { MouseFilter = MouseFilterEnum.Stop };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        canvas.AddChild(overlay);

        var window = CreateWindow(overlay, 1640f, 820f);
        var character = FindCharacter(_character);
        Color characterColor = character?.NameColor ?? Gold;
        window.AddChild(CreateHeader(
            ApRunRecapView.CharacterIcon(character, CharacterName(character, _character), characterColor, 64f),
            "Archipelago singleplayer",
            CharacterName(character, _character),
            characterColor,
            CreateSlotInfo("AP slot")));

        CreateBody(window, BuildActions()).AddChild(BuildCheckpoints());
    }

    /// <summary>The left column: a new run (on a chosen seed in Seeded Run), the remote save, and leaving.</summary>
    private Control BuildActions()
    {
        var column = VBox(14);
        column.CustomMinimumSize = new Vector2(340f, 0f);

        Button start;
        if (_seeds.Count > 0)
        {
            start = AddSeedCards(column);
        }
        else
        {
            start = CreateStartCard("Start new run", "A fresh run with this character. Your checkpoints are kept.");
            start.Pressed += () => StartNewRun(seedNumber: null);
            column.AddChild(start);
        }
        _defaultFocus = start;
        Ready += () => start.GrabFocus();

        if (ApRemoteSingleplayerSave.IsEnabled && _list.BankKey != null)
        {
            var remote = CreateCard(ActionCardContent(
                "Load remote save", "Download and load the latest remote checkpoint for this character.", Useful), 118f, Useful);
            remote.Pressed += () => { if (!_loading) _ = LoadRemote(_list.BankKey); };
            column.AddChild(remote);
        }

        column.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        var cancel = CreateButton("Cancel");
        cancel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        cancel.Pressed += Cancel;
        column.AddChild(cancel);
        return column;
    }

    /// <summary>
    /// One start card per seed, each with what its earlier runs reached. Returns the card to focus:
    /// the seed played last, so Enter plays it again.
    /// </summary>
    private Button AddSeedCards(VBoxContainer column)
    {
        column.AddChild(Caps("Start a new run on", 13, TextMuted, spacing: 3));
        var history = ReadSeedHistory();
        var latest = history.Values.MaxBy(seed => seed.Latest.StartTime)?.Latest;
        int playedLast = ApSeededRun.NumberOf(_seeds, latest?.RunSeed) ?? 1;

        Button? focus = null;
        for (int i = 0; i < _seeds.Count; i++)
        {
            int number = i + 1;
            history.TryGetValue(_seeds[i], out var seedHistory);
            var card = CreateCard(SeedCardContent(number, _seeds[i], seedHistory, latest != null && number == playedLast),
                SeedCardHeight, Gold);
            card.AddThemeStyleboxOverride("normal", Box(Card, Gold.Darkened(0.3f), 12, 0f, borderWidth: 2));
            card.TooltipText = $"Seed {_seeds[i]}";
            card.Pressed += () => StartNewRun(number);
            column.AddChild(card);
            if (number == playedLast)
                focus = card;
        }
        return focus!;
    }

    private IReadOnlyDictionary<string, ApSeededRun.SeedHistory> ReadSeedHistory()
    {
        try
        {
            return ApSeededRun.HistoryFor(_character);
        }
        catch (Exception ex)
        {
            // The seeds still start without their history.
            LogUtility.Warn($"Could not read Seeded Run history: {ex.Message}");
            return new Dictionary<string, ApSeededRun.SeedHistory>();
        }
    }

    private static Control SeedCardContent(int number, string seed, ApSeededRun.SeedHistory? history, bool playedLast)
    {
        var box = VBox(4);
        var title = HBox(10);
        var name = Label($"Seed {number}", 24, Gold, bold: true);
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.AddChild(name);
        title.AddChild(Centered(Label($"…{ApRunRecapView.Tail(seed)}", 14, TextFaint)));
        box.AddChild(title);

        if (history == null)
        {
            box.AddChild(Label("Not played yet", 15, TextMuted));
            return box;
        }
        string runs = history.Runs == 1 ? "1 run" : $"{history.Runs} runs";
        string won = history.Won ? " · won" : "";
        box.AddChild(Label($"{runs} · best floor {history.BestFloor}{won}", 15, TextMuted));
        box.AddChild(Label(LastRun(history.Latest) + (playedLast ? " · played last" : ""), 14, TextFaint));
        return box;
    }

    private static string LastRun(ApRunGraphLog log)
    {
        int floor = Math.Max(1, log.FurthestFloor);
        return log.Outcome switch
        {
            ApRunOutcome.Won => "Last run: won",
            ApRunOutcome.Lost => $"Last run: died on floor {floor}",
            _ => $"Last run: left on floor {floor}",
        };
    }

    private void Cancel()
    {
        if (!_loading)
            NModalContainer.Instance?.Clear();
    }

    /// <summary>The checkpoints, one column per act in the order a run reaches them.</summary>
    private Control BuildCheckpoints()
    {
        var area = VBox(16);
        area.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        area.AddChild(CreateSectionHeading("Checkpoints",
            "Choose a checkpoint or start again. Existing checkpoints stay until you reach and overwrite them."));

        if (_list.Error != null)
        {
            area.AddChild(CreateLabel($"Cannot read checkpoints: {_list.Error}", 18, DeathText));
            return area;
        }

        var acts = HBox(18);
        acts.SizeFlagsVertical = SizeFlags.ExpandFill;
        area.AddChild(acts);
        foreach (var act in _list.Choices.GroupBy(choice => choice.Key[0]))
        {
            var column = VBox(10);
            column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            column.AddChild(Caps($"Act {act.Key}", 13, TextMuted, spacing: 3));
            foreach (var choice in act)
                column.AddChild(CheckpointCard(choice));
            acts.AddChild(column);
        }
        return area;
    }

    private Control CheckpointCard(CheckpointChoice choice)
    {
        var snapshot = choice.Snapshot;
        var player = choice.Summary?.Players.FirstOrDefault();
        var content = VBox(10);

        var top = HBox(12);
        top.AddChild(RoomIcon(choice, dim: snapshot == null));
        var names = VBox(0);
        names.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        names.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        names.AddChild(Label(Title(choice.Key), 19, snapshot == null ? TextMuted : Text, bold: true));
        string detail = snapshot == null ? "Not reached yet"
            : $"Floor {snapshot.Floor} · saved {FormatSaved(snapshot.SavedAt)}";
        names.AddChild(Label(detail, 13, TextFaint));
        top.AddChild(names);
        if (ApSeededRun.NumberOf(_seeds, choice.Summary?.RunSeed) is int seedNumber)
            top.AddChild(Centered(ApRunRecapView.Pill($"Seed {seedNumber}", Gold)));
        content.AddChild(top);

        if (player != null)
        {
            content.AddChild(CreateHpBar(player.Hp, player.MaxHp));
            var stats = HBox(14);
            stats.AddChild(Centered(Label($"{player.Gold} gold", 14, Gold)));
            stats.AddChild(Centered(Label($"{player.DeckSize} cards", 14, TextMuted)));
            var relics = CreateRelicStrip(player.Relics, 5, 24f);
            relics.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            relics.Alignment = BoxContainer.AlignmentMode.End;
            stats.AddChild(relics);
            content.AddChild(stats);
        }

        var card = CreateCard(content, CheckpointHeight, Progression);
        card.Disabled = snapshot == null;
        if (card.Disabled)
            card.FocusMode = FocusModeEnum.None;
        card.TooltipText = snapshot != null ? $"Saved {snapshot.SavedAt.ToLocalTime():g}" : "No checkpoint recorded.";
        card.Pressed += () => { if (!_loading && _list.BankKey != null) _ = Load(_list.BankKey, choice.Key); };
        return card;
    }

    private static string Title(string key) => key[2..] switch
    {
        "ancient" => "Initial Ancient",
        "boss" => "Boss defeated",
        "campfire" => "Pre-boss Campfire",
        _ => "Treasure",
    };

    /// <summary>
    /// The room the checkpoint was saved in, read from the saved floors so a boss checkpoint shows
    /// that act's boss. A position not reached yet shows the room type's plain icon, if it has one.
    /// </summary>
    private static Control RoomIcon(CheckpointChoice choice, bool dim)
    {
        var (mapPoint, room) = choice.Key[2..] switch
        {
            "ancient" => (MapPointType.Ancient, RoomType.Event),
            "boss" => (MapPointType.Boss, RoomType.Boss),
            "campfire" => (MapPointType.RestSite, RoomType.RestSite),
            _ => (MapPointType.Treasure, RoomType.Treasure),
        };
        Texture2D? icon = choice.Summary?.Floors.LastOrDefault(floor => floor.MapPointType == mapPoint)?.Icon;
        if (icon == null && ImageHelper.GetRoomIconPath(mapPoint, room, null) is { } path && ResourceLoader.Exists(path))
            icon = PreloadManager.Cache.GetCompressedTexture2D(path);

        var frame = ApRunRecapView.Panel(Card.Darkened(0.25f), Card.Darkened(0.25f), 10, 4f);
        frame.CustomMinimumSize = new Vector2(48f, 48f);
        frame.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        if (icon != null)
        {
            frame.AddChild(new TextureRect
            {
                Texture = icon,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                Modulate = dim ? new Color(1f, 1f, 1f, 0.3f) : Colors.White,
            });
        }
        return frame;
    }

    /// <summary>Starts a fresh run, on Seeded Run's seed <paramref name="seedNumber"/> when it is given.</summary>
    private void StartNewRun(int? seedNumber)
    {
        if (_loading) return;
        if (!ArchipelagoClient.CanSelectCharacter(_screen.Lobby.LocalPlayer.character, out string reason))
        { NotificationUtility.ShowRawText(reason); return; }
        if (seedNumber is int number)
            ApSeededRun.Choose(number);
        NModalContainer.Instance?.Clear();
        _screen.Lobby.SetReady(ready: true);
    }

    private Task Load(SingleplayerCheckpointBank.BankKey bankKey, string key) => RunLoad(
        () => ApSingleplayerSaves.Load(bankKey, key),
        $"local AP checkpoint {bankKey.Character}/{key}",
        ex => $"Could not load checkpoint: {ex.Message}. Saved checkpoints were preserved.");

    private Task LoadRemote(SingleplayerCheckpointBank.BankKey bankKey) => RunLoad(
        () => ApSingleplayerSaves.LoadRemote(bankKey),
        $"remote AP checkpoint {bankKey.Character}",
        ex => $"Could not load remote save: {ex.Message}");

    private async Task RunLoad(Func<Task> load, string description, Func<Exception, string> failureNotice)
    {
        _loading = true;
        NModalContainer.Instance?.Clear();
        try
        {
            await load();
        }
        catch (Exception ex)
        {
            LogUtility.Error($"Failed to load {description}: {ex}");
            NotificationUtility.ShowRawText(failureNotice(ex));
            // Setup may have partially initialized the native run. Return through its cleanup
            // with AP ownership still active, instead of allowing a second setup on stale state.
            if (ApSingleplayerSaves.IsHandlingSingleplayerRun)
                if (MegaCrit.Sts2.Core.Nodes.NGame.Instance is { } game)
                    await game.ReturnToMainMenuAfterRun();
        }
        finally { _loading = false; }
    }
}
