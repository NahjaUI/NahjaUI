using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;
using NahjaUI.Modules.PartyListBar;

namespace NahjaUI.Modules.ProgressBars;

/// <summary>The cards of the progress bars (cast bars) of the player, the target and the focus. They are drawn inside the tabs of the Frames page, next to the frame they belong to.</summary>
internal sealed class ProgressBarEditor
{
    private readonly Plugin plugin;

    public ProgressBarEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void DrawPlayer()
    {
        // While the tab is open, the bar shows a sample cast so it can be adjusted without casting anything.
        plugin.ProgressBarSystem.PreviewRequested = true;
        DrawBar("Player progress bar", "##card_progressbar_player", plugin.Configuration.ProgressBars.Player, plugin.ProgressBarSystem.PlayerElement, false);
    }

    public void DrawTarget()
    {
        plugin.ProgressBarSystem.PreviewRequested = true;
        DrawBar("Target progress bar", "##card_progressbar_target", plugin.Configuration.ProgressBars.Target, plugin.ProgressBarSystem.TargetElement, true);
    }

    public void DrawFocus()
    {
        plugin.ProgressBarSystem.PreviewRequested = true;
        DrawBar("Focus progress bar", "##card_progressbar_focus", plugin.Configuration.ProgressBars.Focus, plugin.ProgressBarSystem.FocusElement, true, true);
    }

    /// <summary>The progress bar of each member of the party: its size and its place on the bar of the member are the party's own settings.</summary>
    public void DrawParty(PartyListSettings party)
    {
        DrawBar("Party progress bar", "##card_progressbar_party", party.ProgressBar, null, false, false, party);
    }

