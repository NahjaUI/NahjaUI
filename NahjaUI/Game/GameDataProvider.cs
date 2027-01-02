using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.JobGauge.Enums;
using GaugeCardType = Dalamud.Game.ClientState.JobGauge.Enums.CardType;
using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Party;
using Dalamud.Game.ClientState.Statuses;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;

namespace NahjaUI.Game;

/// <summary>
/// The ONLY place where NahjaUI reads game data from Dalamud.
/// Once per frame it builds a <see cref="GameSnapshot"/>; modules read <see cref="Current"/> and nothing else.
/// If a game patch breaks something, this is the file to fix.
/// </summary>
internal sealed class GameDataProvider : IDisposable
{
    private long frame;
    private int consecutiveErrors;

    // The sections of the snapshot that failed to read in the frame being built, and the ones already logged (one log line per failure, not one per frame).
    private readonly HashSet<string> failedNow = new();
    private readonly HashSet<string> failedLogged = new();
    private readonly HashSet<string> knownSections = new();

    /// <summary>The names of the sections of the snapshot that have been read so far (the plugin checks the health of each one every frame).</summary>
    public IReadOnlyCollection<string> KnownSections => knownSections;

    private static readonly HashSet<string> AllFailed = new() { GameSnapshot.AllSections };

    // The game only refreshes the remaining time of many statuses every few seconds (the ones of other players, for example).
    // To show a smooth countdown, the first time a given value is seen is remembered and the time that has passed since then
    // is taken off. When the game sends a new value, it wins. Key = (unit, status, who applied it).
    private Dictionary<(uint Unit, uint Status, uint Source), (float Reported, long Stamp)> statusClock = new();
    private Dictionary<(uint Unit, uint Status, uint Source), (float Reported, long Stamp)> nextStatusClock = new();

    // Your chocobo companion: found by scanning the object table now and then (not every frame), then looked up by id.
    private uint chocoboId;
    private long nextChocoboSearchFrame;
    private uint petId;
    private long nextPetSearchFrame;
    private long lastPetFrame;

    // Cooldowns are only read for the actions someone asked for.
    private readonly HashSet<uint> watchedActions = new();
    private readonly HashSet<uint> alwaysWatchedActions = new();
    private static readonly IReadOnlyDictionary<uint, CooldownSnapshot> NoCooldowns = new Dictionary<uint, CooldownSnapshot>();

    /// <summary>Set by the nameplate module every frame: the plates are only read while someone wants them.</summary>
    public bool WantNamePlates { get; set; }

    /// <summary>Set by the enmity list every frame it is on: the provider reads the game's enmity list only then.</summary>
    public bool WantEnmityList { get; set; }

    /// <summary>The snapshot of the latest frame. Never null.</summary>
    public GameSnapshot Current { get; private set; } = GameSnapshot.Empty;

    /// <summary>How long building the last snapshot took, in milliseconds.</summary>
    public double LastBuildMs { get; private set; }

    /// <summary>Message of the last error while building the snapshot, or null if all is well.</summary>
    public string? LastError { get; private set; }

    public GameDataProvider()
    {
        Plugin.Framework.Update += OnUpdate;
    }

    /// <summary>
    /// Says which actions to read cooldowns for. Call it every frame with the actions that are needed right now;
    /// the cooldowns then appear in the next snapshot.
    /// </summary>
    public void SetWatchedActions(IEnumerable<uint> actionIds)
    {
        watchedActions.Clear();

        foreach (var id in actionIds)
            watchedActions.Add(id);

        foreach (var id in alwaysWatchedActions)
            watchedActions.Add(id);
    }

    /// <summary>
    /// Asks for the cooldowns of these actions for as long as the plugin runs, whatever the trackers ask for (an aura that reads the form of a button
    /// has no tracker that watches it).
    /// </summary>
    public void WatchAlways(IEnumerable<uint> actionIds)
    {
        foreach (var id in actionIds)
        {
            alwaysWatchedActions.Add(id);
            watchedActions.Add(id);
        }
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
    }

    private void OnUpdate(IFramework framework)
    {
        var start = Stopwatch.GetTimestamp();

        try
        {
            Current = Build();
            consecutiveErrors = 0;
            LastError = null;
        }
        catch (Exception ex)
        {
            // One failing frame must never break the plugin: show an empty snapshot and log the first error only.
            Current = GameSnapshot.Empty with { Frame = frame, FailedSections = AllFailed };
            LastError = ex.Message;

            consecutiveErrors++;
            if (consecutiveErrors == 1)
                Plugin.Log.Error(ex, "NahjaUI: failed to build the game snapshot.");
        }

        LastBuildMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // Reads one section of the snapshot on its own. If the read fails (a game update moved something), only that section stays empty and
    // the rest of the snapshot is built as usual. The failure is remembered for this frame (GameSnapshot.Failed) and logged once.
    private T Section<T>(string name, Func<T> read, T fallback)
    {
        knownSections.Add(name);
        try
        {
            var value = read();
            if (failedLogged.Count > 0)
                failedLogged.Remove(name);
            return value;
        }
        catch (Exception ex)
        {
            failedNow.Add(name);
            if (failedLogged.Add(name))
                Plugin.Log.Error(ex, $"NahjaUI: failed to read the '{name}' section of the game snapshot.");
            return fallback;
        }
    }

    private GameSnapshot Build()
    {
        frame++;
        failedNow.Clear();

        var localPlayer = Plugin.ObjectTable.LocalPlayer;
        if (localPlayer is null || !Plugin.PlayerState.IsLoaded)
        {
            statusClock.Clear();
            return GameSnapshot.Empty with { Frame = frame };
        }

        nextStatusClock.Clear();

        var target = Plugin.TargetManager.Target;

        // The game's option to show the party list while alone (the name says "off": 0 means it is shown).
        // It can live in the UI control options or in the UI config ones depending on the game version: both are asked.
        var soloRaw = Section("solo option", () =>
        {
            if (Plugin.GameConfig.UiControl.TryGet("PartyListSoloOff", out uint rawValue))
                return (int)rawValue;
            if (Plugin.GameConfig.UiConfig.TryGet("PartyListSoloOff", out uint rawConfigValue))
                return (int)rawConfigValue;
            return -1;
        }, -1);

        var soloShown = soloRaw == 0;

        // The chocobo companion, out or not (the list of the game only shows it in a party; the trackers count it as a party member).
        var companion = Section<IBattleNpc?>("companion", () => FindChocobo(localPlayer), null);

        // Whether the player has a pet out (for the trigger "You have no pet out" of the trackers).
        var petOut = Section("pet", () => FindPet(localPlayer), true);

        var context = Section("context", () => new ContextSnapshot(
            Plugin.ClientState.TerritoryType,
            Plugin.Condition[ConditionFlag.InCombat],
            Plugin.Condition[ConditionFlag.BoundByDuty],
            Plugin.PartyList.Length,
            soloShown,
            soloRaw,
            Plugin.ClientState.IsPvP,
            Plugin.ClientState.IsPvPExcludingDen,
            localPlayer.StatusFlags.HasFlag(StatusFlags.WeaponOut),
            companion is not null,
            petOut,
            IsOwnLevelSynced()), ContextSnapshot.None);

        // The player is the base of everything: if it cannot be read, the whole snapshot stays empty (see OnUpdate).
        var player = WithGaugeStatuses(ToUnit(localPlayer));
        var targetUnit = Section("target", () => ToUnit(target), null);

        var snapshot = new GameSnapshot(
            true,
            player,
            targetUnit,
            Section("focus", () => ToUnit(Plugin.TargetManager.FocusTarget), null),
            Section("target of target", () => ToUnit(TargetOfTarget(target, localPlayer)), null),
            Section<IReadOnlyList<UnitSnapshot>>("party", BuildParty, Array.Empty<UnitSnapshot>()),
            context,
            Section<IReadOnlyDictionary<uint, CooldownSnapshot>>("cooldowns", BuildCooldowns, new Dictionary<uint, CooldownSnapshot>()),
            frame,
            Section("white mage gauge", () => BuildWhiteMageGauge(player), null),
            Section("warrior gauge", () => BuildWarriorGauge(player), null),
            Section("chocobo", () => BuildChocobo(soloShown, companion), null),
            Section<IReadOnlyList<NamePlateSnapshot>?>("nameplates", BuildNamePlates, null),
            Section("paladin gauge", () => BuildPaladinGauge(player), null),
            Section<ComboSnapshot?>("combo", BuildCombo, null),
            Section<IReadOnlyList<EnemyEntrySnapshot>?>("enmity list", () => BuildEnmityList(localPlayer), null),
            Section("red mage gauge", () => BuildRedMageGauge(player), null),
            Section("limit break", () => BuildLimitBreak(context), null),
            Section("frontline", () => BuildFrontlineGauge(context), null),
            Section("dark knight gauge", () => BuildDarkKnightGauge(player), null),
            Section("gunbreaker gauge", () => BuildGunbreakerGauge(player), null),
            Section("scholar gauge", () => BuildScholarGauge(player), null),
            Section("astrologian gauge", () => BuildAstrologianGauge(player), null),
            Section("sage gauge", () => BuildSageGauge(player), null),
            Section("extra gauge", () => BuildExtraGauge(player, targetUnit), null),
            Section<GcdSnapshot?>("gcd", BuildGcd, null),
            Section<IReadOnlyList<UnitSnapshot?>?>("alliance", BuildAlliance, null),
            Section<string?>("alliance letters", BuildAllianceLetters, null),
            Section("own alliance letter", BuildOwnAllianceLetter, '\0'),
            failedNow.Count > 0 ? new HashSet<string>(failedNow) : null);

        // The statuses seen this frame are the ones to remember for the next one.
        (statusClock, nextStatusClock) = (nextStatusClock, statusClock);
        return snapshot;
    }

    // The colour of your chocobo as the game has it now (its dye, "Current Color" in the Companion window), or null when unknown.
    // It is read from the game's own data: the dye id of the companion and the colour of that dye in the Stain sheet.
    public Vector4? ChocoboColor { get; private set; }

    private byte lastChocoboStain = byte.MaxValue;

    /// <summary>The seconds that your chocobo companion has left out (the game's own timer), or 0 when the game does not say.</summary>
    public float ChocoboSecondsLeft { get; private set; }

    // Is the level of the player synced down (duty, FATE...)? The game only tells it about the player himself.
    private static unsafe bool IsOwnLevelSynced()
    {
        var state = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        return state != null && state->IsLevelSynced;
    }

    private unsafe void ReadChocoboColor()
    {
        byte stain;
        try
        {
            var state = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance();
            if (state == null)
                return;

            stain = state->Buddy.CompanionInfo.CurrentColorStainId;
            ChocoboSecondsLeft = Math.Max(0f, state->Buddy.CompanionInfo.TimeLeft);
        }
        catch
        {
            return;
        }

        if (stain == lastChocoboStain)
            return;

        lastChocoboStain = stain;
        ChocoboColor = null;

        if (stain != 0 && Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Stain>().TryGetRow(stain, out var row) && row.Color != 0)
        {
            var rgb = row.Color;
            ChocoboColor = new Vector4(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
        }
    }

    // Whether the player has a pet out: any pet of the game's object table owned by the player (Carbuncle, a demi-summon, the fairy... whatever its name). Looked for now and then,
    // and when it is not there it still counts for two seconds, so the change between Carbuncle and a demi-summon does not flash the warning.
    private bool FindPet(IGameObject localPlayer)
    {
        if (petId != 0 && Plugin.ObjectTable.SearchByEntityId(petId) is IBattleNpc known &&
            known.BattleNpcKind == BattleNpcSubKind.Pet && known.OwnerId == localPlayer.EntityId)
        {
            lastPetFrame = frame;
            return true;
        }

        if (frame >= nextPetSearchFrame)
        {
            nextPetSearchFrame = frame + 30;
            petId = 0;

            foreach (var gameObject in Plugin.ObjectTable)
            {
                if (gameObject is IBattleNpc npc && npc.BattleNpcKind == BattleNpcSubKind.Pet && npc.OwnerId == localPlayer.EntityId)
                {
                    petId = npc.EntityId;
                    lastPetFrame = frame;
                    return true;
                }
            }
        }

        return frame - lastPetFrame < 120;
    }

    // Your chocobo companion, or null when it is not out. Looked for by scanning the object table now and then, whatever the party list shows.
    private IBattleNpc? FindChocobo(IGameObject localPlayer)
    {
        if (chocoboId != 0 && Plugin.ObjectTable.SearchByEntityId(chocoboId) is IBattleNpc known &&
            known.BattleNpcKind == BattleNpcSubKind.Buddy && known.OwnerId == localPlayer.EntityId)
        {
            return known;
        }

        if (frame >= nextChocoboSearchFrame)
        {
            // Not found: look again in about half a second.
            nextChocoboSearchFrame = frame + 30;
            chocoboId = 0;

            foreach (var gameObject in Plugin.ObjectTable)
            {
                if (gameObject is IBattleNpc npc && npc.BattleNpcKind == BattleNpcSubKind.Buddy && npc.OwnerId == localPlayer.EntityId)
                {
                    chocoboId = npc.EntityId;
                    return npc;
                }
            }
        }

        return null;
    }

    // Your chocobo companion as the game shows it at the end of its party list: only while in a party (or alone, when the game is set to show the list alone).
    private UnitSnapshot? BuildChocobo(bool soloShown, IBattleNpc? chocobo)
    {
        if (Plugin.PartyList.Length == 0 && !soloShown)
            return null;

        ReadChocoboColor();

        // ToUnit already gives the chocobo its streamer-mode name and its own color (it does it wherever the chocobo shows: party list, target, focus...).
        var unit = chocobo is null ? null : ToUnit(chocobo);
        return unit is null ? null : unit with { IsCompanion = true };
    }

    // The units that have a plate in the game, with the screen position of the point above their head.
    // The game keeps its plates in two lists with the same order: the numbers (kind, entity id) and the 3D objects (world position).
    private unsafe IReadOnlyList<NamePlateSnapshot> BuildNamePlates()
    {
        var result = new List<NamePlateSnapshot>();
        if (!WantNamePlates)
            return result;

        var uiModule = UIModule.Instance();
        if (uiModule == null)
            return result;

        var ui3d = uiModule->GetUI3DModule();
        var numbers = NamePlateNumberArray.Instance();
        if (ui3d == null || numbers == null)
            return result;

        var count = Math.Min(Math.Min(numbers->ActiveNamePlateCount, ui3d->NamePlateObjectInfoCount), 50);

        // In this version of the game structures, the per plate data is a Span: it is read by index.
        var plateData = numbers->ObjectData;

        var currentTarget = Plugin.TargetManager.Target;

        for (var i = 0; i < count; i++)
        {
            var kind = plateData[i].NamePlateKind;
            var isEnemy = kind == UIObjectKind.BattleNpcEnemy;
            var isPlayer = kind == UIObjectKind.PlayerCharacter;

            // Characters of the fight keep the old check: 0xE0000000 is how the game marks an empty plate. Objects can have no
            // entity id at all, so they are found through the object the plate points to.
            var entityId = plateData[i].EntityId;
            if ((isEnemy || isPlayer) && (entityId == 0 || entityId == 0xE0000000))
                continue;

            var info = ui3d->NamePlateObjectInfoPointers[i].Value;
            if (info == null || info->GameObject == null)
                continue;

            var gameObject = Plugin.ObjectTable.CreateObjectReference((nint)info->GameObject);
            if (gameObject is null)
                continue;

            var name = gameObject is IBattleNpc { BattleNpcKind: BattleNpcSubKind.Buddy }
                ? StreamerMode.CompanionName(CleanName(gameObject.Name.ToString()))
                : StreamerMode.Name(CleanName(gameObject.Name.ToString()), isPlayer, gameObject.EntityId);
            if (string.IsNullOrWhiteSpace(name))
                continue;

            // The game gives the plate position as screen coordinates from -1 to 1 (checked with the log: x 0 is the middle of
            // the screen and y 0.43 is a bit above the middle). The z value is the depth: not positive means behind the camera.
            var point = info->NamePlatePos;
            if (point.Z <= 0f || MathF.Abs(point.X) > 1.2f || MathF.Abs(point.Y) > 1.2f)
                continue;

            var scale = Math.Clamp(plateData[i].Scale / 100f, 0f, 1f);
            var isTarget = currentTarget is not null && currentTarget.GameObjectId == gameObject.GameObjectId;
            var ndc = new Vector2(point.X, point.Y);

            if (gameObject is IBattleChara chara)
            {
                if (isEnemy && chara.IsDead)
                    continue;

                // Players: you, the people of your party, or anyone else (a hostile player, as in PvP, counts as an enemy).
                // Other fighting characters (pets, chocobo, friendly battle NPCs) are Friendly.
                var relation = isEnemy ? NamePlateRelation.Enemy : isPlayer ? PlayerRelation(chara) : NamePlateRelation.Friendly;
                result.Add(new NamePlateSnapshot(chara.EntityId, name, chara.Level, chara.CurrentHp, chara.MaxHp, ndc, scale, ToCast(chara), relation, chara.GameObjectId, isTarget, ToStatuses(chara.EntityId, chara.StatusList)));
            }
            else
            {
                // No HP: a plate of text only.
                result.Add(new NamePlateSnapshot(gameObject.EntityId, name, 0, 0, 0, ndc, scale, null, NamePlateRelation.Other, gameObject.GameObjectId, isTarget));
            }
        }

        return result;
    }

    /// <summary>Who a player plate belongs to (also used by the plate module to know which game plates to leave alone).</summary>
    internal static NamePlateRelation PlayerRelation(IGameObject gameObject)
    {
        if (gameObject is IBattleChara chara && chara.StatusFlags.HasFlag(StatusFlags.Hostile))
            return NamePlateRelation.EnemyPlayer;

        if (Plugin.ObjectTable.LocalPlayer is { } me && me.EntityId == gameObject.EntityId)
            return NamePlateRelation.Self;

        if (IsInParty(gameObject.EntityId))
            return NamePlateRelation.Party;

        // In a PvP match the hostile flag is not always on an enemy player: the game's own check of an attack (the way the frames tell an enemy) says who he is.
        // Only there, so a city full of players is never checked one by one.
        if (Plugin.ClientState.IsPvPExcludingDen && ReachCheck.IsEnemy(gameObject.EntityId))
            return NamePlateRelation.EnemyPlayer;

        return NamePlateRelation.OtherPlayer;
    }

    private static bool IsInParty(uint entityId)
    {
        foreach (var member in Plugin.PartyList)
        {
            if (member.EntityId == entityId)
                return true;
        }

        return false;
    }

    // The enemies of the game's own enmity list (the ones that are fighting you, up to 8), with who each one is attacking.
    private unsafe IReadOnlyList<EnemyEntrySnapshot> BuildEnmityList(IGameObject localPlayer)
    {
        var result = new List<EnemyEntrySnapshot>();
        if (!WantEnmityList)
            return result;

        // The game fills the data of its list only while its own list is on: the module turns that option on when it is off.
        var numbers = EnemyListNumberArray.Instance();
        if (numbers == null)
            return result;

        var count = Math.Clamp(numbers->EnemyCount, 0, 8);
        var enemies = numbers->Enemies;

        for (var i = 0; i < count; i++)
        {
            var entityId = (uint)enemies[i].EntityId;
            if (entityId == 0 || entityId == 0xE0000000)
                continue;

            if (Plugin.ObjectTable.SearchByEntityId(entityId) is not IBattleChara chara || chara.IsDead)
                continue;

            var unit = ToUnit(chara);
            if (unit is null)
                continue;

            result.Add(new EnemyEntrySnapshot(
                unit with { IsHostile = true },
                chara.TargetObjectId == localPlayer.GameObjectId,
                enemies[i].ActiveInList ? 1 : 0,
                enemies[i].LockedInList ? 1 : 0,
                chara.IsTargetable ? 1 : 0));
        }

        return result;
    }

    // The game puts its own symbols into some names (in PvP, the marks beside enemy players): they are characters of the game's
    // private area, which our fonts do not have and draw as "?". They are taken out.
    private static string CleanName(string name)
    {
        var hasPrivate = false;
        foreach (var c in name)
        {
            if (c >= '\uE000' && c <= '\uF8FF')
            {
                hasPrivate = true;
                break;
            }
        }

        if (!hasPrivate)
            return name;

        return string.Concat(name.Where(c => c < '\uE000' || c > '\uF8FF')).Trim();
    }

    // The White Mage gauge (class job 24). Nobody else has one, and the game only fills it for White Mages.
    private const uint WhiteMageJobId = 24;

    private static WhiteMageGaugeSnapshot? BuildWhiteMageGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != WhiteMageJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<WHMGauge>();

        // The lilies come with Afflatus Solace (level 52) and the blood lilies with Afflatus Misery (level 74): each row appears once its action is learned.
        return new WhiteMageGaugeSnapshot(gauge.Lily, gauge.BloodLily, Math.Max((short)0, gauge.LilyTimer),
            GaugeLearned(player, WhiteMageJobId, "Afflatus Solace"), GaugeLearned(player, WhiteMageJobId, "Afflatus Misery"));
    }

    // The Warrior gauge. Warrior is class job 21 (Marauder, its first class, is 3 and has no Beast Gauge).
    private const uint WarriorJobId = 21;

    private static WarriorGaugeSnapshot? BuildWarriorGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != WarriorJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<WARGauge>();
        return new WarriorGaugeSnapshot(gauge.BeastGauge);
    }

