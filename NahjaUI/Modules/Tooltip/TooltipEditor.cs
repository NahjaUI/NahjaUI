using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Ui;

namespace NahjaUI.Modules.Tooltip;

/// <summary>The "Tooltip" page of the main window.</summary>
internal sealed class TooltipEditor
{
    private readonly Plugin plugin;

    public TooltipEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var s = plugin.Configuration.Tooltip;

        // While this page is open, an example of the tooltip is shown at the top of the screen.
        plugin.StatusRows.ShowTooltipPreview();

        if (!ImGui.BeginTabBar("##tt_tabs"))
            return;

        if (ImGui.BeginTabItem("Look"))
        {
            using (Widgets.TabBody("##tt_body_look"))
                DrawLook(s);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Show on"))
        {
            using (Widgets.TabBody("##tt_body_where"))
                DrawWhere(s);

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // What it says (the name and the description are always shown) and how it looks.
    private void DrawLook(TooltipSettings s)
    {
        Check("Status ID", s.ShowId, v => s.ShowId = v);
        Check("Who applied it", s.ShowSource, v => s.ShowSource = v);

        TextSizeCombo(s);
        Slider("Maximum width (px)", s.MaxWidthPx, 160, 600, v => s.MaxWidthPx = v);
        Check("The name uses the accent color", s.NameUsesAccent, v => s.NameUsesAccent = v);
        if (!s.NameUsesAccent)
            Color("Name color", s.NameColor, false, v => s.NameColor = v, Widgets.Default(s).NameColor);

        Color("Description color", s.DescriptionColor, false, v => s.DescriptionColor = v, Widgets.Default(s).DescriptionColor);
        Color("Details color (ID, who applied it)", s.DetailColor, false, v => s.DetailColor = v, Widgets.Default(s).DetailColor);
        Color("Background color", s.BackgroundColor, true, v => s.BackgroundColor = v, Widgets.Default(s).BackgroundColor);
        Color("Border color", s.BorderColor, false, v => s.BorderColor = v, Widgets.Default(s).BorderColor);
    }

    // The rows whose icons show the tooltip, and the minimap.
    private void DrawWhere(TooltipSettings s)
    {
        Check("Player: enhancements", s.PlayerEnhancements, v => s.PlayerEnhancements = v);
        Check("Player: enfeeblements", s.PlayerEnfeeblements, v => s.PlayerEnfeeblements = v);
        Check("Target: enhancements", s.TargetEnhancements, v => s.TargetEnhancements = v);
        Check("Target: enfeeblements", s.TargetEnfeeblements, v => s.TargetEnfeeblements = v);
        Check("Focus: enhancements", s.FocusEnhancements, v => s.FocusEnhancements = v);
        Check("Focus: enfeeblements", s.FocusEnfeeblements, v => s.FocusEnfeeblements = v);
        Check("Party: enhancements", s.PartyEnhancements, v => s.PartyEnhancements = v);
        Check("Party: enfeeblements", s.PartyEnfeeblements, v => s.PartyEnfeeblements = v);
        Check("Nameplates: enhancements", s.NameplateEnhancements, v => s.NameplateEnhancements = v);
        Check("Nameplates: enfeeblements", s.NameplateEnfeeblements, v => s.NameplateEnfeeblements = v);
        Check("Minimap", s.Minimap, v => s.Minimap = v);
        Check("Damage meter menu", s.DamageMeterMenu, v => s.DamageMeterMenu = v);
    }

    // Font sizes are fixed steps (each one is a real font, so the text is always sharp), like the text of every other element.
    private void TextSizeCombo(TooltipSettings s)
    {
        if (!ImGui.BeginCombo("Text size (px)", $"{s.TextSize} px", ImGuiComboFlags.None))
            return;

        foreach (var size in OverlayFonts.AvailableSizes)
        {
            if (size < 10 || size > 24)
                continue;

            if (ImGui.Selectable($"{size} px", s.TextSize == size))
            {
                s.TextSize = size;
                plugin.RequestSave();
            }
        }

        ImGui.EndCombo();
    }

    private void Check(string label, bool current, Action<bool> apply)
    {
        var value = current;
        if (ImGui.Checkbox(label, ref value))
        {
            apply(value);
            plugin.RequestSave();
        }
    }

    private void Slider(string label, int current, int min, int max, Action<int> apply)
    {
        var value = current;
        if (ImGui.SliderInt(label, ref value, min, max))
        {
            apply(value);
            plugin.RequestSave();
        }
    }

    private void Color(string label, Vector4 current, bool alpha, Action<Vector4> apply, Vector4 original)
    {
        var value = current;
        if (Widgets.ColorSetting(label, ref value, original, alpha))
        {
            apply(value);
            plugin.RequestSave();
        }
    }
}
