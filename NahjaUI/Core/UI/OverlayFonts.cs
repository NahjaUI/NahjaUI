using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;

namespace NahjaUI.Core.Ui;

/// <summary>The fonts the interface and the overlays can use.</summary>
public enum OverlayFont
{
    /// <summary>NahjaUI display font: Saira Condensed SemiBold. For names and progress bar texts.</summary>
    NahjaDisplay,

    /// <summary>NahjaUI number font: Saira Condensed Bold. For timers, stacks and numbers.</summary>
    NahjaDisplayBold,

    /// <summary>NahjaUI text font: Saira Regular. For menus, chat and labels.</summary>
    NahjaText
}

/// <summary>
/// The fonts of NahjaUI (Saira, stored inside the plugin), at a few fixed sizes. There are only these three: names and words use Display, small numbers use Numbers, menus use Text.
/// Every size is a real font built by Dalamud, never a stretched one, so text is always sharp.
/// A font family is prepared the first time something asks for it (they load in the background);
/// until it is ready, the default NahjaUI font is used instead.
/// </summary>
internal sealed class OverlayFonts : IDisposable
{
    /// <summary>The font the interface uses by default, and the fallback while another one is loading.</summary>
    public const OverlayFont Default = OverlayFont.NahjaDisplayBold;

        /// <summary>The sizes a user can choose for overlays: the HEIGHT OF THE LETTERS (capitals and digits) in pixels.</summary>
    public const int MinTextSize = 6;

    /// <summary>The biggest letter height a user can choose (see <see cref="MinTextSize"/>).</summary>
    public const int MaxTextSize = 48;

    /// <summary>Puts a letter height chosen by the user (or read from an old configuration) inside the allowed range.</summary>
    public static int ClampTextSize(int size) => Math.Clamp(size, MinTextSize, MaxTextSize);

    // The font sizes that are really built (the letter size asked for is turned into one of these, then drawn exactly).
    // Every whole size from 8 to 50 (a letter height of 6 to 48 px needs a font of about 8.5 to 69 px), then steps of two.
    private static readonly int[] BuiltOverlaySizes = Enumerable.Range(8, 43).Concat(new[] { 52, 54, 56, 58, 60, 62, 64, 66, 68, 70, 72 }).ToArray();

    /// <summary>The sizes the menu text can use. They are all prepared.</summary>
    public static IReadOnlyList<int> MenuTextSizes { get; } = new[] { 12, 13, 14, 15, 16, 17, 18, 20, 22, 24, 26, 28, 32 };

    // Every size that is built: the overlay sizes plus the extra menu sizes.
    private static readonly float[] Sizes = BuiltOverlaySizes.Concat(MenuTextSizes).Distinct().OrderBy(size => size).Select(size => (float)size).ToArray();

    // The letters the NahjaUI fonts contain: Latin with accents, common punctuation and the euro sign.
    // Pairs of first and last character, and a closing zero (the format ImGui expects).
    private static readonly ushort[] LatinRanges =
    {
        0x0020, 0x007E, 0x00A0, 0x00FF, 0x0100, 0x017F, 0x2010, 0x2027, 0x2039, 0x203A, 0x20AC, 0x20AC, 0
    };

    // The symbols and letters that the NahjaUI fonts do not have but the game's own font (Axis) does: Greek and Cyrillic, punctuation, arrows, shapes and symbols (the
    // hearts and stars that players write in the chat), the punctuation of Japanese, the kana and the full-width forms. The chat takes them from the game's font, so a character
    // is never shown as a question mark when the game can draw it. The font of the game only gives the ones it has.
    private static readonly ushort[] GameRanges =
    {
        0x0370, 0x04FF, 0x2030, 0x205E, 0x2190, 0x21FF, 0x2200, 0x22FF, 0x2460, 0x24FF, 0x25A0, 0x25FF, 0x2600, 0x26FF, 0x2700, 0x27BF,
        0x3000, 0x303F, 0x3040, 0x30FF, 0xFF01, 0xFF5E, 0
    };

    // Above this size (the big numbers of the overlays) there are no texts written by players, so the symbols of the game are not added and the atlas stays small.
    private const float GameGlyphsMaxSize = 32f;