    // The combo of the game: the last action of the chain you used and the time left to continue it.
    private static unsafe ComboSnapshot BuildCombo()
    {
        var actionManager = ActionManager.Instance();
        if (actionManager == null)
            return ComboSnapshot.None;

        var combo = actionManager->Combo;
        return combo.Timer > 0f ? new ComboSnapshot(combo.Action, combo.Timer) : ComboSnapshot.None;
    }

    // The gauge of the game's Frontline window (PvP). Read from the values the game gives that window (value 3 is the number on
    // the gauge, value 4 its maximum). The window's visibility is NOT used: when ours
    // is drawn the game's window is switched off, and the values are still there.
    private static unsafe FrontlineGaugeSnapshot? BuildFrontlineGauge(ContextSnapshot context)
    {
        if (!context.InPvPMatch)
            return null;

        var pointer = Plugin.GameGui.GetAddonByName("PvPFrontlineGauge");
        if (pointer.IsNull)
            return null;

        var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)pointer.Address;
        if (addon->AtkValuesCount < 5)
            return null;

        var value = addon->AtkValues[3].UInt;
        var max = addon->AtkValues[4].UInt;
        return new FrontlineGaugeSnapshot(value, max == 0 ? 100u : max);
    }

    // How many bars the game's own Limit Break window shows (0 when it cannot be read). The window may be hidden: its nodes are still kept up to date.
    private static unsafe int NativeLimitBreakBars()
    {
        var pointer = Plugin.GameGui.GetAddonByName("_LimitBreak");
        if (pointer.IsNull)
            return 0;

        var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)pointer.Address;
        var bars = 0;
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node != null && (int)node->Type >= 1000 && (node->NodeFlags & FFXIVClientStructs.FFXIV.Component.GUI.NodeFlags.Visible) != 0)
                bars++;
        }

        return bars;
    }

    // The Limit Break gauge (units gathered, units per bar), in PvE (the party's) and in PvP (the team's, read the same way); null when the game has none.
    private static unsafe LimitBreakSnapshot? BuildLimitBreak(ContextSnapshot context)
    {
        var controller = FFXIVClientStructs.FFXIV.Client.Game.UI.LimitBreakController.Instance();
        // BarCount is how many bars the game gives the party right now (0 when there is no limit break to gather: alone, for example).
        if (controller == null || controller->BarUnits == 0 || controller->BarCount == 0)
            return null;

        // The bars the content has (2 in Occult Crescent, 3 in an alliance raid): the game keeps one component node per bar visible in its own
        // window (_LimitBreak). The controller's BarCount is only how many bars the units reach, so it is the fallback.
        var bars = NativeLimitBreakBars();
        if (bars == 0)
            bars = (int)controller->BarCount;

        return new LimitBreakSnapshot(controller->CurrentUnits, controller->BarUnits, bars);
    }

    // Statuses that the game keeps only in the job gauge (they are not in the status list): they are added here as a status of the player, with the time of the
    // gauge, so a tracker reads them like any other status. If the game does list the status itself, nothing is added.
    // Darkside (751): the Dark Knight gauge holds its time (in milliseconds).
    private const uint DarksideStatusId = 751;

    private static UnitSnapshot? WithGaugeStatuses(UnitSnapshot? player)
    {
        if (player is null || player.JobId != DarkKnightJobId)
            return player;

        var darksideMs = Plugin.JobGauges.Get<DRKGauge>().DarksideTimeRemaining;
        if (darksideMs == 0 || player.Statuses.Any(status => status.Id == DarksideStatusId))
            return player;

        var statuses = new List<StatusSnapshot>(player.Statuses.Count + 1);
        statuses.AddRange(player.Statuses);
        statuses.Add(new StatusSnapshot(DarksideStatusId, player.EntityId, darksideMs / 1000f, 0));
        return player with { Statuses = statuses };
    }

    // The Dark Knight gauge. Dark Knight is class job 32 (it has no earlier class).
    private const uint DarkKnightJobId = 32;

    private static DarkKnightGaugeSnapshot? BuildDarkKnightGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != DarkKnightJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<DRKGauge>();
        return new DarkKnightGaugeSnapshot(gauge.Blood, gauge.DarksideTimeRemaining, gauge.HasDarkArts, gauge.ShadowTimeRemaining,
            GaugeLearned(player, DarkKnightJobId, "Bloodspiller"), GaugeLearned(player, DarkKnightJobId, "Flood of Darkness"));
    }

    // The Gunbreaker gauge. Gunbreaker is class job 37.
    private const uint GunbreakerJobId = 37;

    private static GunbreakerGaugeSnapshot? BuildGunbreakerGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != GunbreakerJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<GNBGauge>();
        return new GunbreakerGaugeSnapshot(gauge.Ammo);
    }

    // The Scholar gauge. Scholar is class job 28.
    private const uint ScholarJobId = 28;

    private static ScholarGaugeSnapshot? BuildScholarGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != ScholarJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<SCHGauge>();
        return new ScholarGaugeSnapshot(gauge.Aetherflow, gauge.FairyGauge, (ushort)Math.Max((short)0, gauge.SeraphTimer));
    }

    // The Astrologian gauge. Astrologian is class job 33.
    private const uint AstrologianJobId = 33;

    private static AstrologianGaugeSnapshot? BuildAstrologianGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != AstrologianJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<ASTGauge>();
        var crown = gauge.DrawnCrownCard;
        var crownValue = crown == GaugeCardType.Lord ? (byte)1 : crown == GaugeCardType.Lady ? (byte)2 : (byte)0;
        return new AstrologianGaugeSnapshot(
            gauge.Card1 != GaugeCardType.None,
            gauge.Card2 != GaugeCardType.None,
            gauge.Card3 != GaugeCardType.None,
            gauge.ActiveDraw == DrawType.Umbral,
            crownValue);
    }

    // The Sage gauge. Sage is class job 40.
    private const uint SageJobId = 40;

    private static SageGaugeSnapshot? BuildSageGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != SageJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<SGEGauge>();
        return new SageGaugeSnapshot(gauge.Addersgall, gauge.AddersgallTimer, gauge.Addersting);
    }

    // ---------------------------------------------------------------- the generic gauges (melee, physical ranged and casters)

    // The longest value seen of a timer while it ran: the game gives the time left, not the total, and the bar needs the total.
    private readonly Dictionary<string, float> timerMax = new();

    private float RememberMax(string key, float value, float floor)
    {
        if (value <= 0f)
        {
            timerMax.Remove(key);
            return floor;
        }

        var max = MathF.Max(floor, MathF.Max(value, timerMax.GetValueOrDefault(key)));
        timerMax[key] = max;
        return max;
    }

    private static string Secs(float milliseconds) => ((int)MathF.Ceiling(milliseconds / 1000f)).ToString();

    private static GaugePartSnapshot Bar(string id, float value, float max, string? text = null, int variant = 0)
        => new(id, GaugePartKind.Bar, value, max, 0f, text, variant);

    private static GaugePartSnapshot Pips(string id, float count, int max, float partial = 0f, string? text = null, int variant = 0)
        => new(id, GaugePartKind.Pips, count, max, partial, text, variant);

    // A slot with a colour is lit (a slot row reads its lit slots from Highlights, see SlotsShown), -1 is off.
    private static GaugePartSnapshot Slots(string id, params int[] colors)
    {
        var lit = 0;
        for (var i = 0; i < colors.Length && i < 31; i++)
        {
            if (colors[i] >= 0)
                lit |= 1 << i;
        }

        return new(id, GaugePartKind.Slots, 0f, colors.Length, 0f, null, 0, colors, lit);
    }

    private ExtraGaugeSnapshot? BuildExtraGauge(UnitSnapshot? player, UnitSnapshot? target)
    {
        if (player is null)
            return null;

        GaugePartSnapshot[]? parts = player.JobId switch
        {
            20 => BuildMonk(),
            22 => BuildDragoon(player),
            30 => BuildNinja(),
            34 => BuildSamurai(),
            39 => BuildReaper(),
            41 => BuildViper(player),
            23 or 5 => BuildBard(player),
            31 => BuildMachinist(),
            38 => BuildDancer(player, Plugin.Condition[ConditionFlag.InCombat] || (Plugin.TargetManager.Target is { } enemy && ReachCheck.IsEnemy(enemy.EntityId))),
            25 or 7 => BuildBlackMage(player),    // Thaumaturge has the same gauge, with only what it has learned so far
            27 => BuildSummoner(player),
            42 => BuildPictomancer(player),
            _ => null
        };

        // Only the rows the player has unlocked (the Black Mage does this itself).
        // The Archer (5) uses the rows of the Bard (23): the ones of the job (songs) stay hidden until the Bard learns them.
        if (parts is not null && player.JobId is not (25 or 7))
        {
            var rowsJob = player.JobId == 5 ? 23u : player.JobId == 6 ? 24u : player.JobId;
            parts = parts.Where(part => !RowUnlockActions.TryGetValue((rowsJob, part.Id), out var action) || GaugeLearned(player, rowsJob, action)).ToArray();
        }

        // The Thaumaturge (7) uses the gauge of the Black Mage (25).
        return parts is null ? null : new ExtraGaugeSnapshot(player.JobId == 7 ? 25u : player.JobId == 5 ? 23u : player.JobId == 6 ? 24u : player.JobId, parts);
    }

    private static GaugePartSnapshot[] BuildMonk()
    {
        var gauge = Plugin.JobGauges.Get<MNKGauge>();

        // The Fury stacks of Dawntrail (they replaced Disciplined Fist, Demolish and the forms) are part of the gauge: one Opo-opo, one Raptor and up to two Coeurl.
        var opo = gauge.OpoOpoFury;
        var raptor = gauge.RaptorFury;
        var coeurl = gauge.CoeurlFury;

        // The index of the colour of the row for each chakra: 0 Opo-opo, 1 Raptor, 2 Coeurl. The names of the enum are used because
        // the numbers have changed between versions of Dalamud.
        static int Chakra(string name) => name.Contains("opo", StringComparison.OrdinalIgnoreCase) ? 0
            : name.Contains("raptor", StringComparison.OrdinalIgnoreCase) ? 1
            : name.Contains("coeurl", StringComparison.OrdinalIgnoreCase) ? 2
            : -1;

        // The two Nadi: a flags value written with names ("Lunar, Solar").
        var nadi = gauge.Nadi.ToString();
        var lunar = nadi.Contains("lunar", StringComparison.OrdinalIgnoreCase);
        var solar = nadi.Contains("solar", StringComparison.OrdinalIgnoreCase);
        if (!lunar && !solar && int.TryParse(nadi, out var raw) && raw != 0)
        {
            // A number without a name: both bits of the flags (lunar and solar), whichever pair of numbers this version uses.
            lunar = raw is 1 or 3 or 6 or 2;
            solar = raw is 2 or 3 or 6 or 4;
        }

        return new[]
        {
            Pips("chakra", gauge.Chakra, 5),
            Slots("blitz", Chakra(gauge.BeastChakra1.ToString()), Chakra(gauge.BeastChakra2.ToString()), Chakra(gauge.BeastChakra3.ToString())),
            Slots("nadi", lunar ? 0 : -1, solar ? 1 : -1),
            // Four slots: Opo-opo, Raptor and the two of Coeurl. The index of the colour is the same as the one of the Beast Chakra row.
            Slots("fury", opo > 0 ? 0 : -1, raptor > 0 ? 1 : -1, coeurl > 0 ? 2 : -1, coeurl > 1 ? 2 : -1)
        };
    }

    private static GaugePartSnapshot[] BuildDragoon(UnitSnapshot player)
    {
        var gauge = Plugin.JobGauges.Get<DRGGauge>();
        float life = gauge.IsLOTDActive ? Math.Max((short)0, gauge.LOTDTimer) : 0f;

        // Life of the Dragon is the upgrade of Blood of the Dragon (level 70 and its quest, the one that gives Nastrond): same timer, another colour (0 red, 1 cyan).
        var variant = GaugeLearned(player, 22, "Nastrond") ? 0 : 1;

        return new[]
        {
            Bar("lotd", life, 20000f, life > 0f ? Secs(life) : null, variant),
            Pips("focus", gauge.FirstmindsFocusCount, 2)
        };
    }

    private static GaugePartSnapshot[] BuildNinja()
    {
        var gauge = Plugin.JobGauges.Get<NINGauge>();
        return new[]
        {
            Bar("ninki", gauge.Ninki, 100f, gauge.Ninki.ToString(), gauge.Ninki >= 50 ? 1 : 0),
            Pips("kazematoi", gauge.Kazematoi, 5)
        };
    }

    private static GaugePartSnapshot[] BuildSamurai()
    {
        var gauge = Plugin.JobGauges.Get<SAMGauge>();
        return new[]
        {
            Bar("kenki", gauge.Kenki, 100f, gauge.Kenki.ToString()),
            Slots("sen", gauge.HasSetsu ? 0 : -1, gauge.HasGetsu ? 1 : -1, gauge.HasKa ? 2 : -1),
            Pips("meditation", gauge.MeditationStacks, 3)
        };
    }

    // The five diamonds of the Death Gauge: the Lemure Shroud stacks in colour 1 (cyan), then the Void Shroud in colour 2 (magenta), the rest empty.
    private static GaugePartSnapshot DeathGauge(int lemure, int voidShroud, string? text)
    {
        const int Slots = 5;
        var colors = new int[Slots];
        var lit = 0;

        for (var i = 0; i < Slots; i++)
        {
            if (i < lemure)
            {
                colors[i] = 1;
                lit |= 1 << i;
            }
            else if (i < lemure + voidShroud)
            {
                colors[i] = 2;
                lit |= 1 << i;
            }
        }

        return new GaugePartSnapshot("shroud", GaugePartKind.Slots, 0f, Slots, 0f, text, 0, colors, lit);
    }

    private static GaugePartSnapshot[] BuildReaper()
    {
        var gauge = Plugin.JobGauges.Get<RPRGauge>();

        // While enshrouded the Shroud row is the Death Gauge: five diamonds with the seconds left, first the Lemure Shroud (cyan) and then the Void Shroud (magenta) that the
        // Lemure ones turn into when they are spent. Otherwise it is the Shroud gauge itself.
        var enshrouded = gauge.EnshroudedTimeRemaining > 0;
        return new[]
        {
            Bar("soul", gauge.Soul, 100f, gauge.Soul.ToString()),
            enshrouded
                ? DeathGauge(gauge.LemureShroud, gauge.VoidShroud, Secs(gauge.EnshroudedTimeRemaining))
                : Bar("shroud", gauge.Shroud, 100f, gauge.Shroud.ToString())
        };
    }

    // ---- Viper: the Vipersight row (the two blades of the game's gauge, as pairs of pips: starter, middle, finisher).
    // Which blade is lit comes from the game's own gauge (the addon of the Viper's job HUD keeps LeftGlow and RightGlow, the ones that light the swords);
    // the step of the combo comes from the last combo action; the colour is yellow until the third step, where it says the finisher
    // (Hunter's = flank, green; Swiftskin's = rear, red), because each middle button always opens the same side.
    private static uint steelFangsId, reavingFangsId, steelMawId, reavingMawId, huntersStingId, swiftskinsStingId, huntersBiteId, swiftskinsBiteId;
    private static bool viperIdsFound;

    // The colours of the row (see ExtraGauges): 0 starter / middle (yellow), 1 flank (green), 2 rear (red).
    // Two pips like the blades of the game's gauge: the lit side is the one the game lights; the colour changes with the step (the change back to yellow
    // after a finisher is what says the combo is over).
    private static GaugePartSnapshot BuildVipersight(UnitSnapshot player)
    {
        if (!viperIdsFound)
        {
            steelFangsId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Steel Fangs", 41);
            reavingFangsId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Reaving Fangs", 41);
            steelMawId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Steel Maw", 41);
            reavingMawId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Reaving Maw", 41);
            huntersStingId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Hunter's Sting", 41);
            swiftskinsStingId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Swiftskin's Sting", 41);
            huntersBiteId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Hunter's Bite", 41);
            swiftskinsBiteId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Swiftskin's Bite", 41);

            viperIdsFound = true;
        }

        var combo = BuildCombo();
        var action = combo.Timer > 0f ? combo.Action : 0u;
        var (left, right, _, read) = ReadVipersight();

        bool Is(uint id) => id != 0 && action == id;
        var afterMiddle = Is(huntersStingId) || Is(swiftskinsStingId) || Is(huntersBiteId) || Is(swiftskinsBiteId);
        var afterStarter = !afterMiddle && (Is(steelFangsId) || Is(reavingFangsId) || Is(steelMawId) || Is(reavingMawId));
        var stage = afterMiddle ? 2 : afterStarter ? 1 : 0;

        // The finisher side is known when the middle step is pressed: Hunter's = flank (green), Swiftskin's = rear (red). Before that, yellow.
        // The AoE combo (Maw, Bite) has no positionals: it is orange all along (colour 4).
        var inAoE = Is(steelMawId) || Is(reavingMawId) || Is(huntersBiteId) || Is(swiftskinsBiteId);
        var finishColour = Is(huntersStingId) ? 1 : Is(swiftskinsStingId) ? 2 : 0;

        // The blade the game lights: left = the first pip, right = the second. Both lit when the game lights none or both (or cannot be read).
        var highlights = !read || left == right ? 3 : left ? 1 : 2;

        // Two pips, like the blades of the game: yellow for the first two steps, green or red only on the third (the change back to yellow says the combo is over).
        var colour = inAoE ? 4 : stage == 2 ? finishColour : 0;

        // The combo of Vicewinder / Vicepit (the game's blades do not light for it, the log showed it): the left pip is the Hunter's side (Steel Fangs side, flank, green)
        // and the right pip the Swiftskin's side (Reaving Fangs side, rear, red). The state of the gauge says the coil that was used last: the other one is next.
        var vprGauge = Plugin.JobGauges.Get<VPRGauge>();

        // Reawaken: the pips become one per generation (the four Generations and Ouroboros, as many as the gauge started with); the ones left stay lit.
        var tribute = (int)vprGauge.AnguineTribute;
        if (tribute > 0)
        {
            if (tribute > anguineMax)
                anguineMax = tribute;

            var total = Math.Clamp(anguineMax, 1, 5);
            var slotColours = new int[total];
            Array.Fill(slotColours, 3);
            return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, total, 0f, null, 0, slotColours, (1 << Math.Min(tribute, total)) - 1);
        }

        anguineMax = 0;

        // Single target (Vicewinder): the coils have a positional, so the sides are light green (Hunter's, flank: colour 5) and light red (Swiftskin's, rear: colour 6),
        // lighter than the finishers of the normal combo so that both can be told apart. AoE (Vicepit): the Dens have no positional: violet (colour 7).
        // Left: Hunter's side; right: Swiftskin's side.
        var dread = vprGauge.DreadCombo;
        if (dread == DreadCombo.Dreadwinder)
            return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, 2, 0f, null, 0, new[] { 5, 6 }, 3);
        if (dread == DreadCombo.PitOfDread)
            return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, 2, 0f, null, 0, new[] { 7, 7 }, 3);
        if (dread == DreadCombo.HuntersCoil)
            return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, 2, 0f, null, 0, new[] { 5, 6 }, 2);
        if (dread == DreadCombo.SwiftskinsCoil)
            return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, 2, 0f, null, 0, new[] { 5, 6 }, 1);
        if (dread == DreadCombo.HuntersDen)
            return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, 2, 0f, null, 0, new[] { 7, 7 }, 2);
        if (dread == DreadCombo.SwiftskinsDen)
            return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, 2, 0f, null, 0, new[] { 7, 7 }, 1);

        return new GaugePartSnapshot("sight", GaugePartKind.Slots, 0f, 2, 0f, null, 0, new[] { colour, colour }, highlights);
    }

    // The two blades of the game's own Vipersight: the glows and the step it keeps in the addon of the Viper's job HUD. The addon may be hidden: its data is read anyway.
    private static unsafe (bool Left, bool Right, int Step, bool Read) ReadVipersight()
    {
        try
        {
            var pointer = Plugin.GameGui.GetAddonByName("JobHudRDB0");
            if (pointer.IsNull)
                return (false, false, -1, false);

            var addon = (FFXIVClientStructs.FFXIV.Client.UI.AddonJobHudRDB0*)pointer.Address;
            var data = addon->DataCurrent;
            return (data.LeftGlow, data.RightGlow, data.ComboStep, true);
        }
        catch
        {
            return (false, false, -1, false);
        }
    }

    private static uint readyToReawakenId;
    private static bool readyToReawakenFound;

    // The Serpent Offering bar: blue (Reawaken ready) with 50 or more, or while Ready to Reawaken (the free Reawaken that Serpent's Ire gives) is on, whatever the bar says.
    // While that buff is on the bar pulses in white and a second text counts its seconds down.
    private static GaugePartSnapshot BuildSerpentOffering(UnitSnapshot player, int offering, int coils = -1)
    {
        if (!readyToReawakenFound)
        {
            readyToReawakenId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Ready to Reawaken");
            readyToReawakenFound = true;
        }

        var seconds = 0f;
        if (readyToReawakenId != 0)
        {
            foreach (var status in player.Statuses)
            {
                if (status.Id == readyToReawakenId)
                {
                    seconds = Math.Max(seconds, status.RemainingTime);
                }
            }
        }

        var ready = offering >= 50 || seconds > 0f;
        var pulse = seconds > 0f ? 0.35f * (0.5f + 0.5f * MathF.Sin((float)(Environment.TickCount64 / 1000.0) * 4f)) : 0f;
        var text2 = seconds > 0f ? MathF.Ceiling(seconds).ToString() : null;

        return new GaugePartSnapshot("offering", GaugePartKind.Bar, offering, 100f, 0f, offering.ToString(), ready ? 1 : 0, Text2: text2, Flash: pulse, Text3: coils >= 0 ? coils.ToString() : null, Text3AtMax: coils >= (player.Level >= 88 ? 3 : 2));
    }
    private static int anguineMax;
    private static uint serpentTailId, twinfangId, twinbloodId;
    private static bool serpentActionsFound;

    // The game's own highlight ("the ants") of a button that changes with the combo: the highlight is asked for the form it has now and for the base one.
    private static unsafe bool IsHighlighted(uint baseId)
    {
        if (baseId == 0)
            return false;

        var manager = ActionManager.Instance();
        if (manager == null)
            return false;

        var current = manager->GetAdjustedActionId(baseId);
        return manager->IsActionHighlighted(ActionType.Action, current) || (current != baseId && manager->IsActionHighlighted(ActionType.Action, baseId));
    }

    // The button has turned into one of its follow-up forms (Twinfang into Twinfang Bite, Serpent's Tail into Death Rattle...): it can be used, with the ants or without them.
    private static unsafe bool IsActive(uint baseId)
    {
        if (baseId == 0)
            return false;

        var manager = ActionManager.Instance();
        return manager != null && manager->GetAdjustedActionId(baseId) != baseId;
    }

    // The row of the follow-up abilities: one slot each for Serpent's Tail, Twinfang and Twinblood, in that order.
    // The ones with the ants (the game's highlight) are the only ones lit; when none has the ants (the order of the Vicewinder combo was not the best one)
    // the ones that can be used are lit anyway; and when none can be used, no slot is lit.
    private static GaugePartSnapshot BuildSerpentActions()
    {
        if (!serpentActionsFound)
        {
            serpentTailId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Serpent's Tail", 41);
            twinfangId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Twinfang", 41);
            twinbloodId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Twinblood", 41);
            serpentActionsFound = true;
        }

        var lit = (IsHighlighted(serpentTailId) ? 1 : 0) | (IsHighlighted(twinfangId) ? 2 : 0) | (IsHighlighted(twinbloodId) ? 4 : 0);
        if (lit == 0)
            lit = (IsActive(serpentTailId) ? 1 : 0) | (IsActive(twinfangId) ? 2 : 0) | (IsActive(twinbloodId) ? 4 : 0);

        return new GaugePartSnapshot("ogcd", GaugePartKind.Slots, 0f, 3, 0f, null, 0, new[] { 0, 0, 0 }, lit);
    }

    private static GaugePartSnapshot[] BuildViper(UnitSnapshot player)
    {
        var gauge = Plugin.JobGauges.Get<VPRGauge>();

        // The Reawaken generations are in the Vipersight; the Serpent's Tail / Twinfang / Twinblood that can be used have their own row.
        // Rattling Coil holds 2 stacks until the trait Enhanced Viper's Rattle (level 88) makes it 3.
        // Both the pips row and the number on the Serpent Offering bar are given; the gauge draws one or the other (an option of the Serpent Offering row).
        return new[]
        {
            BuildVipersight(player),
            BuildSerpentActions(),
            Pips("coil", gauge.RattlingCoilStacks, player.Level >= 88 ? 3 : 2),
            BuildSerpentOffering(player, gauge.SerpentOffering, gauge.RattlingCoilStacks)
        };
    }

    private static GaugePartSnapshot[]? BuildBard(UnitSnapshot player)
    {
        // The Archer has no gauge of its own (and the DoTs are the usual trackers now).
        if (player.JobId != 23)
            return null;

        var gauge = Plugin.JobGauges.Get<BRDGauge>();

        // The names of the enum are the ones of the songs, whatever their numbers are.
        var name = gauge.Song.ToString();
        var variant = name.Contains("Minuet", StringComparison.Ordinal) ? 0
            : name.Contains("Ballad", StringComparison.Ordinal) ? 1
            : name.Contains("Paeon", StringComparison.Ordinal) ? 2
            : 3;

        float time = variant == 3 ? 0f : gauge.SongTimer;

        // The mark of the song is where to leave it to start the next one: with 3 seconds left in the Minuet and the Ballad, and with about 12 in the Paeon
        // (the guide of The Balance: 3-2 seconds the first two, 12-10 the Paeon).
        var leaveMark = variant == 2 ? 12f / 45f : 3f / 45f;

        // The flash of the Ballad is watched every frame, whatever song is playing.
        var flash = BalladProcFlash(variant == 1, gauge.Repertoire);

        // While the Wanderer's Minuet plays (the last song a Bard learns, so the three are learned) the three cells are the three stacks of Pitch Perfect: pale diamonds
        // for the stacks, red with 3 seconds left. The seconds the Minuet has left are written over the row, so over the middle pip. Colours 5 and 4 of the row.
        var parts = new List<GaugePartSnapshot>
        {
            variant == 0 && time > 0f
                ? Pips("song", gauge.Repertoire, 3, 0f, ((int)MathF.Ceiling(time / 1000f)).ToString(), time <= 3000f ? 4 : 5)
                : BardSongs(player, gauge, variant, time, leaveMark) with { Flash = flash }
        };

        // The colour of the Soul Voice says what Apex Arrow can do: under 20 it cannot be used (0, red), from 20 it can (1), and from 80, once Blast Arrow is
        // learned (level 86), it also grants Blast Arrow Ready (2).
        var soulVoice = gauge.SoulVoice;
        var soulColour = soulVoice < 20 ? 0 : soulVoice >= 80 && player.Level >= 86 ? 2 : 1;

        // The codas (one per song played, up to three: Radiant Finale spends them) are a number on the Soul Voice, only when there is one.
        var codas = gauge.Coda.Count(song => song.ToString() != "None");
        parts.Add(Bar("soulvoice", soulVoice, 100f, soulVoice.ToString(), soulColour) with { Text3 = codas > 0 ? codas.ToString() : null });
        return parts.ToArray();
    }

    // The three songs as cells (see the row "song" of the Bard): the ones learned, from left to right Minuet, Paeon and Ballad (the order of the keys F, D, S: the first one learned is on the right). A song that is playing empties in the 45
    // seconds it lasts; one on recast fills from 0 to full while its recast runs (it is full the moment the song is ready); one ready is full. The action ids are
    // the ones of the songs.
    private static readonly (string Name, string Key, uint Action, int Variant)[] BardSongList =
    {
        ("Wanderer's Minuet", "Minuet", 3559, 0),
        ("Army's Paeon", "Paeon", 116, 2),
        ("Mage's Ballad", "Ballad", 114, 1)
    };

    // The seconds left of the recast of each song when its fill started (0: not filling).
    private static readonly float[] songRecastStart = new float[3];

    private static unsafe GaugePartSnapshot BardSongs(UnitSnapshot player, BRDGauge gauge, int activeVariant, float activeTime, float leaveMark)
    {
        var manager = ActionManager.Instance();
        var cells = new List<GaugeCell>();

        // The songs are looked up by action id: the game names the Minuet "the Wanderer's Minuet", and a name that is not found counts as learned.
        static bool SongLearned(UnitSnapshot who, uint action) => GameNames.ActionLevel(action) <= who.Level && GameNames.ActionUsableBy(who.JobId, action);

        // The mark of where to leave a song only makes sense with the three songs: two of 45 seconds do not reach the 120 of the recast, so no song is ever cut short.
        var allSongs = BardSongList.All(song => SongLearned(player, song.Action));

        for (var i = 0; i < BardSongList.Length; i++)
        {
            var (name, key, action, variant) = BardSongList[i];
            if (!SongLearned(player, action))
                continue;

            var remaining = 0f;
            if (manager != null)
            {
                var group = manager->GetRecastGroup((int)ActionType.Action, manager->GetAdjustedActionId(action));
                var detail = group >= 0 ? manager->GetRecastGroupDetail(group) : null;
                if (detail != null && detail->IsActive)
                    remaining = Math.Max(0f, manager->GetRecastTimeForGroup(group) - detail->Elapsed);
            }

            if (variant == activeVariant && activeTime > 0f)
            {
                // Playing: it empties in 45 seconds, and the recast starts to be counted when it ends.
                songRecastStart[i] = 0f;
                cells.Add(new GaugeCell(variant, Math.Clamp(activeTime / 45000f, 0f, 1f), true, allSongs ? leaveMark : -1f, ((int)MathF.Ceiling(activeTime / 1000f)).ToString()));
            }
            else if (remaining > 0.05f)
            {
                // On recast: from 0 to full between the moment the song ended (or the first time it is seen) and the moment it is ready.
                if (songRecastStart[i] <= 0f || remaining > songRecastStart[i] + 0.5f)
                    songRecastStart[i] = remaining;

                cells.Add(new GaugeCell(variant, Math.Clamp(1f - remaining / songRecastStart[i], 0f, 1f), false));
            }
            else
            {
                songRecastStart[i] = 0f;
                cells.Add(new GaugeCell(variant, 1f, true));
            }
        }

        return new GaugePartSnapshot("song", GaugePartKind.Cells, 0f, cells.Count, Cells: cells.ToArray());
    }

    // The proc of the Repertoire in the Mage's Ballad (takes 7.5 seconds off the recast of Bloodletter / Heartbreak Shot) has no status. It is noticed when the
    // recast of Bloodletter jumps forward by more than a few seconds between two frames, or when the Repertoire of the gauge goes up. It gives a number from
    // 1 to 0 for 0.7 seconds, which the bar uses for its white flash. The cooldown trackers read the game every frame, so they need nothing more.
    private const uint BloodletterId = 110;
    private const float BalladFlashSeconds = 0.7f;
    private static float lastBloodletterElapsed = -1f;
    private static int lastRepertoire;
    private static long balladProcStamp;

    private static unsafe float BalladProcFlash(bool ballad, int repertoire)
    {
        var elapsed = -1f;
        var manager = ActionManager.Instance();
        if (manager != null)
        {
            var group = manager->GetRecastGroup((int)ActionType.Action, manager->GetAdjustedActionId(BloodletterId));
            var detail = group >= 0 ? manager->GetRecastGroupDetail(group) : null;
            if (detail != null && detail->IsActive)
                elapsed = detail->Elapsed;
        }

        var jumped = lastBloodletterElapsed >= 0f && elapsed - lastBloodletterElapsed > 5f;
        if (ballad && (jumped || repertoire > lastRepertoire))
        {
            balladProcStamp = Stopwatch.GetTimestamp();
        }

        lastBloodletterElapsed = elapsed;
        lastRepertoire = repertoire;

        if (balladProcStamp == 0)
            return 0f;

        var seconds = (float)Stopwatch.GetElapsedTime(balladProcStamp).TotalSeconds;
        return seconds < BalladFlashSeconds ? 1f - seconds / BalladFlashSeconds : 0f;
    }

    private GaugePartSnapshot[] BuildMachinist()
    {
        var gauge = Plugin.JobGauges.Get<MCHGauge>();

        float overheat = gauge.IsOverheated ? Math.Max((short)0, gauge.OverheatTimeRemaining) : 0f;
        float queen = gauge.IsRobotActive ? Math.Max((short)0, gauge.SummonTimeRemaining) : 0f;
        var overheatMax = RememberMax("mch.heat", overheat, 8000f);
        var queenMax = RememberMax("mch.queen", queen, 10000f);

        return new[]
        {
            overheat > 0f ? Bar("heat", overheat, overheatMax, Secs(overheat), 1) : Bar("heat", gauge.Heat, 100f, gauge.Heat.ToString()),
            queen > 0f ? Bar("battery", queen, queenMax, Secs(queen), 1) : Bar("battery", gauge.Battery, 100f, gauge.Battery.ToString())
        };
    }

    // The Dancer: the Standard Finish bar (60 seconds), the four colours of the dance (yellow, green, blue, red: always the same four, in and out of the dance)
    // and the Fan Dance feathers. The colours are the ones of the steps of the game: Emboite red, Entrechat blue, Jete green, Pirouette yellow.
    private const int DancerRed = 3;
    private const int DancerBlue = 2;
    private const int DancerGreen = 1;
    private const int DancerYellow = 0;
    private static uint standardFinishId, silkenSymmetryId, silkenFlowId, flourishingSymmetryId, flourishingFlowId, cascadeId, windmillId;
    private static bool dancerIdsFound;

    // engaged: in combat or with an enemy targeted. The bar of Standard Finish only pulses in red then; out of combat, empty, it is just an empty bar.
    private static GaugePartSnapshot[] BuildDancer(UnitSnapshot player, bool engaged)
    {
        var gauge = Plugin.JobGauges.Get<DNCGauge>();

        if (!dancerIdsFound)
        {
            standardFinishId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Standard Finish");
            silkenSymmetryId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Silken Symmetry");
            silkenFlowId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Silken Flow");
            flourishingSymmetryId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Flourishing Symmetry");
            flourishingFlowId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Flourishing Flow");
            cascadeId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Cascade", 38);
            windmillId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Windmill", 38);
            dancerIdsFound = true;
        }

        // The buffs of the player: Standard Finish (its time) and the procs that light the green and the yellow pip (the ones that Flourish gives work the same).
        var finish = 0f;
        var symmetry = false;
        var flow = false;
        foreach (var status in player.Statuses)
        {
            if (standardFinishId != 0 && status.Id == standardFinishId)
                finish = Math.Max(status.RemainingTime, 0f);
            else if ((silkenSymmetryId != 0 && status.Id == silkenSymmetryId) || (flourishingSymmetryId != 0 && status.Id == flourishingSymmetryId))
                symmetry = true;
            else if ((silkenFlowId != 0 && status.Id == silkenFlowId) || (flourishingFlowId != 0 && status.Id == flourishingFlowId))
                flow = true;
        }

        // Lit: what can be done now (the step of the dance, or the buttons that can be pressed). Dim: the step after it in the dance. The rest is off.
        var highlights = 0;
        var dim = 0;

        if (gauge.IsDancing)
        {
            // The step to do is lit and the next one is shown at 25 %: Emboite red, Entrechat blue, Jete green, Pirouette yellow. When the steps are done every pip is off.
            var steps = gauge.Steps;
            var next = (int)gauge.CompletedSteps;
            highlights = next >= 0 && next < 4 ? StepBit((long)steps[next]) : 0;
            dim = next >= -1 && next + 1 < 4 ? StepBit((long)steps[next + 1]) : 0;
        }
        else
        {
            // Out of the dance, the buttons of the combo that can be pressed. The procs change the button: Silken Symmetry turns Cascade / Windmill into Reverse Cascade /
            // Bloodshower, and Silken Flow turns Fountain / Bladeshower into Fountainfall / Rising Windmill.
            var combo = BuildCombo();
            var comboOn = combo.Timer > 0f && ((cascadeId != 0 && combo.Action == cascadeId) || (windmillId != 0 && combo.Action == windmillId));
            if (!comboOn && !symmetry) highlights |= 1 << DancerRed;
            if (comboOn && !flow) highlights |= 1 << DancerBlue;
            if (symmetry) highlights |= 1 << DancerGreen;
            if (flow) highlights |= 1 << DancerYellow;
        }

        var slots = new[] { DancerYellow, DancerGreen, DancerBlue, DancerRed };
        return new[]
        {
            new GaugePartSnapshot("standard", GaugePartKind.Bar, finish, 60f, 0f, finish > 0f ? ((int)MathF.Ceiling(finish)).ToString() : null, 0, null, 0, finish <= 0f && engaged),
            new GaugePartSnapshot("steps", GaugePartKind.Slots, 0f, 4, 0f, null, 0, slots, highlights, false, dim),
            Pips("feathers", gauge.Feathers, 4),
            Bar("esprit", gauge.Esprit, 100f, gauge.Esprit.ToString())
        };
    }

    // The bit of the colour of a step of the dance (0 when the value is not a step: the dance has fewer steps).
    private static int StepBit(long raw)
    {
        var step = raw - 15999L + 1L;
        var colour = step switch { 1 => DancerRed, 2 => DancerBlue, 3 => DancerGreen, 4 => DancerYellow, _ => -1 };
        return colour >= 0 ? 1 << colour : 0;
    }

    private static GaugePartSnapshot[] BuildBlackMage(UnitSnapshot player)
    {
        var gauge = Plugin.JobGauges.Get<BLMGauge>();

        // Astral Fire or Umbral Ice: the stacks are in the gauge. They do not expire (since patch 7.2), so there is no time to show.
        // The row only has as many pips as stacks the job can hold at its level (Aspect Mastery: 1 stack from the start, 2 at level 20, 3 at level 35),
        // so the pips fill the whole width. Without an aspect the pips are empty.
        var fire = gauge.InAstralFire;
        var ice = gauge.InUmbralIce;
        var stacks = fire ? gauge.AstralFireStacks : ice ? gauge.UmbralIceStacks : 0;
        var maxStacks = player.Level >= 35 ? 3 : player.Level >= 20 ? 2 : 1;

        var parts = new List<GaugePartSnapshot> { Pips("element", stacks, maxStacks, 0f, null, fire ? 0 : 1) };

        // The other rows only exist once the player can use them: the level is high enough AND the action that gives or spends them is learned
        // (a Thaumaturge has not learned the actions of the Black Mage). A row that is not there is not drawn.
        // Umbral Hearts come from Blizzard IV (level 58): Umbral Soul and Freeze only give them from that level too.
        if (BlackMageLearned(player, "Blizzard IV"))
            parts.Add(Pips("hearts", gauge.UmbralHearts, 3));

        // Polyglot: 1 stack from level 70 (Foul), 2 from level 80 and 3 from level 98. The game counts the Polyglot timer down from 30 seconds while Enochian is on.
        if (BlackMageLearned(player, "Foul"))
        {
            var maxPolyglot = player.Level >= 98 ? 3 : player.Level >= 80 ? 2 : 1;
            var polyglot = Math.Min((int)gauge.PolyglotStacks, maxPolyglot);
            var partial = gauge.IsEnochianActive && polyglot < maxPolyglot ? Math.Clamp((30000f - gauge.EnochianTimer) / 30000f, 0f, 1f) : 0f;
            parts.Add(Pips("polyglot", polyglot, maxPolyglot, partial));
        }

        // Astral Soul: from level 100 (Flare Star).
        if (BlackMageLearned(player, "Flare Star"))
            parts.Add(Pips("soul", gauge.AstralSoulStacks, 6));

        // Not a row of the gauge: the Paradox marker (Paradox can be cast), read by the aura of the Black Mage. The rows are matched by name, so this one is never drawn as a row.
        parts.Add(Pips("paradox", gauge.IsParadoxActive ? 1 : 0, 1));

        return parts.ToArray();
    }

    // The action that gives each row of a generic gauge. The row appears once the player has learned it: the level (the one the game uses, with the sync)
    // reaches the action and, if it needs a quest, the quest is done. Rows that are not here (or whose action is not found by name) are always shown.
    private static readonly Dictionary<(uint Job, string Row), string> RowUnlockActions = new()
    {
        [(20, "chakra")] = "Steel Peak",
        [(20, "blitz")] = "Masterful Blitz",
        [(20, "nadi")] = "Masterful Blitz",
        [(20, "fury")] = "Twin Snakes",
        [(22, "lotd")] = "Geirskogul",
        [(22, "focus")] = "Wyrmwind Thrust",
        // The Ninki gauge appears with the trait Shukiho (level 62), the same level as its first spender, Hellfrog Medium (Mug, level 15, gives no Ninki gauge yet).
        [(30, "ninki")] = "Hellfrog Medium",
        [(30, "kazematoi")] = "Armor Crush",
        [(34, "sen")] = "Iaijutsu",
        [(34, "meditation")] = "Meditate",
        [(23, "song")] = "Mage's Ballad",
        [(23, "repertoire")] = "Mage's Ballad",
        [(23, "soulvoice")] = "Apex Arrow",
        [(31, "heat")] = "Hypercharge",
        [(31, "battery")] = "Rook Autoturret",
        [(38, "standard")] = "Standard Step",
        [(38, "steps")] = "Standard Step",
        [(38, "feathers")] = "Fan Dance",
        [(38, "esprit")] = "Saber Dance",
        [(27, "aetherflow")] = "Energy Drain",
        [(39, "soul")] = "Blood Stalk",
        [(39, "shroud")] = "Enshroud",
        [(41, "ogcd")] = "Serpent's Tail",
        [(41, "coil")] = "Uncoiled Fury",
        [(41, "offering")] = "Reawaken",
    };

    private static readonly Dictionary<string, uint> GaugeActionIds = new();

    // The action is learned: its level is reached and its quest (if any) is done. An action that cannot be found by name counts as learned, so a wrong name never hides a row.
    private static bool GaugeLearned(UnitSnapshot player, uint jobId, string actionName)
    {
        // The Summoner's actions of the Arcanist (Energy Drain at level 10) belong to the Arcanist in the game's data; without this the search finds the one of the Scholar.
        var lookupJob = jobId == 27 ? 26u : jobId;
        var key = $"{jobId}:{actionName}";
        if (!GaugeActionIds.TryGetValue(key, out var id))
        {
            id = NahjaUI.Modules.Trackers.TrackerPresets.FindAction(actionName, lookupJob);
            GaugeActionIds[key] = id;
        }

        return id == 0 || (GameNames.ActionLevel(id) <= player.Level && GameNames.ActionUsableBy(player.JobId, id));
    }

    // The Black Mage actions that unlock the rows of the gauge, found by name once.
    private static readonly Dictionary<string, uint> BlackMageActionIds = new();

    // The action is learned: the level of the player (the one the game uses, with the sync) reaches it and the class (not the Thaumaturge) has it.
    private static bool BlackMageLearned(UnitSnapshot player, string actionName)
    {
        if (!BlackMageActionIds.TryGetValue(actionName, out var id))
        {
            id = NahjaUI.Modules.Trackers.TrackerPresets.FindAction(actionName, 25);
            BlackMageActionIds[actionName] = id;
        }

        return id != 0 && GameNames.ActionLevel(id) <= player.Level && GameNames.ActionUsableBy(player.JobId, id);
    }

    private static uint smnRuinId, smnBahamutId;
    private static uint[] smnBahamutForms = Array.Empty<uint>(), smnPhoenixForms = Array.Empty<uint>(), smnSolarForms = Array.Empty<uint>();
    private static bool smnIdsFound;

    // The demi-summon that is out: the game turns Ruin III into the action of the trance (Astral Impulse for Bahamut, Fountain of Fire for Phoenix,
    // Umbral Impulse for Solar Bahamut). Before Summon Bahamut is learned, the same action belongs to the Dreadwyrm Trance. 3: Bahamut, 4: Phoenix, 5: Solar Bahamut, 6: Dreadwyrm.
    private static unsafe int SummonerDemiVariant(int level)
    {
        if (!smnIdsFound)
        {
            smnRuinId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Ruin III", 27);

            // All the rows with the name (the data has several, most of them empty): the game gives back one of them.
            smnBahamutForms = NahjaUI.Modules.Trackers.TrackerPresets.FindActions("Astral Impulse");
            smnPhoenixForms = NahjaUI.Modules.Trackers.TrackerPresets.FindActions("Fountain of Fire");
            smnSolarForms = NahjaUI.Modules.Trackers.TrackerPresets.FindActions("Umbral Impulse");
            smnBahamutId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Summon Bahamut", 27);
            smnIdsFound = true;
        }

        var manager = ActionManager.Instance();
        if (manager == null || smnRuinId == 0)
            return 3;

        var current = manager->GetAdjustedActionId(smnRuinId);
        if (current != smnRuinId)
        {
            if (Array.IndexOf(smnPhoenixForms, current) >= 0)
                return 4;

            if (Array.IndexOf(smnSolarForms, current) >= 0)
                return 5;

            if (Array.IndexOf(smnBahamutForms, current) >= 0)
                return smnBahamutId != 0 && GameNames.ActionLevel(smnBahamutId) > level ? 6 : 3;
        }

        return 3;
    }

    // The buttons of the Summoner that change form. Not read by name: the ids are the ones of the game's own data (the Debug page of the plugin).
    private const uint SmnEnkindleId = 7429;
    private const uint SmnAstralFlowId = 25822;
    private static readonly uint[] SmnEnkindleForms = { 7429, 16516, 36998 };      // Bahamut, Phoenix, Solar Bahamut
    private static readonly uint[] SmnAstralForms = { 3582, 25830, 36996, 25835, 25885, 25836, 25837 };   // Deathflare, Rekindle, Sunflare, Crimson Cyclone, Crimson Strike, Mountain Buster, Slipstream

    // The action is on its recast (the same reading as the cooldowns of the trackers, for an action of one charge).
    private static unsafe bool SmnOnRecast(ActionManager* manager, uint id)
    {
        var group = manager->GetRecastGroup((int)ActionType.Action, id);
        var detail = group >= 0 ? manager->GetRecastGroupDetail(group) : null;
        if (detail != null)
            return detail->IsActive && detail->Elapsed < manager->GetRecastTimeForGroup(group);

        return manager->IsRecastTimerActive(ActionType.Action, id);
    }

    // The part of the auras (no row of the gauge uses it): Variant is the form of Enkindle that can be used (0: none, 1: Bahamut, 2: Phoenix, 3: Solar Bahamut) and Variant2 the form
    // of Astral Flow (0: none, 1 Deathflare, 2 Rekindle, 3 Sunflare, 4 Crimson Cyclone, 5 Crimson Strike, 6 Mountain Buster, 7 Slipstream). Value and Max are the time of the demi-summon.
    // The forms of the trance and Enkindle only count while they are not on their recast (they stay as a form of the button after being used); the ones of the primals
    // go away by themselves when the favor is spent (they are weaponskills: their recast is the GCD, so it is not read).
    private static unsafe GaugePartSnapshot SummonerAuras(int level, float demi, float demiMax, bool primalPhase)
    {
        // Enkindle only exists inside a real trance (Bahamut, Phoenix, Solar Bahamut: 15 seconds at most). While a primal is summoned or attuned the timer of the gauge can
        // be running too (the primal lasts longer), so a primal phase, or a time over the length of a trance, is not a trance.
        var inTrance = demi > 0f && demi <= 15500f && !primalPhase;

        var manager = ActionManager.Instance();
        var enkindle = 0;
        var astral = 0;
        if (manager != null)
        {
            var current = manager->GetAdjustedActionId(SmnEnkindleId);
            var form = Array.IndexOf(SmnEnkindleForms, current);
            if (form >= 0 && inTrance && GameNames.ActionLevel(SmnEnkindleId) <= level && !SmnOnRecast(manager, current))
                enkindle = form + 1;

            current = manager->GetAdjustedActionId(SmnAstralFlowId);
            var next = manager->GetAdjustedActionId(current);
            if (next != current)
                current = next;

            form = Array.IndexOf(SmnAstralForms, current);
            if (form >= 0 && (form >= 3 || !SmnOnRecast(manager, current)))
                astral = form + 1;
        }

        return new GaugePartSnapshot("auras", GaugePartKind.Pips, demi, demiMax, 0f, null, enkindle, Variant2: astral);
    }

    // The statuses that open Ruin IV (Further Ruin, from Energy Drain and Energy Siphon: 60 seconds) and Searing Flash (Ruby's Glimmer, from Searing Light: 30 seconds).
    // The ids are the ones of the game's table of statuses ("Able to execute Ruin IV" and "Able to execute Searing Flash"), not read by name.
    private const uint SmnFurtherRuinId = 2701;
    private const uint SmnRubysGlimmerId = 3873;
    private const float SmnFurtherRuinSeconds = 60f;
    private const float SmnRubysGlimmerSeconds = 30f;

    // The part "procs": Value is the time left of Further Ruin as a fraction of its length (0: not there) and Value2 the same for Ruby's Glimmer.
    private static GaugePartSnapshot SummonerProcs(UnitSnapshot player)
    {
        var ruin = 0f;
        var searing = 0f;
        foreach (var status in player.Statuses)
        {
            if (status.Id == SmnFurtherRuinId)
                ruin = Math.Max(ruin, Math.Clamp(status.RemainingTime / SmnFurtherRuinSeconds, 0.001f, 1f));
            else if (status.Id == SmnRubysGlimmerId)
                searing = Math.Max(searing, Math.Clamp(status.RemainingTime / SmnRubysGlimmerSeconds, 0.001f, 1f));
        }

        return new GaugePartSnapshot("procs", GaugePartKind.Pips, ruin, 1f, 0f, null, Value2: searing);
    }

    private GaugePartSnapshot[] BuildSummoner(UnitSnapshot player)
    {
        var gauge = Plugin.JobGauges.Get<SMNGauge>();

        // The Aetherflow stacks are a number (0 to 2) in the two lowest bits of the flags, not one bit for each stack (with two stacks the value is 2, bit 1 only).
        var aetherflow = (int)gauge.AetherFlags & 3;

        // The Trance row: while a primal is attuned (Ifrit, Titan, Garuda) it is a row of pips, one for each stack left (2 for Ifrit, 4 for Titan and Garuda) in the colour of
        // the primal; the time of the attunement (30 seconds) goes on the pip of the primal in the primals row. With a demi-summon out it is its bar, with its time.
        var attunement = (int)gauge.AttunementType;
        var stacks = (int)gauge.AttunementCount;
        float demi = gauge.SummonTimerRemaining;
        var demiMax = RememberMax("smn.demi", demi, 15000f);
        var attuned = gauge.AttunementTimerRemaining > 0 && attunement is >= 1 and <= 3;

        GaugePartSnapshot trance;
        if (attuned)
            trance = Pips("trance", Math.Clamp(stacks, 0, 4), Math.Max(attunement == 1 ? 2 : 4, stacks), 0f, null, attunement - 1);
        else if (demi > 0f)
            trance = Bar("trance", demi, demiMax, Secs(demi), SummonerDemiVariant(player.Level));
        else
            trance = Bar("trance", 0f, 1f, null, 3);

        // The primals row: a primal is lit while it can be summoned and also while its attunement lasts (summoning it clears the "ready" flag, but the stacks are
        // still there until they are spent). The time of the attunement goes over the pip of the primal that is attuned (Variant is its place plus one, 0: none).
        var active = attuned && stacks > 0 ? attunement - 1 : -1;
        var primalColors = new[] { gauge.IsIfritReady || active == 0 ? 0 : -1, gauge.IsTitanReady || active == 1 ? 1 : -1, gauge.IsGarudaReady || active == 2 ? 2 : -1 };

        // While a demi-summon is out the primals cannot be summoned (the game highlights them again when it ends): the ones that are ready show dimmed, in their colour.
        // The one that is attuned stays lit.
        var primalLit = 0;
        var primalDim = 0;
        for (var i = 0; i < primalColors.Length; i++)
        {
            if (primalColors[i] < 0)
                continue;

            if (demi > 0f && i != active)
                primalDim |= 1 << i;
            else
                primalLit |= 1 << i;
        }

        var primals = new GaugePartSnapshot("primals", GaugePartKind.Slots, 0f, 3, 0f, active >= 0 ? Secs(gauge.AttunementTimerRemaining) : null, active + 1, primalColors, primalLit, Dim: primalDim);

        return new[]
        {
            Pips("aetherflow", aetherflow, 2),
            primals,
            trance,
            SummonerAuras(player.Level, demi, demiMax, attuned || attunement != 0),
            SummonerProcs(player)
        };
    }

    private static uint pictomancerMonochromeId;
    private static bool pictomancerIdsFound;

    // The paint row: five diamonds, cyan for each White Paint. While Monochrome Tones is on (Subtractive Palette at level 90 and up) the game turns one of them into
    // Black Paint (a magenta diamond, the last one that is lit); Comet in Black spends it.
    private static GaugePartSnapshot PictomancerPaint(UnitSnapshot player, int paint)
    {
        if (!pictomancerIdsFound)
        {
            pictomancerMonochromeId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Monochrome Tones");
            pictomancerIdsFound = true;
        }

        var monochrome = pictomancerMonochromeId != 0 && player.Statuses.Any(status => status.Id == pictomancerMonochromeId);
        var count = Math.Clamp(paint, 0, 5);
        var colours = new int[5];
        var lit = 0;
        for (var i = 0; i < 5; i++)
        {
            colours[i] = i < count ? (monochrome && i == count - 1 ? 1 : 0) : -1;
            if (colours[i] >= 0)
                lit |= 1 << i;
        }

        return new GaugePartSnapshot("paint", GaugePartKind.Slots, 0f, 5, 0f, null, 0, colours, lit);
    }

    private static GaugePartSnapshot[] BuildPictomancer(UnitSnapshot player)
    {
        var gauge = Plugin.JobGauges.Get<PCTGauge>();
        return new[]
        {
            Bar("palette", gauge.PalleteGauge, 100f, gauge.PalleteGauge.ToString()),
            PictomancerPaint(player, gauge.Paint),
            Slots("canvas", gauge.CreatureMotifDrawn ? 0 : -1, gauge.WeaponMotifDrawn ? 1 : -1, gauge.LandscapeMotifDrawn ? 2 : -1, gauge.MooglePortraitReady ? 3 : -1, gauge.MadeenPortraitReady ? 4 : -1)
        };
    }

    // The Red Mage gauge. Red Mage is class job 35.
    private const uint RedMageJobId = 35;

    private static RedMageGaugeSnapshot? BuildRedMageGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != RedMageJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<RDMGauge>();

        // The game spends the three Mana Stacks with Verflare / Verholy, and the follow-ups come out of the combo. The gauge reads the game's own glow ("the ants"):
        // Verflare or Verholy glowing = the three stacks mean something to press; Scorch glowing (from level 80) = 2 pips; Resolution glowing (from level 90) = 1 pip.
        if (!redMageFollowUpIdsFound)
        {
            verflareId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Verflare", RedMageJobId);
            verholyId = NahjaUI.Modules.Trackers.TrackerPresets.FindAction("Verholy", RedMageJobId);

            // Scorch exists under several rows (24831 and 24898 in the game's data, level 0, besides the one of the job): the glow is asked for all of them.
            // Resolution too, in case it has more than one.
            scorchIds = NahjaUI.Modules.Trackers.TrackerPresets.FindActions("Scorch");
            resolutionIds = NahjaUI.Modules.Trackers.TrackerPresets.FindActions("Resolution");
            magickedSwordplayId = NahjaUI.Modules.Trackers.TrackerPresets.FindStatus("Magicked Swordplay");
            redMageFollowUpIdsFound = true;
        }

        // The free steps of the melee combo that Manafication gives (3 stacks of Magicked Swordplay, 30 s): the stacks of the status.
        byte swordplay = 0;
        if (magickedSwordplayId != 0)
        {
            foreach (var status in player.Statuses)
            {
                if (status.Id == magickedSwordplayId)
                {
                    swordplay = status.Param is >= 1 and <= 3 ? (byte)status.Param : (byte)3;
                    break;
                }
            }
        }

        var verflareReady = player.Level >= 68 && IsHighlighted(verflareId);
        var verholyReady = player.Level >= 70 && IsHighlighted(verholyId);
        byte countdown = 0;
        if (player.Level >= 90 && IsAnyHighlighted(resolutionIds))
            countdown = 1;
        else if (player.Level >= 80 && IsAnyHighlighted(scorchIds))
            countdown = 2;

        // The side (Verflare = Black, Verholy = White) is remembered from the combo, which says which of the two was cast: the follow-ups do not say it.
        // If the plugin did not see it (it started in the middle), the mana that is higher now, which is the one that has just been raised by 11.
        var combo = BuildCombo();
        var action = combo.Timer > 0f ? combo.Action : 0u;
        if (action != 0 && action == verflareId)
            redMageLastFinisherBlack = true;
        else if (action != 0 && action == verholyId)
            redMageLastFinisherBlack = false;

        var black = redMageLastFinisherBlack ?? gauge.BlackMana >= gauge.WhiteMana;
        return new RedMageGaugeSnapshot(gauge.WhiteMana, gauge.BlackMana, gauge.ManaStacks, countdown, black, verflareReady, verholyReady, swordplay);
    }

    private static bool redMageFollowUpIdsFound;
    private static uint verflareId;
    private static uint verholyId;
    private static uint magickedSwordplayId;
    private static uint[] scorchIds = System.Array.Empty<uint>();
    private static uint[] resolutionIds = System.Array.Empty<uint>();

    private static bool IsAnyHighlighted(uint[] ids)
    {
        foreach (var id in ids)
        {
            if (IsHighlighted(id))
                return true;
        }

        return false;
    }
    private static bool? redMageLastFinisherBlack;

    // The Paladin gauge. Paladin is class job 19 (Gladiator, its first class, is 1 and has no Oath Gauge).
    private const uint PaladinJobId = 19;

    private static PaladinGaugeSnapshot? BuildPaladinGauge(UnitSnapshot? player)
    {
        if (player is null || player.JobId != PaladinJobId)
            return null;

        var gauge = Plugin.JobGauges.Get<PLDGauge>();
        return new PaladinGaugeSnapshot(gauge.OathGauge);
    }

    // The target of the target. For your own character the game keeps the target somewhere else than for the rest, so the
    // usual reading comes back empty when you target yourself. In that case your target's target is you.
    private static IGameObject? TargetOfTarget(IGameObject? target, IGameObject localPlayer)
    {
        if (target is null)
            return null;

        return target.EntityId == localPlayer.EntityId ? target : target.TargetObject;
    }

    // ---------------------------------------------------------------- conversion helpers

    // Only characters that fight (players, enemies, battle NPCs) have HP and statuses.
    private UnitSnapshot? ToUnit(IGameObject? gameObject)
    {
        var unit = ToUnitCore(gameObject);

        // A chocobo companion looks the same wherever it is shown (party list, target, focus, target of target): with streamer mode on, the name you
        // gave it is replaced by the name of a chocobo of the saga, and yours has the color of your chocobo.
        if (unit is not null && gameObject is IBattleNpc { BattleNpcKind: BattleNpcSubKind.Buddy } buddy)
        {
            unit = unit with { Name = StreamerMode.CompanionName(unit.Name) };
            if (buddy.OwnerId == Plugin.ObjectTable.LocalPlayer?.EntityId)
            {
                ReadChocoboColor();
                unit = unit with { IsCompanion = true };
            }
        }

        return unit;
    }

    private UnitSnapshot? ToUnitCore(IGameObject? gameObject)
    {
        if (gameObject is null)
            return null;

        // The kind of object the game reports (numbers of the game's ObjectKind: 3 event NPC, 9 minion, 10 retainer).
        var objectKind = (byte)gameObject.ObjectKind;

        if (gameObject is not IBattleChara chara)
        {
            // Not a fighting character: no HP, no statuses. It still gets a frame (name and colour only).
            var kind = objectKind switch
            {
                9 => UnitKind.Pet,
                3 or 10 => UnitKind.Npc,
                _ => UnitKind.Object
            };

            return new UnitSnapshot(gameObject.EntityId, CleanName(gameObject.Name.ToString()), 0, 0, 0, 0, 0, 0, false, null,
                Array.Empty<StatusSnapshot>(), Kind: kind);
        }

        // Pets (summons, carbuncle...) and companions (SubKind 2 and 3 of a battle NPC) get their own colour.
        var unitKind = objectKind == 2 && gameObject.SubKind is 2 or 3 ? UnitKind.Pet : UnitKind.Character;

        return new UnitSnapshot(
            chara.EntityId,
            StreamerMode.Name(CleanName(chara.Name.ToString()), chara.ObjectKind == ObjectKind.Pc, chara.EntityId),
            chara.ClassJob.RowId,
            chara.Level,
            chara.CurrentHp,
            chara.MaxHp,
            ResourceNow(chara),
            ResourceMax(chara),
            chara.IsDead,
            ToCast(chara),
            ToStatuses(chara.EntityId, chara.StatusList),
            chara.ObjectKind == ObjectKind.Pc,
            chara.ShieldPercentage,
            chara.StatusFlags.HasFlag(StatusFlags.Hostile),
            Kind: unitKind);
    }

    // The resource of the MP bar: MP, except for crafters (CP, jobs 8 to 15) and gatherers (GP, jobs 16 to 18).
    private static uint ResourceNow(IBattleChara chara) => chara.ClassJob.RowId switch
    {
        >= 8 and <= 15 => chara.CurrentCp,
        >= 16 and <= 18 => chara.CurrentGp,
        _ => chara.CurrentMp
    };

    private static uint ResourceMax(IBattleChara chara) => chara.ClassJob.RowId switch
    {
        >= 8 and <= 15 => chara.MaxCp,
        >= 16 and <= 18 => chara.MaxGp,
        _ => chara.MaxMp
    };

    // The online status the game gives to someone who is watching a cutscene (the icon next to his name in the party list). Its number is read once
    // from the English table, so it does not depend on the language of the game; after that only numbers are compared.
    public static readonly uint CutsceneStatusId = FindOnlineStatus("Viewing Cutscene");

    // The icon the game draws for that online status (the same one its party list shows next to the member).
    public static readonly uint CutsceneIconId = FindOnlineStatusIcon("Viewing Cutscene");

    // The icon the game gives to the online status "Party Leader" (the crown of the leader of a party). 0 when the game has no such status.
    public static readonly uint PartyLeaderIconId = FindOnlineStatusIcon("Party Leader");

    // The member that leads the party (the game's own party list says which one), or 0 when there is none (alone, or a cross-world party).
    private static uint CurrentLeaderId()
    {
        var list = Plugin.PartyList;
        var index = (int)list.PartyLeaderIndex;
        return list.Length > 1 && index >= 0 && index < list.Length ? list[index]?.EntityId ?? 0u : 0u;
    }

    private static uint FindOnlineStatusIcon(string name)
    {
        foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.OnlineStatus>(Dalamud.Game.ClientLanguage.English))
        {
            if (row.Name.ToString() == name)
                return (uint)row.Icon;
        }

        return 0;
    }

    private static uint FindOnlineStatus(string name)
    {
        foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.OnlineStatus>(Dalamud.Game.ClientLanguage.English))
        {
            if (row.Name.ToString() == name)
                return row.RowId;
        }

        return 0;
    }

    private UnitSnapshot ToUnit(IPartyMember member)
    {
        // The party list has the data of every member, even those far away.
        // Cast and death state only exist when the member is also in the object table.
        var chara = member.GameObject as IBattleChara;

        // Without a character next to you, the member is in another area (its territory is not yours), offline (it has no territory)
        // or only too far away.
        var territory = member.Territory.RowId;
        var presence = chara is not null ? (CutsceneStatusId != 0 && chara.OnlineStatus.RowId == CutsceneStatusId ? Presence.ViewingCutscene : Presence.Here)
            : territory == 0 ? Presence.Offline
            : territory != Plugin.ClientState.TerritoryType ? Presence.OtherArea
            : Presence.OutOfRange;

        // The game has no statuses to show for a member in another area or offline: what is left in those lists is old or meaningless
        // data (it showed random icons), so nothing is read from them. A dead member lost his statuses too, except the ones that tell if he
        // can be raised (the ones of a previous raise), which are the only ones kept.
        var dead = chara?.IsDead ?? false;
        var statuses = presence is Presence.OtherArea or Presence.Offline
            ? Array.Empty<StatusSnapshot>()
            : chara is null ? ToStatuses(member.EntityId, member.Statuses)
            : dead ? KeepRaiseStatuses(ToStatuses(member.EntityId, chara.StatusList))
            : ToStatuses(member.EntityId, chara.StatusList);

        return new UnitSnapshot(
            member.EntityId,
            StreamerMode.Name(CleanName(member.Name.ToString()), true, member.EntityId),
            member.ClassJob.RowId,
            member.Level,
            member.CurrentHP,
            member.MaxHP,
            member.CurrentMP,
            member.MaxMP,
            dead,
            chara is null ? null : ToCast(chara),
            // The statuses of the party list are only refreshed when the server sends them (every few seconds), so their times jump and lag
            // behind. A member next to you is read from its own character instead, which the game counts down every frame (the same
            // list the status rows use). The party list is the fallback for members that are far away.
            statuses,
            ShieldPercent: chara?.ShieldPercentage ?? 0,
            Presence: presence,
            IsLeader: member.EntityId != 0 && member.EntityId == CurrentLeaderId());
    }

    // Weakness (43), Brink of Death (44), Transcendent (148) and Damage Down (2092): what a raised or recently dead player carries.
    private static IReadOnlyList<StatusSnapshot> KeepRaiseStatuses(IReadOnlyList<StatusSnapshot> statuses)
    {
        var kept = new List<StatusSnapshot>(2);
        foreach (var status in statuses)
        {
            if (status.Id is 43 or 44 or 148 or 2092)
                kept.Add(status);
        }

        return kept;
    }

    private static CastSnapshot? ToCast(IBattleChara chara)
    {
        if (!chara.IsCasting)
            return null;

        return new CastSnapshot(chara.CastActionId, chara.CurrentCastTime, chara.TotalCastTime, chara.IsCastInterruptible, chara.CastActionType, (uint)(ulong)chara.CastTargetObjectId);
    }

    private unsafe IReadOnlyList<StatusSnapshot> ToStatuses(uint unitId, StatusList statusList)
    {
        if (statusList.Length == 0)
            return Array.Empty<StatusSnapshot>();

        var result = new List<StatusSnapshot>(statusList.Length);

        foreach (var status in statusList)
        {
            // Empty slots have id 0.
            if (status.StatusId == 0)
                continue;

            // A status with no real duration (the 24 hour ones, for example) has no countdown in the game. Dalamud gives the time as a
            // positive number even then (it drops the sign), which made a false countdown appear after every loading screen.
            // The game marks it with a negative time (or its data says it is permanent): no time.
            var remaining = status.RemainingTime;
            if (remaining > 0f)
            {
                var raw = ((FFXIVClientStructs.FFXIV.Client.Game.Status*)status.Address)->RemainingTime;
                if (raw < 0f || GameNames.StatusIsPermanent(status.StatusId))
                    remaining = 0f;
            }

            // A new status can have its time still empty (0) for a frame or two: it is reported at once, so a proc is drawn the moment the game lists it,
            // and its time comes when the game fills it in.
            result.Add(new StatusSnapshot(status.StatusId, status.SourceId, SmoothRemaining(unitId, status.StatusId, status.SourceId, remaining), status.Param));
        }

        return result;
    }

    // ---------------------------------------------------------------- global cooldown

    // The recast group of the global cooldown (the game numbers the groups from 0; the GCD is the 58th).
    private const int GcdGroup = 57;

    private unsafe GcdSnapshot? BuildGcd()
    {
        var actionManager = ActionManager.Instance();
        if (actionManager == null)
            return null;

        var detail = actionManager->GetRecastGroupDetail(GcdGroup);
        if (detail == null)
            return null;

        var total = actionManager->GetRecastTimeForGroup(GcdGroup);
        return new GcdSnapshot(detail->IsActive && total > 0f && detail->Elapsed < total, detail->Elapsed, total);
    }

    // ---------------------------------------------------------------- cooldowns

    // Reads the recast information of the game for each watched action.
    // For actions with several charges the game keeps one timer for ALL charges: it counts up from empty
    // to full, and every (total / charges) seconds one more charge is available.
    private unsafe IReadOnlyDictionary<uint, CooldownSnapshot> BuildCooldowns()
    {
        if (watchedActions.Count == 0)
            return NoCooldowns;

        var actionManager = ActionManager.Instance();
        if (actionManager == null)
            return NoCooldowns;

        var result = new Dictionary<uint, CooldownSnapshot>(watchedActions.Count);

        foreach (var requested in watchedActions)
        {
            // Some actions turn into another one at higher levels; the game works with the current form.
            var id = actionManager->GetAdjustedActionId(requested);

            var maxCharges = Math.Max(1, (int)ActionManager.GetMaxCharges(id, 0));
            var charges = Math.Min((int)actionManager->GetCurrentCharges(id), maxCharges);

            // The game keeps one "gauge" per recast group. It fills from empty to full (all the charges) as time passes.
            var group = actionManager->GetRecastGroup((int)ActionType.Action, id);
            var detail = group >= 0 ? actionManager->GetRecastGroupDetail(group) : null;

            float totalForAllCharges;
            float elapsed;
            bool groupActive;

            if (detail != null)
            {
                totalForAllCharges = actionManager->GetRecastTimeForGroup(group);
                elapsed = detail->Elapsed;
                groupActive = detail->IsActive;
            }
            else
            {
                totalForAllCharges = actionManager->GetRecastTime(ActionType.Action, id);
                elapsed = actionManager->GetRecastTimeElapsed(ActionType.Action, id);
                groupActive = actionManager->IsRecastTimerActive(ActionType.Action, id);
            }

            // An ability that stores one charge at this level: the game's own charge count can say "1" long before the recast ends
            // (Acceleration, whose second charge comes at level 88, reported 1 charge after about half of its recast). The timer decides.
            if (maxCharges <= 1 && totalForAllCharges > 0f)
                charges = groupActive && elapsed < totalForAllCharges ? 0 : 1;

            // The gauge of the group is as long as all the charges the ability can ever have (Bloodletter: 3 charges of 15 seconds = 45), not only the ones
            // of the current level (2 at level 42). So the time of one charge is the whole gauge over the most charges there are, not over the ones we have now.
            var gaugeCharges = maxCharges > 1 ? Math.Max(maxCharges, (int)ActionManager.GetMaxCharges(id, 100)) : maxCharges;
            var perCharge = totalForAllCharges / gaugeCharges;

            // Seconds until the next charge. It does not depend on the "active" flag: an ability with one charge
            // spent and one left is still recharging, because its gauge is not full yet.
            var remaining = 0f;
            if (charges < maxCharges && perCharge > 0f && elapsed < totalForAllCharges)
            {
                if (maxCharges > 1)
                {
                    // The next charge is back when the gauge reaches (charges + 1) times the time of one charge. This follows the charges the game says it
                    // has even when the recast was cut in the middle (the Repertoire of Mage's Ballad takes 7.5 seconds off Heartbreak Shot). The rest of
                    // the division is the fallback when the two numbers do not agree.
                    var untilNext = (charges + 1) * perCharge - elapsed;
                    remaining = untilNext > 0f && untilNext <= perCharge + 0.05f ? untilNext : perCharge - (elapsed % perCharge);
                }
                else
                {
                    remaining = MathF.Max(0f, totalForAllCharges - elapsed);
                }
            }

            result[requested] = new CooldownSnapshot(
                requested, charges, maxCharges, remaining, perCharge, elapsed, totalForAllCharges, groupActive, group, id,
                actionManager->IsActionHighlighted(ActionType.Action, id));
        }

        return result;
    }

    // The remaining time of a status, counted down between the moments the game refreshes it (see statusClock).
    private float SmoothRemaining(uint unitId, uint statusId, uint sourceId, float reported)
    {
        // No time limit (or already over): nothing to count.
        if (reported <= 0f)
            return reported;

        var key = (unitId, statusId, sourceId);
        var now = Stopwatch.GetTimestamp();

        if (statusClock.TryGetValue(key, out var previous) && previous.Reported == reported)
        {
            // The game still says the same number: it has not refreshed yet, so count the time ourselves.
            nextStatusClock[key] = previous;
            var elapsed = (float)Stopwatch.GetElapsedTime(previous.Stamp, now).TotalSeconds;
            return MathF.Max(0f, reported - elapsed);
        }

        // New status, or the game sent a new value: start counting from it.
        nextStatusClock[key] = (reported, now);
        return reported;
    }

    // The members of the other parties of the alliance, one slot each, in the game's order; null when you are not in an alliance.
    // An empty slot is null. A normal alliance has 16 slots (two other parties of eight); the game keeps room for 20, which only
    // small group alliances (parties of four) fill.
    private unsafe IReadOnlyList<UnitSnapshot?>? BuildAlliance()
    {
        var partyList = Plugin.PartyList;
        if (!partyList.IsAlliance)
            return null;

        var own = new HashSet<uint>();
        foreach (var member in partyList)
            own.Add(member.EntityId);

        // A normal alliance is two other parties of eight (16 slots). Only the small group alliances (parties of four) use all 20: the
        // game says which one it is in a flag of its group manager (bit 2). The slots after the real ones hold nothing that can be trusted.
        var group = FFXIVClientStructs.FFXIV.Client.Game.Group.GroupManager.Instance();
        var small = group != null && (group->MainGroup.AllianceFlags & 2) != 0;
        var count = small ? 20 : 16;
        var slots = new UnitSnapshot?[count];

        for (var i = 0; i < count; i++)
        {
            var member = partyList.CreateAllianceMemberReference(partyList.GetAllianceMemberAddress(i));
            if (member is null || member.EntityId == 0 || own.Contains(member.EntityId))
                continue;

            try
            {
                var unit = ToUnit(member);

                // Nobody there: no job and no HP at all. It stays an empty slot (never a dead member).
                if (unit.JobId != 0 || unit.MaxHp != 0)
                    slots[i] = unit;
            }
            catch (Exception ex)
            {
                // One member that cannot be read leaves his cell empty; it never breaks the rest of the snapshot.
                Plugin.Log.Warning(ex, "NahjaUI: an alliance member could not be read.");
            }
        }

        return slots;
    }

    // The letter of each party shown in the alliance list, in the order of the groups of the list (for example "AB": the first group of
    // the list is party A, the second one B). The game numbers the groups from 0 (A). Null when you are not in an alliance.
    // Checked in game: the slots of the game's group table start with YOUR party (slot 0), then come the other ones in the order the list
    // shows them (starting after yours and wrapping round: from C you get A, then B). Unused slots hold 255.
    private unsafe string? BuildAllianceLetters()
    {
        if (!Plugin.PartyList.IsAlliance)
            return null;

        var group = FFXIVClientStructs.FFXIV.Client.Game.Group.GroupManager.Instance();
        if (group == null)
            return null;

        var small = (group->MainGroup.AllianceFlags & 2) != 0;
        var blocks = small ? 5 : 2;
        var letters = new char[blocks];

        for (var i = 0; i < blocks; i++)
        {
            var index = group->MainGroup.GetAllianceGroupIndexBySlot(i + 1);
            if (index < 0 || index > 25)
                return null;

            letters[i] = (char)('A' + index);
        }

        return new string(letters);
    }

    // The letter of your own party: the game's first slot (see above). '\0' when it is not known.
    private unsafe char BuildOwnAllianceLetter()
    {
        if (!Plugin.PartyList.IsAlliance)
            return '\0';

        var group = FFXIVClientStructs.FFXIV.Client.Game.Group.GroupManager.Instance();
        if (group == null)
            return '\0';

        var index = group->MainGroup.GetAllianceGroupIndexBySlot(0);
        return index is < 0 or > 25 ? '\0' : (char)('A' + index);
    }

    private IReadOnlyList<UnitSnapshot> BuildParty()
    {
        var partyList = Plugin.PartyList;

        // A cross-world party outside of a duty: the game keeps its members in its cross-world list, not in the normal party list.
        if (partyList.Length == 0)
        {
            var crossRealm = BuildCrossRealmParty();
            if (crossRealm.Count > 0)
                return crossRealm;

            // No real party: you may still have NPC party members (Trust, Duty Support).
            var alone = new List<UnitSnapshot>();
            AddNpcPartyMembers(alone);
            return alone.Count > 0 ? alone.OrderBy(unit => ReadGameListOrder() is { } order && order.TryGetValue(unit.EntityId, out var position) ? position : int.MaxValue).ToList() : alone;
        }

        var result = new List<UnitSnapshot>(partyList.Length);

        foreach (var member in partyList)
            result.Add(ToUnit(member));

        AddNpcPartyMembers(result);

        // The game's own party list has its own order (the "sort" option of the game: you first, by role...). The party list of
        // Dalamud does not follow it, so the position of each member in the game's list is read and used here.
        var order = ReadGameListOrder();
        if (order is not null && result.Count > 1)
            return result.OrderBy(unit => order.TryGetValue(unit.EntityId, out var position) ? position : int.MaxValue).ToList();

        return result;
    }

    // The members of a cross-world party (the group of the local player in the game's cross-world list). The game gives each one his name, job, level
    // and entity id. HP, statuses and casts only exist for the ones whose character is loaded next to you (found by entity id); the others
    // are drawn like the game draws them: name and job, no HP, as "Out of range".
    private unsafe IReadOnlyList<UnitSnapshot> BuildCrossRealmParty()
    {
        var proxy = FFXIVClientStructs.FFXIV.Client.UI.Info.InfoProxyCrossRealm.Instance();
        if (proxy == null || !proxy->IsInCrossRealmParty)
            return Array.Empty<UnitSnapshot>();

        var groups = proxy->CrossRealmGroups;
        var groupIndex = proxy->LocalPlayerGroupIndex;
        if (groupIndex >= groups.Length)
            return Array.Empty<UnitSnapshot>();

        var group = groups[groupIndex];
        var count = Math.Min((int)group.GroupMemberCount, group.GroupMembers.Length);
        var result = new List<UnitSnapshot>(count);
        var localId = Plugin.ObjectTable.LocalPlayer?.EntityId ?? 0u;

        for (var i = 0; i < count; i++)
        {
            var member = group.GroupMembers[i];
            if (member.EntityId == 0)
                continue;

            try
            {
                // A member whose character is loaded gets everything the game has (HP, statuses, cast).
                var loaded = Plugin.ObjectTable.SearchByEntityId(member.EntityId) is IBattleChara chara ? ToUnit(chara) : null;
                if (loaded is not null)
                {
                    result.Add(loaded);
                    continue;
                }

                result.Add(new UnitSnapshot(
                    member.EntityId,
                    StreamerMode.Name(CleanName(member.NameString), true, member.EntityId),
                    member.ClassJobId,
                    member.Level,
                    0u, 0u, 0u, 0u,
                    false,
                    null,
                    Array.Empty<StatusSnapshot>(),
                    Presence: Presence.OutOfRange));
            }
            catch (Exception ex)
            {
                // One member that cannot be read is left out; it never breaks the rest of the snapshot.
                Plugin.Log.Warning(ex, "NahjaUI: a cross-world party member could not be read.");
            }
        }

        // You are in your own list; if the game's list did not have you, you go first.
        if (localId != 0 && result.Count > 0 && !result.Any(unit => unit.EntityId == localId) && Plugin.ObjectTable.LocalPlayer is { } me)
        {
            var self = ToUnit(me);
            if (self is not null)
                result.Insert(0, self);
        }

        var order = ReadGameListOrder();
        if (order is not null && result.Count > 1)
            return result.OrderBy(unit => order.TryGetValue(unit.EntityId, out var position) ? position : int.MaxValue).ToList();

        return result;
    }

    // The NPC members of the party (Trust, Duty Support): they are in the game's party list but not in the party list of Dalamud, which only has players.
    // The game's HUD agent knows every member of its list; the ones that are missing here are found in the object table by their entity id.
    // If the list is empty because you have no real party, you are added too (the game lists you first).
    private unsafe void AddNpcPartyMembers(List<UnitSnapshot> result)
    {
        var agent = AgentHUD.Instance();
        if (agent == null)
            return;

        var members = agent->PartyMembers;
        var count = Math.Min((int)agent->PartyMemberCount, members.Length);
        var localId = Plugin.ObjectTable.LocalPlayer?.EntityId ?? 0u;
        var known = new HashSet<uint>(result.Select(unit => unit.EntityId));

        for (var i = 0; i < count; i++)
        {
            var entityId = members[i].EntityId;
            if (entityId == 0 || !known.Add(entityId))
            {
                continue;
            }

            if (Plugin.ObjectTable.SearchByEntityId(entityId) is not IBattleChara chara)
                continue;

            // Only a player (you) or a battle NPC is added; a real player that is missing from the party list is left to it.
            if (chara.EntityId != localId && chara.ObjectKind != ObjectKind.BattleNpc)
            {
                continue;
            }

            // A pet or a chocobo is not a member of the party (the chocobo has its own frame), so it is left out. The Trust NPCs are owned by
            // the player (seen in the log: their owner is the player's own id), so the owner cannot tell them apart: the kind of NPC does.
            if (chara.EntityId != localId && chara is IBattleNpc npcMember &&
                (npcMember.BattleNpcKind is BattleNpcSubKind.Buddy or BattleNpcSubKind.Pet ||
                 (chara.OwnerId is not (0u or 0xE0000000u) && chara.OwnerId != localId)))
            {
                continue;
            }

            var unit = ToUnit(chara);
            if (unit is not null)
            {
                result.Add(unit);
            }
        }
    }

    // The position of each party member in the game's party list (entity id -> position, 0 is the top one), or null when it
    // cannot be read. It comes from the game's HUD agent: its list has you first, but each member also knows its real
    // position in the interface (HudPartyMember.Index).
    private static unsafe Dictionary<uint, int>? ReadGameListOrder()
    {
        var agent = AgentHUD.Instance();
        if (agent == null)
            return null;

        var members = agent->PartyMembers;
        var count = Math.Min((int)agent->PartyMemberCount, members.Length);
        if (count <= 0)
            return null;

        var order = new Dictionary<uint, int>(count);

        for (var i = 0; i < count; i++)
        {
            var entityId = members[i].EntityId;
            if (entityId != 0)
                order[entityId] = members[i].Index;
        }

        return order;
    }
}
