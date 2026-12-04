using System;
using Dalamud.Bindings.ImGui;
using System.Linq;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;
using NahjaUI.Modules.PartyListBar;

namespace NahjaUI.Modules.AllianceList;

/// <summary>The cards of the Alliance List tab of the HUD bars page.</summary>
internal sealed class AllianceListEditor
{
    private readonly Plugin plugin;

    public AllianceListEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        plugin.AllianceListSystem.PreviewRequested = true;
        var settings = plugin.Configuration.HudBars.Alliance;

        // One page, no cards: the grid, the job icon, the raise icon and the dead text, one after the other.
        DrawGeneral(settings);
        Separator();
        DrawOptions(settings);
        Separator();
        DrawLetters(settings);
        Separator();
        DrawDeadText(settings);
    }

    private static void Separator()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
    }

    private void DrawGeneral(AllianceListSettings settings)
    {
        ImGui.PushID("##card_al_general");
        {
            var enabled = settings.Enabled;
            if (ImGui.Checkbox("Enabled", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }

            Widgets.EnabledHint("Hides the game's Alliance List 1 and 2, and shows one grid with all the other members of the alliance.");

            ImGui.Spacing();

            // The size is the size of one cell. It belongs to the layout system, like the position.
            var layout = plugin.AllianceListSystem.AllianceElement.Layout;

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

            ImGui.Spacing();

            // Columns and rows are linked: the number of slots is fixed, so changing one changes the other.
            var slots = plugin.GameData.Current.Alliance?.Count ?? AllianceListModule.NormalSlots;
            var columns = Math.Clamp(settings.Columns, 1, slots);
            var rows = (slots + columns - 1) / columns;

            if (ImGui.SliderInt("Columns", ref columns, 1, slots))
            {
                settings.Columns = Math.Clamp(columns, 1, slots);
                plugin.RequestSave();
            }

            if (ImGui.SliderInt("Rows", ref rows, 1, slots))
            {
                settings.Columns = Math.Clamp((slots + Math.Clamp(rows, 1, slots) - 1) / Math.Clamp(rows, 1, slots), 1, slots);
                plugin.RequestSave();
            }

            var spacing = settings.SpacingPx;
            if (ImGui.SliderInt("Space between cells (px)", ref spacing, 0, 30))
            {
                settings.SpacingPx = spacing;
                plugin.RequestSave();
            }
        }
        ImGui.PopID();
    }

    // The letter of each party of the alliance (A, B, C).
    private void DrawLetters(AllianceListSettings settings)
    {
        ImGui.PushID("##card_al_letters");
        {
            Widgets.SectionLabel("Alliance letters");

            ImGui.PushID("##letters");
            var showLetters = settings.ShowLetters;
            if (ImGui.Checkbox("Show the letter of each party", ref showLetters))
            {
                settings.ShowLetters = showLetters;
                plugin.RequestSave();
            }

            Widgets.Tip("Written over the first cell of each party of the alliance (A, B, C...).");

            if (settings.ShowLetters && HudBarEditor.TextControls(settings.Letter))
                plugin.RequestSave();
            ImGui.PopID();

        }
        ImGui.PopID();
    }

    // The word over a dead member: the same controls as every other text.
    private void DrawDeadText(AllianceListSettings settings)
    {
        ImGui.PushID("##card_al_dead");
        {
            Widgets.SectionLabel("Dead text");

            ImGui.TextColored(Theme.TextMuted, "If the cell is too narrow for the word, it ends in ... so it never goes out of the cell.");

            if (HudBarEditor.TextControls(settings.DeadText))
                plugin.RequestSave();
        }
        ImGui.PopID();
    }

    private void DrawOptions(AllianceListSettings settings)
    {
        ImGui.PushID("##card_al_options");
        {
            Widgets.SectionLabel("Job icon");

            var showJobIcon = settings.ShowJobIcon;
            if (ImGui.Checkbox("Show the job icon", ref showJobIcon))
            {
                settings.ShowJobIcon = showJobIcon;
                plugin.RequestSave();
            }

            if (settings.ShowJobIcon)
            {
                var iconStyle = settings.JobIconStyle;
                if (HudBarEditor.EnumCombo("Icon set", ref iconStyle, style => style == PartyJobIconStyle.Plain ? "Plain" : "Light"))
                {
                    settings.JobIconStyle = iconStyle;
                    plugin.RequestSave();
                }

                var iconAnchor = settings.JobIconBarAnchor;
                if (HudBarEditor.EnumCombo("Position##jobicon", ref iconAnchor, point => point.Label()))
                {
                    settings.JobIconBarAnchor = iconAnchor;
                    plugin.RequestSave();
                }

                var iconOffsetX = settings.JobIconOffsetX;
                if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)##jobicon", ref iconOffsetX, 1, 5))
                {
                    settings.JobIconOffsetX = Math.Clamp(iconOffsetX, -500, 500);
                    plugin.RequestSave();
                }

                // Up is plus (the saved value counts downwards).
                var iconOffsetY = -settings.JobIconOffsetY;
                if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)##jobicon", ref iconOffsetY, 1, 5))
                {
                    settings.JobIconOffsetY = -Math.Clamp(iconOffsetY, -500, 500);
                    plugin.RequestSave();
                }

                var iconSize = settings.JobIconSizePx;
                if (NahjaUI.Core.Ui.CommitInput.Int("Size (px)##jobicon", ref iconSize, 1, 2))
                {
                    settings.JobIconSizePx = Math.Clamp(iconSize, 8, 64);
                    plugin.RequestSave();
                }
            }

            Separator();
            Widgets.SectionLabel("Raise icon");

            var raiseAnchor = settings.RaiseIconBarAnchor;
            if (HudBarEditor.EnumCombo("Position##raiseicon", ref raiseAnchor, point => point.Label()))
            {
                settings.RaiseIconBarAnchor = raiseAnchor;
                plugin.RequestSave();
            }

            var raiseOffsetX = settings.RaiseIconOffsetX;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)##raiseicon", ref raiseOffsetX, 1, 5))
            {
                settings.RaiseIconOffsetX = Math.Clamp(raiseOffsetX, -500, 500);
                plugin.RequestSave();
            }

            var raiseOffsetY = -settings.RaiseIconOffsetY;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)##raiseicon", ref raiseOffsetY, 1, 5))
            {
                settings.RaiseIconOffsetY = -Math.Clamp(raiseOffsetY, -500, 500);
                plugin.RequestSave();
            }

            var raiseSize = settings.RaiseIconSizePx;
            if (NahjaUI.Core.Ui.CommitInput.Int("Size (px)##raiseicon", ref raiseSize, 1, 10))
            {
                settings.RaiseIconSizePx = Math.Clamp(raiseSize, 4, 200);
                plugin.RequestSave();
            }
        }
        ImGui.PopID();
    }
}
