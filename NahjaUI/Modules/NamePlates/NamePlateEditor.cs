using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.HudBars;
using NahjaUI.Modules.PartyListBar;

namespace NahjaUI.Modules.NamePlates;

/// <summary>The "Nameplates" page of the main window: enemies and players.</summary>
internal sealed class NamePlateEditor
{
    private readonly Plugin plugin;

    public NamePlateEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var master = plugin.Configuration.NamePlates;

        if (!ImGui.BeginTabBar("##np_kinds"))
            return;

        DrawKind("Me", master.Self, NamePlateRelation.Self);
        DrawKind("Party", master.Party, NamePlateRelation.Party);
        DrawKind("Other players", master.OtherPlayers, NamePlateRelation.OtherPlayer);
        DrawKind("Friendly NPCs", master.FriendlyNpcs, NamePlateRelation.Friendly);
        DrawKind("Enemy NPCs", master.EnemyNpcs, NamePlateRelation.Enemy);
        DrawKind("Enemy players", master.EnemyPlayers, NamePlateRelation.EnemyPlayer);
        DrawKind("Others", master.OtherPlates, NamePlateRelation.Other);

        ImGui.EndTabBar();
    }

    // One tab of a kind of plate: its own switch, a button to copy another kind's settings, and the same three tabs for each.
    private void DrawKind(string title, NamePlateStyle style, NamePlateRelation kind)
    {
        if (!ImGui.BeginTabItem(title))
            return;

        // While this tab is open, a made-up plate of this kind is shown at a fixed place of the screen.
        plugin.NamePlateSystem.PreviewKind = kind;

        ImGui.PushID($"kind{(int)kind}");

        // This body only holds the card and the sub-tabs, which scroll their own bodies.
        var kindBody = Widgets.TabBody($"##np_body_kind{(int)kind}", false);

        Widgets.Card("##card_np_kind", 2, () =>
        {
            if (Check("Enabled", style.Active, out var active))
            {
                style.Active = active;
                Plugin.NamePlateGui.RequestRedraw();
            }

            // Off: the game's own plate of this kind is left as it is.
            Widgets.EnabledHint();

            // Only the kinds that are checked for reach (a city full of players would mean a check for every one of them).
            if (kind is NamePlateRelation.Enemy or NamePlateRelation.EnemyPlayer or NamePlateRelation.Party or NamePlateRelation.Friendly)
            {
                ImGui.SameLine();
                if (Check("Fade when out of reach", plugin.Configuration.HudBars.FadeOf(style.FadeOutOfReach, true), out var fadeOut))
                    style.FadeOutOfReach = fadeOut;
            }

            // Only for NPCs, objects and enemy NPCs: the game hides their plates behind walls and on other floors, ours are drawn over everything unless this is on.
            if (kind is NamePlateRelation.Other or NamePlateRelation.Enemy)
            {
                var master = plugin.Configuration.NamePlates;
                ImGui.SameLine();
                var hide = master.HideBehindWalls;
                if (ImGui.Checkbox("Hide behind walls", ref hide))
                {
                    master.HideBehindWalls = hide;
                    plugin.RequestSave();
                }

                Widgets.Tip("Hides the plates of NPCs, objects and enemies that walls or floors hide from the camera, as the game does with its own. A plate that is partly visible is shown whole. Your target, your focus, the target of your target and the enemies fighting you or your party are never hidden. Enemy players (PvP) are not affected. Off: every plate is drawn wherever the object is.");
            }

            // On the same line as the switches, so the tabs below start higher.
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 9f);
            DrawCopyButton(style, kind);
        });

        DrawStyle(style, kind);

        kindBody.Dispose();

        ImGui.PopID();
        ImGui.EndTabItem();
    }

    // "Copy settings from": copies everything of another kind of plate into this one (nothing stays linked).
    private void DrawCopyButton(NamePlateStyle target, NamePlateRelation kind)
    {
        var master = plugin.Configuration.NamePlates;
        var sources = new (string Label, NamePlateRelation Kind)[]
        {
            ("Me", NamePlateRelation.Self), ("Party", NamePlateRelation.Party), ("Other players", NamePlateRelation.OtherPlayer),
            ("Friendly NPCs", NamePlateRelation.Friendly), ("Enemy NPCs", NamePlateRelation.Enemy), ("Enemy players", NamePlateRelation.EnemyPlayer)
        };

        if (!ImGui.BeginCombo("Copy settings from", "Choose...", ImGuiComboFlags.None))
            return;

        foreach (var source in sources)
        {
            if (source.Kind == kind)
                continue;

            if (!ImGui.Selectable(source.Label))
                continue;

            // A copy through the saved form, so nothing is shared between the two (rows, filters, colors...).
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(master.StyleOf(source.Kind));
            var copy = Newtonsoft.Json.JsonConvert.DeserializeObject<NamePlateStyle>(json);
            if (copy is null)
                continue;

            copy.Active = target.Active;
            copy.FadeOutOfReach = target.FadeOutOfReach;
            master.SetStyle(kind, copy);
            plugin.RequestSave();
        }

        ImGui.EndCombo();
    }

    // "Only the ones I applied" only where you can apply them: enhancements go on yourself, your party and friendly NPCs (not on enemies),
    // enfeeblements go on enemies (never on your own party, other players or friendly NPCs, and not on yourself).
    private static bool CanOnlyMine(NamePlateRelation kind, bool enhancements) => kind switch
    {
        NamePlateRelation.Self or NamePlateRelation.Party or NamePlateRelation.OtherPlayer or NamePlateRelation.Friendly => enhancements,
        NamePlateRelation.Enemy or NamePlateRelation.EnemyPlayer => !enhancements,
        _ => true
    };

    // The cards of the Plate tab: HP bar, name and level.
    private void DrawPlateCards(NamePlateStyle settings, NamePlateRelation kind, NamePlateStyle original)
    {
        if (kind != NamePlateRelation.Other)
        Widgets.Card("##card_np_hp", 9, () =>
        {
            Widgets.SectionLabel("HP Bar");

            settings.WidthPx = Number("Width (px)", settings.WidthPx, 1, 4000, 1, 10);
            settings.HeightPx = Number("Height (px)", settings.HeightPx, 1, 1000, 1, 10);
            if (HudBarEditor.BackgroundAndBorder("bgbd15", "Background color", "Border color",
                settings.CustomBarBackground, settings.BarBackgroundColor, onBg => settings.CustomBarBackground = onBg, colBg => settings.BarBackgroundColor = colBg,
                settings.CustomBarBorder, settings.BarBorderColor, onBd => settings.CustomBarBorder = onBd, colBd => settings.BarBorderColor = colBd))
                plugin.RequestSave();
            ImGui.TextColored(Theme.TextMuted, "The color of the HP is the game's own (set in the game).");
        });

        Widgets.Card("##card_np_name", 8, () =>
        {
            Widgets.SectionLabel("Name");

            var anchor = settings.NameAnchor;
            if (EnumCombo("Position", ref anchor, point => point.Label()))
            {
                settings.NameAnchor = anchor;
                plugin.RequestSave();
            }

            settings.NameOffsetX = Number("Offset X (px)", settings.NameOffsetX, -500, 500, 1, 5);
            // Up is plus: the saved value counts downwards, so the sign is turned here.
            settings.NameOffsetY = -Number("Offset Y (px)", -settings.NameOffsetY, -500, 500, 1, 5);

            var nameSize = OverlayFonts.ClampTextSize(settings.NameSize);
            if (NahjaUI.Core.Ui.CommitInput.Int("Text size (px)", ref nameSize, 1, 3))
            {
                settings.NameSize = OverlayFonts.ClampTextSize(nameSize);
                plugin.RequestSave();
            }

            var nameColor = settings.NameColor;
            if (Widgets.ColorSetting("Text color", ref nameColor, original.NameColor))
            {
                settings.NameColor = nameColor;
                plugin.RequestSave();
            }

            // Which plates show a name and how it is written (full name, surname, initials...) are the game's own options.
            ImGui.TextColored(Theme.TextMuted, "When the name shows, how it is written and whether the title shows (it joins the name): set in the game.");
        });

        if (kind != NamePlateRelation.Other)
        Widgets.Card("##card_np_level", 7, () =>
        {
            Widgets.SectionLabel("Level");

            var levelMode = settings.LevelMode;
            if (EnumCombo("Level", ref levelMode, LevelModeLabel))
            {
                settings.LevelMode = levelMode;
                plugin.RequestSave();
            }

            if (HudBarEditor.SharedColor($"np_level_{kind}", "Level color", settings.CustomLevelColor, settings.LevelColor, false,
                    on => settings.CustomLevelColor = on, c => settings.LevelColor = c, GlobalColors.DefaultLevelText))
                plugin.RequestSave();

            if (Check("Hide the level when it is the same as mine", settings.HideSameLevel, out var hideSame))
                settings.HideSameLevel = hideSame;

            ImGui.TextColored(Theme.TextMuted, "The level is written right after the name.");
        });

        Widgets.Card("##card_np_icons", kind == NamePlateRelation.Party ? 22 : kind == NamePlateRelation.EnemyPlayer ? 13 : 12, () =>
        {
            Widgets.SectionLabel("Icons");

            SubTitle("Next to the name");

            if (Check("Small icon at the left of the name (job, hostile, hunt rank)", settings.ShowNameIcon, out var showIcon))
                settings.ShowNameIcon = showIcon;

            settings.NameIconSizePx = Slide("Name icon size (px)", settings.NameIconSizePx, 8, 64);
            settings.NameIconGapPx = Number("Space between icon and name (px)", settings.NameIconGapPx, 0, 30, 1, 5);

            // Party and enemy players: the icon at the left of the name is the one of his job.
            if (kind is NamePlateRelation.Party or NamePlateRelation.EnemyPlayer)
            {
                var jobIconStyle = settings.JobIconStyle;
                if (EnumCombo("Job icon set", ref jobIconStyle, value => value == PartyJobIconStyle.Light ? "Light (frame with the color of the role)" : "Plain (gold outline)"))
                {
                    settings.JobIconStyle = jobIconStyle;
                    plugin.RequestSave();
                }
            }

            if (kind == NamePlateRelation.Party
                && Check("Always show the class icon of a member over his head when the name does not show", settings.ShowClassIconAlone, out var showClassAlone))
                settings.ShowClassIconAlone = showClassAlone;

            SubTitle("Above the plate");

            if (Check("Big marker above the plate (quest and similar marks)", settings.ShowMarkerIcon, out var showMarker))
                settings.ShowMarkerIcon = showMarker;

            settings.MarkerIconSizePx = Slide("Marker size (px)", settings.MarkerIconSizePx, 12, 128);
            settings.MarkerOffsetX = Number("Marker offset X (px)", settings.MarkerOffsetX, -500, 500, 1, 5);
            settings.MarkerOffsetY = -Number("Marker offset Y (px)", -settings.MarkerOffsetY, -500, 500, 1, 5);

            // Players of the party: the game's icon of someone who is watching a cutscene.
            if (kind == NamePlateRelation.Party)
            {
                SubTitle("Cutscene");

                if (Check("Show an icon when a party member is watching a cutscene", settings.ShowCutsceneIcon, out var showCutscene))
                    settings.ShowCutsceneIcon = showCutscene;

                if (settings.ShowCutsceneIcon)
                {
                    settings.CutsceneIconSizePx = Slide("Cutscene icon size (px)", settings.CutsceneIconSizePx, 8, 64);

                    var cutsceneBarAnchor = settings.CutsceneIconBarAnchor;
                    if (EnumCombo("Cutscene icon: position", ref cutsceneBarAnchor, point => point.Label()))
                    {
                        settings.CutsceneIconBarAnchor = cutsceneBarAnchor;
                        plugin.RequestSave();
                    }

                    settings.CutsceneIconOffsetX = Number("Cutscene icon: offset X (px)", settings.CutsceneIconOffsetX, -500, 500, 1, 5);
                    settings.CutsceneIconOffsetY = -Number("Cutscene icon: offset Y (px)", -settings.CutsceneIconOffsetY, -500, 500, 1, 5);
                }
            }
        });
    }

    // The title of a group of options inside a card.
    private static void SubTitle(string text)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(Theme.TextMuted, text);
    }

    private void DrawStyle(NamePlateStyle settings, NamePlateRelation kind)
    {
        // What "Reset" of a color goes back to: each kind of plate starts with its own colors.
        var original = Widgets.Default(plugin.Configuration.NamePlates).StyleOf(kind);

        // "Others" has only the plate cards (no progress bar, no status icons): there is nothing to choose between, so no tabs.
        if (kind == NamePlateRelation.Other)
        {
            using (Widgets.TabBody("##np_body_plate"))
                DrawPlateCards(settings, kind, original);

            return;
        }

        if (!ImGui.BeginTabBar("##np_sub_tabs"))
            return;

        if (ImGui.BeginTabItem("Plate"))
        {
            using (Widgets.TabBody("##np_body_plate"))
                DrawPlateCards(settings, kind, original);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Progress Bar"))
        {
        var progressBody = Widgets.TabBody("##np_body_progress");

        Widgets.Card("##card_np_progress_bar", 15, () =>
        {
            if (Check("Show the progress bar", settings.ShowProgressBar, out var showProgressBar))
                settings.ShowProgressBar = showProgressBar;

            var barAnchor = settings.ProgressBarBarAnchor;
            if (EnumCombo("Progress Bar position", ref barAnchor, point => point.Label()))
            {
                settings.ProgressBarBarAnchor = barAnchor;
                plugin.RequestSave();
            }

            settings.ProgressBarWidthPx = Number("Progress Bar width (px, 0 = same as the HP bar)", settings.ProgressBarWidthPx, 0, 4000, 1, 10);
            settings.ProgressBarHeightPx = Number("Progress Bar height (px)", settings.ProgressBarHeightPx, 1, 1000, 1, 10);

            settings.ProgressBarOffsetX = Number("Progress Bar offset X (px)", settings.ProgressBarOffsetX, -500, 500, 1, 5);
            // Up is plus: the saved value counts downwards, so the sign is turned here.
            settings.ProgressBarOffsetY = -Number("Progress Bar offset Y (px)", -settings.ProgressBarOffsetY, -500, 500, 1, 5);

            ColorRow("Color when it can be interrupted", settings.ProgressBarColor, true, v => settings.ProgressBarColor = v, original.ProgressBarColor);
            ColorRow("Color when it cannot be interrupted", settings.ProgressBarUninterruptibleColor, true, v => settings.ProgressBarUninterruptibleColor = v, original.ProgressBarUninterruptibleColor);
            if (HudBarEditor.BackgroundAndBorder("bgbd16", "Background color", "Border color",
                settings.CustomProgressBarBackground, settings.ProgressBarBackgroundColor, onBg => settings.CustomProgressBarBackground = onBg, colBg => settings.ProgressBarBackgroundColor = colBg,
                settings.CustomProgressBarBorder, settings.ProgressBarBorderColor, onBd => settings.CustomProgressBarBorder = onBd, colBd => settings.ProgressBarBorderColor = colBd))
                plugin.RequestSave();
        });

        Widgets.Card("##card_np_progress_bar_name", 12, () =>
        {
            Widgets.SectionLabel("Progress Bar: action name");

            if (Check("Show the action name", settings.ProgressBarName.Enabled, out var showName))
                settings.ProgressBarName.Enabled = showName;

            if (HudBarEditor.TextControls(settings.ProgressBarName))
                plugin.RequestSave();
        });

        Widgets.Card("##card_np_progress_bar_time", 12, () =>
        {
            Widgets.SectionLabel("Progress Bar: time left");

            if (Check("Show the time left", settings.ProgressBarTime.Enabled, out var showTime))
                settings.ProgressBarTime.Enabled = showTime;

            var timeMode = settings.ProgressBarTimeMode;
            if (EnumCombo("Time format", ref timeMode, NahjaUI.Modules.ProgressBars.ProgressBarEditor.TimeModeLabel))
            {
                settings.ProgressBarTimeMode = timeMode;
                plugin.RequestSave();
            }

            if (HudBarEditor.TextControls(settings.ProgressBarTime))
                plugin.RequestSave();
        });

            progressBody.Dispose();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enhancements"))
        {
            using (Widgets.TabBody("##np_body_enhancements"))
                plugin.HudBarEditorPage.DrawStatusRowCard("##card_np_enhancements", "Enhancements", settings.Enhancements, true, flat: true, canOnlyMine: CanOnlyMine(kind, true));

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enfeeblements"))
        {
            using (Widgets.TabBody("##np_body_enfeeblements"))
                plugin.HudBarEditorPage.DrawStatusRowCard("##card_np_enfeeblements", "Enfeeblements", settings.Enfeeblements, false, flat: true, canOnlyMine: CanOnlyMine(kind, false));

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // A color of the progress bar, with the same control as the Progress bars page (with or without the transparency slider).
    private void ColorRow(string label, Vector4 current, bool opaque, Action<Vector4> apply, Vector4 original)
    {
        var value = current;
        if (Widgets.ColorSetting(label, ref value, original, !opaque))
        {
            apply(value);
            plugin.RequestSave();
        }
    }

    private static string LevelModeLabel(NamePlateLevelMode mode) => mode switch
    {
        NamePlateLevelMode.Hidden => "Do not show it",
        NamePlateLevelMode.NumberOnly => "Only the number (100)",
        NamePlateLevelMode.WithPrefix => "With the prefix (Lv 100)",
        _ => mode.ToString()
    };

    private bool Check(string label, bool current, out bool value)
    {
        value = current;
        var changed = ImGui.Checkbox(label, ref value);
        if (changed)
            plugin.RequestSave();

        return changed;
    }

    // A single size (a square or a dot): a slider.
    private int Slide(string label, int current, int min, int max)
    {
        var value = current;
        if (ImGui.SliderInt(label, ref value, min, max))
            plugin.RequestSave();

        return value;
    }

    private int Number(string label, int current, int min, int max, int step, int fastStep)
    {
        var value = current;
        if (NahjaUI.Core.Ui.CommitInput.Int(label, ref value, step, fastStep))
        {
            value = Math.Clamp(value, min, max);
            plugin.RequestSave();
        }

        return value;
    }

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
