using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;

namespace NahjaUI.Modules.EnmityList;

/// <summary>The "Enmity list" page of the main window.</summary>
internal sealed class EnmityListEditor
{
    private readonly Plugin plugin;

    public EnmityListEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        plugin.EnmityListSystem.PreviewRequested = true;

        // The same tabs as the nameplates and the frames of the HUD bars page: the list itself, its progress bar and its two rows of status icons.
        if (!ImGui.BeginTabBar("##el_tabs"))
            return;

        if (ImGui.BeginTabItem("HP Bar"))
        {
            using (Widgets.TabBody("##el_body_frame"))
                DrawFrame();

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Progress Bar"))
        {
            using (Widgets.TabBody("##el_body_progress"))
                DrawProgressBar();

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enhancements"))
        {
            using (Widgets.TabBody("##el_body_enhancements"))
                plugin.HudBarEditorPage.DrawStatusRowCard("##card_el_enhancements", "Enhancements", plugin.Configuration.EnmityList.Enhancements, true, barName: "The HP bar", flat: true, canOnlyMine: false);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enfeeblements"))
        {
            using (Widgets.TabBody("##el_body_enfeeblements"))
                plugin.HudBarEditorPage.DrawStatusRowCard("##card_el_enfeeblements", "Enfeeblements", plugin.Configuration.EnmityList.Enfeeblements, false, barName: "The HP bar", flat: true);

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawFrame()
    {
        var settings = plugin.Configuration.EnmityList;

        Widgets.Card("##card_el_general", 3, () =>
        {
            Check("Enabled", settings.Enabled, v => settings.Enabled = v);
            Widgets.EnabledHint();

            ImGui.SameLine();
            Check("Start from the bottom", settings.StartFromBottom, v => settings.StartFromBottom = v);
            Widgets.Tip("The bars sit at the bottom of the box of the list (the empty places are on top) instead of the top. The same option is in Unlock Mode.");

            Check("Fade when out of reach", plugin.Configuration.HudBars.FadeOf(settings.FadeOutOfReach, false), v => settings.FadeOutOfReach = v);
            Widgets.Tip("The row of an enemy is faded when the game says it is too far (beyond 25 yalms, the range of an attack spell) or out of sight.");
        });

        Widgets.Card("##card_el_bar", 8, () =>
        {
            Widgets.SectionLabel("Bars");

            var layout = plugin.EnmityListSystem.Element.Layout;

            var width = layout.Width;
            if (NahjaUI.Core.Ui.CommitInput.Int("Width (px)", ref width, 1, 10))
            {
                layout.Width = Math.Clamp(width, 1, 4000);
                plugin.RequestSave();
            }

            var height = layout.Height;
            if (NahjaUI.Core.Ui.CommitInput.Int("Height (px)", ref height, 1, 10))
            {
                layout.Height = Math.Clamp(height, 1, 1000);
                plugin.RequestSave();
            }

            Slider("Space between bars (px)", settings.SpacingPx, 0, 30, v => settings.SpacingPx = v);
            Color("HP color", settings.HpColor, v => settings.HpColor = v, Widgets.Default(settings).HpColor);
            if (HudBarEditor.BackgroundAndBorder("bgbd13", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });

        Widgets.Card("##card_el_dot", 9, () =>
        {
            Widgets.SectionLabel("Enmity dot");

            Check("Show the dot", settings.ShowEnmityDot, v => settings.ShowEnmityDot = v);
            Slider("Dot size (px)", settings.EnmityDotSizePx, 4, 30, v => settings.EnmityDotSizePx = v);
            var dotAnchor = settings.EnmityDotAnchor;
            if (HudBarEditor.EnumCombo("Dot position", ref dotAnchor, point => point.Label()))
            {
                settings.EnmityDotAnchor = dotAnchor;
                plugin.RequestSave();
            }

            Offset("Dot offset X (px)", settings.EnmityDotOffsetX, v => settings.EnmityDotOffsetX = v);
            Offset("Dot offset Y (px)", -settings.EnmityDotOffsetY, v => settings.EnmityDotOffsetY = -v);
            Color("Enemy is attacking me", settings.OnMeColor, v => settings.OnMeColor = v, Widgets.Default(settings).OnMeColor);
            Color("Enemy is not attacking me", settings.OnOthersColor, v => settings.OnOthersColor = v, Widgets.Default(settings).OnOthersColor);
        });

        Widgets.Card("##card_el_name", 12, () =>
        {
            Widgets.SectionLabel("Name");

            Check("Show the name", settings.Name.Enabled, v => settings.Name.Enabled = v);

            if (HudBarEditor.TextControls(settings.Name))
                plugin.RequestSave();
        });

        Widgets.Card("##card_el_hp", 11, () =>
        {
            Widgets.SectionLabel("HP percentage");

            Check("Show the HP percentage", settings.Hp.Enabled, v => settings.Hp.Enabled = v);

            if (HudBarEditor.TextControls(settings.Hp))
                plugin.RequestSave();
        });
    }

    private void DrawProgressBar()
    {
        var settings = plugin.Configuration.EnmityList;

        Widgets.Card("##card_el_progress_bar", 14, () =>
        {
            Check("Enabled", settings.ShowProgressBar, v => settings.ShowProgressBar = v);
            ImGui.Spacing();

            var barAnchor = settings.ProgressBarBarAnchor;
            if (HudBarEditor.EnumCombo("Progress Bar position", ref barAnchor, point => point.Label()))
            {
                settings.ProgressBarBarAnchor = barAnchor;
                plugin.RequestSave();
            }

            Size("Progress Bar width (px, 0 = same as the HP bar)", settings.ProgressBarWidthPx, 0, 4000, v => settings.ProgressBarWidthPx = v);
            Size("Progress Bar height (px)", settings.ProgressBarHeightPx, 1, 1000, v => settings.ProgressBarHeightPx = v);
            Offset("Progress Bar offset X (px)", settings.ProgressBarOffsetX, v => settings.ProgressBarOffsetX = v);
            // Up is plus: the saved value counts downwards, so the sign is turned here.
            Offset("Progress Bar offset Y (px)", -settings.ProgressBarOffsetY, v => settings.ProgressBarOffsetY = -v);
            Color("Color when it can be interrupted", settings.ProgressBarColor, v => settings.ProgressBarColor = new Vector4(v.X, v.Y, v.Z, 1f), Widgets.Default(settings).ProgressBarColor);
            Color("Color when it cannot be interrupted", settings.ProgressBarUninterruptibleColor, v => settings.ProgressBarUninterruptibleColor = new Vector4(v.X, v.Y, v.Z, 1f), Widgets.Default(settings).ProgressBarUninterruptibleColor);
            if (HudBarEditor.BackgroundAndBorder("bgbd14", "Progress Bar background color", "Progress Bar border color",
                settings.CustomProgressBarBackground, settings.ProgressBarBackgroundColor, onBg => settings.CustomProgressBarBackground = onBg, colBg => settings.ProgressBarBackgroundColor = colBg,
                settings.CustomProgressBarBorder, settings.ProgressBarBorderColor, onBd => settings.CustomProgressBarBorder = onBd, colBd => settings.ProgressBarBorderColor = colBd))
                plugin.RequestSave();
        });

        Widgets.Card("##card_el_progress_bar_name", 12, () =>
        {
            Widgets.SectionLabel("Action name");

            Check("Show the action name", settings.ProgressBarName.Enabled, v => settings.ProgressBarName.Enabled = v);

            if (HudBarEditor.TextControls(settings.ProgressBarName))
                plugin.RequestSave();
        });

        Widgets.Card("##card_el_progress_bar_time", 12, () =>
        {
            Widgets.SectionLabel("Time left");

            Check("Show the time left", settings.ProgressBarTime.Enabled, v => settings.ProgressBarTime.Enabled = v);

            var timeMode = settings.ProgressBarTimeMode;
            if (HudBarEditor.EnumCombo("Time format", ref timeMode, NahjaUI.Modules.ProgressBars.ProgressBarEditor.TimeModeLabel))
            {
                settings.ProgressBarTimeMode = timeMode;
                plugin.RequestSave();
            }

            if (HudBarEditor.TextControls(settings.ProgressBarTime))
                plugin.RequestSave();
        });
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

    // An offset: a numeric field with the small +/- buttons (1 px, 5 with Ctrl), like every other offset of the interface.
    private void Offset(string label, int current, Action<int> apply)
    {
        var value = current;
        if (NahjaUI.Core.Ui.CommitInput.Int(label, ref value, 1, 5))
        {
            apply(Math.Clamp(value, -500, 500));
            plugin.RequestSave();
        }
    }

    // A size: a numeric field with the small +/- buttons (1 px, 10 with Ctrl), like every other width and height of the interface.
    private void Size(string label, int current, int min, int max, Action<int> apply)
    {
        var value = current;
        if (NahjaUI.Core.Ui.CommitInput.Int(label, ref value, 1, 10))
        {
            apply(Math.Clamp(value, min, max));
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

    private void Color(string label, Vector4 current, Action<Vector4> apply, Vector4 original)
    {
        var value = current;
        if (Widgets.ColorSetting(label, ref value, original, true))
        {
            apply(value);
            plugin.RequestSave();
        }
    }
}
