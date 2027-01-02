using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NahjaUI.Game;

/// <summary>
/// Knows which game windows are on the screen and cover part of it.
/// Dalamud always draws the plugin interface ABOVE the game's own windows, so without this a frame would be drawn over
/// a menu. Things that are drawn through <see cref="Draw"/> are cut around the covering windows, and the mouse
/// helpers can ask whether the cursor is over one.
/// Only two kinds of window cover: the ones with a window frame (title bar and close button: the menus, logs and books, also the ones a patch adds)
/// and a short list of pieces of the HUD that have no frame. Everything else (the banners like "Duty Commence", the texts of the screen, the
/// speech balloons, the quest list...) is big and almost transparent, and cutting around it hid the HUD with nothing visible on top.
/// </summary>
internal sealed unsafe class GameWindowCover
{
    // The list of loaded windows holds up to 256 (AtkUnitList.Entries, with its Count); the name of a window is AtkUnitBase.NameString.
    private const int MaxEntries = 256;

    // Nodes looked at per frame at most, and how deep inside components we go.
    private const int MaxNodes = 40000;
    private const int MaxDepth = 4;

    // The windows without a frame that cover our HUD, by exact name: the chat (the extra chat panels 1 to 3 are not here on purpose: the game keeps
    // them "visible" even when you do not use them, and one of them cut the status icons of a party list in the middle of the screen) and the minimap (nothing of
    // ours should be drawn over it: with the round map, the game's own window, the plates and frames were over it; with the square one the window is hidden and
    // this entry is skipped), and the window that says a duty is ready ("Duty Ready", with its own frame and no title bar).
    private static readonly HashSet<string> CutNames = new() { "ChatLog", "ChatLogPanel_0", "_NaviMap", "ContentsFinderConfirm" };

    // The same, for every window whose name starts like this: the right click menu (and its submenus) and the hotbars (the normal ones and the cross hotbars).
    private static readonly string[] CutPrefixes = { "ContextMenu", "_ActionBar", "_ActionCross", "_ActionDoubleCross" };

    private readonly List<(Vector2 Min, Vector2 Max)> rects = new();

    /// <summary>The name of a window that is NOT cut while it is set: the minimap sets it for its own drawing (it must not be cut by its own window) and clears it afterwards.</summary>
    public string? IgnoreName { get; set; }

    private bool Ignored(int index) => IgnoreName != null && index < rectNames.Count && rectNames[index] == IgnoreName;

    // The name of the window of each rectangle (only to show them while looking for the one that cuts something).
    private readonly List<string> rectNames = new();

    /// <summary>Draws the border and the name of every area that is being cut, and the border of each part that paints inside it. Only for finding which window cuts something ("/nui covers").</summary>
    public bool ShowAreas { get; set; }

    // The parts (images, texts...) that make up the cut windows, kept only while ShowAreas is on.
    private readonly List<(Vector2 Min, Vector2 Max, bool IsText)> debugNodes = new();
    private readonly List<(Vector2 Min, Vector2 Max, bool IsText)> currentNodes = new();
    private int nodesSeen;

    /// <summary>True while at least one covering window is on the screen.</summary>
    public bool Any => rects.Count > 0;

    /// <summary>How many areas are cut right now.</summary>
    public int Count => rects.Count;

