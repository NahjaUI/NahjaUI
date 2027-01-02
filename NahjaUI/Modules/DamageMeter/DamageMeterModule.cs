using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.HudBars;
using NahjaUI.Modules.PartyListBar;

namespace NahjaUI.Modules.DamageMeter;

/// <summary>
/// The damage meter: an optional header and one bar per player of the fight with the numbers of IINACT, in the style of the rest of the interface
/// (the same fonts, the role colors of the frames, the borders of Appearance). It only draws what IINACT reports; without IINACT it draws nothing.
/// It is isolated like every module (Plugin.Draw guards it), and the connection to IINACT lives in <see cref="DamageMeterClient"/>, which only exists while the meter is on.
/// A right click on the meter opens a small menu with the saved fights.
/// </summary>
internal sealed class DamageMeterModule : IDisposable
{
    // What the settings page shows when there is no fight yet.
    private static readonly MeterFight SampleFight = new(
        "Sample fight", "02:41", 31250, 5033000, true, DateTime.UtcNow,
        new[]
        {
            new MeterRow("Warrior Of Light", "VPR", 8420, 1356000, 27, false),
            new MeterRow("YOU", "BRD", 7310, 1177000, 24, true),
            new MeterRow("Minfilia Warde", "BLM", 6980, 1124000, 22, false),
            new MeterRow("Thancred Waters", "DRG", 5900, 950000, 19, false),
            new MeterRow("Alisaie Leveilleur", "PLD", 1800, 290000, 5, false),
            new MeterRow("Urianger Augurelt", "WHM", 840, 135000, 3, false)
        });

    private readonly Plugin plugin;
    private readonly Dictionary<string, uint> jobIds = new(StringComparer.OrdinalIgnoreCase);
    private DamageMeterClient? client;
    private int seenGeneration;

    // The length each bar is drawn with right now (by player), so it can glide toward the real one. Cleared when another fight is shown.
    private readonly Dictionary<string, float> shownFractions = new();
    private readonly HashSet<string> seenNames = new();
    private (int View, int Generation, bool Sample) shownKey;

    // The first player shown when there are more players than bars (the mouse wheel moves it), and how far it can go.
    private int scrollOffset;
    private int scrollMax;

    // The right click menu: open or not, where, and whether it was opened this very frame (that click must not close it).
    private bool menuOpen;
    private bool menuJustOpened;
    private Vector2 menuPos;

    // Which corner of the menu goes on the mouse (1 = the right / bottom one), and the size it had last frame: together they keep it inside the screen.
    private Vector2 menuPivot;
    private Vector2 menuSize;

    public DamageMeterModule(Plugin plugin)
    {
        this.plugin = plugin;

        Element = plugin.Layout.Register("damagemeter", "Damage meter", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.BottomRight,
            SelfAnchor = AnchorPoint.BottomRight,
            OffsetX = -60,
            OffsetY = -60,
            Width = 240,
            Height = 100
        });

