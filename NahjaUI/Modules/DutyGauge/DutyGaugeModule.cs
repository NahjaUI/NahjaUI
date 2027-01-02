using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.HudBars;

namespace NahjaUI.Modules.DutyGauge;

/// <summary>What the user can change about the gauge that some duties show (the "Suffering" bar of Occult Crescent and the like).</summary>
[Serializable]
public class DutyGaugeSettings
{
    /// <summary>Off by default: it is a new element and nobody gets it without asking.</summary>
    public bool Enabled { get; set; }

    public int WidthPx { get; set; } = 240;
    public int HeightPx { get; set; } = 18;

    // The name and the number, with the same text settings and starting values as the name and the time of the progress bars (font, size, point of the bar, offsets, color).
    public FrameTextSettings Name { get; set; } = new()
    {
        Anchor = AnchorPoint.Left,
        OffsetX = 6,
        OffsetY = 0,
        TextSize = 10
    };

    public FrameTextSettings Value { get; set; } = new()
    {
        Anchor = AnchorPoint.Right,
        OffsetX = -6,
        OffsetY = 0,
        TextSize = 10
    };

    /// <summary>The bar has the color that the game gives it at that moment (it changes with the value). Off: the color below.</summary>
    public bool UseGameColor { get; set; } = true;

    public Vector4 BarColor { get; set; } = new(0f, 0.55f, 0.65f, 1f);
    public Vector4 BackgroundColor { get; set; } = new(0f, 0f, 0f, 0.6f);
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 0.9f);
}

/// <summary>
/// The gauge that a duty shows at the top right (the game's "_ContentGauge") drawn as a bar of NahjaUI. There is no structure of that window in Client Structs and no
/// service in Dalamud for it, so this is the one place where NahjaUI reads the window itself: the name and the number are the TEXTS of two of its nodes (9 and 10, seen in a dump
/// of the window), and the number is a percentage (the bar of the game is 70 + 170 x value / 100 pixels wide). If a patch moves those nodes the bar stops showing (it never shows
/// a wrong number: a text that is not a number is ignored). The window is made invisible, not removed, so the game keeps filling it.
/// </summary>
internal sealed class DutyGaugeModule : IDisposable
{
    private const string WindowName = "_ContentGauge";
    private static readonly string[] Native = { WindowName };

    private const uint NameNodeId = 9;
    private const uint ValueNodeId = 10;

    private readonly Plugin plugin;
    private nint hiddenRoot;
    private byte hiddenRootAlpha;

    // What was read in the last draw of the window, and when.
    private string name = string.Empty;
    private int value = -1;
    private long seenAt;

    // The color the game gives the bar for the value it has now (null when it could not be read), and whether the game is showing the gauge at all.
    private Vector4? gameColor;
    private bool relevant;

    private bool previewThisFrame;

