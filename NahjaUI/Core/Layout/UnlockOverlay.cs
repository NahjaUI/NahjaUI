using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using NahjaUI.Core.Ui;
using NahjaUI.Game;

namespace NahjaUI.Core.Layout;

/// <summary>
/// Unlock mode, in the style of ElvUI movers: every element is a plain box. The panel with the name, the exact
/// X/Y fields, Locked and Reset position only appears next to the box under the mouse, or next to the selected one,
/// so the screen stays clean and every box is easy to find and click.
/// </summary>
internal sealed class UnlockOverlay
{
    private readonly Plugin plugin;
    private readonly Configuration config;
    private readonly LayoutManager layout;

    // State of the drag that is currently in progress.
    private Vector2 dragTotal;
    private float dragStartX;
    private float dragStartY;

    // Which box is being dragged, or is under the mouse, this frame (filled while the boxes are drawn).
    private string? activeId;
    private string? hoveredId;

    // The panel: whose it was last frame, where it is, and for how long it stays after the mouse leaves a box
    // (so the mouse has time to travel from the box to the panel).
    private string? panelId;
    private bool panelShown;
    private bool panelBusy;
    private double keepPanelUntil;
    private Vector2 panelPos;
    private Vector2 panelSize;
    private Vector2 panelPlacedWith;
    private bool panelReplaced;

    // Where the panel was put for the element it belongs to. It is worked out once, when the panel starts to belong to an element, and then it stays
    // there: moving the element does not move the panel. It is moved by dragging it from any place that does nothing.
    private string? panelFixedFor;
    private Vector2 panelFixed;
    private bool draggingPanel;

    private const double PanelGraceSeconds = 0.4;

    // Boxes that overlap: only ONE of the boxes under the mouse answers it (the smallest, so the small ones inside a big one can always be reached;
    // the mouse wheel goes through the others). While a box is being dragged it is the only one that answers.
    private string? topId;
    private string? draggingId;
    private string cycleKey = string.Empty;
    private int cycleIndex;
    private int stackCount;

    // Frames since unlock mode opened, to center the top bar a few times (see DrawToolbar).
    private int toolbarFrames;

    public UnlockOverlay(Plugin plugin, LayoutManager layout)
    {
        this.plugin = plugin;
        this.config = plugin.Configuration;
        this.layout = layout;
    }

    public void Draw()
    {
        if (!layout.UnlockMode)
        {
            toolbarFrames = 0;
            return;
        }

        using var theme = new ThemeScope(config);
        using var contentStyle = new ContentStyleScope();

        DrawGuides();

        // Elements placed by a group are not moved by hand: the group's own box is.
        // The biggest boxes are drawn first, so the small ones sit on top of them and can always be clicked.
        var movable = layout.Positionable
            .OrderByDescending(element => (long)element.Layout.Width * element.Layout.Height)
            .ToList();

        activeId = null;
        hoveredId = null;

        if (draggingId is not null && (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || movable.All(element => element.Id != draggingId)))
            draggingId = null;

        PickBoxUnderMouse(movable);

        foreach (var element in movable)
            DrawElement(element);

        DrawStackHint();

        // The bar with Done first, then the panel of the box: the panel is always over the bar.
        DrawToolbar();
        DrawInspector(movable);
    }

    // Which of the boxes under the mouse answers it: the smallest one. The mouse wheel goes to the next bigger one under the same point (and back to
    // the smallest after the biggest), so a box that is covered by the ones inside it can still be picked. A window of the game's own or of the panel on top does not count.
    private void PickBoxUnderMouse(List<LayoutElement> movable)
    {
        topId = null;
        stackCount = 0;

        var mouse = ImGui.GetMousePos();
        var under = movable
            .Where(element =>
            {
                var (pos, size) = LayoutManager.GetDisplayRect(element);
                return mouse.X >= pos.X && mouse.X < pos.X + size.X && mouse.Y >= pos.Y && mouse.Y < pos.Y + size.Y;
            })
            .OrderBy(element => (long)element.Layout.Width * element.Layout.Height)
            .ThenBy(element => element.Id, StringComparer.Ordinal)
            .ToList();

        var key = string.Join("|", under.Select(element => element.Id));
        if (key != cycleKey)
        {
            cycleKey = key;
            cycleIndex = 0;
        }

        stackCount = under.Count;
        if (under.Count == 0)
            return;

        var wheel = ImGui.GetIO().MouseWheel;
        if (under.Count > 1 && wheel != 0f && draggingId is null && !MouseOverPanel())
            cycleIndex = ((cycleIndex + (wheel < 0f ? 1 : -1)) % under.Count + under.Count) % under.Count;

        topId = under[Math.Clamp(cycleIndex, 0, under.Count - 1)].Id;
    }

