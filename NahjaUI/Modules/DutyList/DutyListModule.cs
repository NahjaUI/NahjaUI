using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.Textures;
using Dalamud.Interface.ManagedFontAtlas;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;

namespace NahjaUI.Modules.DutyList;

/// <summary>Which side the text of the list is justified to.</summary>
public enum DutyListJustify
{
    Automatic,
    Left,
    Right
}

/// <summary>Which way the list grows when it gets taller (the place the position refers to stays still).</summary>
public enum DutyListGrow
{
    Down,
    Up,
    Center
}

/// <summary>What the user can change in the text of the game's Duty List (the window with the objectives inside a duty).</summary>
[Serializable]
public class DutyListSettings
{
    /// <summary>On by default while NahjaUI is in beta, so that it gets tested.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The height of the capital letters of the titles, in pixels (the lines under them are a little smaller). With the game's own window (when NahjaUI cannot draw the list) it only scales the texts.</summary>
    public int SizePx { get; set; } = DefaultSizePx;

    /// <summary>The height of the capital letters of the lines under the titles (the description of a quest, the objectives of a duty), in pixels.</summary>
    public int DetailSizePx { get; set; } = 9;

    /// <summary>Extra space between a title (of a quest or of the duty) and the lines under it, in pixels (it can be negative to bring them closer).</summary>
    public int TitleGapPx { get; set; } = 3;

    /// <summary>The height of the bar of progress of a FATE, in pixels.</summary>
    public int FateBarHeightPx { get; set; } = 6;

    /// <summary>The space between one quest and the next, in pixels.</summary>
    public int QuestGapPx { get; set; } = 12;

    public const int DefaultSizePx = DefaultSize;

    private const int DefaultSize = 9;

    /// <summary>Automatic: the text goes to the side of the screen the list is on (left half: left, right half: right), as the game's own list does. Left and Right force it.</summary>
    public DutyListJustify Justify { get; set; } = DutyListJustify.Automatic;

    /// <summary>Down: the top of the list stays where the position puts it and it grows downwards. Up: the bottom stays and it grows upwards. Center: the middle stays and it grows both ways.</summary>
    public DutyListGrow Grow { get; set; } = DutyListGrow.Down;
}

/// <summary>
/// The game's Duty List keeps drawing its icons, bars and buttons (so folding it, its menus and its position work as always), but its TEXTS are drawn by NahjaUI
/// with the NahjaUI font, in the same place, with the same size, alignment and colour. Right before the game draws the window each visible text is read and made
/// invisible for that draw only; right after, it is given back, so nothing is left changed. A text with letters that the NahjaUI font does not have (Japanese, for
/// example) is left to the game.
/// </summary>
internal sealed class DutyListModule : IDisposable
{
    private const string NativeName = "_ToDoList";

    // The font of every text of the list: the words (names of duties and quests, objectives) are NahjaUI's display font, as everywhere else in the plugin.
    private const OverlayFont TextFont = OverlayFont.NahjaDisplay;

    private const int MinSizePx = 6;
    private const int MaxSizePx = 20;
    private static readonly string[] Native = { NativeName };

    // The letters the NahjaUI fonts contain (see OverlayFonts): a text with anything else stays as the game draws it.
    private static bool HasGlyph(char c) =>
        c == '\n' || (c >= 0x20 && c <= 0x7E) || (c >= 0xA0 && c <= 0x17F) || (c >= 0x2010 && c <= 0x2027) || c == 0x2039 || c == 0x203A || c == 0x20AC;

    private static readonly Regex Macros = new("\u0002[\\s\\S]*?\u0003", RegexOptions.Compiled);

    // One text of the window as the game would draw it. Positions and sizes are in physical pixels.
    private readonly record struct TextItem(string Text, string Symbols, Vector2 Pos, Vector2 Size, float FontPx, int FontType, int Horizontal, int Vertical, Vector4 Color, Vector4 Edge);

    private readonly Plugin plugin;
    private readonly NativeWindowHider hider = new();
    private bool ownFailed;
    private readonly List<TextItem> items = new();
    private readonly List<(nint Node, byte Alpha)> hiddenNodes = new();
    private long collectedAt;

    // The game's own font, only to draw the little symbols that some texts begin with (the circle with a cross in front of a quest title, for example): they are
    // characters of the game's font that the NahjaUI fonts do not have.
    private readonly IFontHandle? symbolFont;

    public DutyListModule(Plugin plugin)
    {
        this.plugin = plugin;

        // The box of the list when NahjaUI draws it: its width; the height is whatever the list needs.
        Element = plugin.Layout.Register("dutylist", "Duty list", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.TopRight,
            SelfAnchor = AnchorPoint.TopRight,
            OffsetX = -20,
            OffsetY = 300,
            Width = 260,
            Height = 20
        });

        // The width is the user's (the texts break into lines to fit it); the height is whatever the list holds.
        Element.HeightIsAutomatic = true;

        Element.DrawOptions = () =>
        {
            var settings = plugin.Configuration.DutyList;
            SizeFields();
            JustifyCombo("unlock");
            GrowCombo("unlock");
        };