        // Shown in the panel of unlock mode, under X and Y.
        Element.DrawOptions = () =>
        {
            var settings = plugin.Configuration.DamageMeter;
            var fromBottom = settings.StartFromBottom;
            if (ImGui.Checkbox("Start drawing from the bottom", ref fromBottom))
            {
                settings.StartFromBottom = fromBottom;
                plugin.RequestSave();
            }
        };
    }

    public LayoutElement Element { get; }

    /// <summary>Set by the settings page every frame it is open: a sample fight is shown when there is no real one.</summary>
    public bool PreviewRequested { get; set; }

    /// <summary>What the settings page shows about the connection (null while the meter is off).</summary>
    public DamageMeterClient? Client => client;

    /// <summary>The fight on the screen: -1 is the current (or the last) one, 0 and up are the ones before it.</summary>
    public int ViewIndex { get; set; } = -1;

    public void Dispose()
    {
        StopClient();
    }

    private void StopClient()
    {
        menuOpen = false;
        if (client is null)
            return;

        var old = client;
        client = null;
        try
        {
            old.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Damage meter: could not close the connection.");
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private bool leftWasDown;
    private bool rightWasDown;
    private bool buttonPressedNow;       // A mouse button (left or right) went down this frame, read from Windows (the game may keep the click from ImGui).

    public void Draw()
    {
        var leftDown = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        var rightDown = (GetAsyncKeyState(0x02) & 0x8000) != 0;
        buttonPressedNow = (leftDown && !leftWasDown) || (rightDown && !rightWasDown);
        leftWasDown = leftDown;
        rightWasDown = rightDown;

        var settings = plugin.Configuration.DamageMeter;
        settings.MigrateLegacy();
        var open = PreviewRequested;
        PreviewRequested = false;

        // Off: nothing is connected and nothing is drawn.
        if (!settings.Enabled)
        {
            StopClient();
            ViewIndex = -1;
            return;
        }

        client ??= new DamageMeterClient();
        client.MaxHistory = settings.SavedFights;
        client.Tick();

        var snapshot = plugin.GameData.Current;
        if (!snapshot.IsLoggedIn)
        {
            menuOpen = false;
            return;
        }

        // A new fight started: the meter goes back to showing the current one.
        var generation = client.Generation;
        if (generation != seenGeneration)
        {
            seenGeneration = generation;
            ViewIndex = -1;
        }

        // Never made-up data during combat (unlock mode is a choice of the player).
        var preview = ((open || plugin.Layout.IsPreviewing(Element.Id)) && !snapshot.Context.InCombat) || plugin.Layout.UnlockMode;

        var fight = ChooseFight();
        var isSample = false;
        if (fight is null || fight.Rows.Count == 0)
        {
            if (!preview)
            {
                menuOpen = false;
                return;
            }

            fight = SampleFight;
            isSample = true;
        }
        else if (!preview && settings.HideAfterSeconds > 0 && !fight.Active && ViewIndex < 0
                 && (DateTime.UtcNow - fight.ReceivedUtc).TotalSeconds > settings.HideAfterSeconds)
        {
            menuOpen = false;
            return;
        }

        if (!plugin.Layout.IsShown(Element, preview))
        {
            menuOpen = false;
            return;
        }

        var (boxPos, boxSize) = DrawFight(settings, fight, isSample, snapshot);

        if (!isSample && !plugin.Layout.UnlockMode)
            HandleMouse(boxPos, boxSize);
        else
            menuOpen = false;

        DrawMenu();
    }

    private MeterFight? ChooseFight()
    {
        if (client is null)
            return null;

        if (ViewIndex >= 0)
        {
            var history = client.History();
            if (ViewIndex < history.Count)
                return history[ViewIndex];
            ViewIndex = -1;
        }

        return client.Latest;
    }

    // The mouse over the meter: it is ours while it is there (the game does not get the click), and a right click opens the menu of fights.
    private void HandleMouse(Vector2 pos, Vector2 size)
    {
        var mouse = ImGui.GetIO().MousePos;

        // Where a game window is over the meter, the meter steps aside so the window can be clicked.
        if (plugin.GameCover.Contains(mouse))
            return;

        var hovered = ImGui.IsMouseHoveringRect(pos, pos + size, false) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if (!hovered || !plugin.HudBarSystem.MayCapture())
            return;

        ImGui.SetNextFrameWantCaptureMouse(true);

        // With more players than bars the wheel scrolls through them (the whole block answers, also the gaps between bars).
        var wheel = ImGui.GetIO().MouseWheel;
        if (scrollMax > 0 && wheel != 0f)
            scrollOffset = Math.Clamp(scrollOffset - Math.Sign(wheel), 0, scrollMax);

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            menuOpen = true;
            menuJustOpened = true;
            menuPos = mouse;
            menuSize = Vector2.Zero;

            // In the right or the lower half of the screen the menu opens toward the left or upward, never out of the screen.
            var screen = ImGui.GetMainViewport();
            var center = screen.Pos + screen.Size / 2f;
            menuPivot = new Vector2(mouse.X > center.X ? 1f : 0f, mouse.Y > center.Y ? 1f : 0f);
        }
    }

    // The small menu of the right click: the current fight and the saved ones. Picking one shows it in the meter.
    private void DrawMenu()
    {
        if (!menuOpen || client is null)
            return;

        var picked = false;
        bool hovered;

        using (new ThemeScope(plugin.Configuration))
        {
            // The text of the menu has the size of the tooltips (page Tooltip), unless the menu is switched off there.
            using var tipFont = plugin.Configuration.Tooltip.DamageMeterMenu
                ? plugin.Fonts.PushClosest(OverlayFont.NahjaText, plugin.Configuration.Tooltip.TextSize)
                : null;

            // The corner on the mouse comes from the pivot; then, with the size of the last frame, the whole menu is moved inside the screen if it is not.
            var screen = ImGui.GetMainViewport();
            var min = menuPos - menuPivot * menuSize;
            var lowest = screen.Pos;
            var highest = screen.Pos + screen.Size - menuSize;
            min = new Vector2(
                MathF.Max(lowest.X, MathF.Min(min.X, MathF.Max(lowest.X, highest.X))),
                MathF.Max(lowest.Y, MathF.Min(min.Y, MathF.Max(lowest.Y, highest.Y))));
            ImGui.SetNextWindowPos(min + menuPivot * menuSize, ImGuiCond.Always, menuPivot);
            var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings
                        | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar;

            if (ImGui.Begin("##nui_meter_menu", flags))
            {
                var latest = client.Latest;
                var currentPressed = latest is not null && ImGui.Selectable($"Current: {DamageMeterEditor.Describe(latest)}##dm_menu_now", ViewIndex < 0);
                if (latest is not null)
                    currentPressed |= ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !menuJustOpened
                                      && ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), false);

                if (currentPressed)
                {
                    ViewIndex = -1;
                    picked = true;
                }

                var history = client.History();
                for (var i = 0; i < history.Count; i++)
                {
                    var pressed = ImGui.Selectable($"{DamageMeterEditor.Describe(history[i])}##dm_menu_{i}", ViewIndex == i);

                    // The click is also read straight from the mouse over the row: the same way the right click that opens the menu is read.
                    pressed |= ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !menuJustOpened
                               && ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), false);
                    if (pressed)
                    {
                        ViewIndex = i;
                        picked = true;
                    }
                }

                if (history.Count == 0)
                    ImGui.TextDisabled("No older fights yet.");
            }

            hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows)
                      || ImGui.IsMouseHoveringRect(ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize(), false);
            if (hovered)
                ImGui.SetNextFrameWantCaptureMouse(true);

            menuSize = ImGui.GetWindowSize();
            ImGui.End();
        }

        // It closes after a pick, with Escape, or with a click anywhere else (the click that opened it does not count).
        if (picked || ImGui.IsKeyPressed(ImGuiKey.Escape)
            || (!menuJustOpened && !hovered && (buttonPressedNow || ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))))
            menuOpen = false;

        menuJustOpened = false;
    }

    private (Vector2 Pos, Vector2 Size) DrawFight(DamageMeterSettings settings, MeterFight fight, bool isSample, GameSnapshot snapshot)
    {
        var scale = UiScale.Overlay;
        var drawList = ImGui.GetBackgroundDrawList();

        var slots = Math.Clamp(settings.MaxRows, 1, 24);
        var rowCount = Math.Min(slots, fight.Rows.Count);
        scrollMax = Math.Max(0, fight.Rows.Count - rowCount);
        scrollOffset = Math.Clamp(scrollOffset, 0, scrollMax);
        var heightPx = Math.Clamp(settings.HeightPx, 8, 100);
        var headerPx = Math.Clamp(settings.HeaderHeightPx, 8, 100);
        var gapPx = Math.Clamp(settings.SpacingPx, 0, 30);

        // The box of the element is always as tall as the most players it can show (and the header, if it is on), so it does not change with the number of
        // players: the bars sit at the bottom of it (or at the top) and the box stays where the anchors put it.
        var boxHeightPx = slots * heightPx + (slots - 1) * gapPx;
        if (settings.ShowHeader)
            boxHeightPx += headerPx + gapPx;

        if (Element.Layout.Height != boxHeightPx)
            Element.Layout.Height = boxHeightPx;

        var (_, layoutSize) = LayoutManager.GetRect(Element.Layout);
        var gap = MathF.Round(gapPx * scale);
        var barHeight = MathF.Round(heightPx * scale);
        var headerHeight = MathF.Round(headerPx * scale);
        var boxHeight = slots * barHeight + (slots - 1) * gap + (settings.ShowHeader ? headerHeight + gap : 0f);
        var boxSize = new Vector2(layoutSize.X, boxHeight);
        var boxPos = LayoutManager.GetBoxPos(Element.Layout, boxSize);
        var boxOrigin = new Vector2(MathF.Round(boxPos.X), MathF.Round(boxPos.Y));

        // What is really drawn: the header and the bars of the players there are. It goes at the bottom of the box or at its top.
        var contentHeight = rowCount * barHeight + (rowCount - 1) * gap + (settings.ShowHeader ? headerHeight + gap : 0f);
        var pos = settings.StartFromBottom
            ? new Vector2(boxOrigin.X, MathF.Round(boxOrigin.Y + boxHeight - contentHeight))
            : boxOrigin;

        if (isSample && !plugin.Layout.UnlockMode)
            PreviewBadge.Draw(drawList, pos);

        var y = pos.Y;

        if (settings.ShowHeader)
        {
            DrawHeader(drawList, scale, settings, fight, new Vector2(pos.X, y), new Vector2(boxSize.X, headerHeight));
            y += headerHeight + gap;
        }

        var best = 1.0;
        foreach (var row in fight.Rows)
            best = Math.Max(best, row.Dps);

        // Another fight on the screen (or the sample): the bars start from their real length, they do not glide from the old fight.
        var key = (ViewIndex, seenGeneration, isSample);
        if (key != shownKey)
        {
            shownKey = key;
            shownFractions.Clear();
            scrollOffset = 0;
        }

        seenNames.Clear();
        var glide = 1f - MathF.Exp(-MathF.Min(ImGui.GetIO().DeltaTime, 0.25f) * 9f);

        var myName = snapshot.Player?.Name;
        var frames = plugin.Configuration.HudBars;
        var size = new Vector2(boxSize.X, barHeight);

        // The players shown: the ones the wheel has scrolled to. With "Always show me", if I am not among them my bar is pinned on top (I rank above them) or on the last place (below them).
        var first = scrollOffset;
        var mine = -1;
        var mineSlot = rowCount - 1;
        if (settings.ShowMeAlways)
        {
            var rawName = isSample ? null : Plugin.ObjectTable.LocalPlayer?.Name.ToString();
            for (var k = 0; k < fight.Rows.Count; k++)
            {
                if (fight.Rows[k].IsYou || (rawName is not null && fight.Rows[k].Name == rawName))
                {
                    mine = k;
                    break;
                }
            }

            if (mine >= first && mine < first + rowCount)
                mine = -1;
            else if (mine >= 0 && mine < first)
                mineSlot = 0; // I rank above the shown ones: my bar is pinned on top; below them, on the last place.
        }

        for (var i = 0; i < rowCount; i++)
        {
            var index = first + i;
            if (mine >= 0 && i == mineSlot)
                index = mine;

            var row = fight.Rows[index];
            var rowPos = new Vector2(pos.X, MathF.Round(y));
            var jobId = JobId(row.Job);
            var fraction = (float)Math.Clamp(row.Dps / best, 0.0, 1.0);
            if (!float.IsFinite(fraction))
                fraction = 0f;

            // The colored part glides to its new length instead of jumping (the parser reports about once a second).
            seenNames.Add(row.Name);
            if (shownFractions.TryGetValue(row.Name, out var shown) && float.IsFinite(shown))
                shown += (fraction - shown) * glide;
            else
                shown = fraction;

            shownFractions[row.Name] = shown;
            fraction = shown;
            var color = JobRoles.Color(frames, jobId, frames.NoRoleColor);

            // The parser calls the local player "YOU"; any other name goes through streamer mode like everywhere else.
            string name;
            if (row.IsYou && !string.IsNullOrEmpty(myName))
                name = myName;
            else
                name = isSample ? row.Name : StreamerMode.Name(row.Name, true);

            if (settings.ShowRank)
                name = (index + 1).ToString(CultureInfo.InvariantCulture) + ". " + name;

            DrawPlayerBar(drawList, scale, settings, row, name, jobId, rowPos, size, fraction, color);
            y += barHeight + gap;
        }

        // Unlock mode shows the whole box; the mouse only answers on what is drawn.
        // Players that are no longer on the screen are forgotten.
        if (shownFractions.Count > seenNames.Count)
            shownFractions.Keys.Where(name => !seenNames.Contains(name)).ToList().ForEach(name => shownFractions.Remove(name));

        Element.DisplayRect = (boxOrigin, boxSize);
        return (pos, new Vector2(boxSize.X, contentHeight));
    }

    // The background, the colored part and the border of a bar.
    private void DrawBarFrame(ImDrawListPtr drawList, float scale, DamageMeterSettings settings, Vector2 pos, Vector2 size, float fraction, Vector4 color, bool highlight)
    {
        var max = pos + size;
        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), size.Y / 2f);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(settings.BackgroundColor), rounding);

        // The colored part is the full rounded bar cut by a clip rectangle, so it never sticks out of the corners.
        var fillRight = MathF.Round(pos.X + size.X * fraction);
        if (fraction > 0f && fillRight > pos.X)
        {
            drawList.PushClipRect(pos, new Vector2(fillRight, max.Y), true);
            BarGradient.Fill(drawList, pos, max, ImGui.GetColorU32(color), rounding, ImDrawFlags.None, pos.X, fillRight);
            drawList.PopClipRect();
        }

        BorderStyle.BarRect(drawList, pos, max,
            ImGui.GetColorU32(highlight ? plugin.Configuration.TargetRingColor : settings.BorderColor),
            rounding, ImDrawFlags.None, thickness, highlight);
    }

    private void DrawHeader(ImDrawListPtr drawList, float scale, DamageMeterSettings settings, MeterFight fight, Vector2 pos, Vector2 size)
    {
        DrawBarFrame(drawList, scale, settings, pos, size, 0f, default, false);

        var hud = plugin.HudBarSystem;
        var time = fight.Duration;
        var dps = settings.HeaderDpsFormat.Write(fight.Dps);
        var damage = settings.HeaderDamageFormat.Write(fight.Damage);
        var boss = string.IsNullOrWhiteSpace(fight.Title) ? "Encounter" : fight.Title;

        // The boss goes last and is shortened so it never runs into the others. The duration is one block with it (before or after it) unless it is free.
        var timeFree = settings.HeaderTimePlacement == AttachedPlacement.Free;

        // The DPS of the group is the one with the position; the damage of the group hangs from it (before or after) as one block, which the boss keeps away from.
        var damagePlacement = settings.HeaderDamagePlacement == AttachedPlacement.Before ? AttachedPlacement.Before : AttachedPlacement.After;
        var damageRoom = AttachedWidth(damage, settings.HeaderDamage, scale);
        var dpsRect = hud.DrawText(drawList, dps, settings.HeaderDps, pos, size,
            reserveBefore: damagePlacement == AttachedPlacement.Before ? damageRoom : 0f,
            reserveAfter: damagePlacement == AttachedPlacement.After ? damageRoom : 0f);
        var damageRect = DrawAttached(drawList, scale, damage, settings.HeaderDamage, damagePlacement, dpsRect, settings.HeaderDps, pos, size);
        var avoid = Union(dpsRect, damageRect);

        if (timeFree)
        {
            avoid = Union(avoid, hud.MeasureText(time, settings.HeaderTime, pos, size));
            hud.DrawText(drawList, time, settings.HeaderTime, pos, size);
        }

        var room = timeFree ? 0f : AttachedWidth(time, settings.HeaderTime, scale);
        var bossRect = hud.DrawText(drawList, boss, settings.HeaderBoss, pos, size, fitInBox: true, avoid: avoid, ignoreVertical: true,
            reserveBefore: settings.HeaderTimePlacement == AttachedPlacement.Before ? room : 0f,
            reserveAfter: settings.HeaderTimePlacement == AttachedPlacement.After ? room : 0f);

        if (!timeFree)
            DrawAttached(drawList, scale, time, settings.HeaderTime, settings.HeaderTimePlacement, bossRect, settings.HeaderBoss, pos, size);
    }

    private void DrawPlayerBar(ImDrawListPtr drawList, float scale, DamageMeterSettings settings, MeterRow row, string name, uint jobId,
        Vector2 pos, Vector2 size, float fraction, Vector4 color)
    {
        DrawBarFrame(drawList, scale, settings, pos, size, fraction, color, settings.HighlightYourself && row.IsYou);

        var hud = plugin.HudBarSystem;

        var dps = settings.DpsFormat.Write(row.Dps);
        var share = row.Percent.ToString("F" + Math.Clamp(settings.ShareDecimals, 0, 2), CultureInfo.InvariantCulture) + "%";

        // The DPS is the one with the position; the share hangs from it (before or after) as one block. The name keeps away from the whole block.
        var sharePlacement = settings.SharePlacement == AttachedPlacement.Before ? AttachedPlacement.Before : AttachedPlacement.After;
        var shareRoom = AttachedWidth(share, settings.Share, scale);
        var dpsRect = hud.DrawText(drawList, dps, settings.Dps, pos, size,
            reserveBefore: sharePlacement == AttachedPlacement.Before ? shareRoom : 0f,
            reserveAfter: sharePlacement == AttachedPlacement.After ? shareRoom : 0f);
        var shareRect = DrawAttached(drawList, scale, share, settings.Share, sharePlacement, dpsRect, settings.Dps, pos, size);
        var avoid = Union(dpsRect, shareRect);
        // The name and the icon next to it are one block placed by the anchor and the offsets of the name (the same rule as the frames): the room of the icon
        // counts for the position and for the cuts of the name, so it never goes out of the bar or into the numbers.
        var icon = settings.JobIcon;
        float before = 0f, after = 0f;
        if (icon.Enabled && jobId != 0 && icon.Placement != NamePartPlacement.Free && settings.Name.Enabled && !string.IsNullOrEmpty(name))
        {
            var room = MathF.Max(MathF.Round(icon.SizePx * scale), 4f) + MathF.Round(3f * scale);
            if (icon.Placement == NamePartPlacement.BeforeName)
                before = room;
            else
                after = room;
        }

        var nameRect = hud.DrawText(drawList, name, settings.Name, pos, size, fitInBox: true, avoid: avoid, ignoreVertical: true, reserveBefore: before, reserveAfter: after);

        if (settings.JobIcon.Enabled && jobId != 0)
            DrawJobIcon(drawList, scale, settings, jobId, pos, size, nameRect);
    }

    // The job icon (the game's own, as in the party list): hanging before or after the name, or free over the bar.
    private void DrawJobIcon(ImDrawListPtr drawList, float scale, DamageMeterSettings settings, uint jobId, Vector2 pos, Vector2 size, (Vector2 Min, Vector2 Max)? nameRect)
    {
        var icon = settings.JobIcon;
        var side = MathF.Max(MathF.Round(icon.SizePx * scale), 4f);
        var gap = MathF.Round(3f * scale);

        // Without a name the icon hangs from the point where it would have been.
        var name = settings.Name;
        var point = pos + size * name.Anchor.Fraction() + new Vector2(name.OffsetX, name.OffsetY) * scale;
        var rect = nameRect ?? (point, point);
        var hasName = nameRect is not null;
        var centreY = (rect.Min.Y + rect.Max.Y) / 2f;

        Vector2 min;
        if (icon.Placement == NamePartPlacement.Free)
        {
            var fraction = icon.Anchor.Fraction();
            var attach = pos + size * fraction + new Vector2(icon.OffsetX, icon.OffsetY) * scale;
            min = attach - new Vector2(side, side) * fraction;
        }
        else if (icon.Placement == NamePartPlacement.BeforeName)
        {
            min = new Vector2(rect.Min.X - (hasName ? gap : 0f) - side, centreY - side / 2f);
        }
        else
        {
            min = new Vector2(rect.Max.X + (hasName ? gap : 0f), centreY - side / 2f);
        }

        min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));

        // The game's own job icons: 62000 + job id (plain) or 62100 + job id (light).
        var iconId = (icon.Style == PartyJobIconStyle.Light ? 62100u : 62000u) + jobId;
        var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
        drawList.AddImage(texture.Handle, min, min + new Vector2(side, side), Vector2.Zero, Vector2.One, 0xFFFFFFFFu);
    }

    // The room that a text takes when it hangs before or after another one (its width and the gap), 0 when it is off.
    private float AttachedWidth(string text, FrameTextSettings settings, float scale)
    {
        if (!settings.Enabled || string.IsNullOrEmpty(text))
            return 0f;

        using var face = plugin.Fonts.PushCap(OverlayFont.NahjaDisplay, settings.TextSize);
        return face.Measure(text).X + MathF.Round(3f * scale);
    }

    // Draws a text hanging before or after the area of the text it belongs with (<primaryRect>). Without that text it hangs from the point where it would have been.
    private (Vector2 Min, Vector2 Max)? DrawAttached(ImDrawListPtr drawList, float scale, string text, FrameTextSettings settings, AttachedPlacement placement,
        (Vector2 Min, Vector2 Max)? primaryRect, FrameTextSettings primary, Vector2 pos, Vector2 size)
    {
        if (!settings.Enabled || string.IsNullOrEmpty(text))
            return null;

        using var face = plugin.Fonts.PushCap(OverlayFont.NahjaDisplay, settings.TextSize);
        var textSize = face.Measure(text);
        var gap = MathF.Round(3f * scale);

        var point = pos + size * primary.Anchor.Fraction() + new Vector2(primary.OffsetX, primary.OffsetY) * scale;
        var hasPrimary = primaryRect is not null;
        var rect = primaryRect ?? (point, point);
        var centreY = (rect.Min.Y + rect.Max.Y) / 2f;

        var x = placement == AttachedPlacement.Before
            ? rect.Min.X - (hasPrimary ? gap : 0f) - textSize.X
            : rect.Max.X + (hasPrimary ? gap : 0f);

        var textPos = new Vector2(MathF.Round(x), MathF.Round(centreY - textSize.Y * 0.5f));
        face.Draw(drawList, textPos, text, ImGui.GetColorU32(settings.Color));
        return (textPos, textPos + textSize);
    }

    private static (Vector2 Min, Vector2 Max)? Union((Vector2 Min, Vector2 Max)? a, (Vector2 Min, Vector2 Max)? b)
    {
        if (a is null)
            return b;

        if (b is null)
            return a;

        return (Vector2.Min(a.Value.Min, b.Value.Min), Vector2.Max(a.Value.Max, b.Value.Max));
    }

    // The id of a job from the abbreviation of the parser ("Mnk", "BRD"...). 0 for anything else (a pet, a name that is not a job).
    private uint JobId(string abbreviation)
    {
        if (string.IsNullOrWhiteSpace(abbreviation))
            return 0;

        if (!jobIds.TryGetValue(abbreviation, out var id))
        {
            id = GameNames.JobIdByAbbreviation(abbreviation.ToUpperInvariant(), 0);
            jobIds[abbreviation] = id;
        }

        return id;
    }
}