    // A small note by the mouse when several boxes are on the same point: which one is picked and that the wheel changes it.
    private void DrawStackHint()
    {
        if (stackCount < 2 || draggingId is not null || MouseOverPanel())
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var text = $"{Math.Clamp(cycleIndex, 0, stackCount - 1) + 1}/{stackCount}  mouse wheel: next box";
        var at = ImGui.GetMousePos() + new Vector2(16f, 18f) * scale;
        var drawList = ImGui.GetForegroundDrawList();
        var textSize = ImGui.CalcTextSize(text);
        var pad = new Vector2(6f, 3f) * scale;

        drawList.AddRectFilled(at - pad, at + textSize + pad, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.7f)), 3f * scale);
        drawList.AddText(at, ImGui.GetColorU32(Theme.Text), text);
    }

    // Thin lines through the centre of the screen, to help with alignment.
    private static void DrawGuides()
    {
        var viewport = ImGui.GetMainViewport();
        var drawList = ImGui.GetBackgroundDrawList();
        var color = ImGui.GetColorU32(Theme.WithAlpha(Theme.Accent, 0.35f));

        var centerX = MathF.Round(viewport.Pos.X + viewport.Size.X * 0.5f);
        var centerY = MathF.Round(viewport.Pos.Y + viewport.Size.Y * 0.5f);

        drawList.AddLine(
            new Vector2(centerX, viewport.Pos.Y),
            new Vector2(centerX, viewport.Pos.Y + viewport.Size.Y),
            color, 1f);

        drawList.AddLine(
            new Vector2(viewport.Pos.X, centerY),
            new Vector2(viewport.Pos.X + viewport.Size.X, centerY),
            color, 1f);
    }

    // ---------------------------------------------------------------- elements

    // The draggable box of one element. It has no text, so any size works.
    private void DrawElement(LayoutElement element)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var data = element.Layout;
        var (pos, size) = LayoutManager.GetDisplayRect(element);
        var selected = layout.SelectedId == element.Id;

        // A bare window with no padding or border, exactly the size of the element.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, new Vector2(1f, 1f));

        ImGuiHelpers.ForceNextWindowMainViewport();
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);

        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
                    ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings |
                    ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoBringToFrontOnFocus;

        // Only the box picked under the mouse (or the one being dragged) answers the mouse; the others are only drawn, and the mouse goes through them.
        var interactive = draggingId is not null ? draggingId == element.Id : topId == element.Id;
        if (!interactive)
            flags |= ImGuiWindowFlags.NoInputs;

        var open = true;
        if (ImGui.Begin($"##nui_layout_{element.Id}", ref open, flags))
        {
            var hovered = false;
            if (interactive)
            {
                ImGui.SetCursorPos(Vector2.Zero);
                ImGui.InvisibleButton("##drag", size);
                hovered = ImGui.IsItemHovered();

                // The box being dragged wins over the one under the mouse.
                if (ImGui.IsItemActive())
                    activeId = element.Id;
                else if (hovered)
                    hoveredId = element.Id;

                // Right click on the selected box lets go of it, so the panel can follow the mouse again.
                if (selected && ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    layout.SelectedId = null;
            }

            if (interactive && ImGui.IsItemActivated())
            {
                draggingId = element.Id;
                layout.SelectedId = element.Id;
                dragTotal = Vector2.Zero;
                dragStartX = data.OffsetX;
                dragStartY = data.OffsetY;
            }

            // Dragging: the mouse moves in physical pixels, offsets are logical pixels (the scale of Dalamud).
            if (interactive && ImGui.IsItemActive() && !data.Locked)
            {
                var overlayScale = UiScale.Overlay;
                dragTotal += ImGui.GetIO().MouseDelta;

                // The box stops at the edges of the screen: an element cannot be dragged out of it.
                var newX = MathF.Round(dragStartX) + MathF.Round(dragTotal.X / overlayScale);
                var newY = MathF.Round(dragStartY) + MathF.Round(dragTotal.Y / overlayScale);
                LayoutManager.KeepOnScreen(element, ref newX, ref newY);
                data.OffsetX = newX;
                data.OffsetY = newY;

                plugin.RequestSave();
            }

            var drawList = ImGui.GetWindowDrawList();
            var baseColor = data.Locked ? Theme.Warning : (selected ? Theme.Accent : Theme.Info);
            var fillAlpha = selected ? 0.35f : 0.22f;

            // The box under the mouse is clearly different from the rest: a bright yellow (white when it is locked), more solid and with a thicker border.
            if (hovered)
            {
                baseColor = data.Locked ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(1f, 0.9f, 0.25f, 1f);
                fillAlpha = 0.5f;
            }

            drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(Theme.WithAlpha(baseColor, fillAlpha)), 0f);
            drawList.AddRect(pos, pos + size, ImGui.GetColorU32(baseColor), 0f, ImDrawFlags.None, selected || hovered ? 2f : 1f);
        }

        ImGui.End();
        ImGui.PopStyleVar(4);
    }

    // ---------------------------------------------------------------- inspector

    // Panel next to one box: its name, exact X/Y fields, Locked and Reset position.
    // It belongs to the box being dragged or under the mouse. When the mouse is on neither, it stays for a moment
    // (and while the mouse is on the panel or a field is being edited), and then it falls back to the selected box.
    // With nothing selected and nothing under the mouse there is no panel at all.
    private void DrawInspector(List<LayoutElement> movable)
    {
        var now = ImGui.GetTime();
        var pointedId = activeId ?? hoveredId;

        LayoutElement? selected = null;

        // Once a box has been clicked, the panel stays with it, even when the mouse passes over other boxes on its way
        // to the panel. Right click on the box (or click another box) to change.
        var chosenBox = layout.SelectedElement;
        if (chosenBox is not null && movable.Contains(chosenBox))
        {
            selected = chosenBox;
            keepPanelUntil = now + PanelGraceSeconds;
        }
        else if (pointedId is not null)
        {
            selected = movable.FirstOrDefault(element => element.Id == pointedId);
            keepPanelUntil = now + PanelGraceSeconds;
        }
        else if (panelShown && panelId is not null && (panelBusy || MouseOverPanel() || now < keepPanelUntil))
        {
            selected = movable.FirstOrDefault(element => element.Id == panelId);
        }

        if (selected is null)
        {
            var chosen = layout.SelectedElement;
            if (chosen is not null && !chosen.IsManaged)
                selected = chosen;
        }

        if (selected is null)
        {
            panelShown = false;
            panelId = null;
            panelBusy = false;
            panelFixedFor = null;
            draggingPanel = false;
            return;
        }

        panelId = selected.Id;

        var scale = ImGuiHelpers.GlobalScale;
        var data = selected.Layout;
        var (pos, size) = LayoutManager.GetDisplayRect(selected);
        var viewport = ImGui.GetMainViewport();

        // Where to put the panel: under the box (and its tag), or above it when the box is near the bottom, or beside it when neither
        // fits (a tall box near the left or right edge). It never leaves the screen: the size of the last frame is used (the panel
        // sizes itself), and a panel taller than the screen gets a scrollbar.
        var margin = 8f * scale;
        var viewMin = viewport.Pos;
        var viewMax = viewport.Pos + viewport.Size;
        var maxHeight = Math.Max(100f * scale, viewport.Size.Y - margin * 2f);

        // The last size the panel had is used (it sizes itself); the first time a generous one, so it is never placed too tight.
        var panelW = panelSize.X > 0f ? panelSize.X : 340f * scale;
        var panelH = Math.Min(panelSize.Y > 0f ? panelSize.Y : 460f * scale, maxHeight);
        var gap = 12f * scale;

        var centeredX = pos.X + size.X * 0.5f - panelW * 0.5f;
        var below = pos.Y + size.Y + gap;

        // The panel must be close to what the person is looking at and never in the way. The only hard rule: it never covers the box it belongs to and it never covers
        // the mouse. Everything else is only a preference, and the nearest place wins: the whole screen is searched in small steps (only the first time for this element)
        // and the place with the lowest cost is taken, so the panel is as near as it can be to the box and to the mouse and never ends up in another corner of the screen.
        var panelX = 0f;
        var panelY = 0f;

        // Placed the first time for this element, and once more when the panel turns out to have another size than the one that was assumed.
        var sizeChanged = panelFixedFor == selected.Id && !panelReplaced && !draggingPanel && panelSize.X > 0f && (panelSize - panelPlacedWith).Length() > 6f * scale;
        if (panelFixedFor != selected.Id || sizeChanged)
        {
            panelReplaced = panelFixedFor == selected.Id;
            panelPlacedWith = new Vector2(panelW, panelH);

            var mouse = ImGui.GetMousePos();
            var room = 24f * scale;
            var boxMin = pos - new Vector2(10f * scale);
            var boxMax = pos + size + new Vector2(10f * scale);

            // A little more than the size of the panel is kept free, so a small mistake in its size never makes it touch the box or the mouse.
            var safeW = panelW + 16f * scale;
            var safeH = panelH + 16f * scale;

            var maxX = Math.Max(viewMin.X + margin, viewMax.X - panelW - margin);
            var maxY = Math.Max(viewMin.Y + margin, viewMax.Y - panelH - margin);
            var step = 24f * scale;
            var bestCost = float.MaxValue;
            panelX = Math.Clamp(centeredX, viewMin.X + margin, maxX);
            panelY = Math.Clamp(below, viewMin.Y + margin, maxY);

            for (var y0 = viewMin.Y + margin; y0 <= maxY + 0.5f; y0 += step)
            {
                for (var x0 = viewMin.X + margin; x0 <= maxX + 0.5f; x0 += step)
                {
                    var x1 = x0 + safeW;
                    var y1 = y0 + safeH;

                    var cost = 0f;

                    // Hard: over its own box, or over the mouse (with some room around it).
                    if (Math.Min(x1, boxMax.X) - Math.Max(x0, boxMin.X) > 0f && Math.Min(y1, boxMax.Y) - Math.Max(y0, boxMin.Y) > 0f)
                        cost += 1e9f;

                    if (mouse.X >= x0 - room && mouse.X <= x1 + room && mouse.Y >= y0 - room && mouse.Y <= y1 + room)
                        cost += 1e9f;

                    // Preference: near the box and near the mouse (the distance from the panel to each).
                    var boxDistX = Math.Max(0f, Math.Max(x0 - (pos.X + size.X), pos.X - x1));
                    var boxDistY = Math.Max(0f, Math.Max(y0 - (pos.Y + size.Y), pos.Y - y1));
                    cost += MathF.Sqrt(boxDistX * boxDistX + boxDistY * boxDistY) * 60f / scale;

                    var mouseDistX = Math.Max(0f, Math.Max(x0 - mouse.X, mouse.X - x1));
                    var mouseDistY = Math.Max(0f, Math.Max(y0 - mouse.Y, mouse.Y - y1));
                    cost += MathF.Sqrt(mouseDistX * mouseDistX + mouseDistY * mouseDistY) * 30f / scale;

                    if (cost < bestCost)
                    {
                        bestCost = cost;
                        panelX = x0;
                        panelY = y0;
                    }
                }
            }
        }

        // The place is the one worked out above only the first time for this element; after that the panel stays where it is (or where it was dragged).
        if (panelFixedFor == selected.Id && !sizeChanged)
        {
            panelX = Math.Clamp(panelFixed.X, viewMin.X + margin, Math.Max(viewMin.X + margin, viewMax.X - panelW - margin));
            panelY = Math.Clamp(panelFixed.Y, viewMin.Y + margin, Math.Max(viewMin.Y + margin, viewMax.Y - panelH - margin));
        }

        if (panelFixedFor != selected.Id)
            panelReplaced = false;

        panelFixedFor = selected.Id;
        panelFixed = new Vector2(panelX, panelY);

        ImGuiHelpers.ForceNextWindowMainViewport();
        ImGui.SetNextWindowPos(new Vector2(MathF.Round(panelX), MathF.Round(panelY)), ImGuiCond.Always, Vector2.Zero);
        ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new Vector2(float.MaxValue, maxHeight));

        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove |
                    ImGuiWindowFlags.NoBackground;

        var open = true;
        PushWindowStyle();
        if (ImGui.Begin("##nui_unlock_inspector", ref open, flags))
        {
            DrawWindowBackground();
            ImGui.TextColored(Theme.Accent, selected.Name);
            ImGui.TextColored(Theme.TextMuted, "Offset in pixels from the anchor point");
            ImGui.Spacing();

            // Exact position: type a value, or use the small +/- buttons (1 px, or 10 px with Ctrl held).
            var fieldWidth = 130f * scale;

            ImGui.SetNextItemWidth(fieldWidth);
            var x = data.OffsetX;
            if (OffsetField.Draw("X", ref x, false) && !data.Locked)
            {
                var keptY = data.OffsetY;
                LayoutManager.KeepOnScreen(selected, ref x, ref keptY);
                data.OffsetX = x;
                data.OffsetY = keptY;
                plugin.RequestSave();
            }

            ImGui.SameLine();

            ImGui.SetNextItemWidth(fieldWidth);
            // Up is plus (the saved value counts downwards, so the sign is turned here).
            var y = data.OffsetY;
            if (OffsetField.Draw("Y", ref y, true) && !data.Locked)
            {
                var keptX = data.OffsetX;
                LayoutManager.KeepOnScreen(selected, ref keptX, ref y);
                data.OffsetX = keptX;
                data.OffsetY = y;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            // Size (not for tracker groups or status effects: their size comes from their icon settings).
            if (AnchorControls.DrawSize(selected, fieldWidth))
                plugin.RequestSave();

            // Where it is attached and which points are joined.
            ImGui.Spacing();
            if (data.Locked)
            {
                ImGui.TextColored(Theme.TextMuted, "Untick Locked to change the size and the anchors.");
            }
            else if (AnchorControls.DrawAnchors(layout, selected, fieldWidth * 2f + ImGui.GetStyle().ItemSpacing.X))
            {
                plugin.RequestSave();
            }

            ImGui.Spacing();

            // When it is shown: a common choice for every element.
            if (VisibilityControls.Draw(data, fieldWidth * 1.6f))
                plugin.RequestSave();

            ImGui.Spacing();

            // The same position for every job, or one of its own for the job being played.
            if (JobPositionControl.Draw(layout, selected))
                plugin.RequestSave();

            ImGui.Spacing();

            var locked = data.Locked;
            if (ImGui.Checkbox("Locked", ref locked))
            {
                data.Locked = locked;
                plugin.RequestSave();
            }

            ImGui.SameLine();

            if (ImGui.Button("Reset position"))
            {
                selected.ResetToDefaults();
                plugin.RequestSave();
            }

            if (selected.DrawOptions is not null)
            {
                ImGui.Spacing();
                selected.DrawOptions();
            }

            // Dragging the panel: pressing on any place that is not a field, a button, a check or a list moves it with the mouse.
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered() && !ImGui.IsAnyItemActive())
                draggingPanel = true;

            if (draggingPanel)
            {
                if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    panelFixed += ImGui.GetIO().MouseDelta;
                else
                    draggingPanel = false;
            }

            // Remember where the panel is and whether a field is in use, for the next frame.
            panelPos = ImGui.GetWindowPos();
            panelSize = ImGui.GetWindowSize();
            panelBusy = (ImGui.IsAnyItemActive() && activeId is null) || draggingPanel;
            panelShown = true;
        }

        ImGui.End();
        ImGui.PopStyleVar(3);
    }

    // The animated background of the menu (a little fainter), under the contents of the window being drawn. The windows of unlock mode
    // size themselves to their contents, so the size is the one they have this frame.
    private void DrawWindowBackground()
    {
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        AnimatedBackground.Draw(
            ImGui.GetWindowDrawList(),
            pos,
            pos + size,
            WindowRounding(),
            ImDrawFlags.RoundCornersAll,
            config.AnimatedBackground,
            0.75f);
    }

    // The corner rounding chosen in Appearance, never less than the one of the menu, and a bit bigger because these windows are big.
    private static float WindowRounding()
        => MathF.Round(Math.Max(GlobalColors.Current.Rounding, Theme.WindowRounding) * 2f * ImGuiHelpers.GlobalScale);

    // Margin inside the windows of unlock mode, as in the menu, and the rounding of their corners.
    private static void PushWindowStyle()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(36f, 28f) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, WindowRounding());
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
    }

    // True while the mouse is on the panel of the last frame (with a little margin).
    private bool MouseOverPanel()
    {
        var margin = new Vector2(8f, 8f) * ImGuiHelpers.GlobalScale;
        return ImGui.IsMouseHoveringRect(panelPos - margin, panelPos + panelSize + margin, false);
    }

    // ---------------------------------------------------------------- toolbar

    // Floating bar at the top of the screen with the Done button.
    private void DrawToolbar()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGui.GetMainViewport();

        // Centered at the top each time unlock mode opens. The window sizes itself to its text, and the centering
        // uses the size of the previous frame, so it is repeated for the first few frames until the size settles.
        // After that the bar stays where the user drags it.
        ImGuiHelpers.ForceNextWindowMainViewport();
        if (toolbarFrames < 5)
        {
            ImGui.SetNextWindowPos(
                new Vector2(viewport.Pos.X + viewport.Size.X * 0.5f, viewport.Pos.Y + 24f * scale),
                ImGuiCond.Always,
                new Vector2(0.5f, 0f));
            toolbarFrames++;
        }

        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoBackground;

        var open = true;
        PushWindowStyle();
        if (ImGui.Begin("##nui_unlock_bar", ref open, flags))
        {
            DrawWindowBackground();

            // The icon of the plugin next to the title, as in the menu.
            var markSize = MathF.Round(22f * scale);
            var markPos = ImGui.GetCursorScreenPos();
            NahjaMark.Draw(ImGui.GetWindowDrawList(), markPos, markSize);
            ImGui.Dummy(new Vector2(markSize, markSize));
            ImGui.SameLine();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + MathF.Round((markSize - ImGui.GetTextLineHeight()) * 0.5f));
            ImGui.TextColored(Theme.Accent, "Unlock mode");
            ImGui.TextColored(Theme.TextMuted, "Point at a box to see its name and position. Click it to keep its panel open, drag it to move it, or type exact values. Right click lets go. Where boxes overlap, the smallest is picked; the mouse wheel changes it.");
            ImGui.TextColored(Theme.TextMuted, "Everything is shown here. In the game, what is anchored to a piece that is off or not learned yet takes its place (Layout page).");
            ImGui.Spacing();

            // PvE or PvP: one or the other, whatever is being played. The trackers, auras, gauges and frames that do not belong to the chosen one are left out.
            var snapshot = plugin.GameData.Current;
            var actualPvp = snapshot.Context.InPvP;
            var viewPvp = layout.ViewPvp(actualPvp);
            if (viewPvp ? ImGui.Button("Show PvE elements") : Widgets.PrimaryButton("Show PvE elements"))
                layout.SetUnlockView(false, GameNames.ProfileJobId(snapshot.IsLoggedIn ? snapshot.Player?.JobId ?? 0u : 0u), actualPvp);

            ImGui.SameLine();
            if (viewPvp ? Widgets.PrimaryButton("Show PvP elements") : ImGui.Button("Show PvP elements"))
                layout.SetUnlockView(true, GameNames.ProfileJobId(snapshot.IsLoggedIn ? snapshot.Player?.JobId ?? 0u : 0u), actualPvp);

            ImGui.Spacing();

            if (layout.ConfirmExitPending)
            {
                // Something was moved or resized: save it or go back to how everything was when unlock mode started.
                ImGui.TextColored(Theme.Accent, "Save the changes to the layout?");
                if (Widgets.PrimaryButton("Save"))
                {
                    layout.SaveAndExit();
                    plugin.RequestSave();
                }

                ImGui.SameLine();
                if (ImGui.Button("Discard"))
                {
                    layout.DiscardAndExit();
                    plugin.RequestSave();
                }

                ImGui.SameLine();
                if (ImGui.Button("Keep editing"))
                    layout.ConfirmExitPending = false;
            }
            else if (Widgets.PrimaryButton("Done"))
            {
                layout.RequestExitUnlock();
            }
        }

        ImGui.End();
        ImGui.PopStyleVar(3);
    }
}