        try
        {
            symbolFont = Plugin.PluginInterface.UiBuilder.FontAtlas.NewGameFontHandle(new GameFontStyle(GameFontFamily.Axis, 24f));
        }
        catch
        {
            // Without it the texts that begin with a symbol stay as the game draws them.
            symbolFont = null;
        }

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
    }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
        GiveBack();
        hider.ShowAll();
        LockCursor(false);
        symbolFont?.Dispose();
    }

    public LayoutElement Element { get; }

    private void SizeFields()
    {
        var settings = plugin.Configuration.DutyList;

        var title = settings.SizePx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Title size (px)", ref title, 1, 2))
        {
            settings.SizePx = Math.Clamp(title, MinSizePx, MaxSizePx);
            plugin.RequestSave();
        }

        var detail = settings.DetailSizePx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Description size (px)", ref detail, 1, 2))
        {
            settings.DetailSizePx = Math.Clamp(detail, MinSizePx, MaxSizePx);
            plugin.RequestSave();
        }

        var titleGap = settings.TitleGapPx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Title to description (px)", ref titleGap, 1, 2))
        {
            settings.TitleGapPx = Math.Clamp(titleGap, -10, 30);
            plugin.RequestSave();
        }

        var barHeight = settings.FateBarHeightPx;
        if (NahjaUI.Core.Ui.CommitInput.Int("FATE bar height (px)", ref barHeight, 1, 2))
        {
            settings.FateBarHeightPx = Math.Clamp(barHeight, 1, 20);
            plugin.RequestSave();
        }

        var gap = settings.QuestGapPx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Quest spacing (px)", ref gap, 1, 2))
        {
            settings.QuestGapPx = Math.Clamp(gap, 0, 40);
            plugin.RequestSave();
        }
    }

    private static string JustifyName(DutyListJustify justify) => justify == DutyListJustify.Left ? "Left" : justify == DutyListJustify.Right ? "Right" : "Automatic";

    private static string GrowName(DutyListGrow grow) => grow == DutyListGrow.Up ? "Up" : grow == DutyListGrow.Center ? "From the center" : "Down";

    private void GrowCombo(string id)
    {
        var settings = plugin.Configuration.DutyList;
        if (!ImGui.BeginCombo($"Grows##duty_grow_{id}", GrowName(settings.Grow), ImGuiComboFlags.None))
            return;

        foreach (var option in new[] { DutyListGrow.Down, DutyListGrow.Up, DutyListGrow.Center })
        {
            if (ImGui.Selectable(GrowName(option), option == settings.Grow))
            {
                settings.Grow = option;
                plugin.RequestSave();
            }
        }

        ImGui.EndCombo();
    }

    private void JustifyCombo(string id)
    {
        var settings = plugin.Configuration.DutyList;
        if (!ImGui.BeginCombo($"Justify##duty_justify_{id}", JustifyName(settings.Justify), ImGuiComboFlags.None))
            return;

        foreach (var option in new[] { DutyListJustify.Automatic, DutyListJustify.Left, DutyListJustify.Right })
        {
            if (ImGui.Selectable(JustifyName(option), option == settings.Justify))
            {
                settings.Justify = option;
                plugin.RequestSave();
            }
        }

        ImGui.EndCombo();
    }

    private bool Active => plugin.Configuration.DutyList.Enabled && plugin.CanHideNative("duty list");

    // Right before the game draws the window: read every visible text and hide it for this draw.
    private unsafe void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        items.Clear();
        GiveBack();

        if (!Active)
            return;

        var addon = args.GetAddonPointer<AtkUnitBase>();
        if (addon == null || !addon->IsVisible)
            return;

        // With the module on, the game's window is never drawn: the list on screen is always NahjaUI's.
        hider.Hide(args);
    }

    // Right after the game has drawn the window: every text that was hidden gets its own alpha back.
    private void OnPostDraw(AddonEvent type, AddonArgs args) => GiveBack();

    private unsafe void GiveBack()
    {
        if (hiddenNodes.Count == 0)
            return;

        foreach (var (node, alpha) in hiddenNodes)
            ((AtkResNode*)node)->Alpha_2 = alpha;

        hiddenNodes.Clear();
    }

    private unsafe void Collect(AtkUldManager* manager, float scale, int depth)
    {
        var count = Math.Min((int)manager->NodeListCount, 200);
        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible() || node->Alpha_2 == 0)
                continue;

            var nodeScale = scale * MathF.Abs(node->ScaleX);

            if ((int)node->Type == 3)
            {
                var textNode = node->GetAsAtkTextNode();
                if (textNode == null)
                    continue;

                // A text can begin with symbols of the game's font (private-use characters): they are drawn with the game's font, the rest with ours.
                var text = SplitSymbols(Clean(textNode->NodeText.ToString()), out var symbols);
                if (text.Length == 0 || !AllGlyphs(text) || (symbols.Length > 0 && symbolFont is not { Available: true }))
                    continue;

                var alignment = (int)textNode->AlignmentType;
                var color = textNode->TextColor;
                var edge = textNode->EdgeColor;
                var alpha = node->Alpha_2 / 255f * color.A / 255f;

                items.Add(new TextItem(
                    text,
                    symbols,
                    new Vector2(node->ScreenX, node->ScreenY),
                    new Vector2(node->Width * nodeScale, node->Height * nodeScale),
                    textNode->FontSize * nodeScale,
                    (int)textNode->FontType,
                    alignment % 3,
                    alignment / 3,
                    new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, alpha),
                    new Vector4(edge.R / 255f, edge.G / 255f, edge.B / 255f, alpha)));

                hiddenNodes.Add(((nint)node, (byte)node->Alpha_2));
                node->Alpha_2 = 0;
            }
            else if ((int)node->Type >= 1000 && depth < 8)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    Collect(&component->UldManager, nodeScale, depth + 1);
            }
        }
    }

    private static string Clean(string raw)
    {
        var text = Macros.Replace(raw, string.Empty);
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c == '\n' || c >= 0x20)
                builder.Append(c);
        }

        return builder.ToString().Trim();
    }

    // The colours the game gives to words inside a text are macros in the string: type 0x48 sets the colour of the letters and 0x49 the colour of their edge, each with the row
    // of the game's colour sheet (UIColor), and row 0 puts the normal colour back. A macro is: 0x02, its type, its length, the data and 0x03.
    private static readonly Dictionary<uint, uint> ColorCache = new();

    private static uint ColorOf(uint row)
    {
        if (row == 0)
            return 0;

        if (ColorCache.TryGetValue(row, out var known))
            return known;

        uint packed = 0;
        try
        {
            if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.UIColor>().TryGetRow(row, out var color))
            {
                // The sheet keeps red, green, blue and alpha from the highest byte down.
                var rgba = color.Dark;
                packed = ((rgba & 0xFF) << 24) | (((rgba >> 8) & 0xFF) << 16) | (((rgba >> 16) & 0xFF) << 8) | ((rgba >> 24) & 0xFF);
            }
        }
        catch
        {
            packed = 0;
        }

        ColorCache[row] = packed;
        return packed;
    }

    // The number inside a colour macro. A number below 0xD0 is one byte (the number plus one); larger ones start with a marker byte (0xF0 and up) and then the bytes that are not
    // zero, highest first. The marker is not valid text, so the string has it as U+FFFD: it is known by its place (the first one) and the bytes after it are the number.
    private static bool TryReadMacroNumber(string raw, int start, int length, out uint value)
    {
        value = 0;
        if (length <= 0)
            return false;

        if (raw[start] != '\uFFFD')
        {
            if (length != 1 || raw[start] < 1 || raw[start] >= 0xD0)
                return false;

            value = (uint)(raw[start] - 1);
            return true;
        }

        for (var i = 1; i < length; i++)
        {
            var c = raw[start + i];
            if (c > 0x7F)
                return false;

            value = (value << 8) | c;
        }

        return length > 1;
    }

    // Cleans a text like Clean does and, when the game colours parts of it, tells the colour of each character.
    // dropSymbols: the symbols of the game's font (private-use characters, like the icon of your own company in front of its name in a Frontline) are left out, since
    // our font cannot draw them and they would show as "?".
    private static string ParseColors(string raw, out ColorMap? map, bool dropSymbols = false)
    {
        map = null;
        if (raw.IndexOf('\u0002') < 0)
            return DropSymbols(Clean(raw), dropSymbols);

        var text = new StringBuilder(raw.Length);
        var foreground = new List<uint>(raw.Length);
        var glow = new List<uint>(raw.Length);
        uint currentFg = 0, currentGlow = 0;
        var colored = false;
        var i = 0;

        while (i < raw.Length)
        {
            var c = raw[i];
            if (c == '\u0002')
            {
                if (i + 2 >= raw.Length)
                    break;

                var type = raw[i + 1];
                var lengthByte = raw[i + 2];
                if (lengthByte < 1 || lengthByte > 0xCF)
                {
                    // A length this reading does not know: the macro is skipped up to its end mark.
                    var end = raw.IndexOf('\u0003', i + 1);
                    i = end < 0 ? raw.Length : end + 1;
                    continue;
                }

                var length = lengthByte - 1;
                var dataStart = i + 3;
                if (dataStart + length > raw.Length)
                    break;

                if ((type == 0x48 || type == 0x49) && TryReadMacroNumber(raw, dataStart, length, out var number))
                {
                    var color = ColorOf(number);
                    if (type == 0x48)
                        currentFg = color;
                    else
                        currentGlow = color;

                    colored |= color != 0;
                }

                i = dataStart + length;
                if (i < raw.Length && raw[i] == '\u0003')
                    i++;

                continue;
            }

            if ((c == '\n' || c >= 0x20) && !(dropSymbols && c >= 0xE000 && c <= 0xF8FF))
            {
                text.Append(c);
                foreground.Add(currentFg);
                glow.Add(currentGlow);
            }

            i++;
        }

        if (!colored)
            return DropSymbols(Clean(raw), dropSymbols);

        // Trimmed like Clean does, keeping the colours of what stays.
        var first = 0;
        var last = text.Length - 1;
        while (first <= last && char.IsWhiteSpace(text[first]))
            first++;

        while (last >= first && char.IsWhiteSpace(text[last]))
            last--;

        var count = last - first + 1;
        if (count <= 0)
            return string.Empty;

        map = new ColorMap(foreground.GetRange(first, count).ToArray(), glow.GetRange(first, count).ToArray());
        return text.ToString(first, count);
    }

    private static string DropSymbols(string text, bool drop)
    {
        if (!drop)
            return text;

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c < 0xE000 || c > 0xF8FF)
                builder.Append(c);
        }

        return builder.ToString().Trim();
    }

    // The private-use characters at the start (the symbols of the game's font) and the text after them.
    private static string SplitSymbols(string text, out string symbols)
    {
        var count = 0;
        while (count < text.Length && text[count] >= 0xE000 && text[count] <= 0xF8FF)
            count++;

        symbols = text[..count];
        return text[count..].TrimStart();
    }

    private static bool AllGlyphs(string text)
    {
        foreach (var c in text)
        {
            if (!HasGlyph(c))
                return false;
        }

        return true;
    }

    // How tall the capitals are compared with the size the game gives a text, by the game's own font: the normal one (0, Axis) has capitals at about 0.70 of the size,
    // but the others draw bigger letters at the same size (the button "Level Sync" and "Bonus" use font 1 and looked tiny with the same factor). Tune here if one still looks off.
    private static float CapRatio(int fontType) => fontType switch
    {
        0 => 0.70f,
        1 or 2 => 0.88f,
        3 => 0.95f,
        _ => 0.80f
    };

    /// <summary>Runs every frame from Plugin.Draw: our own list when the tables allow it, otherwise the texts of the game's window in our font.</summary>
    // What the settings show about why the game's window is the one on screen.
    private string ownFailure = string.Empty;
    private bool ownUnsupported;

    // --- A record of what the list does frame by frame (the "Debug" page): only the frames in which something differs from the one before are written, and the slow ones.
    private static readonly List<string> FrameLines = new();
    private static string lastFrameKey = string.Empty;
    private static long frameLogStart;

    public static bool FrameRecording { get; private set; }

    public static int FrameLineCount => FrameLines.Count;

    public static void StartFrameRecord()
    {
        FrameLines.Clear();
        lastFrameKey = string.Empty;
        frameLogStart = Environment.TickCount64;
        FrameRecording = true;
    }

    public static string StopFrameRecord()
    {
        FrameRecording = false;
        try
        {
            var folder = System.IO.Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            System.IO.Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, $"duty-frames_{DateTime.Now:HHmmss}.txt");
            System.IO.File.WriteAllLines(path, FrameLines);
            return $"Saved: {path}";
        }
        catch (Exception exception)
        {
            return $"Could not save: {exception.Message}";
        }
    }

    private void LogFrame()
    {
        if (FrameLines.Count > 6000)
            return;

        var data = Active && !ownFailed ? ReadStable() : null;
        var rect = Element.DisplayRect is { } r ? $"{r.Item1.X:F0},{r.Item1.Y:F0} {r.Item2.X:F0}x{r.Item2.Y:F0}" : "none";
        var key = $"own={(data != null)} failed={ownFailed} timer='{data?.Duty?.Timer}' quests={data?.Quests.Count} objectives={data?.Duty?.Objectives.Count} gameWindowVisible={Visible("_ToDoList")} box={rect}";
        var delta = ImGui.GetIO().DeltaTime * 1000f;
        var stamp = Environment.TickCount64 - frameLogStart;

        if (key != lastFrameKey)
        {
            lastFrameKey = key;
            FrameLines.Add($"{stamp,7} ms  {key}   (frame {delta:F1} ms)");
        }
        else if (delta > 30f)
        {
            FrameLines.Add($"{stamp,7} ms  SLOW FRAME {delta:F1} ms");
        }
    }

    public void Draw()
    {
        DrawList();
        if (FrameRecording)
            LogFrame();
    }

    private void DrawList()
    {
        // The game's window comes back only when the module is off.
        hider.ShowAgain(_ => Active);
        if (!Active)
            LockCursor(false);

        // What the list has that NahjaUI does not draw yet (a FATE, the queue...) is not read: the last list that could be read stays on screen, and the menu says so.
        var read = Active ? ReadStable() : null;
        ownUnsupported = Active && read == null;
        var own = read ?? (Active ? lastGood : null);

        if (own != null)
        {
            try
            {
                DrawOwn(own, false);
                ownFailed = false;
                return;
            }
            catch (Exception exception)
            {
                if (!ownFailed)
                    Plugin.Log.Warning(exception, "Duty list: NahjaUI's own list failed.");

                ownFailed = true;
                ownFailure = exception.GetType().Name + ": " + exception.Message;
            }
        }

        if (Active && plugin.Layout.UnlockMode)
        {
            DrawOwn(SampleData, true);
            return;
        }

        Element.DisplayRect = null;
    }

    private void DrawGameTexts()
    {
        if (items.Count == 0 || !Active)
            return;

        // Texts older than a moment belong to a window that is not drawn any more.
        if (Stopwatch.GetElapsedTime(collectedAt).TotalMilliseconds > 150)
            return;

        var settings = plugin.Configuration.DutyList;
        var drawList = ImGui.GetBackgroundDrawList();
        var overlayScale = UiScale.Overlay;
        var sizeFactor = Math.Clamp(settings.SizePx, MinSizePx, MaxSizePx) / (float)DutyListSettings.DefaultSizePx;

        foreach (var item in items)
        {
            // Cut around the game's windows that are over the Duty List (the inventory, a menu...): the game draws them above it, and so must we.
            var current = item;
            plugin.GameCover.Draw(current.Pos, current.Size, current.FontPx * 2f, () => DrawItem(current, drawList, overlayScale, sizeFactor));
        }
    }

    private void DrawItem(TextItem item, ImDrawListPtr drawList, float overlayScale, float sizeFactor)
    {
        {
            // The game's size is the height of the whole line; the letters (capitals and digits) are a little over two thirds of it.
            var capPx = item.FontPx * CapRatio(item.FontType) * sizeFactor;
            using var face = plugin.Fonts.PushCap(TextFont, capPx / overlayScale);

            // The symbols of the game's font (if any) go in front of the first line at the size of the game's text.
            var symbolWidth = 0f;
            if (item.Symbols.Length > 0 && symbolFont is { Available: true })
            {
                using (symbolFont.Push())
                    symbolWidth = ImGui.CalcTextSizeA(ImGui.GetFont(), item.FontPx, float.MaxValue, 0f, item.Symbols, out _).X + item.FontPx * 0.25f;
            }

            var lines = Wrap(face, item.Text, item.Size.X - symbolWidth);
            var step = face.Height * 1.6f;
            var block = face.Height + (lines.Count - 1) * step;
            var pad = item.FontPx * 0.16f;

            var top = item.Vertical == 0 ? item.Pos.Y + pad
                : item.Vertical == 1 ? item.Pos.Y + (item.Size.Y - block) / 2f
                : item.Pos.Y + item.Size.Y - block - pad;

            var color = ImGui.GetColorU32(item.Color);
            var edge = ImGui.GetColorU32(item.Edge);

            for (var line = 0; line < lines.Count; line++)
            {
                var lead = line == 0 ? symbolWidth : 0f;
                var width = face.Width(lines[line]) + lead;
                var x = item.Horizontal == 0 ? item.Pos.X
                    : item.Horizontal == 1 ? item.Pos.X + (item.Size.X - width) / 2f
                    : item.Pos.X + item.Size.X - width;

                if (lead > 0f && symbolFont is { Available: true })
                    DrawSymbols(drawList, item, x, top + face.Height / 2f, color, edge);

                face.Draw(drawList, new Vector2(x + lead, top + line * step), lines[line], color, edge);
            }
        }
    }

    // The symbols at the start of a text, with the game's font, centred on the letters of the line and with the same outline.
    private void DrawSymbols(ImDrawListPtr drawList, TextItem item, float x, float centerY, uint color, uint edge)
    {
        if (symbolFont is null)
            return;

        using (symbolFont.Push())
        {
            var font = ImGui.GetFont();
            var pos = new Vector2(MathF.Round(x), MathF.Round(centerY - item.FontPx / 2f));

            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    if (dx != 0 || dy != 0)
                        drawList.AddText(font, item.FontPx, pos + new Vector2(dx, dy), edge, item.Symbols);
                }
            }

            drawList.AddText(font, item.FontPx, pos, color, item.Symbols);
        }
    }

    // Breaks the text at spaces so that no line is wider than the box (a word wider than the box stays whole).
    private static List<string> Wrap(TextFace face, string text, float maxWidth)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            if (maxWidth <= 0f || face.Width(paragraph) <= maxWidth)
            {
                lines.Add(paragraph);
                continue;
            }

            var current = string.Empty;
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (current.Length > 0 && face.Width(candidate) > maxWidth)
                {
                    lines.Add(current);
                    current = word;
                }
                else
                {
                    current = candidate;
                }
            }

            lines.Add(current);
        }

        return lines;
    }

    // ---------------------------------------------------------------- our own list, from the tables of the game

    // What the game's window itself is drawn from (checked against what the window shows in the dumps of 2026-12-24): the strings and the numbers of the "ToDoList" arrays.
    private const int FirstQuestString = 9;       // all the quest titles, then all their details, compacted
    private const int MaxQuestStrings = 60;       // strings 9..68
    private const int LeveString = 160;
    private const int DutyTitleString = 159;
    private const int DutyTimerString = 162;
    private const int DutyItemStrings = 163;      // 163 and 164: label and tooltip of the duty item
    private const int DutyObjectiveStrings = 165; // 165..174
    private const int MaxLines = 10;
    private const string AverageWaitText = "Average Wait Time";   // The second half of the queue message in English; in another language the message stays on one line.
    private const int WorldVisitState = 513;      // the value of number 4 seen while travelling to another world (the title is string 210; the lines are strings 0 to 4 and the messages strings 5 to 8)
    private const int WorldVisitTitleString = 210;
    private const int FateTitleString = 185;      // 185 title, 186 description, 187 level, 188 clock, 189 button of Level Sync, 190..199 objectives
    private const int FateObjectiveStrings = 190;

    // The colour of each character of a text, for the parts the game colours (the name of a weapon in the text of a quest, for example): 0 = the colour of the text.
    // Packed the way ImGui wants it (alpha, blue, green, red).
    private sealed record ColorMap(uint[] Fg, uint[] Glow);

    private sealed record QuestBlock(string Title, string Symbols, List<string> Lines, List<ColorMap?>? LineColors = null, uint Icon = 0);

    private sealed record ObjectiveLine(string Text, bool Done, ColorMap? Colors = null, float Progress = -1f);

    private sealed record DutyBlock(string Title, string Timer, List<ObjectiveLine> Objectives, string Description = "", string Note = "", bool Queue = false, string Level = "");

    // A FATE: the title, its level and clock, the text of the button of Level Sync (empty when it has none), what it asks for (a bar of progress from 0 to 1 when the game gives one; -1 when not) and its description.
    private sealed record FateObjective(string Text, float Progress);

    private sealed record FateBlock(string Title, string Level, string Timer, string Sync, List<FateObjective> Objectives, string Description);

    // Queue: the Duty Finder queue or the world visit; Duty: a duty or a leve. The game shows both at once (a leve with the queue open), so they are read apart.
    private sealed record ListData(List<QuestBlock> Quests, DutyBlock? Duty, FateBlock? Fate = null, DutyBlock? Queue = null);

    private static readonly ListData SampleData = new(
        new List<QuestBlock> { new("Name of a quest", string.Empty, new List<string> { "What the quest asks you to do. 0/3" }) },
        new DutyBlock("Name of a duty", "30:00", new List<ObjectiveLine> { new("Clear the first room: 1/1", true), new("Defeat the boss: 0/1", false) }));

    private static unsafe string Str(StringArrayData* strings, int index) =>
        index < 0 || index >= strings->Size ? string.Empty : strings->StringArray[index].ToString();

    // Reads the tables. Returns null when the list has something that NahjaUI does not draw (then the game's window stays): a FATE (its Level Sync button needs the
    // game), the bonus mark, the duty queue, leves, buttons of a quest, the duty item, a type of objective other than text, number, fraction and fraction bar.
    // The tables of the game can fail to read for a moment (the game is rewriting them): the last good reading is used for up to a third of a second, so the game's window
    // is not shown in between.
    private ListData? lastGood;
    private long lastGoodAt;

    // The clock of the duty comes empty for a frame or two each second, right before the new value (seen by recording the frames): the last one is kept for that moment.
    private string lastTimer = string.Empty;
    private long lastTimerAt;
    private string lastFateTimer = string.Empty;
    private long lastFateTimerAt;

    private ListData? ReadStable()
    {
        var data = ReadTables();
        var now = Stopwatch.GetTimestamp();
        if (data?.Duty != null)
        {
            if (data.Duty.Timer.Length > 0)
            {
                lastTimer = data.Duty.Timer;
                lastTimerAt = now;
            }
            else if (lastTimer.Length > 0 && (now - lastTimerAt) * 1000 / Stopwatch.Frequency < 400)
            {
                data = data with { Duty = data.Duty with { Timer = lastTimer } };
            }
        }
        else
        {
            lastTimer = string.Empty;
        }

        if (data?.Fate != null)
        {
            if (data.Fate.Timer.Length > 0)
            {
                lastFateTimer = data.Fate.Timer;
                lastFateTimerAt = now;
            }
            else if (lastFateTimer.Length > 0 && (now - lastFateTimerAt) * 1000 / Stopwatch.Frequency < 400)
            {
                data = data with { Fate = data.Fate with { Timer = lastFateTimer } };
            }
        }
        else
        {
            lastFateTimer = string.Empty;
        }

        if (data != null)
        {
            lastGood = data;
            lastGoodAt = now;
            return data;
        }

        if (lastGood != null && (now - lastGoodAt) * 1000 / Stopwatch.Frequency < 300)
            return lastGood;

        return null;
    }

    private static unsafe ListData? ReadTables()
    {
        try
        {
            var stage = AtkStage.Instance();
            if (stage == null)
                return null;

            var strings = stage->GetStringArrayData(StringArrayType.ToDoList);
            var numbers = stage->GetNumberArrayData(NumberArrayType.ToDoList);
            if (strings == null || numbers == null || strings->Size < 212 || numbers->Size < 176)
                return null;

            var n = numbers->IntArray;

            // 0 = the list is hidden by the game (a cutscene...): nothing to draw, nothing to show.
            if (n[0] != 0)
                return new ListData(new List<QuestBlock>(), null);

            // What the list has that NahjaUI does not know is not a reason to hide the list: it is drawn anyway and the menu says what it was (to find out what is missing).
            var unsupported = string.Empty;
            var state = n[4];
            if (state != 0 && state != 1 && state != 2 && state != WorldVisitState)
                unsupported += "state " + state + "; ";

            // (The icons of the duty section, 131 to 135, and the mark of a bonus FATE are not drawn, but the texts around them are.)

            var quests = new List<QuestBlock>();
            if (n[7] != 0)
            {
                var count = n[8];
                if (count < 0 || count > MaxLines)
                    return null;

                var total = count;
                for (var i = 0; i < count; i++)
                {
                    if (n[39 + i] != 0)
                        unsupported += "quest button " + n[39 + i] + "; ";

                    var lines = n[19 + i];
                    if (lines < 0 || lines > 24)
                        return null;

                    total += lines;
                }

                if (total > MaxQuestStrings)
                    return null;

                var next = FirstQuestString + count;
                for (var i = 0; i < count; i++)
                {
                    var title = SplitSymbols(Clean(Str(strings, FirstQuestString + i)), out var symbols);
                    var lines = new List<string>();
                    var lineColors = new List<ColorMap?>();
                    for (var j = 0; j < n[19 + i]; j++)
                    {
                        lines.Add(ParseColors(Str(strings, next++), out var lineMap));
                        lineColors.Add(lineMap);
                    }

                    if (!AllGlyphs(title) || lines.Exists(l => !AllGlyphs(l)))
                        unsupported += "a letter the font lacks (quest); ";

                    // The icon of the quest at the end of its row (numbers 9 and on: the game changes it when the quest can be handed in, among other things).
                    quests.Add(new QuestBlock(title, symbols, lines, lineColors, n[9 + i] > 0 ? (uint)n[9 + i] : 0u));
                }
            }

            DutyBlock? duty = null;
            DutyBlock? queue = null;
            if (state == WorldVisitState || state == 1)
            {
                var visitTitle = Clean(Str(strings, WorldVisitTitleString));
                var visitLines = new List<ObjectiveLine>();
                var visitGlyphs = AllGlyphs(visitTitle);
                // Number 5 is how many lines of destination there are (strings 0 to 4) and number 6 how many messages come after them (strings 5 to 8: an empty one that only
                // leaves a gap, "Position in Queue: 3" and "Time Elapsed: 0:03 Average Wait Time: Less than 5m"; two dumps while waiting to travel). The messages that
                // are not counted keep old text, so only the counted ones are read.
                var destinationLines = n[5] > 0 ? Math.Min(n[5], 5) : 5;
                var messageLines = Math.Clamp(n[6], 0, 4);
                for (var i = 0; i < destinationLines + messageLines; i++)
                {
                    var index = i < destinationLines ? i : 5 + (i - destinationLines);
                    var raw = Str(strings, index);

                    // The line of roles of a queue has the icons of the game's font (macro 0x12) between its numbers; they are not drawn yet, so the line is left out and the menu says so.
                    if (raw.Contains("\u0002\u0012"))
                    {
                        unsupported += "the role icons of the duty queue; ";
                        continue;
                    }

                    var line = ParseColors(raw, out var lineMap);
                    if (line.Length == 0)
                        continue;

                    // "Time Elapsed: 0:03" and "Average Wait Time: Less than 5m" come in one string; they go on two lines (the game's own text joins them with a space or a slash).
                    var waitCut = lineMap == null ? line.IndexOf(AverageWaitText, StringComparison.Ordinal) : -1;
                    if (waitCut > 0)
                    {
                        var elapsed = line[..waitCut].TrimEnd(' ', '/', '\n');
                        var average = line[waitCut..];
                        visitGlyphs &= AllGlyphs(elapsed) && AllGlyphs(average);
                        if (elapsed.Length > 0)
                            visitLines.Add(new ObjectiveLine(elapsed, false));

                        visitLines.Add(new ObjectiveLine(average, false));
                        continue;
                    }

                    visitGlyphs &= AllGlyphs(line);
                    visitLines.Add(new ObjectiveLine(line, false, lineMap));
                }

                if (!visitGlyphs)
                    unsupported += "a letter the font lacks (world visit); ";

                // Queue also for the world visit: its title makes the game's own list show its window of position and wait (WorldTravelFinderStatus; recorded), as the title of the duty queue shows the Duty Finder's.
                queue = new DutyBlock(visitTitle, string.Empty, visitLines, Queue: true);
            }

            // The duty section is on in a duty (state 2) and also in a leve (state 0 or 1, with the section on: its description is string 160 and a note goes after the objectives);
            // with the queue open both are shown, the queue first.
            if (state == 2 || n[129] != 0)
            {
                var count = n[136];
                if (count < 0 || count > MaxLines)
                    return null;

                var objectives = new List<ObjectiveLine>();
                for (var i = 0; i < count; i++)
                {
                    var type = n[137 + i];
                    if (type != 0 && type != 1 && type != 2 && type != 4)
                        unsupported += "objective type " + type + "; ";

                    var text = ParseColors(Str(strings, DutyObjectiveStrings + i), out var objectiveMap, true);
                    if (!AllGlyphs(text))
                        unsupported += "a letter the font lacks (objective); ";

                    // The bars of a leve: type 4 with its percentage in number 147 and on (3/3 = 100, 1/2 = 50 in the dump of the Bloodhounds of Coerthas). In a duty they are not drawn, as before.
                    var leveBar = state != 2 && type == 4 && n[147 + i] >= 0 && n[147 + i] <= 100 ? n[147 + i] / 100f : -1f;
                    objectives.Add(new ObjectiveLine(text, ((uint)n[167] & (1u << i)) != 0, objectiveMap, leveBar));
                }

                var title = Clean(Str(strings, DutyTitleString));
                var timer = n[2] != 0 ? Clean(Str(strings, DutyTimerString)) : string.Empty;
                if (!AllGlyphs(title) || !AllGlyphs(timer))
                    unsupported += "a letter the font lacks (duty); ";

                var description = ParseColors(Str(strings, LeveString), out _);
                var note = ParseColors(Str(strings, DutyItemStrings), out _);
                if (!AllGlyphs(description) || !AllGlyphs(note))
                    unsupported += "a letter the font lacks (description); ";

                // The level of a leve ("Lv. 44", string 161) goes on its own line under the title.
                var level = state != 2 ? Clean(Str(strings, DutyTimerString - 1)) : string.Empty;
                if (!AllGlyphs(level))
                    unsupported += "a letter the font lacks (level); ";

                duty = new DutyBlock(title, timer, objectives, description, note, false, level);
            }

            // A FATE: its texts are only worth reading while the game says it is shown (number 171); the arrays keep the ones of the last FATE otherwise.
            FateBlock? fate = null;
            if (n[171] != 0)
            {
                var fateObjectives = new List<FateObjective>();
                var fateCount = Math.Clamp(n[175], 0, MaxLines);
                for (var i = 0; i < fateCount; i++)
                {
                    var text = Clean(Str(strings, FateObjectiveStrings + i));
                    if (!AllGlyphs(text))
                        unsupported += "a letter the font lacks (FATE objective); ";

                    // Type 9 is the bar of progress (seen with a FATE of one objective; its value is taken as a percentage, which is not confirmed with a started FATE).
                    var progress = n[176 + i] == 9 ? Math.Clamp(n[186 + i], 0, 100) / 100f : -1f;
                    if (text.Length > 0 || progress >= 0f)
                        fateObjectives.Add(new FateObjective(text, progress));
                }

                var fateTitle = Clean(Str(strings, FateTitleString));
                var fateDescription = ParseColors(Str(strings, FateTitleString + 1), out _);
                var fateLevel = Clean(Str(strings, FateTitleString + 2));
                var fateTimer = Clean(Str(strings, FateTitleString + 3));
                var fateSync = Clean(Str(strings, FateTitleString + 4));
                if (!AllGlyphs(fateTitle) || !AllGlyphs(fateDescription) || !AllGlyphs(fateLevel) || !AllGlyphs(fateTimer) || !AllGlyphs(fateSync))
                    unsupported += "a letter the font lacks (FATE); ";

                fate = new FateBlock(fateTitle, fateLevel, fateTimer, fateSync, fateObjectives, fateDescription);
            }

            lastUnsupported = unsupported;
            return new ListData(quests, duty, fate, queue);
        }
        catch
        {
            return null;
        }
    }

    private static string lastUnsupported = string.Empty;

    // The id of each tracked quest by its name (the name comes from the Quest sheet: the tracked quest itself arrives with no text), to know which quest a title is.
    private readonly Dictionary<string, ushort> questIds = new();

    // The same for the levequests the game tracks (the tracked entry of a leve has the id of the leve and no name; its name comes from the Leve sheet).
    private readonly Dictionary<string, ushort> leveIds = new();
    private ulong questIdsSignature;

    private unsafe void RefreshQuestIds()
    {
        var ui = UIState.Instance();
        if (ui == null)
            return;

        var tracked = ui->QuestTodoList.Todo.TrackedQuests;
        var count = (int)Math.Min((long)tracked.Count, 40L);

        ulong signature = 1469598103934665603UL;
        for (var i = 0; i < count; i++)
            signature = (signature ^ (tracked.First + i)->QuestId) * 1099511628211UL;

        if (signature == questIdsSignature)
            return;

        questIdsSignature = signature;
        questIds.Clear();
        leveIds.Clear();

        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>();
            var leveSheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Leve>();
            for (var i = 0; i < count; i++)
            {
                var id = (tracked.First + i)->QuestId;
                if ((tracked.First + i)->LeveAssignmentType != 0)
                {
                    if (leveSheet.TryGetRow(id, out var leve))
                        leveIds[leve.Name.ToString().Trim()] = id;

                    continue;
                }

                if (sheet.TryGetRow(65536u + id, out var row))
                    questIds[SplitSymbols(row.Name.ToString(), out _).Trim()] = id;
            }
        }
        catch
        {
            // Without names no title can be matched: the list is drawn, only the clicks are off.
            questIds.Clear();
            leveIds.Clear();
        }
    }

    // What a click does. It is what the game's own list does (found by recording its clicks): the title opens the Journal with the quest (called with the id of
    // the list's window as its fourth value) and the description opens the map with the place of the objective (type "quest log", with the zone, the map and the quest's name).
    private static unsafe void OpenJournal(ushort questId)
    {
        var agent = AgentQuestJournal.Instance();
        if (agent == null)
            return;

        var list = Plugin.GameGui.GetAddonByName("_ToDoList");
        var listId = list.IsNull ? (ushort)0 : ((AtkUnitBase*)list.Address)->Id;
        agent->OpenForQuest(questId, 1, listId);
    }

    // The same for a levequest (recorded in the game's own list: the Journal is opened with the id of the leve and the type 2; the block of the leve that has the timer
    // calls it with 0 as its fourth value and the row of the leve among the quests with the id of the list's window).
    private static unsafe void OpenLeveJournal(ushort leveId, bool timerBlock)
    {
        var agent = AgentQuestJournal.Instance();
        if (agent == null)
            return;

        var list = Plugin.GameGui.GetAddonByName("_ToDoList");
        var listId = timerBlock || list.IsNull ? (ushort)0 : ((AtkUnitBase*)list.Address)->Id;
        agent->OpenForQuest(leveId, 2, listId);
    }

    // The map of a levequest: type "quest log" with the zone and the map of the place the leve starts at (the Leve sheet says it with its start level) and the name of the leve,
    // as in the game's own call. A second click closes the map.
    private static unsafe void OpenLeveOnMap(ushort leveId)
    {
        var map = AgentMap.Instance();
        if (map == null)
            return;

        var key = (ushort)(leveId | 0x8000);
        if (Visible("AreaMap") && mapQuest == key)
        {
            map->AgentInterface.Hide();
            mapQuest = 0;
            return;
        }

        string name;
        uint territory;
        uint mapId;
        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Leve>();
            if (!sheet.TryGetRow(leveId, out var row) || row.LevelStart.RowId == 0 || row.LevelStart.ValueNullable is not { } level)
                return;

            name = row.Name.ToString();
            mapId = level.Map.RowId;
            territory = level.Territory.RowId;
            if (mapId == 0)
                return;
        }
        catch (Exception exception)
        {
            Plugin.Log.Warning(exception, "Duty list: the place of the levequest could not be read.");
            return;
        }

        var list = Plugin.GameGui.GetAddonByName("_ToDoList");
        var title = Utf8String.FromString(name);
        var info = stackalloc OpenMapInfo[1];
        info->Type = MapType.QuestLog;
        info->AddonId = list.IsNull ? 0u : ((AtkUnitBase*)list.Address)->Id;
        info->TerritoryId = territory;
        info->MapId = mapId;
        info->TitleString = *title;
        map->OpenMap(info);
        title->Dtor();
        mapQuest = key;
    }

    // The button of Level Sync of a FATE. What the game's own button does when it is clicked was recorded (Debug, "Record the clicks on this window"): the window "_ToDoList"
    // receives a click event (type 25, ButtonClick) with the parameter 7, whose target is the button (the component with the id 12 of the window) and whose listener is the
    // window itself; the click changes the FATE the player is synced to (the game does not call any function we know of for it). The same event is made here and sent to the
    // window, the way the game sends it. Nothing is done when the button is not found.
    private const uint LevelSyncButtonNodeId = 12;
    private const int LevelSyncEventParam = 7;

    private static unsafe void PressLevelSync()
    {
        var list = Plugin.GameGui.GetAddonByName("_ToDoList");
        if (list.IsNull)
            return;

        var addon = (AtkUnitBase*)list.Address;
        AtkResNode* button = null;
        var count = Math.Min((int)addon->UldManager.NodeListCount, 200);
        for (var i = 0; i < count; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node != null && node->NodeId == LevelSyncButtonNodeId && (int)node->Type >= 1000 && node->IsVisible())
            {
                button = node;
                break;
            }
        }

        if (button == null)
            return;

        // The event as the game made it in the recording (the first bytes are the node, the target, the listener and the parameter; at 0x28 go the type of the event and its flags).
        var eventMemory = stackalloc byte[0x80];
        for (var i = 0; i < 0x80; i++)
            eventMemory[i] = 0;

        var atkEvent = (AtkEvent*)eventMemory;
        atkEvent->Target = (AtkEventTarget*)button;
        atkEvent->Listener = (AtkEventListener*)addon;
        atkEvent->Param = LevelSyncEventParam;
        eventMemory[0x28] = (byte)AtkEventType.ButtonClick;
        eventMemory[0x2A] = 0x84;
        eventMemory[0x2B] = 0x01;

        var dataMemory = stackalloc byte[0x40];
        for (var i = 0; i < 0x40; i++)
            dataMemory[i] = 0;

        ((AtkEventListener*)addon)->ReceiveEvent(AtkEventType.ButtonClick, LevelSyncEventParam, atkEvent, (AtkEventData*)dataMemory);
    }

    // The title of the duty queue ("Duty Finder"). Recorded in the game's own list: a click on its title makes the window "_ToDoList" receive a click (type 4, parameter 6, the target
    // being a collision node of the list) that shows and hides the window "ContentsFinderStatus"; the game calls no function we know of. The same event is made here and sent to the
    // list, as with Level Sync. Nothing is done when the node is not found.
    private static unsafe void PressDutyFinderTitle()
    {
        var list = Plugin.GameGui.GetAddonByName("_ToDoList");
        if (list.IsNull)
            return;

        var addon = (AtkUnitBase*)list.Address;
        var count = Math.Min((int)addon->UldManager.NodeListCount, 200);
        for (var i = 0; i < count; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (int)node->Type < 1000)
                continue;

            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;

            var inner = Math.Min((int)component->UldManager.NodeListCount, 50);
            for (var j = 0; j < inner; j++)
            {
                var child = component->UldManager.NodeList[j];
                if (child == null || child->NodeId != DutyFinderCollisionNodeId || !child->IsVisible())
                    continue;

                // Only the collision whose event has the parameter of the Duty Finder title.
                var found = false;
                for (var e = child->AtkEventManager.Event; e != null; e = e->NextEvent)
                    found |= e->Param == DutyFinderEventParam;

                if (!found)
                    continue;

                var eventMemory = stackalloc byte[0x80];
                for (var k = 0; k < 0x80; k++)
                    eventMemory[k] = 0;

                var atkEvent = (AtkEvent*)eventMemory;
                atkEvent->Target = (AtkEventTarget*)child;
                atkEvent->Listener = (AtkEventListener*)addon;
                atkEvent->Param = DutyFinderEventParam;
                eventMemory[0x28] = (byte)AtkEventType.MouseUp;
                eventMemory[0x2A] = 0x84;
                eventMemory[0x2B] = 0x01;

                var dataMemory = stackalloc byte[0x40];
                for (var k = 0; k < 0x40; k++)
                    dataMemory[k] = 0;

                ((AtkEventListener*)addon)->ReceiveEvent(AtkEventType.MouseUp, DutyFinderEventParam, atkEvent, (AtkEventData*)dataMemory);
                return;
            }
        }
    }

    // The line of a levequest ("Rechallenge levequest." and the like). Recorded in the game's own list (the green area of the leve on the map only appears this way): a click on the
    // line makes the window "_ToDoList" receive a click (type 4, parameter 3) on the collision node (id 9) of the line, and the game opens (or closes) its map itself.
    // The same event is made here, for the line whose text is the one NahjaUI shows (the nth of them when several are alike, in the order of the screen). Returns false when it is not found.
    private const uint ObjectiveCollisionNodeId = 9;
    private const uint ObjectiveTextNodeId = 6;
    private const int ObjectiveEventParam = 3;

    private static unsafe bool PressLeveObjective(string text, int occurrence)
    {
        var wanted = text.Trim();
        var list = Plugin.GameGui.GetAddonByName("_ToDoList");
        if (wanted.Length == 0 || list.IsNull)
            return false;

        var addon = (AtkUnitBase*)list.Address;
        var found = new List<(float Y, nint Collision)>();
        var count = Math.Min((int)addon->UldManager.NodeListCount, 200);
        for (var i = 0; i < count; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (int)node->Type < 1000 || !node->IsVisible())
                continue;

            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;

            AtkResNode* collision = null;
            AtkTextNode* label = null;
            var inner = Math.Min((int)component->UldManager.NodeListCount, 50);
            for (var j = 0; j < inner; j++)
            {
                var child = component->UldManager.NodeList[j];
                if (child == null)
                    continue;

                if (child->NodeId == ObjectiveCollisionNodeId && child->IsVisible())
                    collision = child;
                else if (child->NodeId == ObjectiveTextNodeId && child->Type == NodeType.Text)
                    label = (AtkTextNode*)child;
            }

            if (collision == null || label == null)
                continue;

            var hasEvent = false;
            for (var e = collision->AtkEventManager.Event; e != null; e = e->NextEvent)
                hasEvent |= e->Param == ObjectiveEventParam;

            if (hasEvent && ParseColors(label->NodeText.ToString(), out _).Contains(wanted, StringComparison.Ordinal))
                found.Add((node->Y, (nint)collision));
        }

        if (found.Count == 0)
            return false;

        found.Sort((a, b) => a.Y.CompareTo(b.Y));
        var target = (AtkResNode*)found[Math.Min(occurrence, found.Count - 1)].Collision;

        var eventMemory = stackalloc byte[0x80];
        for (var k = 0; k < 0x80; k++)
            eventMemory[k] = 0;

        var atkEvent = (AtkEvent*)eventMemory;
        atkEvent->Target = (AtkEventTarget*)target;
        atkEvent->Listener = (AtkEventListener*)addon;
        atkEvent->Param = ObjectiveEventParam;
        eventMemory[0x28] = (byte)AtkEventType.MouseUp;
        eventMemory[0x2A] = 0x84;
        eventMemory[0x2B] = 0x01;

        var dataMemory = stackalloc byte[0x40];
        for (var k = 0; k < 0x40; k++)
            dataMemory[k] = 0;

        ((AtkEventListener*)addon)->ReceiveEvent(AtkEventType.MouseUp, ObjectiveEventParam, atkEvent, (AtkEventData*)dataMemory);
        return true;
    }

    private const uint DutyFinderCollisionNodeId = 15;
    private const int DutyFinderEventParam = 6;

    // The click on the name of the duty opens and closes the game's duty information window (found by recording the game's own list: the window "ContentsFinderMenu" is shown and hidden).
    private static unsafe void ToggleDutyInformation()
    {
        var module = FFXIVClientStructs.FFXIV.Client.UI.UIModule.Instance();
        if (module == null)
            return;

        var agent = module->GetAgentModule()->GetAgentByInternalId(AgentId.ContentsFinderMenu);
        if (agent == null)
            return;

        if (Visible("ContentsFinderMenu"))
            agent->Hide();
        else
            agent->Show();
    }

    // The quest whose place is on the map because of a click here: a second click on it closes the map (the game's own list does the same).
    private static ushort mapQuest;

    private static unsafe bool Visible(string name)
    {
        var pointer = Plugin.GameGui.GetAddonByName(name);
        return !pointer.IsNull && ((AtkUnitBase*)pointer.Address)->IsVisible;
    }

    private static unsafe void OpenQuestOnMap(ushort questId)
    {
        var map = AgentMap.Instance();
        if (map == null)
            return;

        if (Visible("AreaMap") && mapQuest == questId)
        {
            map->AgentInterface.Hide();
            mapQuest = 0;
            return;
        }

        if (!TryGetObjectivePlace(questId, out var name, out var territory, out var mapId))
            return;

        var list = Plugin.GameGui.GetAddonByName("_ToDoList");
        var title = Utf8String.FromString(name);
        var info = stackalloc OpenMapInfo[1];
        info->Type = MapType.QuestLog;
        info->AddonId = list.IsNull ? 0u : ((AtkUnitBase*)list.Address)->Id;
        info->TerritoryId = territory;
        info->MapId = mapId;
        info->TitleString = *title;
        map->OpenMap(info);
        title->Dtor();
        mapQuest = questId;
    }

    // The zone and the map of the objective the quest is at: the data of the Quest sheet (each entry of its to-do list has the sequence it is completed at, 255 for "until the end",
    // and the places of the objective). The first entry that is not completed yet is the current one. The name goes with the symbol the game puts in front of it, as in the game's own call.
    private static unsafe bool TryGetObjectivePlace(ushort questId, out string name, out uint territory, out uint mapId)
    {
        name = string.Empty;
        territory = 0;
        mapId = 0;

        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>();
            if (!sheet.TryGetRow(65536u + questId, out var row))
                return false;

            name = row.Name.ToString();
            var sequence = FFXIVClientStructs.FFXIV.Client.Game.QuestManager.GetQuestSequence(questId);

            for (var i = 0; i < row.TodoParams.Count; i++)
            {
                var entry = row.TodoParams[i];
                if (entry.ToDoCompleteSeq < sequence)
                    continue;

                for (var j = 0; j < entry.ToDoLocation.Count; j++)
                {
                    var level = entry.ToDoLocation[j].ValueNullable;
                    if (level is null || entry.ToDoLocation[j].RowId == 0)
                        continue;

                    mapId = level.Value.Map.RowId;
                    territory = level.Value.Territory.RowId;
                    return mapId != 0;
                }
            }
        }
        catch (Exception exception)
        {
            Plugin.Log.Warning(exception, "Duty list: the place of the objective could not be read.");
        }

        return false;
    }

    private readonly record struct Row(string Text, string Symbols, float Y, float Indent, float Cap, OverlayFont Font, Vector4 Color, bool Right, ushort QuestId, int Click, uint[]? Fg = null, uint[]? Glow = null, bool TitleEdge = false, float Bar = -1f, float IndentRight = float.NaN, uint Icon = 0);

    // NahjaUI's own colours, the ones the rest of the interface uses (they follow the global colours): titles in the gold of the levels, everything else in the normal text colour.
    private static Vector4 TitleColor => GlobalColors.Current.LevelText;
    private static Vector4 White => GlobalColors.Current.Text;
    private static Vector4 Soft => White;
    private static Vector4 Dim => Theme.WithAlpha(White, 0.5f);
    private static readonly Vector4 EdgeColor = new(0f, 0f, 0f, 0.75f);
    // The accent of NahjaUI (violet) when the mouse is over something that can be clicked.
    private static Vector4 Hover => Theme.Accent;

    // While the mouse is over a text with a click the mouse is taken from the game and the cursor must stay the game's one (Dalamud would show the arrow of Windows).
    private bool cursorLocked;

    private void LockCursor(bool locked)
    {
        if (cursorLocked == locked)
            return;

        var io = ImGui.GetIO();
        io.ConfigFlags = locked ? io.ConfigFlags | ImGuiConfigFlags.NoMouseCursorChange : io.ConfigFlags & ~ImGuiConfigFlags.NoMouseCursorChange;
        cursorLocked = locked;
    }

    private void DrawOwn(ListData data, bool sample)
    {
        LockCursor(false);
        var settings = plugin.Configuration.DutyList;
        var scale = UiScale.Overlay;
        var cap = Math.Clamp(settings.SizePx, MinSizePx, MaxSizePx);
        var detailCap = Math.Clamp(settings.DetailSizePx, MinSizePx, MaxSizePx);

        RefreshQuestIds();

        var width = MathF.Round(Math.Max(120, Element.Layout.Width) * scale);
        // The lines under a title start (or end, when justified to the right) where the title does.
        const float indent = 0f;
        var rows = new List<Row>();
        var y = 0f;

        // Puts a text in rows (broken at spaces to the width) and moves y down.
        void Add(string text, string symbols, float rowCap, OverlayFont font, Vector4 color, float rowIndent, bool right, ushort questId, int click, float widthLeft, ColorMap? colors = null, bool titleEdge = false)
        {
            using var face = plugin.Fonts.PushCap(font, rowCap);
            var lines = Wrap(face, text, widthLeft - rowIndent);
            var step = MathF.Round(face.Height * 1.35f);
            var searchFrom = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                // The colours of the characters that went into this line (the lines are pieces of the text, in order).
                uint[]? lineFg = null;
                uint[]? lineGlow = null;
                if (colors != null && lines[i].Length > 0)
                {
                    var at = text.IndexOf(lines[i], searchFrom, StringComparison.Ordinal);
                    if (at >= 0 && at + lines[i].Length <= colors.Fg.Length)
                    {
                        lineFg = colors.Fg[at..(at + lines[i].Length)];
                        lineGlow = colors.Glow[at..(at + lines[i].Length)];
                        searchFrom = at + lines[i].Length;
                    }
                }

                rows.Add(new Row(lines[i], i == 0 ? symbols : string.Empty, y, rowIndent, rowCap, font, color, right, questId, click, lineFg, lineGlow, titleEdge));
                y += step;
            }
        }

        var titleGapPx = MathF.Round(Math.Clamp(settings.TitleGapPx, -10, 30) * scale);

        float Gap(float rowCap) => MathF.Round(rowCap * scale * 0.7f);

        if (data.Fate is { } fate)
        {
            // The clock goes right after the title of the FATE (before it when the text is justified to the right), on the same line and with the size of the title, like the duty.
            var fateClockGap = Gap(cap);
            var fateTimerWidth = 0f;
            if (fate.Timer.Length > 0)
            {
                using var clockFace = plugin.Fonts.PushCap(OverlayFont.NahjaDisplayBold, cap);
                fateTimerWidth = TabularWidth(clockFace, fate.Timer);
            }

            var fateLine = y;
            var fateTitleWidth = 0f;
            if (fate.Title.Length > 0)
            {
                var before = rows.Count;
                Add(fate.Title, string.Empty, cap, OverlayFont.NahjaDisplay, TitleColor, 0f, false, 0, 0, width - (fate.Timer.Length > 0 ? fateTimerWidth + fateClockGap : 0f), null, true);
                if (rows.Count > before)
                {
                    using var titleFace = plugin.Fonts.PushCap(OverlayFont.NahjaDisplay, cap);
                    fateTitleWidth = titleFace.Width(rows[before].Text);
                }
            }

            if (fate.Timer.Length > 0)
            {
                var after = y;
                y = fateLine;
                Add(fate.Timer, string.Empty, cap, OverlayFont.NahjaDisplayBold, White, fateTitleWidth > 0f ? fateTitleWidth + fateClockGap : 0f, false, 0, 0, width + fateTimerWidth + fateClockGap);
                y = Math.Max(after, y);
            }

            // The FATE is two blocks: the title with its clock and the level, and then the button of Level Sync, the bars and the description.
            // Inside a block the parts are separated by "Title to description"; between the two blocks (and after the second) goes "Quest spacing", like between quests.
            var fatePartGap = titleGapPx;
            var fateQuestGap = MathF.Round(Math.Clamp(settings.QuestGapPx, 0, 40) * scale);
            var secondBlock = fate.Sync.Length > 0 || fate.Description.Length > 0;
            foreach (var objective in fate.Objectives)
                secondBlock |= objective.Text.Length > 0 || objective.Progress >= 0f;

            // The level is on its own line, with the size of the description.
            if (fate.Level.Length > 0)
            {
                y += fatePartGap;
                Add(fate.Level, string.Empty, detailCap, OverlayFont.NahjaDisplay, Soft, 0f, false, 0, 0, width);
            }

            if (secondBlock)
                y += fateQuestGap;

            // The button of Level Sync: a click here makes the game's own button receive the click it would get (see PressLevelSync).
            if (fate.Sync.Length > 0)
            {
                Add(fate.Sync, string.Empty, cap, OverlayFont.NahjaDisplay, TitleColor, 0f, false, 0, 4, width);
                y += fatePartGap;
            }

            foreach (var objective in fate.Objectives)
            {
                if (objective.Text.Length > 0)
                    Add(objective.Text, string.Empty, detailCap, OverlayFont.NahjaDisplay, Soft, indent, false, 0, 0, width);

                if (objective.Progress >= 0f)
                {
                    var barHeight = MathF.Max(1f, MathF.Round(Math.Clamp(settings.FateBarHeightPx, 1, 20) * scale));
                    rows.Add(new Row(string.Empty, string.Empty, y, 0f, barHeight, OverlayFont.NahjaDisplay, White, false, 0, 0, null, null, false, objective.Progress));
                    y += barHeight + fatePartGap;
                }
            }

            if (fate.Description.Length > 0)
                Add(fate.Description, string.Empty, detailCap, OverlayFont.NahjaDisplay, Soft, indent, false, 0, 0, width);

            y += MathF.Round(Math.Clamp(settings.QuestGapPx, 0, 40) * scale);
        }

        foreach (var duty in new[] { data.Queue, data.Duty })
        {
            if (duty is null)
                continue;

            if (duty.Title.Length > 0 || duty.Timer.Length > 0)
            {
                // The clock goes right after the name of the duty (before it when the text is justified to the right), on the same line.
                var timerWidth = 0f;
                var clockGap = MathF.Round(cap * scale * 0.7f);
                if (duty.Timer.Length > 0)
                {
                    using var clockFace = plugin.Fonts.PushCap(OverlayFont.NahjaDisplayBold, cap);
                    timerWidth = TabularWidth(clockFace, duty.Timer);
                }

                var line = y;
                var titleWidth = 0f;
                if (duty.Title.Length > 0)
                {
                    var before = rows.Count;
                    // The title of a levequest with its timer opens the Journal at the leve; any other duty opens the duty information.
                    leveIds.TryGetValue(duty.Title.Trim(), out var dutyLeve);
                    Add(duty.Title, string.Empty, cap, OverlayFont.NahjaDisplay, TitleColor, 0f, false, dutyLeve, duty.Queue ? 8 : dutyLeve != 0 ? 5 : 3, width - (duty.Timer.Length > 0 ? timerWidth + clockGap : 0f), null, true);
                    if (rows.Count > before)
                    {
                        using var titleFace = plugin.Fonts.PushCap(OverlayFont.NahjaDisplay, cap);
                        titleWidth = titleFace.Width(rows[before].Text);
                    }
                }

                if (duty.Timer.Length > 0)
                {
                    var after = y;
                    y = line;
                    Add(duty.Timer, string.Empty, cap, OverlayFont.NahjaDisplayBold, White, titleWidth > 0f ? titleWidth + clockGap : 0f, false, 0, 0, width + timerWidth + clockGap);
                    y = Math.Max(after, y);
                }
            }

            y += titleGapPx;

            if (duty.Level.Length > 0)
                Add(duty.Level, string.Empty, detailCap, OverlayFont.NahjaDisplay, Soft, indent, false, 0, 0, width);

            if (duty.Description.Length > 0)
                Add(duty.Description, string.Empty, detailCap, OverlayFont.NahjaDisplay, Soft, indent, false, 0, 0, width);

            foreach (var objective in duty.Objectives)
            {
                Add(objective.Text, string.Empty, detailCap, OverlayFont.NahjaDisplay, objective.Done ? Dim : Soft, indent, false, 0, 0, width, objective.Colors);
                if (objective.Progress >= 0f)
                {
                    var barHeight = MathF.Max(1f, MathF.Round(Math.Clamp(settings.FateBarHeightPx, 1, 20) * scale));
                    rows.Add(new Row(string.Empty, string.Empty, y, 0f, barHeight, OverlayFont.NahjaDisplay, White, false, 0, 0, null, null, false, objective.Progress));
                    y += barHeight + titleGapPx;
                }
            }

            if (duty.Note.Length > 0)
                Add(duty.Note, string.Empty, detailCap, OverlayFont.NahjaDisplay, Soft, indent, false, 0, 0, width);

            // The duty (or the world visit) is one block, like a FATE: "Title to description" inside it and "Quest spacing" after it.
            y += MathF.Round(Math.Clamp(settings.QuestGapPx, 0, 40) * scale);
        }

        foreach (var quest in data.Quests)
        {
            questIds.TryGetValue(quest.Title.Trim(), out var questId);
            leveIds.TryGetValue(quest.Title.Trim(), out var leveId);
            if (questId != 0)
                leveId = 0;

            // A levequest among the quests: its title opens the Journal at the leve (click 6) and its description the map (click 7), like those of a quest.
            var titleClick = questId != 0 ? 1 : leveId != 0 ? 6 : 0;
            var detailClick = questId != 0 ? 2 : leveId != 0 ? 7 : 0;
            if (questId == 0)
                questId = leveId;

            var questRow = rows.Count;
            Add(quest.Title, quest.Symbols, cap, OverlayFont.NahjaDisplay, TitleColor, 0f, false, questId, titleClick, width - (quest.Symbols.Length > 0 ? MathF.Round(cap * scale * 1.5f) : 0f), null, true);
            if (rows.Count > questRow && quest.Icon != 0)
                rows[questRow] = rows[questRow] with { Icon = quest.Icon };

            y += titleGapPx;

            for (var lineIndex = 0; lineIndex < quest.Lines.Count; lineIndex++)
                Add(quest.Lines[lineIndex], string.Empty, detailCap, OverlayFont.NahjaDisplay, Soft, indent, false, questId, detailClick, width, quest.LineColors != null && lineIndex < quest.LineColors.Count ? quest.LineColors[lineIndex] : null);

            y += MathF.Round(Math.Clamp(settings.QuestGapPx, 0, 40) * scale);
        }

        if (rows.Count == 0)
        {
            Element.DisplayRect = null;
            return;
        }

        var boxSize = new Vector2(width, MathF.Max(y, 1f));
        // The line the position refers to is where a box without height would be: the list starts there (grows down), ends there (grows up) or is centred on it, whatever the anchors say.
        var reference = LayoutManager.GetBoxPos(Element.Layout, new Vector2(width, 0f));
        var boxTop = settings.Grow == DutyListGrow.Up ? reference.Y - boxSize.Y : settings.Grow == DutyListGrow.Center ? reference.Y - MathF.Round(boxSize.Y / 2f) : reference.Y;
        var boxPos = new Vector2(reference.X, boxTop);
        Element.DisplayRect = (boxPos, boxSize);

        if (!plugin.Layout.IsShown(Element, plugin.Layout.UnlockMode))
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var mouse = ImGui.GetIO().MousePos;
        var covered = plugin.GameCover.Contains(mouse);
        var clickable = !sample && !plugin.Layout.UnlockMode && !covered && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);

        // Automatic: decided by NahjaUI, to the side of the screen the box is on (the game's own flag is not used). The symbol of a title goes on the side the text is justified to, like the text.
        var screen = ImGui.GetMainViewport();
        var toRight = settings.Justify == DutyListJustify.Right
                      || (settings.Justify == DutyListJustify.Automatic && boxPos.X + width / 2f > screen.Pos.X + screen.Size.X / 2f);

        // The row the mouse is over (only over its text and its symbol, not the empty space of the box), if it has a click.
        var hoveredQuest = (ushort)0;
        var hoveredClick = 0;
        var hoveredText = string.Empty;
        var hoveredSame = 0;
        if (clickable)
        {
            var rowIndex = -1;
            foreach (var row in rows)
            {
                rowIndex++;
                if (row.Click == 0)
                    continue;

                using var face = plugin.Fonts.PushCap(row.Font, row.Cap);
                var top = boxPos.Y + row.Y;
                if (mouse.Y < top || mouse.Y >= top + face.Height * 1.35f)
                    continue;

                var rowTextWidth = face.Width(row.Text);
                var rowSymbol = row.Symbols.Length > 0 && symbolFont is { Available: true } ? face.Height * 1.2f + face.Height * 0.2f : 0f;
                var rowIndentHover = toRight && !float.IsNaN(row.IndentRight) ? row.IndentRight : row.Indent;
                var left = toRight ? boxPos.X + width - rowIndentHover - rowTextWidth - rowSymbol : boxPos.X + rowIndentHover;
                var right = toRight ? boxPos.X + width - rowIndentHover : boxPos.X + rowIndentHover + rowTextWidth + rowSymbol;
                if (mouse.X >= left && mouse.X <= right)
                {
                    hoveredQuest = row.QuestId;
                    hoveredClick = row.Click;
                    hoveredText = row.Text;
                    for (var before = 0; before < rowIndex; before++)
                        hoveredSame += rows[before].Click == row.Click && rows[before].Text == row.Text ? 1 : 0;

                    break;
                }
            }
        }

        LockCursor(hoveredClick != 0);
        if (hoveredClick != 0)
        {
            ImGui.SetNextFrameWantCaptureMouse(true);
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                try
                {
                    if (hoveredClick == 1)
                        OpenJournal(hoveredQuest);
                    else if (hoveredClick == 3)
                        ToggleDutyInformation();
                    else if (hoveredClick == 4)
                        PressLevelSync();
                    else if (hoveredClick == 8)
                        PressDutyFinderTitle();
                    else if (hoveredClick == 5)
                        OpenLeveJournal(hoveredQuest, true);
                    else if (hoveredClick == 6)
                        OpenLeveJournal(hoveredQuest, false);
                    else if (hoveredClick == 7)
                    {
                        // The game does it all itself (the map of the leve with its green area, and a second click closes it) when its own line gets the click; only when that line is not found the map is opened from here.
                        if (!PressLeveObjective(hoveredText, hoveredSame))
                            OpenLeveOnMap(hoveredQuest);
                    }
                    else
                        OpenQuestOnMap(hoveredQuest);
                }
                catch (Exception exception)
                {
                    Plugin.Log.Warning(exception, "Duty list: the click could not be sent to the game.");
                }
            }
        }

        var edgeU32 = ImGui.GetColorU32(EdgeColor);

        plugin.GameCover.Draw(boxPos, boxSize, 8f * scale, () =>
        {
            foreach (var row in rows)
            {
                if (row.Bar >= 0f)
                {
                    // A bar of progress: the colours of the bars of the rest of the interface, filled from the left.
                    var barMin = new Vector2(boxPos.X, boxPos.Y + row.Y);
                    var barMax = new Vector2(boxPos.X + width, barMin.Y + row.Cap);
                    var rounding = MathF.Min(GlobalColors.Current.Rounding * scale, row.Cap / 2f);
                    drawList.AddRectFilled(barMin, barMax, ImGui.GetColorU32(Theme.BarBackground), rounding);
                    if (row.Bar > 0f)
                        drawList.AddRectFilled(barMin, new Vector2(barMin.X + MathF.Round(width * row.Bar), barMax.Y), ImGui.GetColorU32(Theme.Accent), rounding);

                    drawList.AddRect(barMin, barMax, ImGui.GetColorU32(Theme.BarBorder), rounding);
                    continue;
                }

                var lit = hoveredClick != 0 && row.QuestId == hoveredQuest && row.Click == hoveredClick;
                var color = ImGui.GetColorU32(lit ? Hover : row.Color);
                var edge = edgeU32;

                using var face = plugin.Fonts.PushCap(row.Font, row.Cap);
                var top = boxPos.Y + row.Y;
                var hasSymbol = row.Symbols.Length > 0 && symbolFont is { Available: true };
                var symbolWidth = hasSymbol ? face.Height * 1.2f : 0f;

                // The clock of the duty (the only text in the bold font) has every digit of the same width, so it does not move from side to side as the seconds go by.
                var clock = row.Font == OverlayFont.NahjaDisplayBold;
                var textWidth = clock ? TabularWidth(face, row.Text) : face.Width(row.Text);

                // The symbol of a title goes on the inner side of the text, as in the game: before the text when it is justified to the right and after it when it is justified to the left. So every title (with or without symbol) ends or starts in the same place as the lines under it, and the icons of the quests are all in the same vertical.
                var rowIndent = toRight && !float.IsNaN(row.IndentRight) ? row.IndentRight : row.Indent;
                var x = toRight ? boxPos.X + width - rowIndent - textWidth : boxPos.X + rowIndent;

                if (hasSymbol)
                {
                    var symbolX = toRight ? x - symbolWidth : x + textWidth + face.Height * 0.2f;
                    DrawSymbolRun(drawList, row.Symbols, symbolX, top + face.Height / 2f, face.Height * 1.4f, color, edge);
                }

                // The icon of the quest, outside the edge the text is justified to (after the symbol when there is one), centred on the line.
                if (row.Icon != 0)
                {
                    var iconSize = face.Height * 2f;
                    var iconGap = face.Height * 0.2f;
                    var iconCenterX = toRight ? x + textWidth + iconGap + iconSize / 2f : x - iconGap - iconSize / 2f;
                    var iconCenter = new Vector2(iconCenterX, top + face.Height / 2f);
                    var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(row.Icon)).GetWrapOrEmpty();
                    drawList.AddImage(texture.Handle, iconCenter - new Vector2(iconSize / 2f), iconCenter + new Vector2(iconSize / 2f), Vector2.Zero, Vector2.One, 0xFFFFFFFFu);
                }

                if (clock)
                {
                    var cell = DigitCell(face);
                    var penX = x;
                    foreach (var c in row.Text)
                    {
                        var glyph = c.ToString();
                        var glyphWidth = face.Width(glyph);
                        if (char.IsDigit(c))
                        {
                            face.Draw(drawList, new Vector2(penX + (cell - glyphWidth) / 2f, top), glyph, color, edge);
                            penX += cell;
                        }
                        else
                        {
                            face.Draw(drawList, new Vector2(penX, top), glyph, color, edge);
                            penX += glyphWidth;
                        }
                    }
                }
                else if (row.Fg != null && row.Glow != null && row.Fg.Length == row.Text.Length)
                {
                    // Parts the game colours (the name of a weapon, for example) are drawn in their colour, with the colour of their edge.
                    var runStart = 0;
                    while (runStart < row.Text.Length)
                    {
                        var fg = row.Fg[runStart];
                        var gl = row.Glow[runStart];
                        var runEnd = runStart + 1;
                        while (runEnd < row.Text.Length && row.Fg[runEnd] == fg && row.Glow[runEnd] == gl)
                            runEnd++;

                        var offset = runStart == 0 ? 0f : face.Width(row.Text[..runStart]);
                        face.Draw(drawList, new Vector2(x + offset, top), row.Text[runStart..runEnd], fg != 0 ? fg : color, gl != 0 ? gl : edge);
                        runStart = runEnd;
                    }
                }
                else
                {
                    face.Draw(drawList, new Vector2(x, top), row.Text, color, edge);
                }
            }
        });
    }

    // The width of the widest digit of the font: every digit of the clock takes this much.
    private static float DigitCell(in TextFace face)
    {
        var cell = 0f;
        foreach (var digit in "0123456789")
            cell = MathF.Max(cell, face.Width(digit.ToString()));

        return cell;
    }

    private static float TabularWidth(in TextFace face, string text)
    {
        var cell = DigitCell(face);
        var total = 0f;
        foreach (var c in text)
            total += char.IsDigit(c) ? cell : face.Width(c.ToString());

        return total;
    }

    // Symbols of the game's font in front of a title, centred on the line.
    private void DrawSymbolRun(ImDrawListPtr drawList, string symbols, float x, float centerY, float fontPx, uint color, uint edge)
    {
        if (symbolFont is null)
            return;

        using (symbolFont.Push())
        {
            var font = ImGui.GetFont();
            var pos = new Vector2(MathF.Round(x), MathF.Round(centerY - fontPx / 2f));
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    if (dx != 0 || dy != 0)
                        drawList.AddText(font, fontPx, pos + new Vector2(dx, dy), edge, symbols);
                }
            }

            drawList.AddText(font, fontPx, pos, color, symbols);
        }
    }

    // ---------------------------------------------------------------- settings page

    public void DrawSettings()
    {
        var settings = plugin.Configuration.DutyList;

        var enabled = settings.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            settings.Enabled = enabled;
            plugin.RequestSave();
        }

        Widgets.Tip("NahjaUI draws the Duty List (the quests you follow and the objectives and the clock of the duty) itself, with its own font, and you move it in unlock mode. When the list has something NahjaUI does not draw yet, the game's window is shown instead, with its text in the NahjaUI font.");

        SizeFields();
        Widgets.Tip("Title size: the height of the capital letters of the name of a quest or of the duty. Description size: the same for the lines under them. Title to description: the space between a title and the lines under it (it can be negative). Quest spacing: the space between one quest and the next. They are also in the panel of unlock mode, where the list is moved.");

        JustifyCombo("menu");
        GrowCombo("menu");
        Widgets.Tip("Down: the list starts at the place you put it and grows downwards when it gets longer. Up: that place is where it ends and it grows upwards. From the center: that place is the middle of the list and it grows both ways.");
        Widgets.Tip("Automatic: the text is justified to the side of the screen the list is on (to the left in the left half, to the right in the right half), as the game's own list does. Left and Right force it. It applies to the list NahjaUI draws, not to the game's window.");

        if (Active && ownFailed)
            ImGui.TextColored(new Vector4(1f, 0.45f, 0.4f, 1f), "NahjaUI's own list failed: " + ownFailure);
        else if (ownUnsupported)
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.4f, 1f), "Right now the list has something NahjaUI does not draw yet (the last list it could read stays on screen).");

        if (Active && lastUnsupported.Length > 0)
            ImGui.TextDisabled("Drawn anyway, but the list has something NahjaUI does not know: " + lastUnsupported);

        ImGui.TextDisabled("With Enabled on, the list is always NahjaUI's. To see the game's own list, turn Enabled off.");
    }
}
