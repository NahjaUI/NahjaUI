using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Utility;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.Game;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;
using ActionSheet = Lumina.Excel.Sheets.Action;

namespace NahjaUI.Modules.DutyActions;

/// <summary>What the user can change in the row of duty actions (the actions that a duty gives: the phantom actions of Occult Crescent, the lost actions of Bozja...).</summary>
[Serializable]
public class DutyActionsSettings
{
    /// <summary>Off by default: it is a new element and nobody gets it without asking.</summary>
    public bool Enabled { get; set; }

    public int IconWidthPx { get; set; } = 40;
    public int IconHeightPx { get; set; } = 40;
    public int SpacingPx { get; set; } = 3;

    /// <summary>The seconds left of the recast over the icon.</summary>
    public bool ShowTime { get; set; } = true;

    /// <summary>The charges (when the action has more than one) in the corner of the icon.</summary>
    public bool ShowCharges { get; set; } = true;

    // The text of the recast and of the charges: size in px (0 = automatic, from the size of the icon), the point of the icon it is attached to and the offset in px
    // (the offset Y counts downwards, as in the trackers).
    public int TimeSizePx { get; set; }
    public AnchorPoint TimeAnchor { get; set; } = AnchorPoint.Center;
    public int TimeOffsetX { get; set; }
    public int TimeOffsetY { get; set; }

    public int ChargesSizePx { get; set; }
    public AnchorPoint ChargesAnchor { get; set; } = AnchorPoint.BottomRight;
    public int ChargesOffsetX { get; set; } = -3;
    public int ChargesOffsetY { get; set; } = -4;
}

/// <summary>
/// A row of icons with the duty actions that the game has put in your duty action slots (the phantom actions of Occult Crescent are there), each one with its recast
/// and its charges. It is only drawing: the actions are used with your keys or your hotbar as always. It reads the game's own manager of duty actions.
/// </summary>
internal sealed class DutyActionsModule : IDisposable
{
    // The most slots that are drawn (Occult Crescent puts up to five phantom actions in the duty action bar).
    private const int MaxSlots = 5;

    // The game's own bar of duty actions (the triangle of phantom actions).
    private static readonly string[] NativeBars = { "_ActionContents" };

    private readonly Plugin plugin;
    private readonly Dictionary<uint, uint> iconOfAction = new();
    private readonly Dictionary<uint, string> descriptionOfAction = new();
    private readonly NativeWindowHider hider = new();

    // The slot (0 based) that the game has on top of its bar: the one that its normal key executes. -1 when it is not known.
    private int selectedIndex = -1;

    // The settings page sets it while it is drawn: sample slots are shown when the duty has none.
    private bool previewThisFrame;

    private readonly record struct DutySlot(int Index, uint ActionId, bool Active, float Recast, int CurCharges, int MaxCharges);

