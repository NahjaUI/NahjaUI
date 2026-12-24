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
using Dalamud.Interface.ManagedFontAtlas;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Ui;

namespace NahjaUI.Modules.DutyList;

/// <summary>What the user can change in the text of the game's Duty List (the window with the objectives inside a duty).</summary>
[Serializable]
public class DutyListSettings
{
    /// <summary>Off by default: it changes how a window of the game looks and nobody gets it without asking.</summary>
    public bool Enabled { get; set; }

    /// <summary>The font of the texts.</summary>
    public OverlayFont Font { get; set; } = OverlayFont.NahjaText;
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
    private static readonly string[] Native = { NativeName };

    // The letters the NahjaUI fonts contain (see OverlayFonts): a text with anything else stays as the game draws it.
    private static bool HasGlyph(char c) =>
        c == '\n' || (c >= 0x20 && c <= 0x7E) || (c >= 0xA0 && c <= 0x17F) || (c >= 0x2010 && c <= 0x2027) || c == 0x2039 || c == 0x203A || c == 0x20AC;

    private static readonly Regex Macros = new("\u0002[\\s\\S]*?\u0003", RegexOptions.Compiled);

    // One text of the window as the game would draw it. Positions and sizes are in physical pixels.
    private readonly record struct TextItem(string Text, string Symbols, Vector2 Pos, Vector2 Size, float FontPx, int FontType, int Horizontal, int Vertical, Vector4 Color, Vector4 Edge);

    private readonly Plugin plugin;
    private readonly List<TextItem> items = new();
    private readonly List<(nint Node, byte Alpha)> hiddenNodes = new();
    private long collectedAt;

    // The game's own font, only to draw the little symbols that some texts begin with (the circle with a cross in front of a quest title, for example): they are
    // characters of the game's font that the NahjaUI fonts do not have.
    private readonly IFontHandle? symbolFont;

    public DutyListModule(Plugin plugin)
    {
        this.plugin = plugin;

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
        symbolFont?.Dispose();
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

        Collect(&addon->UldManager, addon->Scale, 0);
        collectedAt = Stopwatch.GetTimestamp();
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

    /// <summary>Draws the texts that were read right before the game drew its window. Runs every frame from Plugin.Draw.</summary>
    public void Draw()
    {
        if (items.Count == 0 || !Active)
            return;

        // Texts older than a moment belong to a window that is not drawn any more.
        if (Stopwatch.GetElapsedTime(collectedAt).TotalMilliseconds > 150)
            return;

        var settings = plugin.Configuration.DutyList;
        var drawList = ImGui.GetBackgroundDrawList();
        var overlayScale = UiScale.Overlay;

        foreach (var item in items)
        {
            // The game's size is the height of the whole line; the letters (capitals and digits) are a little over two thirds of it.
            var capPx = item.FontPx * CapRatio(item.FontType);
            using var face = plugin.Fonts.PushCap(settings.Font, capPx / overlayScale);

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

    // ---------------------------------------------------------------- settings page

    public void DrawSettings()
    {
        var settings = plugin.Configuration.DutyList;

        var enabled = settings.Enabled;
        if (ImGui.Checkbox("Use the NahjaUI font in the Duty List", ref enabled))
        {
            settings.Enabled = enabled;
            plugin.RequestSave();
        }

        Widgets.Tip("The game's Duty List (the objectives, the name and the clock of the duty) keeps its icons, bars, position and buttons, but its text is drawn with the NahjaUI font. Text in letters the font does not have (Japanese, for example) stays as the game draws it.");

        var fontLabel = settings.Font == OverlayFont.NahjaText ? "Saira" : settings.Font == OverlayFont.NahjaDisplay ? "Saira Condensed" : "Saira Condensed Bold";
        if (ImGui.BeginCombo("Font##dutylist_font", fontLabel, ImGuiComboFlags.None))
        {
            foreach (var (font, label) in new[] { (OverlayFont.NahjaText, "Saira"), (OverlayFont.NahjaDisplay, "Saira Condensed"), (OverlayFont.NahjaDisplayBold, "Saira Condensed Bold") })
            {
                if (ImGui.Selectable(label, font == settings.Font))
                {
                    settings.Font = font;
                    plugin.RequestSave();
                }
            }

            ImGui.EndCombo();
        }

        ImGui.TextDisabled("The size, the position and the spacing of the Duty List are the game's own: change them with its scale in the game's HUD Layout.");
    }
}