    private readonly Dictionary<OverlayFont, IFontHandle[]> sets = new();

    /// <summary>The fonts in use, so the theme (which has no reference to the plugin) can reach them.</summary>
    public static OverlayFonts? Current { get; private set; }

    public OverlayFonts()
    {
        Current = this;

        // The NahjaUI families are prepared right away.
        GetSet(OverlayFont.NahjaDisplayBold);
        GetSet(OverlayFont.NahjaText);
    }

    /// <summary>
    /// Makes ImGui use the font of the given family closest to <paramref name="wantedPx"/> until the returned value
    /// is disposed. The size is in LOGICAL pixels (what the user chose): Dalamud builds these fonts already multiplied by
    /// the UI scale, so never multiply it by ImGuiHelpers.GlobalScale before calling this. Returns null (and changes nothing) when no font is ready yet; <c>using (null)</c> is fine in C#.
    /// </summary>
    public IDisposable? PushClosest(OverlayFont font, float wantedPx)
    {
        var handle = FindClosest(GetSet(font), wantedPx);

        // The family is still loading: use the default one meanwhile.
        if (handle is null && font != Default)
            handle = FindClosest(GetSet(Default), wantedPx);

        return handle?.Push();
    }


    private readonly Dictionary<OverlayFont, (float Height, float Top)> capRatios = new();

    /// <summary>
    /// Makes ImGui use the given family and returns a <see cref="TextFace"/> whose letters are exactly <paramref name="capPx"/>
    /// LOGICAL pixels tall, give or take a fraction of a pixel (the height of a capital letter or a digit, NOT the font's line box): the font is drawn at the size it was built at, so it stays sharp.
    /// Dispose it when done.
    /// </summary>
    public unsafe TextFace PushCap(OverlayFont font, float capPx)
    {
        if (!capRatios.TryGetValue(font, out var ratios))
        {
            // Not measured yet: use rough values meanwhile.
            ratios = (0.7f, 0.15f);

            // Measure only with the family's OWN font. While it is still loading, another font (or Dalamud's default one)
            // would be measured instead, and a wrong ratio kept for the whole session makes every text of this family the wrong size.
            var own = FindClosest(GetSet(font), 20f);
            if (own is not null)
            {
                using (own.Push())
                {
                    var current = ImGui.GetFont();
                    var glyph = current.FindGlyph((ushort)'H');
                    if (glyph == null)
                        glyph = current.FindGlyph((ushort)'0');

                    // The glyph coordinates are in units of the font as built, so they are divided by the font's own built size
                    // (not by the size ImGui currently draws at, which carries a global scale of its own).
                    var fontSize = current.FontSize;
                    if (glyph != null && fontSize > 0f && glyph->Y1 > glyph->Y0)
                    {
                        ratios = ((glyph->Y1 - glyph->Y0) / fontSize, glyph->Y0 / fontSize);
                        capRatios[font] = ratios;
                    }
                }
            }
        }

        var wantedLine = capPx / ratios.Height;

        // Same choice as PushClosest, but keeping the LOGICAL size of the font that was chosen.
        var handle = FindClosest(GetSet(font), wantedLine, out var builtPx);
        if (handle is null && font != Default)
            handle = FindClosest(GetSet(Default), wantedLine, out builtPx);

        var scope = handle?.Push();

        // Draw at the size the chosen font was built at (its logical size times the UI scale): any other size stretches the letters
        // and makes them blurry. The letters end up a little off the wanted height (the built sizes are close to each other, so it is
        // by a fraction of a pixel). Only while no font is ready yet the wanted size is used.
        var size = (handle is not null ? builtPx : wantedLine) * ImGuiHelpers.GlobalScale;
        return new TextFace(scope, ImGui.GetFont(), size, size * ratios.Top, size * ratios.Height);
    }

    private static IFontHandle? FindClosest(IFontHandle[] set, float wantedPx) => FindClosest(set, wantedPx, out _);

