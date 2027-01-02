using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.SquadronOrders;

/// <summary>What the user can change about the orders of the Squadron command missions.</summary>
public class SquadronOrdersSettings
{
    /// <summary>Shows only the three orders, as icons of NahjaUI, where the layout says (unlock mode or the Layout page).</summary>
    public bool Enabled { get; set; }

    public int IconWidthPx { get; set; } = 32;
    public int IconHeightPx { get; set; } = 24;
    public int SpacingPx { get; set; } = 2;

    /// <summary>The text the game gives each order, in the tooltip of NahjaUI while the mouse is over the icon.</summary>
    public bool ShowTooltip { get; set; } = true;
}

/// <summary>
/// The orders window of the Squadron command missions (the game's "GcArmyOrder") reduced to its three order buttons. The window stays the game's (so the clicks, the keys and the
/// tooltips of the orders are the game's own): it is made invisible, its buttons are shrunk to the size of the icons and put under them, the lock, the close button and the
/// background are put away, and NahjaUI draws the three icons (cropped like the rest of its icons) over the buttons.
/// </summary>
internal sealed class SquadronOrdersModule : IDisposable
{
    private const string WindowName = "GcArmyOrder";
    private static readonly string[] Native = { WindowName };

    // The component types of the window's pieces (the number the node type has: 1000 plus the type of component).
    private const int OrderButtonType = 1003;        // The three orders (icon with a frame).
    private const int ParkedTypeMin = 1001;          // The collision group of the window, the close button (1004) and the lock (1005): put out of the way.
    private const int ParkedTypeMax = 1005;
    private const float ParkedX = -6000f;

    private readonly Plugin plugin;

    /// <summary>The place of the orders in unlock mode and in the Layout page.</summary>
    internal LayoutElement Element { get; }

    // What the game had in the nodes that are changed, to give it back when the feature is switched off.
    private readonly Dictionary<nint, (float X, float Y, float ScaleX, float ScaleY)> saved = new();
    private nint savedAddon;
    private nint hiddenRoot;
    private byte hiddenRootAlpha;

    // What was found in the last draw of the window (the icons of the orders, left to right) and when.
    private readonly uint[] icons = new uint[3];
    private readonly string[] names = { string.Empty, string.Empty, string.Empty };
    private int tooltipFrame = -1;
    private int iconCount;
    private long seenAt;