    /// <summary>
    /// Reads every window of the game that is on the screen. The area of each one is the box around what it really paints
    /// (images, texts, backgrounds), not its whole rectangle, because many windows are big and mostly empty. Call once at the start of every frame.
    /// </summary>
    public void Update(Configuration configuration)
    {
        rects.Clear();
        rectNames.Clear();
        debugNodes.Clear();

        try
        {
            nodesSeen = 0;
            var viewport = ImGui.GetMainViewport();
            var screenArea = viewport.Size.X * viewport.Size.Y;

            var manager = RaptureAtkUnitManager.Instance();
            if (manager == null)
                return;

            var list = &((AtkUnitManager*)manager)->AllLoadedUnitsList;
            var count = Math.Min((int)list->Count, MaxEntries);

            for (var i = 0; i < count && nodesSeen < MaxNodes; i++)
            {
                var unit = list->Entries[i].Value;
                if (unit == null || !unit->IsVisible || unit->RootNode == null || unit->Scale <= 0f)
                    continue;

                // A window the game keeps "on" but has made invisible (a hidden hotbar, a part of the HUD that is switched off).
                if (unit->Alpha == 0 || (unit->RootNode->NodeFlags & NodeFlags.Visible) == 0 || unit->RootNode->Alpha_2 < 32)
                    continue;

                // Bit 0 of the visibility flags is set on the parts of the HUD that are switched off (hotbars, alliance lists, bags, money, the
                // main menu...): the game still draws the window as "visible", but it is not on the screen.
                if ((unit->VisibilityFlags & 1) != 0)
                    continue;

                var name = unit->NameString ?? string.Empty;
                if (unit->WindowNode == null && !CutNames.Contains(name) && !HasCutPrefix(name))
                    continue;

                var box = new Box { Min = new Vector2(float.MaxValue), Max = new Vector2(float.MinValue) };
                currentNodes.Clear();
                if (name == MinimapWindow)
                {
                    // With the square map NahjaUI draws the map itself, after the rest and over it: nothing is cut. With the round one only the map is cut (its picture, not the
                    // zone name or the coordinates that the window has around it).
                    if (configuration.Minimap.Enabled && configuration.Minimap.Square)
                        continue;

                    var map = MapPicture(unit);
                    if (map.Max.X <= map.Min.X)
                        continue;

                    box.Min = map.Min;
                    box.Max = map.Max;
                    rects.Add((box.Min, box.Max));
                    rectNames.Add(name);
                    continue;
                }

                Collect(&unit->UldManager, unit->Scale, 0, new Vector2(float.MinValue), new Vector2(float.MaxValue), ref box);

                if (box.Max.X <= box.Min.X || box.Max.Y <= box.Min.Y)
                    continue;

                // Nothing of a window shows outside its root (the minimap has a huge image inside a small round window).
                var root = unit->RootNode;
                var rootMin = new Vector2(root->ScreenX, root->ScreenY);
                var rootMax = rootMin + new Vector2(root->Width * unit->Scale * MathF.Abs(root->ScaleX), root->Height * unit->Scale * MathF.Abs(root->ScaleY));
                if (rootMax.X - rootMin.X >= 8f && rootMax.Y - rootMin.Y >= 8f)
                {
                    box.Min = Vector2.Max(box.Min, rootMin);
                    box.Max = Vector2.Min(box.Max, rootMax);

                    if (box.Max.X <= box.Min.X || box.Max.Y <= box.Min.Y)
                        continue;
                }

                // A window with a frame (the map, the character window...): nothing of it shows outside the frame. A window that was resized
                // keeps the size of its inner images, but its frame has the new size.
                var frame = (AtkResNode*)unit->WindowNode;
                if (frame != null)
                {
                    var frameMin = new Vector2(frame->ScreenX, frame->ScreenY);
                    var frameMax = frameMin + new Vector2(frame->Width * unit->Scale * MathF.Abs(frame->ScaleX), frame->Height * unit->Scale * MathF.Abs(frame->ScaleY));

                    if (frameMax.X - frameMin.X >= 40f && frameMax.Y - frameMin.Y >= 40f)
                    {
                        box.Min = Vector2.Max(box.Min, frameMin);
                        box.Max = Vector2.Min(box.Max, frameMax);

                        if (box.Max.X <= box.Min.X || box.Max.Y <= box.Min.Y)
                            continue;
                    }
                }

                // A window that fills the screen (a fade, a loading screen) would hide the whole interface: it is not a window to cut around.
                var area = (box.Max.X - box.Min.X) * (box.Max.Y - box.Min.Y);
                if (area >= screenArea * 0.85f)
                    continue;

                rects.Add((box.Min, box.Max));
                rectNames.Add(name);

                if (ShowAreas)
                    debugNodes.AddRange(currentNodes);
            }
        }
        catch
        {
            // If the windows cannot be read, nothing is cut.
            rects.Clear();
            rectNames.Clear();
            debugNodes.Clear();
        }
    }