    // The font closest to the wanted size, and the logical size it was built at (0 when none is ready).
    private static IFontHandle? FindClosest(IFontHandle[] set, float wantedPx, out float builtPx)
    {
        IFontHandle? best = null;
        var bestDifference = float.MaxValue;
        builtPx = 0f;

        for (var i = 0; i < set.Length; i++)
        {
            if (!set[i].Available)
                continue;

            var difference = MathF.Abs(Sizes[i] - wantedPx);
            if (difference < bestDifference)
            {
                bestDifference = difference;
                best = set[i];
                builtPx = Sizes[i];
            }
        }

        return best;
    }

    private IFontHandle[] GetSet(OverlayFont font)
    {
        if (sets.TryGetValue(font, out var existing))
            return existing;

        var atlas = Plugin.PluginInterface.UiBuilder.FontAtlas;
        IFontHandle[] created;

        // The font file is stored inside the plugin (see EmbeddedFonts).
        var data = font switch
        {
            OverlayFont.NahjaDisplay => EmbeddedFonts.DisplaySemiBold(),
            OverlayFont.NahjaDisplayBold => EmbeddedFonts.DisplayBold(),
            _ => EmbeddedFonts.TextRegular()
        };

        created = Sizes
            .Select(size => atlas.NewDelegateFontHandle(toolkit => toolkit.OnPreBuild(preBuild =>
            {
                // The size is logical: Dalamud multiplies it by the UI scale while building.
                var config = new SafeFontConfig { SizePx = size, GlyphRanges = LatinRanges };
                var baseFont = preBuild.AddFontFromMemory(data, config, $"NahjaUI {font} {size}px");

                // The text font also carries the symbols of the game's font (the arrow of the links, the marks of the party finder...), which the chat shows.
                if (font == OverlayFont.NahjaText)
                {
                    preBuild.AddGameSymbol(new SafeFontConfig { SizePx = size, MergeFont = baseFont });

                    if (size <= GameGlyphsMaxSize)
                        preBuild.AddGameGlyphs(new GameFontStyle(GameFontFamily.Axis, size), GameRanges, baseFont);
                }
            })))
            .ToArray();

        sets[font] = created;
        return created;
    }

    public void Dispose()
    {
        if (Current == this)
            Current = null;

        foreach (var set in sets.Values)
        {
            foreach (var handle in set)
                handle.Dispose();
        }

        sets.Clear();
    }
}

/// <summary>
/// A font set to a size where the LETTERS (capitals and digits) are the wanted height. Positions given to <see cref="Draw"/>
/// are the top-left corner of the visible letters, not of the font's line box.
/// </summary>
internal readonly struct TextFace : IDisposable
{
    private readonly IDisposable? scope;
    private readonly ImFontPtr font;
    private readonly float size;
    private readonly float capTop;

    /// <summary>The height of the letters, in physical pixels.</summary>
    public float Height { get; }

    public TextFace(IDisposable? scope, ImFontPtr font, float size, float capTop, float height)
    {
        this.scope = scope;
        this.font = font;
        this.size = size;
        this.capTop = capTop;
        Height = height;
    }

    /// <summary>The width of the text, in physical pixels.</summary>
    public float Width(string text)
    {
        return ImGui.CalcTextSizeA(font, size, float.MaxValue, 0f, text, out _).X;
    }

    /// <summary>The visible size of the text: its width and the height of its letters.</summary>
    public Vector2 Measure(string text) => new(Width(text), Height);

    /// <summary>Draws the text with a black outline. <paramref name="boxTopLeft"/> is the top-left of the letters.</summary>
    public void Draw(ImDrawListPtr drawList, Vector2 boxTopLeft, string text, uint color)
    {
        Draw(drawList, boxTopLeft, text, color, ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 1f)));
    }

    /// <summary>Draws the text with an outline of the given colour.</summary>
    public void Draw(ImDrawListPtr drawList, Vector2 boxTopLeft, string text, uint color, uint outline)
    {
        var pos = new Vector2(MathF.Round(boxTopLeft.X), MathF.Round(boxTopLeft.Y - capTop));

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                if (x != 0 || y != 0)
                    drawList.AddText(font, size, pos + new Vector2(x, y), outline, text);
            }
        }

        drawList.AddText(font, size, pos, color, text);
    }

    public void Dispose() => scope?.Dispose();
}
