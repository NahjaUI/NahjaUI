using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.PartyListBar;

namespace NahjaUI.Modules.HudBars;

/// <summary>
/// Draws the HUD bars: yours, your target's, the target of your target and your focus. Each is a HP bar with the
/// name and the HP text drawn over it where the user wants them and a shield on top of the HP. Yours can also have a
/// MP bar. It also hides the game's own player bar. It only reads the game snapshot.
/// </summary>
internal sealed class HudBarModule : IDisposable
{
    // The game's own bars: yours (HP and MP), the main part of the target info
    // (it includes the target of target) and the focus. The target's statuses (_TargetInfoBuffDebuff) are hidden only while
    // our own enhancement or enfeeblement rows of the target frame are on. The target cursor (_TargetCursor) is left alone. With the target info set to one single window in the game's HUD layout, that window (_TargetInfo) is hidden whole.
    private const string NativePlayerBar = "_ParameterWidget";
    private const string NativeTargetBar = "_TargetInfoMainTarget";
    private const string NativeFocusBar = "_FocusTargetInfo";

    private const string NativeTargetStatuses = "_TargetInfoBuffDebuff";

    // With "Display Target Info Independently" off in the game's HUD layout, the game draws the target as one single window
    // (_TargetInfo: bar, statuses and cast bar together) and the separate parts above do not exist. It is hidden together with the bar.
    private const string NativeTargetCombined = "_TargetInfo";

    private static readonly string[] NativeBars = { NativePlayerBar, NativeTargetBar, NativeFocusBar, NativeTargetStatuses, NativeTargetCombined };

    // What is shown in the preview when the real unit is not there.
    private static readonly UnitSnapshot SamplePlayer = new(
        0, "Nahja Stark", 24, 100, 104071, 140000, 7200, 10000, false, null, Array.Empty<StatusSnapshot>(), true, 14);

    private static readonly UnitSnapshot SampleTarget = new(
        0, "Occult Knight", 0, 99, 412300, 650000, 0, 0, false, null, Array.Empty<StatusSnapshot>(), false, 0, true);

    private static readonly UnitSnapshot SampleTargetOfTarget = new(
        0, "Rowan Vale", 19, 100, 133420, 145000, 0, 0, false, null, Array.Empty<StatusSnapshot>(), true, 0, false);

    private static readonly UnitSnapshot SampleFocus = new(
        0, "Sensual Sandy", 0, 99, 250000, 650000, 0, 0, false, null, Array.Empty<StatusSnapshot>(), false, 0, true);

    private readonly Plugin plugin;
    private readonly NativeWindowHider hider = new();

    public HudBarModule(Plugin plugin)
    {
        this.plugin = plugin;

        // The vanilla style: the player's frame ends 210 px at the left of the middle of the screen and the target's starts 210 px at its right, both
        // 240 px down. The target of target hangs from the right of the target frame and the focus frame from its bottom.
        PlayerElement = plugin.Layout.Register("hudbar.player", "Player frame", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Right,
            OffsetX = -210,
            OffsetY = 240,
            Width = 180,
            Height = 24
        });

