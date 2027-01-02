using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Modules.Trackers;
using Dalamud.Interface.Utility;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;
using NahjaUI.Modules.PartyListBar;
using NahjaUI.Game;

namespace NahjaUI.Modules.NamePlates;

/// <summary>
/// Draws our own plates over the enemies (a HP bar and a name) and hides the game's plate of those enemies.
/// It only reads the game snapshot; the plates themselves (which enemies, where) are found in GameDataProvider.
/// </summary>
internal sealed class NamePlateModule : IDisposable
{
    // The kind of plate of an enemy (UIObjectKind.BattleNpcEnemy in the game's own list).
    private const int EnemyKind = 3;

    // The kind of plate of a player character (UIObjectKind.PlayerCharacter).
    private const int PlayerKind = 0;

    private static readonly Vector4 EnemyColor = new(0.79f, 0.29f, 0.27f, 1f);

    // The game's own progress bars of enemies, found in the game's addon list.
    private static readonly string[] NativeProgressBars = { "CastBarEnemy" };

    // The big arrow the game floats over the target. The game has the addon AddonTargetCursor; its name string "_TargetCursor"
    // is NOT confirmed in the clones (test: if the arrow stays, the name is wrong).
    private static readonly string[] NativeTargetCursor = { "_TargetCursor" };

    // What the game decided for each plate before we hid it (bit 1: draw the name, bit 2: draw the HP bar).
    private const int GameDrawsName = 1;
    private const int GameDrawsGauge = 2;

    // The texts the game wrote for a plate, already shaped by the game's own options (name display type: full name, surname,
    // abbreviated, forename, initials; title shown or not). We never format a name ourselves.
    // JobOnly: the text of the game is the name of the job of the player (what it writes over an enemy player in PvP), not a real name.
    private sealed record GameTexts(string Name, string Title, bool ShowTitle, bool TitleAbove, bool JobOnly = false);

    private readonly Dictionary<ulong, GameTexts> gameTexts = new();
    private readonly Dictionary<ulong, int> gameFlags = new();
    private readonly Dictionary<ulong, (uint Text, uint Edge)> gameColors = new();
    private readonly Dictionary<ulong, int> gameNameIcons = new();
    private readonly NativeWindowHider hider = new();
    private readonly Dictionary<ulong, int> gameMarkerIcons = new();
    private readonly object gameFlagsLock = new();

    private readonly Plugin plugin;

    // The party members who are watching a cutscene this frame (their plates get the cutscene icon).
    private readonly HashSet<uint> cutsceneMembers = new();
    // The job of every member of the party (entity id -> job id), for the class icon of a plate that the game draws nothing for.
    private readonly Dictionary<uint, uint> partyJobs = new();

    // The key of the made-up plate of the preview: no real object has it, so nothing the game told us is mixed in.
    private const ulong PreviewKey = ulong.MaxValue - 1;

    /// <summary>Set by the settings page every frame a tab of a kind of plate is open: one made-up plate of that kind is drawn at a fixed place.</summary>
    public NamePlateRelation? PreviewKind { get; set; }