    public DutyGaugeModule(Plugin plugin)
    {
        this.plugin = plugin;

        Element = plugin.Layout.Register("duty-gauge", "Duty gauge", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.TopRight,
            SelfAnchor = AnchorPoint.TopRight,
            OffsetX = -40,
            OffsetY = 220,
            Width = 240,
            Height = 18
        });

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Native, OnFinalize);
    }

    internal LayoutElement Element { get; }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, Native, OnFinalize);
        GiveBackRoot();
    }

    // ---------------------------------------------------------------- the window of the game

    private unsafe void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        var addon = args.GetAddonPointer<AtkUnitBase>();
        if (addon == null || addon->RootNode == null || !plugin.Configuration.DutyGauge.Enabled || !plugin.CanHideNative("duty gauge"))
            return;

        try
        {
            var nameNode = addon->GetTextNodeById(NameNodeId);
            var valueNode = addon->GetTextNodeById(ValueNodeId);

            // The game keeps the window open and hides its pieces when the gauge has nothing to say: it only counts while the window, its root and the two texts are shown.
            relevant = addon->RootNode->IsVisible() && addon->RootNode->Alpha_2 > 0
                && nameNode != null && nameNode->IsVisible() && valueNode != null && valueNode->IsVisible();

            if (nameNode != null)
                name = nameNode->NodeText.ToString();

            // Only a text made of digits is a number (anything else leaves the bar without a value, never with a wrong one).
            value = -1;
            if (valueNode != null && int.TryParse(valueNode->NodeText.ToString().Trim().TrimEnd('%'), out var parsed))
                value = Math.Clamp(parsed, 0, 100);

            gameColor = value >= 0 ? ColorOfGame(addon, value) : null;
            seenAt = Environment.TickCount64;
        }
        catch
        {
            value = -1;
            relevant = false;
        }

        // The window is not seen; the game keeps filling it.
        hiddenRoot = (nint)addon->RootNode;
        hiddenRootAlpha = (byte)addon->RootNode->Alpha_2;
        addon->RootNode->Alpha_2 = 0;
    }

    // The window is filled with three groups of colors and the two values where the group changes (5000 and 8000 of 10000: 50 % and 80 %): from the start of the
    // gauge the first group, from the first value the second, from the second the third. Of each group the first color is the one of the bar (the third one matched the
    // edge of the texts in two dumps, with 33 and with 77). The colors are stored as the game stores them: red, green, blue, alpha from the lowest byte.
    private static unsafe Vector4? ColorOfGame(AtkUnitBase* addon, int percent)
    {
        if (addon->AtkValues == null || addon->AtkValuesCount < 19)
            return null;

        var first = addon->AtkValues[9].Int;
        var second = addon->AtkValues[14].Int;
        var at = percent * 100 < first ? 6 : percent * 100 < second ? 11 : 16;

        var packed = addon->AtkValues[at].UInt;
        if (packed == 0 || packed == uint.MaxValue)
            return null;

        return new Vector4((packed & 255) / 255f, ((packed >> 8) & 255) / 255f, ((packed >> 16) & 255) / 255f, 1f);
    }

    private void OnPostDraw(AddonEvent type, AddonArgs args) => GiveBackRoot();

    private void OnFinalize(AddonEvent type, AddonArgs args)
    {
        hiddenRoot = 0;
        seenAt = 0;
    }

    private unsafe void GiveBackRoot()
    {
        if (hiddenRoot == 0)
            return;

        ((AtkResNode*)hiddenRoot)->Alpha_2 = hiddenRootAlpha;
        hiddenRoot = 0;
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Runs every frame from Plugin.Draw.</summary>
    public void Draw()
    {
        var settings = plugin.Configuration.DutyGauge;
        Element.IsHidden = !settings.Enabled;

        var preview = previewThisFrame || plugin.Layout.IsPreviewing(Element.Id) || plugin.Layout.UnlockMode;
        previewThisFrame = false;

        if (!settings.Enabled)
            return;

        // The box of the element follows the settings.
        var width = Math.Clamp(settings.WidthPx, 40, 1024);
        var height = Math.Clamp(settings.HeightPx, 6, 128);
        if (Element.Layout.Width != width)
            Element.Layout.Width = width;
        if (Element.Layout.Height != height)
            Element.Layout.Height = height;

        var live = Environment.TickCount64 - seenAt <= 150 && value >= 0 && relevant;
        if (!live && !preview)
            return;

        if (!plugin.Layout.IsShown(Element, preview))
            return;

        var shownName = live ? name : "Suffering";
        var shownValue = live ? value : 50;

        var scale = UiScale.Overlay;
        var (pos, size) = LayoutManager.GetRect(Element.Layout);
        var drawList = ImGui.GetBackgroundDrawList();

        if (!live && !plugin.Layout.UnlockMode)
            PreviewBadge.Draw(drawList, pos);

        // The window of the game is not cut by its own window.
        plugin.GameCover.IgnoreName = WindowName;
        try
        {
            var barColor = live && settings.UseGameColor && gameColor is { } fromGame ? fromGame : settings.BarColor;
            plugin.GameCover.Draw(pos, size, 80f * scale, () => DrawBar(settings, shownName, shownValue, barColor, pos, size, scale));
        }
        finally
        {
            plugin.GameCover.IgnoreName = null;
        }

        Element.DisplayRect = (pos, size);
    }

    private void DrawBar(DutyGaugeSettings settings, string barName, int barValue, Vector4 barColor, Vector2 pos, Vector2 size, float scale)
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var max = pos + size;
        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), size.Y / 2f);

        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(settings.BackgroundColor), rounding, ImDrawFlags.RoundCornersAll);

        var fillRight = MathF.Round(pos.X + size.X * barValue / 100f);
        if (fillRight > pos.X)
        {
            drawList.PushClipRect(pos, new Vector2(fillRight, max.Y), true);
            BarGradient.Fill(drawList, pos, max, ImGui.GetColorU32(barColor), rounding, ImDrawFlags.RoundCornersAll, pos.X, fillRight);
            drawList.PopClipRect();
        }

        BorderStyle.BarRect(drawList, pos, max, ImGui.GetColorU32(settings.BorderColor), rounding, ImDrawFlags.RoundCornersAll, MathF.Max(1f, MathF.Round(scale)));

        // The texts are drawn as in the progress bars: the name is cut with "..." before it reaches the number.
        var valueText = barValue.ToString();
        var valueArea = plugin.HudBarSystem.MeasureText(valueText, settings.Value, pos, size);
        plugin.HudBarSystem.DrawText(drawList, barName, settings.Name, pos, size, fitInBox: true, avoid: valueArea);
        plugin.HudBarSystem.DrawText(drawList, valueText, settings.Value, pos, size);
    }

    // ---------------------------------------------------------------- settings page

    public void DrawSettings()
    {
        var settings = plugin.Configuration.DutyGauge;
        previewThisFrame = true;

        Widgets.Card("##card_duty_gauge", 12, () =>
        {
            Widgets.SectionLabel("Duty gauge");

            var enabled = settings.Enabled;
            if (ImGui.Checkbox("Enabled##dutygauge", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }

            var width = settings.WidthPx;
            if (ImGui.SliderInt("Width (px)##dutygauge_width", ref width, 40, 600))
            {
                settings.WidthPx = width;
                plugin.RequestSave();
            }

            var height = settings.HeightPx;
            if (ImGui.SliderInt("Height (px)##dutygauge_height", ref height, 6, 60))
            {
                settings.HeightPx = height;
                plugin.RequestSave();
            }

            var useGame = settings.UseGameColor;
            if (ImGui.Checkbox("Use the color of the game##dutygauge_gamecolor", ref useGame))
            {
                settings.UseGameColor = useGame;
                plugin.RequestSave();
            }

            if (!settings.UseGameColor)
            {
                var bar = settings.BarColor;
                if (ImGui.ColorEdit4("Bar color##dutygauge_bar", ref bar, ImGuiColorEditFlags.NoInputs))
                {
                    settings.BarColor = bar;
                    plugin.RequestSave();
                }
            }

            var background = settings.BackgroundColor;
            if (ImGui.ColorEdit4("Background color##dutygauge_bg", ref background, ImGuiColorEditFlags.NoInputs))
            {
                settings.BackgroundColor = background;
                plugin.RequestSave();
            }

            var border = settings.BorderColor;
            if (ImGui.ColorEdit4("Border color##dutygauge_border", ref border, ImGuiColorEditFlags.NoInputs))
            {
                settings.BorderColor = border;
                plugin.RequestSave();
            }
        });

        // The name and the number, with the same controls as the texts of the progress bars.
        Widgets.Card("##card_duty_gauge_name", 12, () =>
        {
            ImGui.PushID("dg_name");
            Widgets.SectionLabel("Name");

            var showName = settings.Name.Enabled;
            if (ImGui.Checkbox("Enabled", ref showName))
            {
                settings.Name.Enabled = showName;
                plugin.RequestSave();
            }

            if (HudBarEditor.TextControls(settings.Name))
                plugin.RequestSave();

            ImGui.PopID();
        });

        Widgets.Card("##card_duty_gauge_value", 12, () =>
        {
            ImGui.PushID("dg_value");
            Widgets.SectionLabel("Number");

            var showValue = settings.Value.Enabled;
            if (ImGui.Checkbox("Enabled", ref showValue))
            {
                settings.Value.Enabled = showValue;
                plugin.RequestSave();
            }

            if (HudBarEditor.TextControls(settings.Value))
                plugin.RequestSave();

            ImGui.PopID();
        });
    }
}