    public SquadronOrdersModule(Plugin plugin)
    {
        this.plugin = plugin;

        // Its size is the one of the icons, so unlock mode does not offer width and height.
        Element = plugin.Layout.Register("squadron-orders", "Squadron orders", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.BottomRight,
            SelfAnchor = AnchorPoint.BottomRight,
            OffsetX = -40,
            OffsetY = -200,
            Width = 100,
            Height = 24
        });
        Element.SizeIsAutomatic = true;

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Native, OnFinalize);
    }

    public unsafe void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, Native, OnFinalize);
        GiveBackRoot();

        var pointer = Plugin.GameGui.GetAddonByName(WindowName);
        if (!pointer.IsNull)
            Restore((AtkUnitBase*)pointer.Address);
    }

    private int IconWidth => Math.Clamp(plugin.Configuration.SquadronOrders.IconWidthPx, 16, 160);
    private int IconHeight => Math.Clamp(plugin.Configuration.SquadronOrders.IconHeightPx, 16, 160);
    private int Spacing => Math.Clamp(plugin.Configuration.SquadronOrders.SpacingPx, 0, 30);

    // ---------------------------------------------------------------- the window of the game

    private unsafe void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        var addon = args.GetAddonPointer<AtkUnitBase>();
        if (addon == null || addon->RootNode == null)
            return;

        if (!plugin.Configuration.SquadronOrders.Enabled)
        {
            Restore(addon);
            return;
        }

        if (savedAddon != (nint)addon)
        {
            saved.Clear();
            savedAddon = (nint)addon;
        }

        // The three orders and the pieces to put away, by the type of component of the window's top level nodes.
        var manager = &addon->UldManager;
        var orders = new List<(float X, nint Node)>(3);
        for (var i = 0; i < Math.Min((int)manager->NodeListCount, 60); i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;

            var nodeType = (int)node->Type;
            if (nodeType == OrderButtonType)
                orders.Add((node->X, (nint)node));
            else if (nodeType >= ParkedTypeMin && nodeType <= ParkedTypeMax)
                Park(node);
        }

        orders.Sort((a, b) => a.X.CompareTo(b.X));
        iconCount = 0;
        if (orders.Count == 0 || ((AtkResNode*)orders[0].Node)->ParentNode == null)
            return;

        var parent = ((AtkResNode*)orders[0].Node)->ParentNode;
        var windowScale = addon->Scale;
        var overlay = UiScale.Overlay;
        var iconSize = new Vector2(MathF.Round(IconWidth * overlay), MathF.Round(IconHeight * overlay));
        var gap = MathF.Round(Spacing * overlay);

        // The window goes where the row of icons starts: the box that holds the orders lands on the corner of the element, and each order is put in its place of the row.
        var (target, _) = LayoutManager.GetRect(Element.Layout);
        var x = (short)MathF.Round(target.X - parent->X * windowScale);
        var y = (short)MathF.Round(target.Y - parent->Y * windowScale);
        if (x != addon->X || y != addon->Y)
            addon->SetPosition(x, y);

        for (var i = 0; i < orders.Count && i < icons.Length; i++)
        {
            var node = (AtkResNode*)orders[i].Node;
            Save(node);
            node->SetPositionFloat(i * (iconSize.X + gap) / windowScale, 0f);
            node->SetScale(iconSize.X / (MathF.Max(node->Width, 1f) * windowScale), iconSize.Y / (MathF.Max(node->Height, 1f) * windowScale));
            icons[i] = IconOf(node, 0);
            names[i] = NameOf(addon, icons[i]);
        }

        iconCount = Math.Min(orders.Count, icons.Length);
        seenAt = Environment.TickCount64;

        // The window itself is not seen (its pieces keep working: the clicks, the keys and the tooltips are the game's); NahjaUI draws the icons.
        hiddenRoot = (nint)addon->RootNode;
        hiddenRootAlpha = (byte)addon->RootNode->Alpha_2;
        addon->RootNode->Alpha_2 = 0;
    }

    private void OnPostDraw(AddonEvent type, AddonArgs args) => GiveBackRoot();

    private void OnFinalize(AddonEvent type, AddonArgs args)
    {
        // The window is going away with its nodes: nothing to give back.
        hiddenRoot = 0;
        saved.Clear();
        savedAddon = 0;
        iconCount = 0;
    }

    private unsafe void GiveBackRoot()
    {
        if (hiddenRoot == 0)
            return;

        ((AtkResNode*)hiddenRoot)->Alpha_2 = hiddenRootAlpha;
        hiddenRoot = 0;
    }

    private unsafe void Save(AtkResNode* node)
    {
        if (!saved.ContainsKey((nint)node))
            saved[(nint)node] = (node->X, node->Y, node->ScaleX, node->ScaleY);
    }

    private unsafe void Park(AtkResNode* node)
    {
        Save(node);
        node->SetPositionFloat(ParkedX, node->Y);
    }

    // Gives the window the position and the scale it had (the window stays where the layout put it until the game closes it).
    private unsafe void Restore(AtkUnitBase* addon)
    {
        if (saved.Count == 0 || savedAddon != (nint)addon)
            return;

        foreach (var (node, state) in saved)
        {
            var resNode = (AtkResNode*)node;
            resNode->SetPositionFloat(state.X, state.Y);
            resNode->SetScale(state.ScaleX, state.ScaleY);
        }

        saved.Clear();
    }

    // The icon of the game inside an order: the first image of the component (or of the ones inside it) that shows an icon.
    private static unsafe uint IconOf(AtkResNode* node, int depth)
    {
        if ((int)node->Type < 1000 || depth > 3)
            return 0;

        // The typed way first: the order is a drag and drop component with an icon component inside.
        if (depth == 0)
        {
            var dragDrop = node->GetAsAtkComponentDragDrop();
            if (dragDrop != null && dragDrop->AtkComponentIcon != null)
            {
                var typed = Convert.ToUInt32((object)dragDrop->AtkComponentIcon->IconId);
                if (typed != 0)
                    return typed;
            }
        }

        var component = ((AtkComponentNode*)node)->Component;
        if (component == null)
            return 0;

        var manager = &component->UldManager;
        for (var i = 0; i < Math.Min((int)manager->NodeListCount, 30); i++)
        {
            var child = manager->NodeList[i];
            if (child == null)
                continue;

            if ((int)child->Type >= 1000)
            {
                var inner = IconOf(child, depth + 1);
                if (inner != 0)
                    return inner;

                continue;
            }

            if ((int)child->Type != 2)
                continue;

            var image = (AtkImageNode*)child;
            var list = image->PartsList;
            if (list == null || image->PartId >= list->PartCount)
                continue;

            var asset = list->Parts[image->PartId].UldAsset;
            if (asset == null || asset->AtkTexture.TextureType != TextureType.Resource || asset->AtkTexture.Resource == null)
                continue;

            var icon = asset->AtkTexture.Resource->IconId;
            if (icon != 0 && icon != uint.MaxValue)
                return icon;
        }

        return 0;
    }

    // The text the game gives an order: the window is filled with values (the icon of the order and, right after it, its name), so the name is the text that follows the
    // value with the icon of the order, which is found in the node.
    private static unsafe string NameOf(AtkUnitBase* addon, uint iconId)
    {
        if (iconId == 0 || addon->AtkValues == null)
            return string.Empty;

        var count = Math.Min((int)addon->AtkValuesCount, 60);
        var wanted = iconId.ToString();
        for (var i = 0; i + 1 < count; i++)
        {
            if (addon->AtkValues[i].GetValueAsString() != wanted)
                continue;

            var next = addon->AtkValues[i + 1].GetValueAsString();
            if (next.Length > 0 && !int.TryParse(next, out _))
                return next;
        }

        return string.Empty;
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Runs every frame from Plugin.Draw.</summary>
    public void Draw()
    {
        var settings = plugin.Configuration.SquadronOrders;
        Element.IsHidden = !settings.Enabled;

        // The box of the element is the row of the three icons.
        var boxWidth = 3 * IconWidth + 2 * Spacing;
        if (Element.Layout.Width != boxWidth)
            Element.Layout.Width = boxWidth;
        if (Element.Layout.Height != IconHeight)
            Element.Layout.Height = IconHeight;

        if (!settings.Enabled || iconCount == 0 || Environment.TickCount64 - seenAt > 150)
            return;

        var overlay = UiScale.Overlay;
        var (boxPos, _) = LayoutManager.GetRect(Element.Layout);
        var size = new Vector2(MathF.Round(IconWidth * overlay), MathF.Round(IconHeight * overlay));
        var gap = MathF.Round(Spacing * overlay);
        var rowSize = new Vector2(iconCount * size.X + (iconCount - 1) * gap, size.Y);
        var drawList = ImGui.GetBackgroundDrawList();

        // The window is not cut by its own window.
        plugin.GameCover.IgnoreName = WindowName;
        try
        {
            plugin.GameCover.Draw(boxPos, rowSize, 40f * overlay, () =>
            {
                for (var i = 0; i < iconCount; i++)
                    DrawSlot(drawList, icons[i], names[i], new Vector2(boxPos.X + i * (size.X + gap), boxPos.Y), size, overlay);
            });
        }
        finally
        {
            plugin.GameCover.IgnoreName = null;
        }

        Element.DisplayRect = (boxPos, rowSize);
    }

    private void DrawSlot(ImDrawListPtr drawList, uint iconId, string name, Vector2 pos, Vector2 size, float scale)
    {
        var max = pos + size;
        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), MathF.Min(size.X, size.Y) / 2f);
        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.6f)), rounding);

        if (iconId != 0)
        {
            // The empty margins of the game's icon are cut and the art is cropped (never stretched) to the shape of the box, as in the trackers.
            var margins = IconMargins.Get(iconId);
            var (uv0, uv1) = TrackerEngine.IconUv(size, 1f, margins.Item1, margins.Item2, margins.Item3, margins.Item4);
            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
            drawList.AddImageRounded(texture.Handle, pos, max, uv0, uv1, 0xFFFFFFFFu, rounding);
        }

        var mouse = ImGui.GetIO().MousePos;
        if (!plugin.Layout.UnlockMode && ImGui.IsMouseHoveringRect(pos, max, false) && !plugin.GameCover.Contains(mouse))
        {
            drawList.AddRectFilled(pos, max, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.15f)), rounding);

            if (plugin.Configuration.SquadronOrders.ShowTooltip && name.Length > 0)
                DrawTooltip(name, DescriptionOf(iconId));
        }

        var thickness = MathF.Max(1f, MathF.Round(scale));
        BorderStyle.IconRect(drawList, pos, max, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.9f)), rounding, ImDrawFlags.None, thickness, false);
    }

    private readonly Dictionary<uint, string> descriptionOfIcon = new();

    // The description of an order, from the game's own data: the sheet of the squadron actions (BgcArmyAction, with the icon of each order) and its
    // sheet of texts (BgcArmyActionTransient, the same row). The order of the window is found by its icon. Empty when the game has no text for it.
    private string DescriptionOf(uint iconId)
    {
        if (iconId == 0)
            return string.Empty;

        if (descriptionOfIcon.TryGetValue(iconId, out var known))
            return known;

        var text = string.Empty;
        try
        {
            var actions = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.BgcArmyAction>();
            var texts = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.BgcArmyActionTransient>();
            foreach (var row in actions)
            {
                if ((uint)row.Icon != iconId || !texts.TryGetRow(row.RowId, out var transient))
                    continue;

                text = Plugin.SeStringEvaluator.Evaluate(transient.Text).ExtractText();
                break;
            }
        }
        catch
        {
            // Without the text the tooltip only has the name.
        }

        descriptionOfIcon[iconId] = text;
        return text;
    }

    // The text of the order in the look of the tooltips of NahjaUI (the Tooltip page).
    private void DrawTooltip(string text, string description)
    {
        // Shown once per frame, and not when the mouse is over a window of ours.
        var frame = ImGui.GetFrameCount();
        if (frame == tooltipFrame || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow))
            return;

        tooltipFrame = frame;

        var look = plugin.Configuration.Tooltip;
        var scale = UiScale.Overlay;

        using var theme = new ThemeScope(plugin.Configuration);
        using var font = plugin.Fonts.PushClosest(OverlayFont.NahjaText, look.TextSize);

        ImGui.PushStyleColor(ImGuiCol.PopupBg, look.BackgroundColor);
        ImGui.PushStyleColor(ImGuiCol.Border, look.BorderColor);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, MathF.Round(GlobalColors.Current.Rounding * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, MathF.Max(1f, MathF.Round(scale)));

        ImGui.BeginTooltip();
        ImGui.TextColored(look.NameUsesAccent ? Theme.Accent : look.NameColor, text);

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

    public void DrawSettings()
    {
        var settings = plugin.Configuration.SquadronOrders;

        void Slider(string label, int value, int min, int max, Action<int> set)
        {
            if (ImGui.SliderInt(label, ref value, min, max))
            {
                set(value);
                plugin.RequestSave();
            }
        }

        Widgets.Card("##card_squadron_orders", 7, () =>
        {
            Widgets.SectionLabel("Squadron orders");

            var enabled = settings.Enabled;
            if (ImGui.Checkbox("Enabled##squadron_orders", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }

            var tooltip = settings.ShowTooltip;
            if (ImGui.Checkbox("Tooltip##squadron_tooltip", ref tooltip))
            {
                settings.ShowTooltip = tooltip;
                plugin.RequestSave();
            }

            Slider("Icon width (px)##squadron_width", settings.IconWidthPx, 16, 160, v => settings.IconWidthPx = v);
            Slider("Icon height (px)##squadron_height", settings.IconHeightPx, 16, 160, v => settings.IconHeightPx = v);
            Slider("Spacing (px)##squadron_spacing", settings.SpacingPx, 0, 30, v => settings.SpacingPx = v);
        });
    }
}