    public NamePlateModule(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.NamePlateGui.OnDataUpdate += OnDataUpdate;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, NativeProgressBars, OnNativeProgressBarPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, NativeTargetCursor, OnNativeTargetCursorPreDraw);
    }

    public void Dispose()
    {
        Plugin.NamePlateGui.OnDataUpdate -= OnDataUpdate;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, NativeProgressBars, OnNativeProgressBarPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, NativeTargetCursor, OnNativeTargetCursorPreDraw);
        hider.ShowAll();
        Plugin.NamePlateGui.RequestRedraw();
    }

    // The game is about to draw its plates: switch off the name and the HP bar of the enemies.
    private void OnDataUpdate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        var settings = plugin.Configuration.NamePlates;
        if (!settings.Enabled)
            return;

        foreach (var handler in handlers)
        {
            var kind = (int)handler.NamePlateKind;

            // A kind of plate that is switched off keeps the game's own plate: nothing is read or changed.
            var style = settings.StyleOf(RelationOf(handler, kind));
            if (!style.Active)
                continue;

            // Remember what the game wanted before it is switched off. A zero is either "the game wants nothing" or what
            // we wrote ourselves the last time, so it does not replace what we already know.
            var flags = handler.VisibilityFlags;
            if (handler.GameObject is { } gameObject)
            {
                lock (gameFlagsLock)
                {
                    // Plates that are neither enemies nor players: a zero the game just wrote is a real "show nothing".
                    if (flags != 0 || (kind != EnemyKind && kind != PlayerKind && handler.IsUpdating))
                        gameFlags[gameObject.GameObjectId] = flags;

                    // The colors the game gives this plate (its category: engaged, claimed, party, role...)..
                    gameColors[gameObject.GameObjectId] = (handler.TextColor, handler.EdgeColor);

                    // The small icon the game puts at the left of the name (hostile, neutral, hunt ranks...). -1: none.
                    gameNameIcons[gameObject.GameObjectId] = handler.NameIconId;

                    // The big icon the game floats above the plate (quest mark, objective...). 0: none.
                    // Once we switch the game's marker off the handler reads 0 on the frames the game does not refresh, so a zero
                    // only counts when the game just refreshed this plate.
                    if (handler.IsUpdating || handler.MarkerIconId != 0)
                    {
                        gameMarkerIcons[gameObject.GameObjectId] = handler.MarkerIconId;
                    }
                    else if (gameMarkerIcons.TryGetValue(gameObject.GameObjectId, out var known) && known != 0 && NativeMarkerIcon(gameObject) == 0)
                    {
                        // The game cleared the mark on the object (a quest was turned in) without refreshing the plate: our copy would
                        // keep painting it forever, so it is dropped here.
                        gameMarkerIcons[gameObject.GameObjectId] = 0;
                    }
                }
            }

            // The texts only change when the game refreshes the plate, so they are read then (and the first time).
            if (kind != EnemyKind && handler.GameObject is { } owner)
            {
                var known = false;
                lock (gameFlagsLock)
                    known = gameTexts.ContainsKey(owner.GameObjectId);

                if (handler.IsUpdating || !known)
                {
                    var rawName = handler.Name.TextValue;
                    var texts = new GameTexts(
                        rawName,
                        CleanTitle(handler.Title.TextValue),
                        handler.DisplayTitle,
                        handler.IsPrefixTitle,
                        IsJobName(StripUndrawable(rawName), owner));

                    lock (gameFlagsLock)
                        gameTexts[owner.GameObjectId] = texts;
                }
            }

            handler.VisibilityFlags = 0;

            // The game floats its own marker even when the plate is switched off: when ours is drawn the game's goes away.
            if (style.ShowMarkerIcon)
                handler.MarkerIconId = 0;
        }
    }

    // The icon the game itself keeps on the object (it is not the plate's copy, so our own zero never touches it).
    private static unsafe uint NativeMarkerIcon(Dalamud.Game.ClientState.Objects.Types.IGameObject gameObject)
    {
        if (gameObject.Address == IntPtr.Zero)
            return 0;

        return ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)gameObject.Address)->NamePlateIconId;
    }

    // Which kind of plate this is (the same kinds as the ones of the game snapshot).
    private static NamePlateRelation RelationOf(INamePlateUpdateHandler handler, int kind)
    {
        if (kind == EnemyKind)
            return NamePlateRelation.Enemy;

        if (handler.GameObject is not { } owner)
            return NamePlateRelation.Other;

        if (kind == PlayerKind)
            return GameDataProvider.PlayerRelation(owner);

        return owner is Dalamud.Game.ClientState.Objects.Types.IBattleChara ? NamePlateRelation.Friendly : NamePlateRelation.Other;
    }

    // An enemy that is part of your fight: the focus, the target of your target, or an enemy in combat that is attacking you or a member of your party.
    private static bool InMyFight(NamePlateSnapshot plate, GameSnapshot snapshot)
    {
        if (plate.EntityId == 0)
            return false;

        if (Plugin.TargetManager.FocusTarget is { } focus && focus.EntityId == plate.EntityId)
            return true;

        if (Plugin.TargetManager.Target?.TargetObject is { } targetOfTarget && targetOfTarget.EntityId == plate.EntityId)
            return true;

        if (Plugin.ObjectTable.SearchByEntityId(plate.EntityId) is not Dalamud.Game.ClientState.Objects.Types.IBattleChara chara
            || !chara.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.InCombat))
            return false;

        if (chara.TargetObject is not { } victim)
            return false;

        if (Plugin.ObjectTable.LocalPlayer is { } me && victim.EntityId == me.EntityId)
            return true;

        foreach (var member in snapshot.Party)
        {
            if (member.EntityId == victim.EntityId)
                return true;
        }

        return false;
    }

    // Same trick as the other native windows: do not let the game draw it and keep it hidden.
    private unsafe void OnNativeProgressBarPreDraw(AddonEvent type, AddonArgs args)
    {
        var settings = plugin.Configuration.NamePlates;
        // The game's progress bar of the target goes away when our progress bar replaces it for the enemies.
        var replaced = settings.EnemyNpcs.Active && settings.EnemyNpcs.ShowProgressBar || settings.EnemyPlayers.Active && settings.EnemyPlayers.ShowProgressBar;
        if (!settings.Enabled || !replaced || !plugin.CanHideNative("nameplates", "nameplates"))
            return;

        hider.Hide(args);
    }

    // The game's big target arrow is always hidden while the plates are on (our plate's accent ring marks the target).
    private unsafe void OnNativeTargetCursorPreDraw(AddonEvent type, AddonArgs args)
    {
        var settings = plugin.Configuration.NamePlates;
        if (!settings.Enabled || !plugin.CanHideNative("nameplates", "nameplates"))
            return;

        hider.Hide(args);
    }

    // Does the module want one of the game's windows hidden right now?
    private bool HidesNative(string windowName)
    {
        var settings = plugin.Configuration.NamePlates;
        if (!settings.Enabled || !plugin.CanHideNative("nameplates", "nameplates"))
            return false;

        if (windowName != NativeTargetCursor[0])
        {
            return settings.EnemyNpcs.Active && settings.EnemyNpcs.ShowProgressBar || settings.EnemyPlayers.Active && settings.EnemyPlayers.ShowProgressBar;
        }

        return true;
    }

    /// <summary>Gives the game's window back when ours is off or not working. Runs every frame from Plugin.Draw, even while our Draw is resting after a failure.</summary>
    public void RestoreNative() => hider.ShowAgain(HidesNative);

    public void Draw()
    {
        var settings = plugin.Configuration.NamePlates;

        // Tell the provider whether to read the plates at all (it costs nothing while this is off).
        plugin.GameData.WantNamePlates = settings.Enabled;
        if (!settings.Enabled)
            return;

        var snapshot = plugin.GameData.Current;
        if (!snapshot.IsLoggedIn || snapshot.NamePlates is null)
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var scale = UiScale.Overlay;

        // Only the kinds of plate that are switched on.
        var plates = snapshot.NamePlates.Where(p => settings.StyleOf(p.Relation).Active).ToList();

        // NPCs, objects and enemy NPCs that the walls or floors of the game hide from the camera (see PlateSight). The target is always kept; so are the focus, the target of the
        // target and the enemies that are fighting you or your party. Enemy players (PvP) are left alone.
        if (settings.HideBehindWalls)
        {
            PlateSight.NewFrame();
            plates = plates.Where(p => p.Relation switch
            {
                NamePlateRelation.Other => p.IsTarget || !PlateSight.IsHidden(p.Key),
                NamePlateRelation.Enemy => p.IsTarget || InMyFight(p, snapshot) || !PlateSight.IsHidden(p.Key),
                _ => true,
            }).ToList();
        }

        cutsceneMembers.Clear();
        partyJobs.Clear();
        foreach (var member in snapshot.Party)
        {
            partyJobs[member.EntityId] = member.JobId;
            if (member.Presence == Presence.ViewingCutscene)
                cutsceneMembers.Add(member.EntityId);
        }

        DrawPreview(drawList, scale, settings, snapshot);

        // The plates overlap like the game's own; the target is drawn last, so it is over the rest.
        var viewportSize = ImGuiHelpers.MainViewport.Size;
        foreach (var plate in plates.OrderBy(p => p.IsTarget))
        {
            // The plates are drawn under the windows of the game (the map, the menus, the character screen): around a window that is near they are
            // cut like the frames. A plate of an enemy, a party member or a friendly fighter that is out of reach (the game's own range and sight check) is as faded as in the
            // frames. Other players, NPCs and objects are left alone (a city full of players would mean a check for every one of them).
            // The check is made once per plate, not once for each part that the windows leave of it.
            var style = settings.StyleOf(plate.Relation);
            var playerLevel = snapshot.Player?.Level ?? 0;
            var fade = plugin.Configuration.HudBars.FadeOf(style.FadeOutOfReach, true) && plate.Relation is NamePlateRelation.Enemy or NamePlateRelation.EnemyPlayer or NamePlateRelation.Party or NamePlateRelation.Friendly &&
                ReachCheck.IsOutOfReach(plate.EntityId, plate.Relation is NamePlateRelation.Enemy or NamePlateRelation.EnemyPlayer);

            var point = new Vector2((plate.Ndc.X + 1f) * 0.5f * viewportSize.X, (1f - plate.Ndc.Y) * 0.5f * viewportSize.Y);
            plugin.GameCover.Draw(point, Vector2.Zero, 400f * scale, () =>
            {
                var fadeMark = DrawListFade.Mark(drawList);
                DrawPlate(drawList, scale, settings, style, plate, plate.IsTarget, playerLevel);

                if (fade)
                    DrawListFade.FadeSince(drawList, fadeMark, Fade.Alpha);
            });
        }

        DrawIconsWithoutPlate(drawList, scale, settings, snapshot);
    }

    // A member of the party the game draws no plate for at all (its name and bar are off or hidden by its own options): his class icon still
    // floats over his head, so the party can be told apart without names. Members with a plate are drawn by the plate itself.
    // The game's own job icons: 62000 + job (plain, gold outline) or 62100 + job (light, frame with the color of the role).
    private static readonly Dictionary<uint, string> JobNames = new();

    /// <summary>The name of a job in the language of the game, with its first letter in capitals (the sheet writes some of them in lower case).</summary>
    internal static string JobNameOf(uint jobId)
    {
        lock (JobNames)
        {
            if (JobNames.TryGetValue(jobId, out var known))
                return known;

            var name = string.Empty;
            if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(jobId, out var row))
            {
                name = row.Name.ToString();
                if (name.Length > 0)
                    name = char.ToUpperInvariant(name[0]) + name[1..];
            }

            JobNames[jobId] = name;
            return name;
        }
    }

    private static uint JobIconOf(PartyJobIconStyle iconStyle, uint jobId) =>
        (iconStyle == PartyJobIconStyle.Light ? 62100u : 62000u) + jobId;

    // The entity ids of the objects the game currently has a plate slot for (UI3DModule: the list of the nameplates). Null when it cannot be read or has nothing in it.
    private static unsafe HashSet<uint>? GameNamePlateObjects()
    {
        try
        {
            var module = FFXIVClientStructs.FFXIV.Client.UI.UIModule.Instance();
            if (module == null)
                return null;

            var ui3d = module->GetUI3DModule();
            if (ui3d == null)
                return null;

            var result = new HashSet<uint>();
            var ids = ui3d->NamePlateObjectIds;
            for (var i = 0; i < ids.Length; i++)
            {
                var id = ids[i].ObjectId;
                if (id != 0 && id != 0xE0000000u)
                    result.Add(id);
            }

            return result.Count > 0 ? result : null;
        }
        catch (Exception exception)
        {
            Plugin.Log.Warning(exception, "NahjaUI: the list of nameplates of the game could not be read.");
            return null;
        }
    }

    private void DrawIconsWithoutPlate(ImDrawListPtr drawList, float scale, NamePlateSettings settings, GameSnapshot snapshot)
    {
        var style = settings.Party;
        if (!style.Active || !style.ShowClassIconAlone || snapshot.NamePlates is null)
            return;

        var withPlate = new HashSet<uint>(snapshot.NamePlates.Where(p => p.Relation == NamePlateRelation.Party).Select(p => p.EntityId));
        var ownId = snapshot.Player?.EntityId ?? 0u;
        var listed = GameNamePlateObjects();

        foreach (var member in snapshot.Party)
        {
            if (member.EntityId == ownId || member.JobId == 0 || withPlate.Contains(member.EntityId))
                continue;

            // The game keeps a list of the objects it works the plates of (the ones in range and on screen). A member who is not in it is too far for the game to put
            // anything over his head, so no icon either. When the list cannot be read (or is empty) the icon is drawn as before.
            if (listed is not null && !listed.Contains(member.EntityId))
                continue;

            if (Plugin.ObjectTable.SearchByEntityId(member.EntityId) is not { } gameObject)
                continue;

            // A bit over the head. The game's own plate sits about there.
            if (!Plugin.GameGui.WorldToScreen(gameObject.Position + new Vector3(0f, 2.2f, 0f), out var screen))
                continue;

            var side = MathF.Max(MathF.Round(style.NameIconSizePx * scale), 4f);
            var min = new Vector2(MathF.Round(screen.X - side / 2f), MathF.Round(screen.Y - side));
            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(JobIconOf(style.JobIconStyle, member.JobId))).GetWrapOrEmpty();
            // Under the windows of the game, like the plates.
            plugin.GameCover.Draw(min, new Vector2(side, side), 100f * scale, () => drawList.AddImage(texture.Handle, min, min + new Vector2(side, side), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu));
        }
    }

    // One made-up plate of the kind whose tab is open, over a fixed place of the screen (a bit above the middle), with every piece it can have
    // (name, title, level, bar, cast, status icons). Never during combat, and it always carries the "PREVIEW" mark.
    private void DrawPreview(ImDrawListPtr drawList, float scale, NamePlateSettings settings, GameSnapshot snapshot)
    {
        var kind = PreviewKind;
        PreviewKind = null;

        if (kind is null || snapshot.Context.InCombat)
            return;

        var style = settings.StyleOf(kind.Value);
        if (!style.Active)
            return;

        var (name, level) = kind.Value switch
        {
            NamePlateRelation.Self => ("Nahja Stark", 100),
            NamePlateRelation.Party => ("Aldric", 100),
            NamePlateRelation.OtherPlayer => ("Selene", 100),
            NamePlateRelation.Friendly => ("Allied Soldier", 90),
            NamePlateRelation.Enemy => ("Gurangatch", 92),
            NamePlateRelation.EnemyPlayer => ("Dragoon", 100),
            _ => ("Aetheryte", 1)
        };

        var withCast = kind.Value != NamePlateRelation.Other;
        var plate = new NamePlateSnapshot(0, name, level, 620000, 1000000, new Vector2(0f, 0.1f), 1f,
            withCast ? new CastSnapshot(7, 1.2f, 3f, true) : null, kind.Value, PreviewKey, false, withCast ? StatusRowRenderer.PreviewEnfeeblements : null);

        var size = ImGuiHelpers.MainViewport.Size;
        var anchor = new Vector2((plate.Ndc.X + 1f) * 0.5f * size.X, (1f - plate.Ndc.Y) * 0.5f * size.Y);
        var plateSize = new Vector2(style.WidthPx * scale, style.HeightPx * scale);

        DrawPlate(drawList, scale, settings, style, plate, false, snapshot.Player?.Level ?? 0);
        PreviewBadge.Draw(drawList, new Vector2(anchor.X - plateSize.X / 2f, anchor.Y - 46f * scale));
    }

    private void DrawPlate(ImDrawListPtr drawList, float scale, NamePlateSettings settings, NamePlateStyle style, NamePlateSnapshot plate, bool isTarget, int playerLevel)
    {
        // What the game would have drawn for this plate (everything, when it is not known yet or the option is off).
        var flags = GameDrawsName | GameDrawsGauge;
        lock (gameFlagsLock)
        {
            if (gameFlags.TryGetValue(plate.Key, out var known))
                flags = known;
        }

        // The target always gets its HP bar, whatever the game's options say (looking at something is asking for more than its name).
        // The name still follows the game.
        if (isTarget)
            flags |= GameDrawsGauge;

        // The name and the title the game would have written (players); enemies keep the plain name.
        var displayName = plate.Name;
        GameTexts? texts = null;
        if (!plate.Relation.IsEnemy())
        {
            lock (gameFlagsLock)
                gameTexts.TryGetValue(plate.Key, out texts);

            // A plate where the game writes only the job of the player (the enemies of the Frontline) has no name to change: the text of the game is kept, in streamer mode too,
            // also when the plate was not recognised as an enemy's. The other plates keep their invented name in streamer mode.
            var jobOnly = texts is { JobOnly: true } && plate.Relation == NamePlateRelation.OtherPlayer;
            if (texts is not null && !string.IsNullOrWhiteSpace(texts.Name) && (jobOnly || !StreamerMode.IsAlias(plate.Name)))
                displayName = texts.Name;
        }

        if (plate.Relation == NamePlateRelation.EnemyPlayer)
        {
            // In PvP the game writes only the job over an enemy player: nothing to hide, so streamer mode leaves it alone.
            // A real name (Crystalline Conflict) is not a job, so it keeps its invented name.
            GameTexts? enemyTexts;
            lock (gameFlagsLock)
                gameTexts.TryGetValue(plate.Key, out enemyTexts);

            if (enemyTexts is { JobOnly: true })
            {
                displayName = enemyTexts.Name;
            }
            else if (plate.Key != PreviewKey && plugin.GameData.Current.Context.InPvP
                     && Plugin.ObjectTable.SearchByEntityId(plate.EntityId) is Dalamud.Game.ClientState.Objects.Types.IBattleChara enemy
                     && enemy.ClassJob.RowId != 0)
            {
                // In PvP an enemy player shows his job (what he plays is what matters, not who he is), also where the game writes his name (Crystalline Conflict).
                var jobName = JobNameOf(enemy.ClassJob.RowId);
                if (jobName.Length > 0)
                    displayName = jobName;
            }
        }

        // The made-up plate of the preview: players get a title, so the title can be placed.
        var isPreview = plate.Key == PreviewKey;
        if (isPreview && plate.Relation is NamePlateRelation.Self or NamePlateRelation.Party or NamePlateRelation.OtherPlayer)
            texts = new GameTexts(plate.Name, "Hero", true, false);

        // The game wraps some names in its own quote symbols (in PvP the plate of an enemy player is only its job, between two of them):
        // our font does not have them and they showed as "?". Only what the font can draw is kept.
        var drawableName = StripUndrawable(displayName);
        if (drawableName.Length > 0)
            displayName = drawableName;

        // The bar takes the color the game gives this plate (Character Configuration > Nameplates). The color of the name is
        // ours (the game's option colors the bar) and the outline of the texts is always black.
        var nameColor = ImGui.GetColorU32(style.NameColor);
        var edgeColor = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 1f));
        Vector4? gameBarColor = null;
        lock (gameFlagsLock)
        {
            if (gameColors.TryGetValue(plate.Key, out var colors))
            {
                var gameText = FromGame(colors.Text, 0xFFFFFFFFu);
                gameBarColor = ImGui.ColorConvertU32ToFloat4(gameText);
            }
        }

        var nameIconId = 0;
        var markerIconId = 0;
        lock (gameFlagsLock)
        {
            gameNameIcons.TryGetValue(plate.Key, out nameIconId);
            gameMarkerIcons.TryGetValue(plate.Key, out markerIconId);
        }

        // In some contents (the Frontline, for example) the game puts another icon in the slot of the job icon of a party member (the
        // gauge of the Frontline). The icon of a party member is always his job when we know it; the game's icon is only kept when it
        // wants one (a zero or less means the game shows none, and that is respected).
        if (plate.Relation == NamePlateRelation.Party && nameIconId > 0 && partyJobs.TryGetValue(plate.EntityId, out var knownJob) && knownJob != 0)
            nameIconId = (int)JobIconOf(style.JobIconStyle, knownJob);

        // An enemy player (PvP) also shows the icon of his job, the same set as a party member's: what he plays is what matters there. It goes next to the name, and the icon
        // the game gives (the Battle High of the Frontline, for example) stays at its left.
        var jobIconId = 0u;
        if (plate.Relation == NamePlateRelation.EnemyPlayer && !isPreview
            && Plugin.ObjectTable.SearchByEntityId(plate.EntityId) is Dalamud.Game.ClientState.Objects.Types.IBattleChara enemyPlayer
            && enemyPlayer.ClassJob.RowId != 0)
            jobIconId = JobIconOf(style.JobIconStyle, enemyPlayer.ClassJob.RowId);

        var hasHp = plate.Relation != NamePlateRelation.Other;

        // The small icon belongs to enemies and players. On friendly battle NPCs (the turn-in NPCs of a FATE, for example) the value
        // the game keeps in that slot is a leftover (sometimes a hostile icon, sometimes a class icon) that the game never shows.
        var hasNameIcon = hasHp && plate.Relation != NamePlateRelation.Friendly;
        // Your own plate has no bar while you are dead (it would only be an empty bar over your body). The made-up plate of the preview keeps it.
        var ownDead = plate.Relation == NamePlateRelation.Self && !isPreview && plate.MaxHp > 0 && plate.Hp == 0;
        var drawBar = hasHp && !ownDead && (flags & GameDrawsGauge) != 0;
        var drawName = (flags & GameDrawsName) != 0;

        // The target without a HP bar (an NPC, a door...) is marked with chevrons around its name, so its name always shows.
        var chevrons = isTarget && !hasHp;
        if (chevrons)
            drawName = true;

        var width = MathF.Round(style.WidthPx * scale);
        var height = MathF.Round(style.HeightPx * scale);
        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), height / 2f);

        // The game's point is in the range -1 to 1 with y going up: turn it into pixels of the screen.
        var size = ImGuiHelpers.MainViewport.Size;
        var screen = new Vector2((plate.Ndc.X + 1f) * 0.5f * size.X, (1f - plate.Ndc.Y) * 0.5f * size.Y);

        // The bar is centred under that point; the name above it overlaps the top edge.
        var min = new Vector2(MathF.Round(screen.X - width / 2f), MathF.Round(screen.Y));
        var max = min + new Vector2(width, height);

        if (drawBar)
        {
            drawList.AddRectFilled(min, max, ImGui.GetColorU32(style.BarBackgroundColor), rounding);

            // The fill is the full rounded bar cut by a clip rectangle, so a short fill never sticks out of the corners.
            var fraction = plate.MaxHp == 0 ? 0f : Math.Clamp(plate.Hp / (float)plate.MaxHp, 0f, 1f);
            var fillRight = MathF.Round(min.X + width * fraction);
            if (fillRight > min.X)
            {
                drawList.PushClipRect(min, new Vector2(fillRight, max.Y), true);
                BarGradient.Fill(drawList, min, max, ImGui.GetColorU32(gameBarColor ?? FallbackBarColor(plate.Relation)), rounding, ImDrawFlags.None, min.X, fillRight);
                drawList.PopClipRect();
            }

            // What was just lost or healed (the ghost of the bar). The made-up plate of the preview never changes, so it has none.
            if (!isPreview)
                HpGhost.Draw(drawList, plate.EntityId, 4, fraction, plate.MaxHp, min, max, gameBarColor ?? FallbackBarColor(plate.Relation), rounding);

            BorderStyle.BarRect(drawList, min, max, ImGui.GetColorU32(style.BarBorderColor), rounding, ImDrawFlags.None, 1f);

            if (isTarget)
            {
                // A line is centered on its rectangle: the rectangle is pushed out by half the line (whole pixels) so the ring starts
                // exactly where the bar ends (no gap of screen showing between the bar and the ring).
                var ringWidth = MathF.Max(2f, MathF.Round(2f * scale));
                var ring = new Vector2(ringWidth / 2f, ringWidth / 2f);
                drawList.AddRect(min - ring, max + ring, ImGui.GetColorU32(plugin.Configuration.TargetRingColor), rounding + ringWidth / 2f, ImDrawFlags.None, ringWidth);
            }
        }

        // A player of your party who is watching a cutscene: the game's own icon of that status, on a point of the HP bar.
        // The preview of the Party tab always shows it, so it can be placed. While the plate has no bar (the player is not targeted) the icon goes
        // centered over his head instead (see below), and it comes back to this place when the bar shows.
        var showsCutsceneIcon = style.ShowCutsceneIcon && GameDataProvider.CutsceneIconId != 0 && plate.Relation == NamePlateRelation.Party
                                && (isPreview || cutsceneMembers.Contains(plate.EntityId));
        if (showsCutsceneIcon && drawBar)
        {
            var cutsceneSide = MathF.Max(MathF.Round(style.CutsceneIconSizePx * scale), 4f);
            var cutsceneAttach = min + (max - min) * style.CutsceneIconBarAnchor.Fraction() + new Vector2(style.CutsceneIconOffsetX, style.CutsceneIconOffsetY) * scale;
            var cutsceneMin = cutsceneAttach - new Vector2(cutsceneSide, cutsceneSide) * style.CutsceneIconBarAnchor.Fraction();
            cutsceneMin = new Vector2(MathF.Round(cutsceneMin.X), MathF.Round(cutsceneMin.Y));
            var cutsceneTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(GameDataProvider.CutsceneIconId)).GetWrapOrEmpty();
            drawList.AddImage(cutsceneTexture.Handle, cutsceneMin, cutsceneMin + new Vector2(cutsceneSide, cutsceneSide), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);
        }

        // Where the big marker goes: over the name block (title included) when the name shows, over the bar otherwise.
        var markerTop = min.Y;
        var markerCenterX = min.X + (max.X - min.X) / 2f;

        if (drawName)
        {
            var showLevel = hasHp && style.LevelMode != NamePlateLevelMode.Hidden
                            && !(style.HideSameLevel && plate.Level == playerLevel);
            var levelText = style.LevelMode == NamePlateLevelMode.WithPrefix ? $"Lv {plate.Level}" : plate.Level.ToString();
            var text = showLevel ? $"{displayName}  {levelText}" : displayName;
            // The size is the height of the letters; a line is that tall, and the next one starts a gap below.
            using (var face = plugin.Fonts.PushCap(OverlayFont.NahjaDisplay, style.NameSize))
            {
                // Name and title are ONE block of text (title in the line above or under the name, as the game puts it).
                // The same point of the block is placed on the chosen point of the bar, then the offset moves it.
                var title = texts is { ShowTitle: true } && !string.IsNullOrWhiteSpace(texts.Title) ? texts.Title : null;
                var textSize = face.Measure(text);
                var lineGap = MathF.Round(face.Height * 0.45f);
                var titleSize = title is null ? Vector2.Zero : face.Measure(title);

                var anchorFraction = style.NameAnchor.Fraction();
                var offset = new Vector2(style.NameOffsetX, style.NameOffsetY) * scale;

                // Where the name alone would be.
                var namePos = min + (max - min) * anchorFraction - new Vector2(textSize.X * anchorFraction.X, textSize.Y * 0.5f) + offset;

                // The small icon is part of the name line: the whole line (icon + name + level) is what gets centered.
                var iconSlots = 0;
                if (style.ShowNameIcon && hasNameIcon)
                {
                    if (nameIconId > 0)
                        iconSlots++;

                    if (jobIconId > 0)
                        iconSlots++;
                }

                var iconWidth = iconSlots * (MathF.Round(style.NameIconSizePx * scale) + MathF.Round(style.NameIconGapPx * scale));
                var lineWidth = iconWidth + textSize.X;

                var blockWidth = MathF.Max(lineWidth, titleSize.X);
                var blockLeft = min.X + (max.X - min.X) * anchorFraction.X - blockWidth * anchorFraction.X + offset.X;

                // With a title the block gets taller. A name placed over the bar grows upwards (so the extra line never
                // covers the bar); a name placed under or beside the bar grows downwards.
                var blockTop = namePos.Y;
                var titleAbove = title is not null && texts!.TitleAbove;
                if (title is not null && anchorFraction.Y < 0.5f)
                    blockTop -= titleSize.Y + lineGap;

                markerTop = blockTop;
                markerCenterX = blockLeft + blockWidth / 2f;

                var nameTop = titleAbove ? blockTop + titleSize.Y + lineGap : blockTop;
                var titleTop = titleAbove ? blockTop : blockTop + textSize.Y + lineGap;

                // Each line is lined up inside the block like the name is on the bar (left, centre or right).
                var nameX = MathF.Round(blockLeft + (blockWidth - lineWidth) * anchorFraction.X + iconWidth);
                var pos = new Vector2(nameX, MathF.Round(nameTop));

                var leftEdge = pos.X;

                // The game's small icon at the left of the name (only for plates with HP: on objects and NPCs the value the game keeps in
                // that slot is not shown by the game itself, it looked like a leftover, e.g. a hostile icon on a quest destination).
                if (iconSlots > 0)
                {
                    var side = MathF.Round(style.NameIconSizePx * scale);
                    var step = side + MathF.Round(style.NameIconGapPx * scale);
                    var iconX = pos.X;

                    // From the name to the left: the icon of his job (enemy players), then the one the game gives.
                    foreach (var iconId in new[] { jobIconId, nameIconId > 0 ? (uint)nameIconId : 0u })
                    {
                        if (iconId == 0)
                            continue;

                        iconX -= step;
                        var iconMin = new Vector2(iconX, MathF.Round(pos.Y + (textSize.Y - side) / 2f));
                        var iconTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
                        drawList.AddImage(iconTexture.Handle, iconMin, iconMin + new Vector2(side, side), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);
                        leftEdge = iconMin.X;
                    }
                }

                if (showLevel)
                {
                    // The name and the level are two pieces, so the level can have its own color.
                    var namePart = $"{displayName}  ";
                    face.Draw(drawList, pos, namePart, nameColor, edgeColor);
                    var levelPos = new Vector2(MathF.Round(pos.X + face.Width(namePart)), pos.Y);
                    face.Draw(drawList, levelPos, levelText, ImGui.GetColorU32(style.LevelColor), edgeColor);
                }
                else
                {
                    face.Draw(drawList, pos, text, nameColor, edgeColor);
                }

                // The target without a HP bar: chevrons pointing in at both sides of the name line.
                if (chevrons)
                {
                    var accent = ImGui.GetColorU32(plugin.Configuration.TargetRingColor);
                    var chevronGap = MathF.Round(4f * scale);
                    var leftChevronWidth = face.Width("\u203A");
                    face.Draw(drawList, new Vector2(MathF.Round(leftEdge - chevronGap - leftChevronWidth), pos.Y), "\u203A", accent, edgeColor);
                    face.Draw(drawList, new Vector2(MathF.Round(pos.X + textSize.X + chevronGap), pos.Y), "\u2039", accent, edgeColor);
                }

                if (title is not null)
                {
                    var titleX = MathF.Round(blockLeft + (blockWidth - titleSize.X) * anchorFraction.X);
                    face.Draw(drawList, new Vector2(titleX, MathF.Round(titleTop)), title, nameColor, edgeColor);
                }
            }
        }

        // A party member whose name the game does not write: his class icon is always there, centered over the head when the game draws nothing, and
        // centered over the HP bar when it draws only the bar (below 100 %). When the name shows, the icon next to the name is the class icon, so
        // this one is not drawn (never twice). It is the icon the game puts next to the name when it has one, else the icon of his job.
        if (plate.Relation == NamePlateRelation.Party && style.ShowClassIconAlone && !drawName)
        {
            var classIconId = nameIconId > 0 ? (uint)nameIconId : partyJobs.TryGetValue(plate.EntityId, out var partyJob) && partyJob != 0 ? JobIconOf(style.JobIconStyle, partyJob) : 0u;
            if (classIconId != 0)
            {
                var classSide = MathF.Max(MathF.Round(style.NameIconSizePx * scale), 4f);
                var classMin = new Vector2(MathF.Round(markerCenterX - classSide / 2f), MathF.Round(markerTop - classSide - MathF.Round(2f * scale)));
                var classTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(classIconId)).GetWrapOrEmpty();
                drawList.AddImage(classTexture.Handle, classMin, classMin + new Vector2(classSide, classSide), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);

                // What goes over the head or the bar (the cutscene icon of a plate with no bar, the big marker) goes above this icon.
                markerTop = classMin.Y;
            }
        }

        // The cutscene icon of a plate with no bar: centered over the head (over the name when it shows), a little above it.
        if (showsCutsceneIcon && !drawBar)
        {
            var cutsceneSide = MathF.Max(MathF.Round(style.CutsceneIconSizePx * scale), 4f);
            var cutsceneGap = MathF.Round(2f * scale);
            var cutsceneMin = new Vector2(MathF.Round(markerCenterX - cutsceneSide / 2f), MathF.Round(markerTop - cutsceneSide - cutsceneGap));
            var cutsceneTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(GameDataProvider.CutsceneIconId)).GetWrapOrEmpty();
            drawList.AddImage(cutsceneTexture.Handle, cutsceneMin, cutsceneMin + new Vector2(cutsceneSide, cutsceneSide), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);

            // The big marker (if the game has one) goes above this icon.
            markerTop = cutsceneMin.Y;
        }

        // The game's big marker, centered over the name block and sitting on top of it.
        if (style.ShowMarkerIcon && markerIconId > 0)
        {
            var side = MathF.Round(style.MarkerIconSizePx * scale);
            var markerMin = new Vector2(
                MathF.Round(markerCenterX - side / 2f + style.MarkerOffsetX * scale),
                MathF.Round(markerTop - side + style.MarkerOffsetY * scale));
            var markerTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup((uint)markerIconId)).GetWrapOrEmpty();
            drawList.AddImage(markerTexture.Handle, markerMin, markerMin + new Vector2(side, side), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);
        }

        // Text-only plates (Others) never have a progress bar or status icons.
        var hasExtras = plate.Relation != NamePlateRelation.Other;

        if (hasExtras && style.ShowProgressBar && plate.Cast is not null && plate.Cast.TotalTime > 0f)
        {
            var progressBarHeight = MathF.Round(style.ProgressBarHeightPx * scale);
            var progressBarWidth = style.ProgressBarWidthPx > 0 ? MathF.Round(style.ProgressBarWidthPx * scale) : width;

            // A point of the progress bar on a point of the HP bar, then moved by the offsets (plus Y is up in the page, saved downwards).
            var hpBarSize = max - min;
            var progressBarPos = min + hpBarSize * style.ProgressBarBarAnchor.Fraction()
                                 - new Vector2(progressBarWidth, progressBarHeight) * style.ProgressBarBarAnchor.Fraction();
            progressBarPos = new Vector2(MathF.Round(progressBarPos.X), MathF.Round(progressBarPos.Y));

            progressBarPos += new Vector2(MathF.Round(style.ProgressBarOffsetX * scale), MathF.Round(style.ProgressBarOffsetY * scale));
            DrawProgressBar(drawList, scale, style, plate.Cast, progressBarPos.X, progressBarPos.Y, progressBarWidth);
        }

        // The rows of status icons are attached to the HP bar, so they only go with plates that draw one.
        if (hasExtras && drawBar && plate.Statuses is { Count: > 0 } statuses)
        {
            var playerId = plugin.GameData.Current.Player?.EntityId ?? 0u;
            var barSize = max - min;
            // The preview shows both rows (enhancements and enfeeblements), whatever the filters say.
            var enhancements = isPreview ? StatusRowRenderer.PreviewEnhancements : statuses;
            plugin.StatusRows.DrawRows(drawList, style.Enhancements, style.Enfeeblements, enhancements, statuses, isPreview, playerId, min, barSize, "nameplate", !plate.Relation.IsEnemy());
        }
    }

    // The game wraps the title in its own quote symbols (special characters our font does not have, they showed as "?").
    // Everything the font cannot draw is dropped and the title gets plain quotes.
    private static string CleanTitle(string raw)
    {
        var text = StripUndrawable(raw);
        return text.Length == 0 ? string.Empty : $"\u00AB{text}\u00BB";
    }

    // Is this text the name of the job of the player? (the game's own text, in the language of the game)
    private static bool IsJobName(string text, Dalamud.Game.ClientState.Objects.Types.IGameObject? owner)
    {
        if (text.Length == 0 || owner is not Dalamud.Game.ClientState.Objects.Types.IBattleChara chara)
            return false;

        if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(chara.ClassJob.RowId, out var row))
            return false;

        var job = row.Name.ToString();
        return !string.IsNullOrWhiteSpace(job) && text.Contains(job, StringComparison.OrdinalIgnoreCase);
    }

    // Keeps only the characters the NahjaUI fonts can draw (the same ranges as OverlayFonts: Latin, accents, common punctuation).
    private static string StripUndrawable(string raw)
    {
        var kept = new System.Text.StringBuilder(raw.Length);
        foreach (var c in raw)
        {
            var drawable = (c >= 0x20 && c <= 0x7E) || (c >= 0xA0 && c <= 0x17F) || (c >= 0x2010 && c <= 0x2027);
            if (drawable)
                kept.Append(c);
        }

        return kept.ToString().Trim();
    }

    // The game stores a color as a number (red in the lowest byte, like the colors of ImGui). A zero alpha means "not set":
    // it is drawn solid. A zero color gives the fallback.
    private static uint FromGame(uint value, uint fallback)
    {
        if (value == 0)
            return fallback;

        return (value >> 24) == 0 ? value | 0xFF000000u : value;
    }

    // Only until the game's color of a plate is known (the first frames).
    private static Vector4 FallbackBarColor(NamePlateRelation relation) =>
        relation.IsEnemy() ? EnemyColor : new Vector4(0.62f, 0.62f, 0.72f, 1f);

    // The progress bar: the fill, the action name and the time. The colors are ours (Nameplates page); the fill says if the cast
    // can be interrupted. The texts are placed like the other frame texts.
    private void DrawProgressBar(ImDrawListPtr drawList, float scale, NamePlateStyle settings, CastSnapshot cast, float left, float top, float width)
    {
        var height = MathF.Round(settings.ProgressBarHeightPx * scale);
        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), height / 2f);
        var min = new Vector2(left, top);
        var max = min + new Vector2(width, height);
        var color = cast.Interruptible ? settings.ProgressBarColor : settings.ProgressBarUninterruptibleColor;

        drawList.AddRectFilled(min, max, ImGui.GetColorU32(settings.ProgressBarBackgroundColor), rounding);

        // The fill is the full rounded frame cut by a clip rectangle, so it never sticks out of the corners.
        var fraction = Math.Clamp(cast.CurrentTime / cast.TotalTime, 0f, 1f);
        var fillRight = MathF.Round(min.X + width * fraction);

        if (fillRight > min.X)
        {
            drawList.PushClipRect(min, new Vector2(fillRight, max.Y), true);
            BarGradient.Fill(drawList, min, max, ImGui.GetColorU32(color), rounding, ImDrawFlags.None, min.X, fillRight);
            drawList.PopClipRect();
        }

        BorderStyle.BarRect(drawList, min, max, ImGui.GetColorU32(settings.ProgressBarBorderColor), rounding, ImDrawFlags.None, 1f);

        var boxSize = max - min;
        var timeText = settings.ProgressBarTimeMode == NahjaUI.Modules.ProgressBars.ProgressBarTimeMode.Remaining
            ? MathF.Max(0f, cast.TotalTime - cast.CurrentTime).ToString("0.0")
            : $"{cast.CurrentTime:0.0} / {cast.TotalTime:0.0}";
        // The action name is shortened with "..." so it does not go out of the bar or run into the time.
        if (settings.ProgressBarName.Enabled)
        {
            var timeArea = plugin.HudBarSystem.MeasureText(timeText, settings.ProgressBarTime, min, boxSize);
            plugin.HudBarSystem.DrawText(drawList, GameNames.CastName(cast.ActionType, cast.ActionId), settings.ProgressBarName, min, boxSize, fitInBox: true, avoid: timeArea);
        }

        if (settings.ProgressBarTime.Enabled)
            plugin.HudBarSystem.DrawText(drawList, timeText, settings.ProgressBarTime, min, boxSize);
    }
}