        // The MP bar can live in its own box, for example next to the job gauge.
        MpElement = plugin.Layout.Register("hudbar.player.mp", "Player MP bar", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 224,
            Width = 156,
            Height = 8
        });

        // In PvP there are no job gauges: the MP bar goes on top of the global cooldown bar (1 px apart, like the other stacked bars).
        // Like every bar of the column, it has its own place for each job (the presets set it above the bar of that job).
        MpPvpElement = plugin.Layout.Register("hudbar.player.mp.pvp", "Player MP bar (PvP)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Top,
            OffsetX = 0,
            OffsetY = 224,
            Width = 240,
            Height = 6
        });

        // The target takes the mirrored place of the player's frame. The small ones sit under and over it, at its right.
        TargetElement = plugin.Layout.Register("hudbar.target", "Target frame", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Left,
            OffsetX = 210,
            OffsetY = 240,
            Width = 180,
            Height = 24
        });

        TargetOfTargetElement = plugin.Layout.Register("hudbar.targetoftarget", "Target of target frame", new ElementLayout
        {
            AttachTo = "hudbar.target",
            ScreenAnchor = AnchorPoint.Right,
            SelfAnchor = AnchorPoint.Left,
            OffsetX = 3,
            OffsetY = 0,
            Width = 150,
            Height = 24
        });

        FocusElement = plugin.Layout.Register("hudbar.focus", "Focus frame", new ElementLayout
        {
            AttachTo = "hudbar.target",
            ScreenAnchor = AnchorPoint.Bottom,
            SelfAnchor = AnchorPoint.Top,
            OffsetX = 0,
            OffsetY = 90,
            Width = 180,
            Height = 24
        });

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, NativeBars, OnNativePreDraw);
    }

    public LayoutElement PlayerElement { get; }

    public LayoutElement TargetElement { get; }

    public LayoutElement TargetOfTargetElement { get; }

    public LayoutElement FocusElement { get; }

    public LayoutElement MpElement { get; }

    public LayoutElement MpPvpElement { get; }

    // Are we in PvP now (read once per frame in Draw; the frames use it for the name of the enemy players).
    private bool inPvpNow;

    // Is the player level synced now (or is this a preview)? Frames whose level is "only when synced" use it.
    private bool levelSyncedNow;

    /// <summary>
    /// Set by the settings page every frame it is open: the frame then shows sample values when the real unit is not
    /// there, so its look can be adjusted. (Unlock mode shows the sample too.)
    /// </summary>
    public bool PreviewRequested { get; set; }

    // True during a frame in which the sample values are allowed (settings page open or unlock mode).
    private bool PreviewActive { get; set; }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, NativeBars, OnNativePreDraw);
        hider.ShowAll();
        RestoreCursor();
        ClearMouseOver();
    }

    // The game's cursor is kept only while the mouse is over one of our frames (the setting is global in Dalamud, so it is
    // put back as soon as the mouse leaves). Called once per frame after everything has been drawn.
    private bool cursorWanted;
    private bool cursorChanged;

    // A group of status icons asks to keep the game's cursor while the mouse is over one of its icons.
    internal void KeepGameCursor() => cursorWanted = true;

    // The mouse may be taken from the game only for a press that started over one of our frames. A press that started elsewhere (for
    // example the right click that closes the game's menu, which also starts the camera) must reach the game with its release too,
    // or the game keeps thinking the button is held and the cursor is lost.
    private bool capturedLastFrame;
    private bool capturedThisFrame;
    private bool pressIsOurs;

    internal bool MayCapture()
    {
        if (!ImGui.IsAnyMouseDown())
        {
            pressIsOurs = false;
            capturedThisFrame = true;
            return true;
        }

        if (!pressIsOurs && capturedLastFrame
            && (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle)))
            pressIsOurs = true;

        if (pressIsOurs)
            capturedThisFrame = true;

        return pressIsOurs;
    }

    // How much lighter a frame gets while the mouse is over it (white, 0 to 1).
    private const float HoverLightenAlpha = 0.09f;

    // The unit under the mouse this frame (one of our frames), to publish as the game's mouseover target.
    private uint mouseOverEntityId;
    private bool mouseOverOnFrame;   // The mouse is over one of our frames this frame, even if the unit of that frame has no entity id (a member of the party in another area can come with 0).
    private bool mouseOverPublished;

    /// <summary>The entity id of the unit whose frame of ours has the mouse over it right now (0 = none). Used by the mouseover actions.</summary>
    internal uint HoveredFrameEntityId { get; private set; }

    /// <summary>The mouse is over a frame of ours (a unit's), whether or not that unit can be found. The mouseover actions drop the action when the unit is not there.</summary>
    internal bool HoveredFrameAny { get; private set; }

    private void ClearMouseOver()
    {
        HoveredFrameEntityId = 0;
        HoveredFrameAny = false;

        if (!mouseOverPublished)
            return;

        mouseOverPublished = false;
        Plugin.TargetManager.MouseOverTarget = null;
    }

    // Tells the game which unit is under the mouse (only while the mouse is over one of our frames), and takes it back when the mouse leaves.
    private void UpdateMouseOver()
    {
        var entityId = mouseOverEntityId;
        var onFrame = mouseOverOnFrame;
        mouseOverEntityId = 0;
        mouseOverOnFrame = false;

        if (entityId == 0)
        {
            ClearMouseOver();
            HoveredFrameAny = onFrame;
            return;
        }

        var target = Plugin.ObjectTable.SearchByEntityId(entityId);
        if (target is null)
        {
            // A unit that is too far to be in the object table: the game has nothing to publish as the mouseover target, but the mouse is still over its frame, so the
            // mouseover actions must know (they send the action to it and the game answers "not in range" instead of the action landing on you).
            ClearMouseOver();
            HoveredFrameEntityId = entityId;
            HoveredFrameAny = true;
            return;
        }

        Plugin.TargetManager.MouseOverTarget = target;
        mouseOverPublished = true;
        HoveredFrameEntityId = entityId;
        HoveredFrameAny = true;
    }

    internal void UpdateCursor()
    {
        UpdateMouseOver();

        capturedLastFrame = capturedThisFrame;
        capturedThisFrame = false;

        if (cursorWanted)
        {
            Plugin.PluginInterface.UiBuilder.OverrideGameCursor = false;
            cursorChanged = true;
        }
        else
        {
            RestoreCursor();
        }

        cursorWanted = false;
    }

    private void RestoreCursor()
    {
        if (!cursorChanged)
            return;

        Plugin.PluginInterface.UiBuilder.OverrideGameCursor = true;
        cursorChanged = false;
    }

    // ---------------------------------------------------------------- hiding the game's bar

    // Runs right before the game draws its own bar. Skipping the drawing hides it completely, even during its animations.
    private unsafe void OnNativePreDraw(AddonEvent type, AddonArgs args)
    {
        if (!HidesNative(args.AddonName))
            return;

        hider.Hide(args);
    }

    // Does this module want the game's window hidden right now?
    private bool HidesNative(string windowName)
    {
        var frames = plugin.Configuration.HudBars;

        // The game's window stays when this module is not working or the data of the unit it shows could not be read.
        var section = windowName == NativeFocusBar ? "focus" : "target";
        if (windowName == NativePlayerBar ? !plugin.CanHideNative("frames") : !plugin.CanHideNative("frames", section))
            return false;

        switch (windowName)
        {
            case NativeTargetStatuses:
                var target = frames.Target;
                return target.Enabled && (target.Enhancements.Enabled || target.Enfeeblements.Enabled);

            // The game's player bar (HP and MP together) is hidden whenever the Parameter bar page is Enabled.
            case NativePlayerBar:
                return frames.Player.Enabled;

            case NativeTargetBar:
            case NativeTargetCombined:
                return frames.Target.Enabled;

            case NativeFocusBar:
                return frames.Focus.Enabled;

            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Gives the game's window back when ours is off or not working. Runs every frame from Plugin.Draw, even while our Draw is resting after a failure.</summary>
    public void RestoreNative() => hider.ShowAgain(HidesNative);

    public void Draw()
    {
        var snapshot = plugin.GameData.Current;
        // The preview of a page of the menu is never shown during combat (made-up data must not stay in a real fight); unlock mode is a choice of the player.
        var menuPreview = (PreviewRequested
            || plugin.Layout.IsPreviewing(PlayerElement.Id) || plugin.Layout.IsPreviewing(MpElement.Id) || plugin.Layout.IsPreviewing(MpPvpElement.Id) || plugin.Layout.IsPreviewing(TargetElement.Id)
            || plugin.Layout.IsPreviewing(TargetOfTargetElement.Id) || plugin.Layout.IsPreviewing(FocusElement.Id)) && !snapshot.Context.InCombat;
        var preview = menuPreview || plugin.Layout.UnlockMode;
        PreviewRequested = false;
        PreviewActive = preview;

        var frames = plugin.Configuration.HudBars;

        // The HP bar and the MP bar are two things: each one is on or off for the job you play. A box that is off
        // cannot be moved in unlock mode.
        var player = snapshot.IsLoggedIn ? snapshot.Player : null;
        var hpOn = frames.Player.Enabled;
        var mpOn = frames.Player.Enabled && (player is null || frames.Player.IsMpOn(GameNames.ProfileJobId(player.JobId)));

        PlayerElement.IsHidden = player is not null && !hpOn;

        // In PvP (no job gauges) the MP bar of every job is shown, in its own box on top of the global cooldown bar; in PvE it is the usual one.
        var inPvp = snapshot.Context.InPvP;
        inPvpNow = inPvp;

        // Unlock mode can show the elements of PvE or of PvP whatever is being played (its buttons).
        inPvp = plugin.Layout.ViewPvp(inPvp);
        levelSyncedNow = snapshot.Context.LevelSynced || preview;
        MpElement.IsHidden = inPvp || (player is not null && !mpOn);
        MpPvpElement.IsHidden = !inPvp || !frames.Player.ShowMpInPvp;

        // While you are dead the bar of your own HP is not drawn (it would only be an empty black bar in the middle of the screen). Unlock mode and the previews still show it.
        var dead = player is not null && (player.IsDead || player.Hp == 0);

        if (hpOn && (preview || !dead))
            DrawUnit(frames.Player, PlayerElement, snapshot.Player, SamplePlayer, true, preview);

        // (The box of PvP is also drawn while it is selected in the Layout page, so it can be placed outside PvP.)
        if (frames.Player.Enabled && ((inPvp && frames.Player.ShowMpInPvp) || plugin.Layout.IsPreviewing(MpPvpElement.Id)))
            DrawPlayerMp(frames.Player, MpPvpElement, snapshot.Player, preview);

        if (mpOn && !inPvp)
            DrawPlayerMp(frames.Player, MpElement, snapshot.Player, preview);

        DrawUnit(frames.Target, TargetElement, snapshot.Target, SampleTarget, false, preview);
        DrawUnit(frames.TargetOfTarget, TargetOfTargetElement, snapshot.TargetOfTarget, SampleTargetOfTarget, false, preview);
        DrawUnit(frames.Focus, FocusElement, snapshot.Focus, SampleFocus, false, preview);
    }

    // One frame: the real unit when there is one, a sample while the settings are open or in unlock mode, else nothing.
    private void DrawUnit(HudBarSettings settings, LayoutElement element, UnitSnapshot? unit, UnitSnapshot sample, bool isPlayerFrame, bool preview)
    {
        if (!settings.Enabled || !plugin.Layout.IsShown(element, preview))
            return;

        var isReal = unit is not null;

        if (unit is null)
        {
            if (!preview)
                return;

            unit = sample;
        }

        // Everything of the frame is drawn around the game's own right click menu, never over it.
        var (barPos, barSize) = LayoutManager.GetRect(element.Layout);
        plugin.GameCover.Draw(barPos, barSize, 400f * UiScale.Overlay, () =>
        {
            DrawFrame(settings, element, unit, isPlayerFrame);

            // Enhancements and enfeeblements: not on the target of target (only a small frame) nor on the player (its own page, "Status effects").
            if (!isPlayerFrame && unit.Kind != UnitKind.Object && !ReferenceEquals(settings, plugin.Configuration.HudBars.TargetOfTarget))
            {
                var drawList = ImGui.GetBackgroundDrawList();
                var playerId = plugin.GameData.Current.Player?.EntityId ?? 0;
                var enhancements = isReal ? unit.Statuses : StatusRowRenderer.PreviewEnhancements;
                var enfeeblements = isReal ? unit.Statuses : StatusRowRenderer.PreviewEnfeeblements;

                var frames = plugin.Configuration.HudBars;
                var place = ReferenceEquals(settings, frames.Player) ? "player" : ReferenceEquals(settings, frames.Focus) ? "focus" : "target";

                plugin.StatusRows.DrawRows(drawList, settings.Enhancements, settings.Enfeeblements, enhancements, enfeeblements, !isReal, playerId, barPos, barSize, place, !unit.IsHostile);
            }
        });

        // Made-up data is always marked.
        if (!isReal && !plugin.Layout.UnlockMode)
            PreviewBadge.Draw(ImGui.GetBackgroundDrawList(), barPos);

        // Clicks only make sense on a real unit, and not while the boxes are being moved (they use the same place).
        // The target of target only selects with the left click: the game gives it no menu.
        if (isReal && !plugin.Layout.UnlockMode)
        {
            var isToT = ReferenceEquals(settings, plugin.Configuration.HudBars.TargetOfTarget);

            // The target of target shown as just its name (no frame): the click stays, but there is no bar to light up.
            HandleClicks(element, unit, !isToT, veil: !isToT || settings.ShowFrame);
        }
    }

    // ---------------------------------------------------------------- clicks

    // A see-through window exactly over the frame takes the mouse clicks, so the game does not get them.
    // Left click targets the unit. Right click opens the game's own menu for the unit.
    private void HandleClicks(LayoutElement element, UnitSnapshot unit, bool contextMenu, bool veil = true)
    {
        var (pos, size) = LayoutManager.GetRect(element.Layout);
        HandleClicks(element.Id, pos, size, unit, contextMenu, veil: veil);
    }

    // The same, for a box that is not a layout element of its own (the bars of the party list).
    // hitPos and hitSize: a bigger place that answers to the mouse than the one that is drawn (the veil stays on the bar). The Enmity List uses it so the whole row
    // of an enemy, and not only its thin bar, takes the mouseover and the click.
    internal void HandleClicks(string id, Vector2 pos, Vector2 size, UnitSnapshot unit, bool contextMenu = true, Vector2? hitPos = null, Vector2? hitSize = null, bool veil = true)
    {
        if (size.X < 1f || size.Y < 1f)
            return;

        var areaPos = hitPos ?? pos;
        var areaSize = hitSize ?? size;

        // Where a game window is over our frame (its menu, the map...), our click areas step aside so the window can be clicked.
        var covered = plugin.GameCover.Contains(ImGui.GetIO().MousePos);
        var overRect = ImGui.IsMouseHoveringRect(areaPos, areaPos + areaSize, false);

        if (covered)
            return;

        // No window over the frame: while the mouse is over the box we tell Dalamud the mouse is ours (so the game does not
        // get the click) and read the click ourselves.
        var hovered = overRect && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if (!hovered || !MayCapture())
            return;

        ImGui.SetNextFrameWantCaptureMouse(true);

        // Dalamud swaps the game's cursor for the Windows one while it captures the mouse; this asks it to keep the game's.
        cursorWanted = true;
        mouseOverEntityId = unit.EntityId;
        mouseOverOnFrame = true;

        // A light veil over the frame tells where the mouse is (and which unit a mouseover action will use). Not when there is no frame to light up.
        if (veil)
            ImGui.GetBackgroundDrawList().AddRectFilled(
                pos,
                pos + size,
                ImGui.GetColorU32(new Vector4(1f, 1f, 1f, HoverLightenAlpha)),
                MathF.Round(GlobalColors.Current.Rounding * UiScale.Overlay));

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            var clicked = Plugin.ObjectTable.SearchByEntityId(unit.EntityId);
            if (clicked is not null)
                Plugin.TargetManager.Target = clicked;
        }

        // Right click: the game's own menu for that unit (the same one as on its own frames), where the game has one.
        if (contextMenu && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            OpenGameMenu(unit);
    }

    // Opens the game's own right click menu for a unit, at the mouse. Returns false when it could not.
    private static unsafe bool OpenGameMenu(UnitSnapshot unit)
    {
        var gameObject = Plugin.ObjectTable.SearchByEntityId(unit.EntityId);
        if (gameObject is null)
            return false;

        var agent = AgentHUD.Instance();
        if (agent == null)
            return false;

        agent->OpenContextMenuFromTarget((GameObject*)gameObject.Address);
        return true;
    }

    // The MP bar of the player (CP for crafters, GP for gatherers): its own bar, in its own box of the Layout.
    private void DrawPlayerMp(HudBarSettings settings, LayoutElement element, UnitSnapshot? unit, bool preview)
    {
        if (!plugin.Layout.IsShown(element, preview))
            return;

        float fraction;
        uint mp, maxMp;

        if (unit is not null && unit.MaxMp > 0)
        {
            fraction = Math.Clamp(unit.Mp / (float)unit.MaxMp, 0f, 1f);
            mp = unit.Mp;
            maxMp = unit.MaxMp;
        }
        else if (preview)
        {
            fraction = 0.7f; // a sample, so there is something to see and drag
            mp = 8400;
            maxMp = 12000;

            if (!plugin.Layout.UnlockMode)
                PreviewBadge.Draw(ImGui.GetBackgroundDrawList(), LayoutManager.GetRect(element.Layout).Item1);
        }
        else
        {
            return;
        }

        // The Black Mage in Astral Fire: the bar says when the MP no longer reaches for Fire and for Flare (see BlackMageMp). The preview of the Black Mage
        // page shows the three states one after the other, also with its own fill, so each one can be seen.
        Vector4? fillColor = null;
        var blackMage = plugin.Configuration.JobGauges.BlackMage;
        if (ReferenceEquals(element, MpElement) && blackMage.ColorMpBar)
        {
            var state = BlackMageMp.IsPreviewing ? BlackMageMp.PreviewState : BlackMageMp.Current(unit);
            if (BlackMageMp.IsPreviewing)
                fraction = BlackMageMp.PreviewFraction;

            fillColor = state switch
            {
                BlackMageMpState.AreaWarning => blackMage.MpAreaColor,
                BlackMageMpState.Warning => blackMage.MpWarningColor,
                BlackMageMpState.Empty => blackMage.MpEmptyColor,
                _ => null
            };
        }

        // The Dark Knight (from level 30, the first thing that costs MP): everything that costs MP costs exactly 3000, so the bar has a mark every 3000 and
        // changes color while there is less than that, and from 9000 up (the maximum is 10000) it changes again: the MP is about to cap. It only tracks the MP, not Dark Arts.
        var darkKnightMarks = false;
        var darkKnightSettings = plugin.Configuration.JobGauges.DarkKnight;
        if (ReferenceEquals(element, MpElement) && darkKnightSettings.Enabled && unit is { JobId: 32, Level: >= 30 })
        {
            darkKnightMarks = darkKnightSettings.ShowMpMarks;
            if (darkKnightSettings.ColorMpBar && unit.Mp < 3000)
                fillColor = darkKnightSettings.MpLowColor;
            else if (darkKnightSettings.ColorMpOvercap && unit.Mp >= 9000)
                fillColor = darkKnightSettings.MpOvercapColor;
        }

        // The Red Mage (from level 64, when it learns Verraise): the bar turns red while there is less than 2400 MP, what Verraise costs, to know whether a raise is possible.
        // No mark on the bar, only the color.
        var redMageSettings = plugin.Configuration.JobGauges.RedMage;
        if (ReferenceEquals(element, MpElement) && redMageSettings.ColorMpBar && unit is { JobId: 35, Level: >= 64 } && unit.Mp < 2400)
            fillColor = redMageSettings.MpLowColor;

        // The jobs that raise with an MP cost of 2400 (the Red Mage with Verraise from level 64, the healers with their raise from level 12): below that there is not
        // enough MP to raise someone, and the bar changes color.
        if (ReferenceEquals(element, MpElement))
        {
            var jobGauges = plugin.Configuration.JobGauges;
            if (unit is { JobId: 35, Level: >= 64 } && jobGauges.RedMage.ColorMpBar && unit.Mp < 2400)
                fillColor = jobGauges.RedMage.MpLowColor;
            else if (unit is { JobId: 24, Level: >= 12 } && jobGauges.WhiteMage.ColorMpBar && unit.Mp < 2400)
                fillColor = jobGauges.WhiteMage.MpLowColor;
            else if (unit is { JobId: 26 or 27, Level: >= 12 } && jobGauges.Summoner.ColorMpBar && unit.Mp < 2400)
                fillColor = jobGauges.Summoner.MpLowColor;
            else if (unit is { JobId: 28, Level: >= 12 } && jobGauges.Scholar.ColorMpBar && unit.Mp < 2400)
                fillColor = jobGauges.Scholar.MpLowColor;
            else if (unit is { JobId: 33, Level: >= 12 } && jobGauges.Astrologian.ColorMpBar && unit.Mp < 2400)
                fillColor = jobGauges.Astrologian.MpLowColor;
            else if (unit is { JobId: 40, Level: >= 12 } && jobGauges.Sage.ColorMpBar && unit.Mp < 2400)
                fillColor = jobGauges.Sage.MpLowColor;
        }

        // The White Mage in PvP: below 2000 MP Recuperate and Purify cannot be cast, and the bar changes color.
        if (ReferenceEquals(element, MpPvpElement) && unit is { JobId: 24 } && plugin.Configuration.JobGauges.WhiteMage is { ColorMpBarPvp: true } whiteMagePvp && unit.Mp < 2000)
            fillColor = whiteMagePvp.MpLowColorPvp;

        var scale = UiScale.Overlay;
        var (pos, size) = LayoutManager.GetRect(element.Layout);
        var drawList = ImGui.GetBackgroundDrawList();
        var thickness = MathF.Max(1f, MathF.Round(scale));

        plugin.GameCover.Draw(pos, size, 400f * scale, () =>
        {
            DrawMpBar(drawList, settings, pos, pos + size, fraction, scale, thickness, fillColor);

            if (darkKnightMarks && maxMp > 3000)
            {
                for (var cost = 3000u; cost < maxMp; cost += 3000u)
                {
                    var x = MathF.Round(pos.X + size.X * (cost / (float)maxMp));
                    drawList.AddLine(new Vector2(x, pos.Y), new Vector2(x, pos.Y + size.Y), ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.75f)), thickness);
                }
            }

            // The number over the bar, with the same choices as the HP text.
            var mpText = settings.MpText;
            DrawText(drawList, UnitTextFormatter.FormatValue(mpText, mp, maxMp), mpText.Text, pos, size);
        });
    }

    private void DrawFrame(HudBarSettings settings, LayoutElement element, UnitSnapshot unit, bool isPlayerFrame)
    {
        var scale = UiScale.Overlay;
        var (pos, size) = LayoutManager.GetRect(element.Layout);
        var max = pos + size;
        var drawList = ImGui.GetBackgroundDrawList();

        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));
        var fadeMark = DrawListFade.Mark(drawList);

        // Something without HP (an object, a shopkeeper) is a full bar in its colour.
        var hasHp = unit.MaxHp > 0;
        var fraction = hasHp ? Math.Clamp(unit.Hp / (float)unit.MaxHp, 0f, 1f) : (unit.Kind == UnitKind.Character ? 0f : 1f);
        var fillColor = HpColor(settings, unit, isPlayerFrame);

        // The target of target can be shown as just its name (no bar): the box stays only as the place of the text and the click.
        var barShown = !ReferenceEquals(settings, plugin.Configuration.HudBars.TargetOfTarget) || settings.ShowFrame;

        // Background, then the HP. The right end of the fill is straight, cut with a clip rectangle.
        if (barShown)
            drawList.AddRectFilled(pos, max, ImGui.GetColorU32(settings.BackgroundColor), rounding);

        var fillRight = MathF.Round(pos.X + size.X * fraction);
        if (barShown && fillRight > pos.X)
        {
            // The whole rounded bar, cut at the end of the HP: the fill never sticks out of the rounded corners
            // (with a straight end it did when the HP was between about 95% and 100%).
            drawList.PushClipRect(pos, new Vector2(fillRight, max.Y), true);
            BarGradient.Fill(drawList, pos, max, ImGui.GetColorU32(fillColor), rounding, ImDrawFlags.None, pos.X, fillRight);
            drawList.PopClipRect();
        }

        // What was just lost or healed (the ghost of the bar), only for a unit that has HP.
        if (barShown && hasHp)
            HpGhost.Draw(drawList, unit.EntityId, element.Id.GetHashCode(), fraction, unit.MaxHp, pos, max, fillColor, rounding);

        if (barShown && unit.ShieldPercent > 0)
            DrawShield(drawList, settings, pos, size, fraction, rounding, unit.ShieldPercent);

        if (barShown)
            BorderStyle.BarRect(drawList, pos, max, ImGui.GetColorU32(settings.BorderColor), rounding, ImDrawFlags.None, thickness);

        // The texts are drawn last, over everything, and may stick out of the bar.
        // The name is shortened with "..." when it runs into the HP text (and when it starts inside the bar and would go out of it).
        var name = UnitTextFormatter.FormatName(unit.Name, settings.NameFormat, unit.IsPlayer, settings.NameFormatOnlyPlayers);

        // In PvP an enemy player can show his job instead of his name (an option of each frame).
        if (settings.PvpJobAsName && inPvpNow && unit.IsPlayer && (unit.IsHostile || ReachCheck.IsEnemy(unit.EntityId)) && unit.JobId != 0)
        {
            var jobName = NahjaUI.Modules.NamePlates.NamePlateModule.JobNameOf(unit.JobId);
            if (jobName.Length > 0)
                name = jobName;
        }

        // No HP number for things that have no HP.
        string? hpText = null;
        if (barShown && (hasHp || unit.Kind == UnitKind.Character))
            hpText = UnitTextFormatter.FormatValue(settings, unit.Hp, unit.MaxHp);

        var hpArea = hpText is null ? null : MeasureText(hpText, settings.Hp, pos, size);
        NameReserve(settings, unit, isPlayerFrame, name, out var reserveBefore, out var reserveAfter);
        var nameRect = DrawText(drawList, name, settings.Name, pos, size, fitInBox: true, avoid: hpArea, reserveBefore: reserveBefore, reserveAfter: reserveAfter);
        DrawNameParts(drawList, settings, unit, isPlayerFrame, pos, size, nameRect);

        if (hpText is not null)
            DrawText(drawList, hpText, settings.Hp, pos, size);

        // A target or focus that is out of reach (the game's own range and sight check, with the reference action of an enemy or of an ally) is faded like the party list.
        if (!isPlayerFrame && unit.Kind == UnitKind.Character && plugin.Configuration.HudBars.FadeOf(settings.FadeOutOfReach, false) &&
            !ReferenceEquals(settings, plugin.Configuration.HudBars.TargetOfTarget) && ReachCheck.IsOutOfReach(unit.EntityId, ReachCheck.IsEnemy(unit.EntityId)))
        {
            DrawListFade.FadeSince(drawList, fadeMark, Fade.Alpha);
        }
    }

    // The shield is as tall as the bar and follows its rounded corners.
    // If it fits, it goes right after the HP. If HP and shield together are more than the bar, the shield is drawn from the
    // right end of the bar over the HP (the more shield, the further left it reaches), so there is always a visible block.
    // It is translucent (66 %): the HP under it still shows through.
    internal static void DrawShield(ImDrawListPtr drawList, HudBarSettings settings, Vector2 pos, Vector2 size, float fraction, float rounding, byte shieldPercent)
    {
        var max = pos + size;
        var shieldFraction = Math.Min(shieldPercent / 100f, 1f);

        var overflows = fraction + shieldFraction > 1f;
        var startFraction = overflows ? 1f - shieldFraction : fraction;
        var endFraction = Math.Min(fraction + shieldFraction, 1f);

        var left = MathF.Round(pos.X + size.X * startFraction);
        var right = MathF.Round(pos.X + size.X * endFraction);
        if (right <= left)
            return;

        // 66 % of the color of Appearance: at half transparency the yellow over a blue or green bar came out grey, and opaque it hid the HP under it.
        var color = settings.ShieldColor;
        color.W = Math.Clamp(color.W * 0.66f, 0f, 1f);

        // The rounded bar cut to the part of the shield: it follows the corners of the bar, never sticks out of them.
        drawList.PushClipRect(new Vector2(left, pos.Y), new Vector2(right, max.Y), true);
        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(color), rounding);
        drawList.PopClipRect();
    }

    // The colour of the HP: the hostile colour for enemies, and for players (characters controlled by a person) always the colour
    // of their role. Anything else (friendly NPCs) uses the friendly colour.
    // Sunset Orange (183, 92, 45): the colour of Ember, the chocobo of the author. It is the colour while the game's own is not known.
    private static readonly Vector4 DefaultChocoboColor = new(183f / 255f, 92f / 255f, 45f / 255f, 1f);

    // The colour of the chocobo frame: the colour the chocobo has now (read from the game). Dark coats (the blacks) are lifted to a
    // minimum brightness so the bar can be seen; the hue and the saturation are kept.
    private Vector4 ChocoboColor()
    {
        var color = plugin.GameData.ChocoboColor ?? DefaultChocoboColor;

        // Brightness (the biggest channel): below 0.62 every channel is scaled up so the biggest one reaches it (black becomes grey).
        var max = MathF.Max(color.X, MathF.Max(color.Y, color.Z));
        if (max < 0.62f)
        {
            if (max <= 0.001f)
                return new Vector4(0.62f, 0.62f, 0.62f, 1f);

            var scale = 0.62f / max;
            return new Vector4(color.X * scale, color.Y * scale, color.Z * scale, 1f);
        }

        return color;
    }

    internal Vector4 HpColor(HudBarSettings settings, UnitSnapshot unit, bool isPlayerFrame)
    {
        if (unit.IsCompanion)
            return ChocoboColor();

        if (unit.Kind == UnitKind.Object)
            return GlobalColors.Current.ObjectColor;

        if (unit.Kind == UnitKind.Pet)
            return GlobalColors.Current.PetMinion;

        var isPlayer = isPlayerFrame || unit.IsPlayer;

        // The "hostile" flag of the game is not on everything you can attack (a training dummy does not carry it): the game itself is asked too.
        if (!isPlayer && (unit.IsHostile || ReachCheck.IsEnemy(unit.EntityId)))
            return GlobalColors.Current.EnemyHp;

        if (isPlayer)
            return settings.RoleColor
                ? JobRoles.Color(plugin.Configuration.HudBars, unit.JobId, GlobalColors.Current.FriendlyNpc)
                : GlobalColors.Current.FrameHp;

        return GlobalColors.Current.FriendlyNpc;
    }

    // A MP bar between two corners, filled to <fraction>.
    private static void DrawMpBar(ImDrawListPtr drawList, HudBarSettings settings, Vector2 min, Vector2 max, float fraction, float scale, float thickness, Vector4? fill = null)
    {
        var width = max.X - min.X;
        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), (max.Y - min.Y) / 2f);

        drawList.AddRectFilled(min, max, ImGui.GetColorU32(settings.MpBackgroundColor), rounding);

        var fillRight = MathF.Round(min.X + width * fraction);
        if (fillRight > min.X)
        {
            drawList.PushClipRect(min, new Vector2(fillRight, max.Y), true);
            BarGradient.Fill(drawList, min, max, ImGui.GetColorU32(fill ?? settings.MpColor), rounding, ImDrawFlags.None, min.X, fillRight);
            drawList.PopClipRect();
        }

        BorderStyle.BarRect(drawList, min, max, ImGui.GetColorU32(settings.MpBorderColor), rounding, ImDrawFlags.None, thickness);
    }

    // Where the top left corner of a text goes: the same point of the text is placed on the anchor of the box, then the offset moves it.
    // Horizontally the same point of text and box meet; vertically the CENTRE of the letters goes on the anchor line.
    private static Vector2 PlaceText(FrameTextSettings settings, Vector2 boxPos, Vector2 boxSize, Vector2 textSize, float scale)
    {
        var fraction = settings.Anchor.Fraction();
        var pos = boxPos + boxSize * fraction - new Vector2(textSize.X * fraction.X, textSize.Y * 0.5f) + new Vector2(settings.OffsetX, settings.OffsetY) * scale;
        return new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));
    }

    /// <summary>The area a text would take (null when it is off or empty). Another text can use it to keep away from it.</summary>
    internal (Vector2 Min, Vector2 Max)? MeasureText(string text, FrameTextSettings settings, Vector2 boxPos, Vector2 boxSize, OverlayFont font = OverlayFont.NahjaDisplay)
    {
        if (!settings.Enabled || string.IsNullOrEmpty(text))
            return null;

        using (var face = plugin.Fonts.PushCap(font, settings.TextSize))
        {
            var textSize = face.Measure(text);
            var pos = PlaceText(settings, boxPos, boxSize, textSize, UiScale.Overlay);
            return (pos, pos + textSize);
        }
    }

    // Draws a text attached to a point of the bar: the same point of the text is placed on it, then the offset moves it.
    // White (or the chosen colour) with a black outline, readable over any bar colour and over the game behind it.
    // With <fitInBox> a text is shortened and ends in "..." (if not even the dots fit, nothing is drawn) when:
    //  - it runs into the area <avoid> (another text), always; and
    //  - it goes out of the box at the left or the right, but only if it STARTS inside the box (its point of the bar, moved by the
    //    offsets, is inside the box). A text the user put outside the box on purpose is never cut for that. With <ignoreVertical> only the
    //    horizontal position counts: a text placed above or below the box (a name over a thin bar) is still cut to the width of the box.
    //  - <reserveBefore> and <reserveAfter> (px) are room for parts that hang before or after the text (the job icon and the level of a name): the text and its parts
    //    are ONE block. The anchor and the offsets place the whole block, and the cuts above count the whole block, so the parts never go out of the bar or into <avoid>.
    //    The area that is returned is the one of the text alone.
    internal (Vector2 Min, Vector2 Max)? DrawText(ImDrawListPtr drawList, string text, FrameTextSettings settings, Vector2 boxPos, Vector2 boxSize, OverlayFont font = OverlayFont.NahjaDisplay,
        bool fitInBox = false, (Vector2 Min, Vector2 Max)? avoid = null, bool ignoreVertical = false, float reserveBefore = 0f, float reserveAfter = 0f)
    {
        if (!settings.Enabled || string.IsNullOrEmpty(text))
            return null;

        var scale = UiScale.Overlay;

        // The size is in logical pixels: the fonts are already built scaled by the UI scale.
        // The size is the height of the letters (not of the font's line box).
        using (var face = plugin.Fonts.PushCap(font, settings.TextSize))
        {
            var textSize = face.Measure(text);
            var pos = PlaceBlockText(settings, boxPos, boxSize, textSize, scale, reserveBefore, reserveAfter);

            if (fitInBox)
            {
                var gap = MathF.Round(4f * scale);

                // Does the text start inside the box? Its point of the box, moved by the offsets, is the start.
                var startPoint = boxPos + boxSize * settings.Anchor.Fraction() + new Vector2(settings.OffsetX, settings.OffsetY) * scale;
                var startsInside = startPoint.X >= boxPos.X && startPoint.X <= boxPos.X + boxSize.X
                                   && (ignoreVertical || (startPoint.Y >= boxPos.Y && startPoint.Y <= boxPos.Y + boxSize.Y));
                var cut = text.Length;

                while (true)
                {
                    var candidate = cut >= text.Length ? text : text.Substring(0, cut) + "...";
                    var candidateSize = face.Measure(candidate);
                    var candidatePos = PlaceBlockText(settings, boxPos, boxSize, candidateSize, scale, reserveBefore, reserveAfter);

                    // The block is the text with what hangs before and after it.
                    var blockLeft = candidatePos.X - reserveBefore;
                    var blockRight = candidatePos.X + candidateSize.X + reserveAfter;
                    var fits = !startsInside || (blockLeft >= boxPos.X && blockRight <= boxPos.X + boxSize.X);

                    if (fits && avoid is { } area)
                    {
                        var overlapsX = blockLeft < area.Max.X + gap && blockRight > area.Min.X - gap;
                        var overlapsY = candidatePos.Y < area.Max.Y && candidatePos.Y + candidateSize.Y > area.Min.Y;
                        fits = !(overlapsX && overlapsY);
                    }

                    if (fits)
                    {
                        text = candidate;
                        pos = candidatePos;
                        break;
                    }

                    // Not even the three dots fit: nothing is drawn.
                    if (cut == 0)
                        return null;

                    cut--;
                }
            }

            face.Draw(drawList, pos, text, ImGui.GetColorU32(settings.Color));
            return (pos, pos + face.Measure(text));
        }
    }

    // Where a text goes when it has parts hanging before and after it: the block (before + text + after) is placed like a text of that width, then the text is moved past what is before it.
    private static Vector2 PlaceBlockText(FrameTextSettings settings, Vector2 boxPos, Vector2 boxSize, Vector2 textSize, float scale, float reserveBefore, float reserveAfter)
    {
        if (reserveBefore <= 0f && reserveAfter <= 0f)
            return PlaceText(settings, boxPos, boxSize, textSize, scale);

        var block = PlaceText(settings, boxPos, boxSize, new Vector2(textSize.X + reserveBefore + reserveAfter, textSize.Y), scale);
        return new Vector2(MathF.Round(block.X + reserveBefore), block.Y);
    }

    // Players with a job have a job icon, and so does the chocobo companion (it has no job).
    private static bool HasJobIcon(UnitSnapshot unit, bool isPlayerFrame) =>
        unit.IsCompanion || ((isPlayerFrame || unit.IsPlayer) && unit.JobId != 0);

    /// <summary>
    /// The room that the job icon and the level take before and after the name (px, with their gaps), so the name can be drawn as one block with them.
    /// Only the parts next to the name count (a free one has its own place), and nothing when the name itself is not drawn (then the parts hang from its point).
    /// </summary>
    internal void NameReserve(HudBarSettings settings, UnitSnapshot unit, bool isPlayerFrame, string name, out float before, out float after)
    {
        before = 0f;
        after = 0f;

        if (!settings.Name.Enabled || string.IsNullOrEmpty(name))
            return;

        var scale = UiScale.Overlay;
        var gap = MathF.Round(3f * scale);
        var icon = settings.Icon;
        var level = settings.Level;

        if (icon.Enabled && HasJobIcon(unit, isPlayerFrame) && icon.Placement != NamePartPlacement.Free)
        {
            var room = MathF.Max(MathF.Round(icon.SizePx * scale), 4f) + gap;
            if (icon.Placement == NamePartPlacement.BeforeName)
                before += room;
            else
                after += room;
        }

        if (LevelShown(level, unit) && level.Placement != NamePartPlacement.Free)
        {
            var levelText = level.Prefix ? $"Lv {unit.Level}" : unit.Level.ToString();
            using var face = plugin.Fonts.PushCap(OverlayFont.NahjaDisplay, level.Text.TextSize);
            var room = face.Measure(levelText).X + gap;
            if (level.Placement == NamePartPlacement.BeforeName)
                before += room;
            else
                after += room;
        }
    }

    // The job icon and the level of a frame. Next to the name (before or after it) they follow the name: the level is the part nearest to it and
    // the icon goes beyond the level. Free, they have a place of their own over the bar. <nameRect> is the area the name really took (null when it is not drawn).
    // The level is drawn when it is on, the unit has one and, if the frame asks for it, the player is level synced.
    private bool LevelShown(FrameLevelSettings level, UnitSnapshot unit) =>
        level.Enabled && unit.Level > 0 && (!level.OnlyWhenSynced || levelSyncedNow);

    internal void DrawNameParts(ImDrawListPtr drawList, HudBarSettings settings, UnitSnapshot unit, bool isPlayerFrame, Vector2 pos, Vector2 size, (Vector2 Min, Vector2 Max)? nameRect)
    {
        var icon = settings.Icon;
        var level = settings.Level;
        var showIcon = icon.Enabled && HasJobIcon(unit, isPlayerFrame);
        var showLevel = LevelShown(level, unit);
        if (!showIcon && !showLevel)
            return;

        var scale = UiScale.Overlay;
        var gap = MathF.Round(3f * scale);

        // Without a name the parts hang from the point where it would have been.
        var hasName = nameRect is not null;
        var point = PlaceText(settings.Name, pos, size, Vector2.Zero, scale);
        var rect = nameRect ?? (point, point);
        var centreY = (rect.Min.Y + rect.Max.Y) / 2f;

        var left = rect.Min.X;
        var leftTaken = hasName;
        var right = rect.Max.X;
        var rightTaken = hasName;

        if (showLevel)
        {
            var levelText = level.Prefix ? $"Lv {unit.Level}" : unit.Level.ToString();
            if (level.Placement == NamePartPlacement.Free)
            {
                DrawText(drawList, levelText, level.Text, pos, size);
            }
            else
            {
                using var face = plugin.Fonts.PushCap(OverlayFont.NahjaDisplay, level.Text.TextSize);
                var textSize = face.Measure(levelText);
                float x;
                if (level.Placement == NamePartPlacement.BeforeName)
                {
                    x = left - (leftTaken ? gap : 0f) - textSize.X;
                    left = x;
                    leftTaken = true;
                }
                else
                {
                    x = right + (rightTaken ? gap : 0f);
                    right = x + textSize.X;
                    rightTaken = true;
                }

                face.Draw(drawList, new Vector2(MathF.Round(x), MathF.Round(centreY - textSize.Y * 0.5f)), levelText, ImGui.GetColorU32(level.Text.Color));
            }
        }

        if (showIcon)
        {
            var side = MathF.Max(MathF.Round(icon.SizePx * scale), 4f);
            Vector2 min;
            if (icon.Placement == NamePartPlacement.Free)
            {
                var fraction = icon.Anchor.Fraction();
                var attach = pos + size * fraction + new Vector2(icon.OffsetX, icon.OffsetY) * scale;
                min = attach - new Vector2(side, side) * fraction;
            }
            else if (icon.Placement == NamePartPlacement.BeforeName)
            {
                min = new Vector2(left - (leftTaken ? gap : 0f) - side, centreY - side / 2f);
            }
            else
            {
                min = new Vector2(right + (rightTaken ? gap : 0f), centreY - side / 2f);
            }

            min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));

            // The game's own job icons: 62000 + job id (plain) or 62100 + job id (light).
            // The chocobo companion has no job: its own icons are 62044 (plain) and 62144 (light).
            var iconId = unit.IsCompanion
                ? (icon.Style == PartyJobIconStyle.Light ? 62144u : 62044u)
                : (icon.Style == PartyJobIconStyle.Light ? 62100u : 62000u) + unit.JobId;
            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
            drawList.AddImage(texture.Handle, min, min + new Vector2(side, side), Vector2.Zero, Vector2.One, 0xFFFFFFFFu);
        }
    }
}