    private const string MinimapWindow = "_NaviMap";
    private const uint MinimapMapNodeId = 18;   // The component of the window that holds the picture of the map.

    private static (Vector2 Min, Vector2 Max) MapPicture(AtkUnitBase* unit)
    {
        var manager = &unit->UldManager;
        for (var i = 0; i < manager->NodeListCount && i < 200; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId != MinimapMapNodeId)
                continue;

            var min = new Vector2(node->ScreenX, node->ScreenY);
            return (min, min + new Vector2(node->Width * unit->Scale * MathF.Abs(node->ScaleX), node->Height * unit->Scale * MathF.Abs(node->ScaleY)));
        }

        return (Vector2.Zero, Vector2.Zero);
    }

    private static bool HasCutPrefix(string name)
    {
        foreach (var prefix in CutPrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>Draws the areas that are cut, each with the name of its window (when <see cref="ShowAreas"/> is on).</summary>
    public void DrawAreas()
    {
        if (!ShowAreas)
            return;

        var drawList = ImGui.GetForegroundDrawList();
        var color = ImGui.GetColorU32(new Vector4(1f, 0.2f, 0.8f, 1f));

        // Each part that paints inside a cut window: texts in yellow, images and backgrounds in cyan.
        var imageColor = ImGui.GetColorU32(new Vector4(0.2f, 1f, 1f, 0.9f));
        var textColor = ImGui.GetColorU32(new Vector4(1f, 0.9f, 0.2f, 0.9f));
        foreach (var (nodeMin, nodeMax, isText) in debugNodes)
            drawList.AddRect(nodeMin, nodeMax, isText ? textColor : imageColor, 0f, ImDrawFlags.None, 1f);

        for (var i = 0; i < rects.Count && i < rectNames.Count; i++)
        {
            var (min, max) = rects[i];
            drawList.AddRect(min, max, color, 0f, ImDrawFlags.None, 2f);
            drawList.AddText(min + new Vector2(4f, 2f), color, $"{rectNames[i]}  ({max.X - min.X:0}x{max.Y - min.Y:0})");
        }
    }

    private struct Box
    {
        public Vector2 Min;
        public Vector2 Max;
        public int Painted;
        public int MaxAlpha2;
        public int MaxColorA;
    }

    // Walks up the parents of a node: false when one of them is hidden or fully transparent; the rectangle is cut by every parent that clips.
    private static bool Shown(AtkResNode* node, float scale, ref Vector2 min, ref Vector2 max)
    {
        var parent = node->ParentNode;
        for (var step = 0; parent != null && step < 32; step++, parent = parent->ParentNode)
        {
            if ((parent->NodeFlags & NodeFlags.Visible) == 0 || parent->Alpha_2 == 0)
                return false;

            if ((parent->NodeFlags & NodeFlags.Clip) == 0)
                continue;

            var parentMin = new Vector2(parent->ScreenX, parent->ScreenY);
            var parentMax = parentMin + new Vector2(parent->Width * scale * MathF.Abs(parent->ScaleX), parent->Height * scale * MathF.Abs(parent->ScaleY));
            min = Vector2.Max(min, parentMin);
            max = Vector2.Min(max, parentMax);

            if (max.X <= min.X || max.Y <= min.Y)
                return false;
        }

        return true;
    }

    // Adds to the box every node of this list that paints something and is visible; components are looked into.
    private void Collect(AtkUldManager* manager, float scale, int depth, Vector2 clipMin, Vector2 clipMax, ref Box box)
    {
        if (manager == null || manager->NodeList == null)
            return;

        for (var i = 0; i < manager->NodeListCount && nodesSeen < MaxNodes; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;

            nodesSeen++;

            if (!node->IsVisible())
                continue;

            var type = node->Type;
            if (type == NodeType.Image || type == NodeType.NineGrid || type == NodeType.Text || type == NodeType.Counter)
            {
                if (node->Alpha_2 == 0)
                    continue;

                var min = new Vector2(node->ScreenX, node->ScreenY);
                var max = min + new Vector2(node->Width * scale * MathF.Abs(node->ScaleX), node->Height * scale * MathF.Abs(node->ScaleY));

                // Only what really shows: a node inside a hidden or see-through parent does not, and a node inside a parent that
                // clips (the map inside its window, when the window is resized) shows only the part inside it.
                if (!Shown(node, scale, ref min, ref max))
                    continue;

                // Inside a component that is hidden further up, or that clips, only what the component shows counts.
                min = Vector2.Max(min, clipMin);
                max = Vector2.Min(max, clipMax);

                if (max.X - min.X < 1f || max.Y - min.Y < 1f)
                    continue;

                box.Min = Vector2.Min(box.Min, min);
                box.Max = Vector2.Max(box.Max, max);
                box.Painted++;

                if (ShowAreas)
                    currentNodes.Add((min, max, type == NodeType.Text));
                box.MaxAlpha2 = Math.Max(box.MaxAlpha2, node->Alpha_2);
                box.MaxColorA = Math.Max(box.MaxColorA, node->Color.A);
            }
            else if ((int)type >= 1000 && depth < MaxDepth)
            {
                if (node->Alpha_2 == 0)
                    continue;

                // The component itself must show (its parents too), and what is inside it shows only inside what the parents that clip allow.
                var componentMin = new Vector2(node->ScreenX, node->ScreenY);
                var componentMax = componentMin + new Vector2(node->Width * scale * MathF.Abs(node->ScaleX), node->Height * scale * MathF.Abs(node->ScaleY));
                if (!Shown(node, scale, ref componentMin, ref componentMax))
                    continue;

                var innerMin = Vector2.Max(clipMin, (node->NodeFlags & NodeFlags.Clip) != 0 ? componentMin : new Vector2(float.MinValue));
                var innerMax = Vector2.Min(clipMax, (node->NodeFlags & NodeFlags.Clip) != 0 ? componentMax : new Vector2(float.MaxValue));

                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    Collect(&component->UldManager, scale, depth + 1, innerMin, innerMax, ref box);
            }
        }
    }

    /// <summary>Is a right click menu of the game (or one of its submenus) over this area? The chat uses it to step aside: it is drawn over the game's windows, so it would hide the menu.</summary>
    public bool MenuOverlaps(Vector2 min, Vector2 max)
    {
        for (var i = 0; i < rects.Count && i < rectNames.Count; i++)
        {
            if (!rectNames[i].StartsWith("ContextMenu", StringComparison.Ordinal))
                continue;

            var (coverMin, coverMax) = rects[i];
            if (coverMin.X < max.X && coverMax.X > min.X && coverMin.Y < max.Y && coverMax.Y > min.Y)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The parts of this area that no right click menu of the game covers, as boxes. Null when no menu is over the area (nothing has to be cut). The chat draws itself once for
    /// each box, with a clip, so the menu is seen over it like over the frames.
    /// </summary>
    public List<(Vector2 Min, Vector2 Max)>? AreaWithoutMenus(Vector2 min, Vector2 max)
    {
        List<(Vector2 Min, Vector2 Max)>? regions = null;
        for (var i = 0; i < rects.Count && i < rectNames.Count; i++)
        {
            if (!rectNames[i].StartsWith("ContextMenu", StringComparison.Ordinal))
                continue;

            var cover = rects[i];
            if (cover.Min.X >= max.X || cover.Max.X <= min.X || cover.Min.Y >= max.Y || cover.Max.Y <= min.Y)
                continue;

            regions ??= new List<(Vector2 Min, Vector2 Max)> { (min, max) };
            var next = new List<(Vector2 Min, Vector2 Max)>();
            foreach (var region in regions)
                Subtract(region, cover, next);

            regions = next;
        }

        return regions;
    }

    /// <summary>Is the point (screen pixels) over a covering window?</summary>
    public bool Contains(Vector2 point)
    {
        for (var i = 0; i < rects.Count; i++)
        {
            var (min, max) = rects[i];
            if (!Ignored(i) && point.X >= min.X && point.X <= max.X && point.Y >= min.Y && point.Y <= max.Y)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Runs <paramref name="draw"/> (which draws on the background draw list) so that nothing is painted over a covering
    /// window. If no window is near the area, it just runs once. Otherwise it runs once for each part of the screen
    /// that is not covered, with a clip rectangle on that part.
    /// </summary>
    public void Draw(Vector2 pos, Vector2 size, float margin, Action draw)
    {
        if (rects.Count == 0)
        {
            draw();
            return;
        }

        var areaMin = pos - new Vector2(margin);
        var areaMax = pos + size + new Vector2(margin);

        var near = false;
        for (var i = 0; i < rects.Count; i++)
        {
            var (min, max) = rects[i];
            if (!Ignored(i) && min.X < areaMax.X && max.X > areaMin.X && min.Y < areaMax.Y && max.Y > areaMin.Y)
            {
                near = true;
                break;
            }
        }

        if (!near)
        {
            draw();
            return;
        }

        // The area minus every covering window that touches it, as a list of boxes.
        var regions = new List<(Vector2 Min, Vector2 Max)> { (areaMin, areaMax) };

        for (var i = 0; i < rects.Count; i++)
        {
            var cover = rects[i];
            if (Ignored(i) || cover.Min.X >= areaMax.X || cover.Max.X <= areaMin.X || cover.Min.Y >= areaMax.Y || cover.Max.Y <= areaMin.Y)
                continue;

            var next = new List<(Vector2 Min, Vector2 Max)>();
            foreach (var region in regions)
                Subtract(region, cover, next);

            regions = next;
        }

        var drawList = ImGui.GetBackgroundDrawList();
        foreach (var (min, max) in regions)
        {
            // Skip the parts that cannot touch the area.
            if (min.X >= areaMax.X || max.X <= areaMin.X || min.Y >= areaMax.Y || max.Y <= areaMin.Y)
                continue;

            drawList.PushClipRect(min, max, true);
            draw();
            drawList.PopClipRect();
        }
    }

    // What is left of a box after cutting a window out of it: up to four boxes (above, below, left and right of the window).
    private static void Subtract((Vector2 Min, Vector2 Max) region, (Vector2 Min, Vector2 Max) cover, List<(Vector2 Min, Vector2 Max)> output)
    {
        if (cover.Min.X >= region.Max.X || cover.Max.X <= region.Min.X || cover.Min.Y >= region.Max.Y || cover.Max.Y <= region.Min.Y)
        {
            output.Add(region);
            return;
        }

        var coverTop = MathF.Max(cover.Min.Y, region.Min.Y);
        var coverBottom = MathF.Min(cover.Max.Y, region.Max.Y);

        if (cover.Min.Y > region.Min.Y)
            output.Add((region.Min, new Vector2(region.Max.X, cover.Min.Y)));

        if (cover.Max.Y < region.Max.Y)
            output.Add((new Vector2(region.Min.X, cover.Max.Y), region.Max));

        if (cover.Min.X > region.Min.X)
            output.Add((new Vector2(region.Min.X, coverTop), new Vector2(cover.Min.X, coverBottom)));

        if (cover.Max.X < region.Max.X)
            output.Add((new Vector2(cover.Max.X, coverTop), new Vector2(region.Max.X, coverBottom)));
    }
}