    public DutyActionsModule(Plugin plugin)
    {
        this.plugin = plugin;

        Element = plugin.Layout.Register("dutyactions", "Duty actions", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Bottom,
            SelfAnchor = AnchorPoint.Bottom,
            OffsetX = 0,
            OffsetY = -260,
            Width = 212,
            Height = 40
        });

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, NativeBars, OnNativePreDraw);
    }

    // The game's own bar is hidden while this row is on (and shown again when it is off): the keys keep working, only the drawing is skipped.
    private void OnNativePreDraw(AddonEvent type, AddonArgs args)
    {
        var settings = plugin.Configuration.DutyActions;
        if (settings.Enabled && plugin.CanHideNative("duty actions"))
            hider.Hide(args);
    }

    public LayoutElement Element { get; }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, NativeBars, OnNativePreDraw);
        hider.ShowAll();
    }

    /// <summary>Gives the game's window back when ours is off or not working. Runs every frame from Plugin.Draw, even while our Draw is resting after a failure.</summary>
    public void RestoreNative()
    {
        var settings = plugin.Configuration.DutyActions;
        hider.ShowAgain(_ => settings.Enabled && plugin.CanHideNative("duty actions"));
    }

    public void Draw()
    {
        var settings = plugin.Configuration.DutyActions;
        var preview = previewThisFrame || plugin.Layout.IsPreviewing(Element.Id) || plugin.Layout.UnlockMode;
        previewThisFrame = false;

        if (!settings.Enabled)
            return;

        var snapshot = plugin.GameData.Current;
        if (!snapshot.IsLoggedIn)
            return;

        // The box of the element follows the settings: five slots of the size and the space that were chosen.
        var iconPx = Math.Clamp(settings.IconWidthPx, 16, 160);
        var iconHeightPx = Math.Clamp(settings.IconHeightPx, 16, 160);
        var gapPx = Math.Clamp(settings.SpacingPx, 0, 30);
        var boxWidth = MaxSlots * iconPx + (MaxSlots - 1) * gapPx;
        if (Element.Layout.Width != boxWidth)
            Element.Layout.Width = boxWidth;
        if (Element.Layout.Height != iconHeightPx)
            Element.Layout.Height = iconHeightPx;

        if (!plugin.Layout.IsShown(Element, preview))
            return;

        var slots = ReadSlots();
        ReadSelection(slots);
        var isSample = false;
        if (slots.Count == 0)
        {
            // Nothing to show out of a duty that gives actions, unless the page or unlock mode asks to see the row.
            if (!preview || plugin.GameData.Current.Context.InCombat && !plugin.Layout.UnlockMode)
                return;

            slots = SampleSlots();
            isSample = true;
        }

        var scale = UiScale.Overlay;
        var (boxPos, _) = LayoutManager.GetRect(Element.Layout);
        var icon = new Vector2(MathF.Round(iconPx * scale), MathF.Round(iconHeightPx * scale));
        var gap = MathF.Round(gapPx * scale);
        var drawList = ImGui.GetBackgroundDrawList();

        if (isSample && !plugin.Layout.UnlockMode)
            PreviewBadge.Draw(drawList, boxPos);

        // The slots are drawn from the left of the box, one after another (the empty slots take no place).
        var shownCount = Math.Min(slots.Count, MaxSlots);
        var rowSize = new Vector2(shownCount * icon.X + Math.Max(0, shownCount - 1) * gap, icon.Y);

        // The box always has room for five slots, but fewer are shown: the row is placed inside the box on the side of its anchor (the right side for a
        // "top right" anchor, the middle for a centered one), so the corner that was anchored is the corner of the visible row.
        var boxWidthPx = MaxSlots * icon.X + (MaxSlots - 1) * gap;
        var rowPos = new Vector2(boxPos.X + MathF.Round((boxWidthPx - rowSize.X) * Element.Layout.SelfAnchor.Fraction().X), boxPos.Y);
        plugin.GameCover.Draw(rowPos, rowSize, 100f * scale, () =>
        {
            for (var i = 0; i < shownCount; i++)
                DrawSlot(drawList, settings, slots[i], new Vector2(rowPos.X + i * (icon.X + gap), rowPos.Y), icon, scale, isSample, isSample ? i == 0 : slots[i].Index == selectedIndex);

            for (var i = 0; i < shownCount; i++)
                DrawCharges(drawList, settings, slots[i], new Vector2(rowPos.X + i * (icon.X + gap), rowPos.Y), icon, scale);
        });

        Element.DisplayRect = (rowPos, rowSize);
    }

    // The charges are drawn after every slot (and after its border and the white border of the selected one), so no neighbour or border covers the number.
    private void DrawCharges(ImDrawListPtr drawList, DutyActionsSettings settings, DutySlot slot, Vector2 pos, Vector2 size, float scale)
    {
        if (!settings.ShowCharges || slot.MaxCharges <= 1)
            return;

        var shortSide = MathF.Min(size.X, size.Y) / scale;
        plugin.TrackerSystem.DrawOverlayText(drawList, slot.CurCharges.ToString(), settings.ChargesSizePx > 0 ? settings.ChargesSizePx : MathF.Max(7f, MathF.Round(shortSide * 0.26f)), OverlayFont.NahjaDisplayBold, pos, size, settings.ChargesAnchor, new Vector2(settings.ChargesOffsetX, settings.ChargesOffsetY));
    }

    private void DrawSlot(ImDrawListPtr drawList, DutyActionsSettings settings, DutySlot slot, Vector2 pos, Vector2 size, float scale, bool isSample, bool selected)
    {
        var max = pos + size;
        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), MathF.Min(size.X, size.Y) / 2f);
        var onCooldown = slot.Recast > 0.05f;
        var usable = slot.Active || isSample;

        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.6f)), rounding);

        var iconId = isSample ? 0u : IconOf(slot.ActionId);
        if (iconId != 0)
        {
            // The empty margins of the game's icon are cut and the art is cropped (never stretched) to the shape of the box, as in the trackers.
            var margins = IconMargins.Get(iconId);
            var (uv0, uv1) = TrackerEngine.IconUv(size, 1f, margins.Item1, margins.Item2, margins.Item3, margins.Item4);
            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
            var tint = usable ? 0xFFFFFFFFu : 0x80FFFFFFu;
            drawList.AddImageRounded(texture.Handle, pos, max, uv0, uv1, tint, rounding);
        }

        var shortSide = MathF.Min(size.X, size.Y) / scale;

        // The recast: the icon goes dark while it runs, with the seconds on top (in the font of the trackers).
        if (onCooldown)
        {
            drawList.AddRectFilled(pos, max, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.55f)), rounding);

            if (settings.ShowTime)
                plugin.TrackerSystem.DrawOverlayText(drawList, FormatSeconds(slot.Recast), settings.TimeSizePx > 0 ? settings.TimeSizePx : MathF.Max(8f, MathF.Round(shortSide * 0.34f)), OverlayFont.NahjaDisplayBold, pos, size, settings.TimeAnchor, new Vector2(settings.TimeOffsetX, settings.TimeOffsetY));
        }


        // The border of the icon; the selected action (the one the normal key executes) has it in the target ring color, as the selected frame of the
        // lists, and drawn inwards like theirs.
        var thickness = MathF.Max(1f, MathF.Round(scale));
        var borderColor = selected ? plugin.Configuration.TargetRingColor : new Vector4(0f, 0f, 0f, 0.9f);
        BorderStyle.IconRect(drawList, pos, max, ImGui.GetColorU32(borderColor), rounding, ImDrawFlags.None, thickness, selected);

        if (!isSample && !plugin.Layout.UnlockMode && ImGui.IsMouseHoveringRect(pos, max, false))
        {
            DrawTooltip(slot.ActionId, slot.Recast);
            TryUse(slot);
        }
    }

    // A click on a slot executes its action, as the game's own bar did (the bar is hidden while this row is on, so the clicks are ours). The mouse is only
    // ours when it is not over a window of ours or one of the game's; the click does not go on to the world behind (it would drop the target).
    private unsafe void TryUse(DutySlot slot)
    {
        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow) || plugin.GameCover.Contains(ImGui.GetIO().MousePos))
            return;

        ImGui.SetNextFrameWantCaptureMouse(true);

        if (!ImGui.IsMouseClicked(ImGuiMouseButton.Left) || !slot.Active)
            return;

        try
        {
            var manager = FFXIVClientStructs.FFXIV.Client.Game.ActionManager.Instance();
            if (manager != null)
                manager->UseAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, slot.ActionId);
        }
        catch
        {
            // A failed call never gets in the way of the game.
        }
    }

    private int tooltipFrame = -1;

    // The tooltip of an action, with the look of the tooltip of the statuses (the Tooltip page): our colors, our font, our rounded box.
    private void DrawTooltip(uint actionId, float remaining)
    {
        var look = plugin.Configuration.Tooltip;
        if (!Plugin.DataManager.GetExcelSheet<ActionSheet>().TryGetRow(actionId, out var row))
            return;

        // Shown once per frame, and not when the mouse is over a window of ours or one of the game's.
        var frame = ImGui.GetFrameCount();
        if (frame == tooltipFrame || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow) || plugin.GameCover.Contains(ImGui.GetIO().MousePos))
            return;

        tooltipFrame = frame;

        if (!descriptionOfAction.TryGetValue(actionId, out var description))
        {
            description = string.Empty;
            try
            {
                if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ActionTransient>().TryGetRow(actionId, out var transient))
                    description = Plugin.SeStringEvaluator.Evaluate(transient.Description).ExtractText();
            }
            catch
            {
                // Without description the tooltip only has the name.
            }

            descriptionOfAction[actionId] = description;
        }

        var scale = UiScale.Overlay;

        using var theme = new ThemeScope(plugin.Configuration);
        using var font = plugin.Fonts.PushClosest(OverlayFont.NahjaText, look.TextSize);

        ImGui.PushStyleColor(ImGuiCol.PopupBg, look.BackgroundColor);
        ImGui.PushStyleColor(ImGuiCol.Border, look.BorderColor);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, MathF.Round(GlobalColors.Current.Rounding * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, MathF.Max(1f, MathF.Round(scale)));

        ImGui.BeginTooltip();
        ImGui.TextColored(look.NameUsesAccent ? Theme.Accent : look.NameColor, row.Name.ExtractText());

        if (look.ShowId)
            ImGui.TextColored(look.DetailColor, $"ID {actionId}");

        // The recast of the action (its own, in seconds) and what is left of it when it is running.
        var recastSeconds = row.Recast100ms / 10f;
        if (recastSeconds > 0f)
        {
            var recastText = remaining > 0.05f ? $"Recast: {recastSeconds:0.#}s  ({FormatSeconds(remaining)}s left)" : $"Recast: {recastSeconds:0.#}s";
            ImGui.TextColored(look.DetailColor, recastText);
        }

        if (description.Length > 0)
        {
            ImGui.Spacing();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + look.MaxWidthPx * scale);
            ImGui.PushStyleColor(ImGuiCol.Text, look.DescriptionColor);
            ImGui.TextUnformatted(description);
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }

        ImGui.EndTooltip();

        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
    }

    // The icon id of the first icon found inside a node of the game's bar (in the node, its children and the inside of its component). 0 when there is none.
    private static unsafe uint FindIcon(FFXIVClientStructs.FFXIV.Component.GUI.AtkResNode* node, int depth)
    {
        if (node == null || depth > 4)
            return 0;

        var dragDrop = node->GetAsAtkComponentDragDrop();
        if (dragDrop != null && dragDrop->AtkComponentIcon != null)
            return Convert.ToUInt32((object)dragDrop->AtkComponentIcon->IconId);

        var icon = node->GetAsAtkComponentIcon();
        if (icon != null)
            return Convert.ToUInt32((object)icon->IconId);

        var guard = 0;
        for (var child = node->ChildNode; child != null && guard < 24; child = child->PrevSiblingNode, guard++)
        {
            var found = FindIcon(child, depth + 1);
            if (found != 0)
                return found;
        }

        if ((int)node->Type >= 1000)
        {
            var component = ((FFXIVClientStructs.FFXIV.Component.GUI.AtkComponentNode*)node)->Component;
            if (component != null)
            {
                var count = Math.Min((int)component->UldManager.NodeListCount, 24);
                for (var i = 0; i < count; i++)
                {
                    var found = FindIcon(component->UldManager.NodeList[i], depth + 1);
                    if (found != 0)
                        return found;
                }
            }
        }

        return 0;
    }

    // The action on top in the game's own bar. The bar has one node per action; the one on top is the biggest (scale 1). The game turns them with an animation when
    // the toggle is pressed and then puts every node back where it was changing its icon, so the icon of the biggest node is the action that the key executes.
    // That icon is looked up among the icons of our own slots (the icon of each action in the game's data).
    private unsafe void ReadSelection(List<DutySlot> slots)
    {
        selectedIndex = -1;

        // The phantom actions: the one the key executes is the action the game keeps in its first phantom slot (RaptureHotbarModule.PhantomActionSlots, the slot that
        // "assign to default phantom action slot" changes). If it is one of ours that is the selected one; if not (or in a duty with no phantom actions) the bar is read as below.
        try
        {
            var hotbar = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.Instance();
            if (hotbar != null && hotbar->PhantomActionsPresent)
            {
                var first = hotbar->PhantomActionSlots[0];
                foreach (var slot in slots)
                {
                    if (slot.ActionId != 0 && (slot.ActionId == first.CommandId || slot.ActionId == first.ApparentActionId))
                    {
                        selectedIndex = slot.Index;
                        return;
                    }
                }
            }
        }
        catch
        {
            // Falls back to the bar of the game.
        }

        try
        {
            var pointer = Plugin.GameGui.GetAddonByName("_ActionContents");
            if (pointer.IsNull)
                return;

            var addon = (FFXIVClientStructs.FFXIV.Component.GUI.AtkUnitBase*)pointer.Address;
            var count = Math.Min((int)addon->UldManager.NodeListCount, 60);

            var bestIcon = 0u;
            var bestScale = -1f;
            var bestY = float.MaxValue;
            var slotIcons = new HashSet<uint>();
            foreach (var slot in slots)
                slotIcons.Add(IconOf(slot.ActionId));

            for (var i = 0; i < count; i++)
            {
                var node = addon->UldManager.NodeList[i];
                if (node == null || (int)node->Type != 1)
                    continue;

                var icon = FindIcon(node, 0);
                if (icon == 0 || icon == uint.MaxValue)
                    continue;

                // Only the nodes that carry the icon of one of our slots count: the bar also has decoration nodes with another icon (an empty-slot placeholder, a
                // glow) that are bigger than the real actions (scale 1.5 against 1) and always won, so the white border never moved. Hidden nodes do not count either.
                if (!node->IsVisible() || !slotIcons.Contains(icon))
                    continue;

                var scale = node->ScaleX;
                var y = node->ScreenY;
                if (scale > bestScale + 0.001f || (MathF.Abs(scale - bestScale) <= 0.001f && y < bestY))
                {
                    bestIcon = icon;
                    bestScale = scale;
                    bestY = y;
                }
            }

            if (bestIcon == 0)
                return;

            foreach (var slot in slots)
            {
                if (IconOf(slot.ActionId) == bestIcon)
                {
                    selectedIndex = slot.Index;
                    break;
                }
            }

        }
        catch
        {
            // Without the game's bar the row simply shows no selection.
        }
    }

    private static string FormatSeconds(float seconds) => seconds >= 60f ? $"{(int)(seconds / 60f)}m" : $"{(int)MathF.Ceiling(seconds)}";

    private uint IconOf(uint actionId)
    {
        if (actionId == 0)
            return 0;

        if (iconOfAction.TryGetValue(actionId, out var known))
            return known;

        var icon = Plugin.DataManager.GetExcelSheet<ActionSheet>().TryGetRow(actionId, out var row) ? (uint)row.Icon : 0u;
        iconOfAction[actionId] = icon;
        return icon;
    }

    private static List<DutySlot> SampleSlots() => new()
    {
        new DutySlot(0, 0, true, 0f, 0, 0),
        new DutySlot(1, 0, true, 12f, 0, 0),
        new DutySlot(2, 0, true, 0f, 2, 3)
    };

    // The slots of the game's manager of duty actions that have an action. The types of its arrays are not assumed (each value goes through Convert),
    // and anything that fails gives an empty row: this never gets in the way of the game.
    private unsafe List<DutySlot> ReadSlots()
    {
        var result = new List<DutySlot>();

        try
        {
            var manager = DutyActionManager.GetInstanceIfReady();
            if (manager == null)
                return result;

            var ids = manager->ActionId;
            var active = manager->ActionActive;
            var recast = manager->Recast;
            var maxCharges = manager->MaxCharges;
            var curCharges = manager->CurCharges;

            // All the slots of the arrays are read, whatever the game says about how many are valid: an action in a slot is shown.
            var count = Math.Min(ids.Length, MaxSlots);

            for (var i = 0; i < count; i++)
            {
                var id = Convert.ToUInt32((object)ids[i]);
                if (id == 0)
                    continue;

                // Each value is read on its own: one that cannot be read gets a neutral value (and the reason goes to the log), so the icon is still shown.
                var isActive = true;
                var recastValue = 0f;
                var curValue = 0;
                var maxValue = 0;

                try { isActive = Convert.ToBoolean((object)active[i]); } catch { }
                // Each recast entry says which action it is for: the one of this action is searched by that id (the position in the list is not the
                // position of the slot). Only when no entry names the action, the position is used.
                try
                {
                    var found = false;
                    for (var j = 0; j < recast.Length; j++)
                    {
                        var detail = recast[j];
                        if (detail.ActionId != id)
                            continue;

                        found = true;
                        recastValue = detail.IsActive ? Math.Max(0f, detail.Total - detail.Elapsed) : 0f;
                        break;
                    }

                    if (!found)
                    {
                        var detail = recast[i];
                        recastValue = detail.IsActive ? Math.Max(0f, detail.Total - detail.Elapsed) : 0f;
                    }
                }
                catch { }

                // The arrays of charges are shorter than the slots: a slot out of them has no charges.
                try { if (i < curCharges.Length) curValue = Convert.ToInt32((object)curCharges[i]); } catch { }
                try { if (i < maxCharges.Length) maxValue = Convert.ToInt32((object)maxCharges[i]); } catch { }

                result.Add(new DutySlot(i, id, isActive, recastValue, curValue, maxValue));
            }
        }
        catch
        {
            result.Clear();
        }

        return result;
    }

    // ---------------------------------------------------------------- settings page

    public void DrawSettings()
    {
        var settings = plugin.Configuration.DutyActions;
        previewThisFrame = true;

        void Check(string label, bool value, Action<bool> set, string? tip = null)
        {
            if (ImGui.Checkbox(label, ref value))
            {
                set(value);
                plugin.RequestSave();
            }

            if (tip is not null)
                Widgets.Tip(tip);
        }

        void Slider(string label, int value, int min, int max, Action<int> set)
        {
            if (ImGui.SliderInt(label, ref value, min, max))
            {
                set(value);
                plugin.RequestSave();
            }
        }

        // The size, the point of the icon and the two offsets of a text (the same controls as the texts of the trackers). Size 0 is automatic.
        void TextControls(string name, string id, int size, AnchorPoint anchor, int offsetX, int offsetY, Action<int, AnchorPoint, int, int> set)
        {
            var changed = false;

            // 0 = automatic. Going down from the smallest size gives 0, going up from 0 gives the smallest size.
            var typedSize = size;
            if (CommitInput.Int($"{name} size (px, 0 = automatic)##{id}_size", ref typedSize, 1, 3))
            {
                if (typedSize < OverlayFonts.MinTextSize)
                    typedSize = typedSize > size ? OverlayFonts.MinTextSize : 0;

                typedSize = Math.Min(typedSize, OverlayFonts.MaxTextSize);
                if (typedSize != size)
                {
                    size = typedSize;
                    changed = true;
                }
            }

            if (ImGui.BeginCombo($"{name} position##{id}_anchor", anchor.Label(), ImGuiComboFlags.None))
            {
                foreach (var option in Enum.GetValues<AnchorPoint>())
                {
                    if (ImGui.Selectable(option.Label(), option == anchor))
                    {
                        anchor = option;
                        changed = true;
                    }
                }

                ImGui.EndCombo();
            }

            if (CommitInput.Int($"{name} offset X (px)##{id}_x", ref offsetX, 1, 5))
                changed = true;

            // Up is plus (the saved value counts downwards, so the sign is turned here).
            var up = -offsetY;
            if (CommitInput.Int($"{name} offset Y (px)##{id}_y", ref up, 1, 5))
            {
                offsetY = -up;
                changed = true;
            }

            if (changed)
            {
                set(size, anchor, offsetX, offsetY);
                plugin.RequestSave();
            }
        }

        Widgets.Card("##card_duty_actions", 12, () =>
        {
            Widgets.SectionLabel("Duty actions");

            Check("Enabled##dutyactions", settings.Enabled, v => settings.Enabled = v,
                "A row of icons with the actions that a duty gives you (the phantom actions of Occult Crescent, among others), each one with its recast and charges. It is only drawing: use the actions with your keys or hotbar as always. While it is on, the game's own bar of duty actions is not drawn (its keys keep working). It is placed in unlock mode or in the Layout page. While this page is open a sample row is shown if you are not in a duty that gives actions.");
            Check("Show the seconds of the recast##dutyactions_time", settings.ShowTime, v => settings.ShowTime = v);
            Check("Show the charges##dutyactions_charges", settings.ShowCharges, v => settings.ShowCharges = v);
            Slider("Icon width (px)##dutyactions_width", settings.IconWidthPx, 16, 160, v => settings.IconWidthPx = v);
            Slider("Icon height (px)##dutyactions_height", settings.IconHeightPx, 16, 160, v => settings.IconHeightPx = v);
            Slider("Space between icons (px)##dutyactions_gap", settings.SpacingPx, 0, 30, v => settings.SpacingPx = v);

            if (settings.ShowTime)
            {
                Widgets.SectionLabel("Recast text");
                TextControls("Recast", "dutyactions_time", settings.TimeSizePx, settings.TimeAnchor, settings.TimeOffsetX, settings.TimeOffsetY,
                    (size, anchor, x, y) => { settings.TimeSizePx = size; settings.TimeAnchor = anchor; settings.TimeOffsetX = x; settings.TimeOffsetY = y; });
            }

            if (settings.ShowCharges)
            {
                Widgets.SectionLabel("Charges text");
                TextControls("Charges", "dutyactions_charges", settings.ChargesSizePx, settings.ChargesAnchor, settings.ChargesOffsetX, settings.ChargesOffsetY,
                    (size, anchor, x, y) => { settings.ChargesSizePx = size; settings.ChargesAnchor = anchor; settings.ChargesOffsetX = x; settings.ChargesOffsetY = y; });
            }
        });
    }
}