    private void DrawBar(string title, string cardId, ProgressBarSettings settings, LayoutElement? element, bool isTarget, bool isFocus = false, PartyListSettings? party = null)
    {
        // What "Reset" of a color goes back to: the player's, the target's and the focus's bars start with different colors.
        var defaults = Widgets.Default(plugin.Configuration.ProgressBars);
        var original = isFocus ? defaults.Focus : isTarget ? defaults.Target : defaults.Player;

        // The bar of a member of the party starts violet like yours, but it has no slidecast (it is not your cast).
        if (party is not null)
            original = Widgets.Default(party).ProgressBar;

        // One continuous page, no cards. Each part has its own id scope, because the same labels (Position, Offset, Text size...) repeat.
        ImGui.PushID("pb_bar");
        {
            var enabled = settings.Enabled;
            if (ImGui.Checkbox("Enabled", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }
            Widgets.EnabledHint(party is not null ? "Shows what each member of the party is casting, under his bar. The menu shows a sample while this tab is open." : isFocus ? "The game's own focus cast bar is part of its focus frame: it is hidden when the Focus frame of NahjaUI is enabled." : isTarget ? "The target progress bar is only hidden if the game's progress bar is separate from the target frame: set the target info to separate parts in the game's HUD layout." : null);

            ImGui.Spacing();

            if (party is not null)
                DrawPartyPlacement(party);
            else
                DrawLayoutSize(element!);

            ImGui.Spacing();

            // The game's target progress bar has no icon, so there is no option for it.
            if (!isTarget)
            {
                var showIcon = settings.ShowIcon;
                if (ImGui.Checkbox("Show the action icon", ref showIcon))
                {
                    settings.ShowIcon = showIcon;
                    plugin.RequestSave();
                }
            }

            // The slidecast marker only makes sense on your own bar.
            if (!isTarget && party is null)
            {
                var showSlide = settings.ShowSlideCast;
                if (ImGui.Checkbox("Show where slidecasting starts", ref showSlide))
                {
                    settings.ShowSlideCast = showSlide;
                    plugin.RequestSave();
                }

                var slideMs = settings.SlideCastMs;
                if (ImGui.SliderInt("Slidecast window (ms)", ref slideMs, 100, 1000))
                {
                    settings.SlideCastMs = slideMs;
                    plugin.RequestSave();
                }

                ImGui.TextColored(Theme.TextMuted, "500 ms is the game's fixed window, the same for every action. A high ping");
                ImGui.TextColored(Theme.TextMuted, "gives a little extra that the game does not report: raise it only if you test it.");

                var slideColor = settings.SlideCastColor;
                if (Widgets.ColorSetting("Slidecast color", ref slideColor, original.SlideCastColor))
                {
                    settings.SlideCastColor = slideColor;
                    plugin.RequestSave();
                }
            }

            ImGui.Spacing();

            var barColor = settings.BarColor;
            if (Widgets.ColorSetting(isTarget ? "Color when it can be interrupted" : "Bar color", ref barColor, original.BarColor))
            {
                settings.BarColor = barColor;
                plugin.RequestSave();
            }

            if (isTarget)
            {
                var uninterruptible = settings.UninterruptibleColor;
                if (Widgets.ColorSetting("Color when it cannot be interrupted", ref uninterruptible, original.UninterruptibleColor))
                {
                    settings.UninterruptibleColor = uninterruptible;
                    plugin.RequestSave();
                }
            }

            if (HudBarEditor.BackgroundAndBorder("bgbd11", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        }
        ImGui.PopID();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // The action name and the time left, with the same controls as every other text.
        ImGui.PushID("pb_name");
        {
            Widgets.SectionLabel("Action name");

            var showName = settings.Name.Enabled;
            if (ImGui.Checkbox("Show the action name", ref showName))
            {
                settings.Name.Enabled = showName;
                plugin.RequestSave();
            }

            if (HudBarEditor.TextControls(settings.Name))
                plugin.RequestSave();
        }
        ImGui.PopID();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.PushID("pb_time");
        {
            Widgets.SectionLabel("Time left");

            var showTime = settings.Time.Enabled;
            if (ImGui.Checkbox("Show the time left", ref showTime))
            {
                settings.Time.Enabled = showTime;
                plugin.RequestSave();
            }

            var timeMode = settings.TimeMode;
            if (EnumCombo("Time format", ref timeMode, TimeModeLabel))
            {
                settings.TimeMode = timeMode;
                plugin.RequestSave();
            }

            if (HudBarEditor.TextControls(settings.Time))
                plugin.RequestSave();
        }
        ImGui.PopID();
    }

    // The size of a bar of the layout system, like its position.
    private void DrawLayoutSize(LayoutElement element)
    {
        var layout = element.Layout;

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
    }

    // The bar of each member: its size and its place on the bar of the member (one position and two offsets, like the MP bar).
    private void DrawPartyPlacement(PartyListSettings party)
    {
        var width = party.ProgressBarWidthPx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Width (px, 0 = same as the bar)", ref width, 1, 10))
        {
            party.ProgressBarWidthPx = Math.Clamp(width, 0, 500);
            plugin.RequestSave();
        }

        var height = party.ProgressBarHeightPx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Height (px)", ref height, 1, 10))
        {
            party.ProgressBarHeightPx = Math.Clamp(height, 1, 1000);
            plugin.RequestSave();
        }

        var anchor = party.ProgressBarAnchor;
        if (EnumCombo("Position", ref anchor, point => point.Label()))
        {
            party.ProgressBarAnchor = anchor;
            plugin.RequestSave();
        }

        var offsetX = party.ProgressBarOffsetX;
        if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)", ref offsetX, 1, 5))
        {
            party.ProgressBarOffsetX = Math.Clamp(offsetX, -500, 500);
            plugin.RequestSave();
        }

        // Up is plus (the saved value counts downwards, so the sign is turned in the editors).
        var offsetY = -party.ProgressBarOffsetY;
        if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)", ref offsetY, 1, 5))
        {
            party.ProgressBarOffsetY = -Math.Clamp(offsetY, -500, 500);
            plugin.RequestSave();
        }
    }

    internal static string TimeModeLabel(ProgressBarTimeMode mode) => mode switch
    {
        ProgressBarTimeMode.Remaining => "Time left (1.4)",
        ProgressBarTimeMode.ElapsedOverTotal => "Done over total (0.6 / 2.0)",
        _ => mode.ToString()
    };

    // A drop-down list for any enum. Returns true when the user picked a different value.
    private static bool EnumCombo<T>(string label, ref T value, Func<T, string> labeler) where T : struct, Enum
    {
        var changed = false;

        if (ImGui.BeginCombo(label, labeler(value), ImGuiComboFlags.None))
        {
            foreach (var option in Enum.GetValues<T>())
            {
                if (ImGui.Selectable(labeler(option), EqualityComparer<T>.Default.Equals(option, value)))
                {
                    value = option;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }
}
