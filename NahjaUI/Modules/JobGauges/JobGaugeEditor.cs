using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Modules.HudBars;
using NahjaUI.Core.Ui;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>The settings cards of the job gauges, drawn by the Jobs page (the Gauge tab of each job).</summary>
internal sealed class JobGaugeEditor
{
    private readonly Plugin plugin;

    public JobGaugeEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    /// <summary>True when the job has gauge cards on this page.</summary>
    public static bool HasCards(uint jobId) => Array.FindIndex(Jobs, entry => entry.JobId == jobId) >= 0;

    /// <summary>The gauge cards of one job (used by the Gauge tab of the Jobs page). Sets the job that shows sample values while it is drawn.</summary>
    internal void DrawJobCards(uint jobId)
    {
        plugin.JobGaugeSystem.PreviewJobId = jobId;

        switch (jobId)
        {
            case 19:
                DrawPaladinOathPage();
                DrawPaladinComboPage();
                break;
            case 24:
                DrawWhiteMageLiliesPage();
                DrawWhiteMageBloodLiliesPage();
                break;
            case 37:
                DrawGunbreaker(plugin.Configuration.JobGauges.Gunbreaker);
                break;
            case 32:
                DrawDarkKnight(plugin.Configuration.JobGauges.DarkKnight);
                break;
            case 35:
                DrawRedMageMpPage();
                DrawRedMageBarsPage();
                DrawRedMageStacksPage();
                break;
            case 28:
                DrawScholar(plugin.Configuration.JobGauges.Scholar);
                break;
            case 33:
                DrawAstrologian(plugin.Configuration.JobGauges.Astrologian);
                break;
            case 40:
                DrawSage(plugin.Configuration.JobGauges.Sage);
                break;
            case 21:
                DrawBarGauge("Warrior", "war", plugin.Configuration.JobGauges.Warrior, plugin.JobGaugeSystem.WarriorElement, "Beast Gauge", extra: () => DrawWarriorBeastExtras(plugin.Configuration.JobGauges.Warrior), extraRows: 11);
                DrawWarriorExtras(plugin.Configuration.JobGauges.Warrior);
                break;
            default:
                // The rows of a generic gauge are listed one by one on the Jobs page (DrawGaugePart).
                break;
        }
    }

    /// <summary>The "Limit Break" page: the gauge shared by every job.</summary>
    public void DrawLimitBreakPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = JobGaugeModule.LimitBreakPageId;
        DrawLimitBreak(plugin.Configuration.JobGauges.LimitBreak, plugin.JobGaugeSystem.LimitBreakElement, "lb", "Limit Break");
    }

    /// <summary>The "Limit Break (PvP)" page: the gauge of the game's PvP matches, with its own position and look.</summary>
    public void DrawLimitBreakPvpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = JobGaugeModule.LimitBreakPvpPageId;
        DrawLimitBreak(plugin.Configuration.JobGauges.LimitBreakPvp, plugin.JobGaugeSystem.LimitBreakPvpElement, "lbpvp", "Limit Break (PvP)");
    }

    /// <summary>The "Frontline gauge" page: the PvP gauge.</summary>
    public void DrawFrontlinePage()
    {
        plugin.JobGaugeSystem.PreviewJobId = JobGaugeModule.FrontlinePageId;
        DrawBarGauge("Frontline", "fl", plugin.Configuration.JobGauges.Frontline, plugin.JobGaugeSystem.FrontlineElement, "PvP gauge", false);
    }

    // The jobs that have a gauge, in the order of the game's job list. New jobs are added in their place.
    internal static readonly (uint JobId, string Name)[] Jobs =
    {
        (19, "Paladin"), (21, "Warrior"), (32, "Dark Knight"), (37, "Gunbreaker"), (24, "White Mage"), (28, "Scholar"), (33, "Astrologian"), (40, "Sage"),
        (20, "Monk"), (22, "Dragoon"), (30, "Ninja"), (34, "Samurai"), (39, "Reaper"), (41, "Viper"),
        (23, "Bard"), (31, "Machinist"), (38, "Dancer"),
        (25, "Black Mage"), (27, "Summoner"), (35, "Red Mage"), (42, "Pictomancer")
    };

    // The two rows of the lily gauge of the White Mage on the Jobs page, one tab each.
    // Their switches are in the tabs: "Active" of the lilies (off: the game's own gauge is shown) and the one of the blood lilies.
    internal void DrawWhiteMageLiliesPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 24;
        var settings = plugin.Configuration.JobGauges.WhiteMage;

        Widgets.Card("##card_gauge_whm", 16, () =>
        {
            Widgets.SectionLabel("Lilies");

            var showTimer = settings.ShowTimer;
            if (ImGui.Checkbox("Show the seconds until the next lily", ref showTimer))
            {
                settings.ShowTimer = showTimer;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            // The size of each row belongs to the layout system, like its position.
            SizeControls("Lilies", plugin.JobGaugeSystem.LilyElement.Layout);
            var lilyGap = settings.LilyGapPx ?? settings.GapPx;
            if (ImGui.SliderInt("Space between lilies (px)", ref lilyGap, -1, 30))
            {
                settings.LilyGapPx = lilyGap;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            ImGui.PushID("gaugeText");
            if (HudBarEditor.TextControls(settings.Text))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();

            var lily = settings.LilyColor;
            if (Widgets.ColorSetting("Lily color", ref lily, Widgets.Default(settings).LilyColor))
            {
                settings.LilyColor = lily;
                plugin.RequestSave();
            }

            // The lilies say what to do with their colour: red with the three blood lilies (Afflatus Misery), yellow with three lilies (the next would be wasted).
            var colorBlood = settings.ColorLiliesWhenBloodFull;
            if (ImGui.Checkbox("Change the color with three blood lilies##whm_color_blood", ref colorBlood))
            {
                settings.ColorLiliesWhenBloodFull = colorBlood;
                plugin.RequestSave();
            }

            if (colorBlood)
            {
                var bloodFull = settings.LilyBloodFullColor;
                if (Widgets.ColorSetting("Color with three blood lilies", ref bloodFull, Widgets.Default(settings).LilyBloodFullColor))
                {
                    settings.LilyBloodFullColor = bloodFull;
                    plugin.RequestSave();
                }
            }

            var colorFull = settings.ColorFullLilies;
            if (ImGui.Checkbox("Change the color with three lilies##whm_color_full", ref colorFull))
            {
                settings.ColorFullLilies = colorFull;
                plugin.RequestSave();
            }

            if (colorFull)
            {
                var full = settings.LilyFullColor;
                if (Widgets.ColorSetting("Color with three lilies", ref full, Widgets.Default(settings).LilyFullColor))
                {
                    settings.LilyFullColor = full;
                    plugin.RequestSave();
                }
            }

            // The background and the border are the same for the lilies and the blood lilies.
            if (HudBarEditor.BackgroundAndBorder("bgbd1", "Background color (lilies and blood lilies)", "Border color (lilies and blood lilies)",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    // The MP bar of the White Mage: it turns red below 2400 MP (the cost of Raise). The bar itself is on the Frames page.
    internal void DrawWhiteMageMpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 24;
        var settings = plugin.Configuration.JobGauges.WhiteMage;
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_whm_mp", 5, () =>
        {
            Widgets.SectionLabel("MP bar");
            Check("Color the MP bar while there is less than 2400 MP (what Raise costs)##whm_mpcolor", settings.ColorMpBar, v => settings.ColorMpBar = v);

            ImGui.Spacing();
            Color("Less than 2400 MP##whm_mplow", settings.MpLowColor, false, v => settings.MpLowColor = v, original.MpLowColor);
        });
    }

    // The MP bar of the White Mage in PvP: it changes color below 2000 MP, when Recuperate and Purify can no longer be cast.
    internal void DrawWhiteMageMpPvpPage()
    {
        var settings = plugin.Configuration.JobGauges.WhiteMage;
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_whm_mp_pvp", 5, () =>
        {
            Widgets.SectionLabel("MP bar");
            Check("Color the MP bar while there is less than 2000 MP (what Recuperate and Purify need)##whm_mpcolor_pvp", settings.ColorMpBarPvp, v => settings.ColorMpBarPvp = v);

            ImGui.Spacing();
            Color("Less than 2000 MP##whm_mplow_pvp", settings.MpLowColorPvp, false, v => settings.MpLowColorPvp = v, original.MpLowColorPvp);
        });
    }

    // The MP bar of the other healers: it turns red below 2400 MP, the cost of their raise (Resurrection, Ascend, Egeiro).
    internal void DrawSummonerMpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 27;
        var settings = plugin.Configuration.JobGauges.Summoner;
        DrawRaiseMpCard("smn", "Resurrection", settings.ColorMpBar, v => settings.ColorMpBar = v, settings.MpLowColor, v => settings.MpLowColor = v, Widgets.Default(settings).MpLowColor);
    }

    internal void DrawScholarMpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 28;
        var settings = plugin.Configuration.JobGauges.Scholar;
        DrawRaiseMpCard("sch", "Resurrection", settings.ColorMpBar, v => settings.ColorMpBar = v, settings.MpLowColor, v => settings.MpLowColor = v, Widgets.Default(settings).MpLowColor);
    }

    internal void DrawAstrologianMpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 33;
        var settings = plugin.Configuration.JobGauges.Astrologian;
        DrawRaiseMpCard("ast", "Ascend", settings.ColorMpBar, v => settings.ColorMpBar = v, settings.MpLowColor, v => settings.MpLowColor = v, Widgets.Default(settings).MpLowColor);
    }

    internal void DrawSageMpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 40;
        var settings = plugin.Configuration.JobGauges.Sage;
        DrawRaiseMpCard("sge", "Egeiro", settings.ColorMpBar, v => settings.ColorMpBar = v, settings.MpLowColor, v => settings.MpLowColor = v, Widgets.Default(settings).MpLowColor);
    }

    private void DrawRaiseMpCard(string key, string raise, bool colorMp, Action<bool> setColorMp, Vector4 lowColor, Action<Vector4> setLowColor, Vector4 originalColor)
    {
        Widgets.Card($"##card_gauge_{key}_mp", 5, () =>
        {
            Widgets.SectionLabel("MP bar");
            Check($"Color the MP bar while there is less than 2400 MP (what {raise} costs)##{key}_mpcolor", colorMp, setColorMp);

            ImGui.Spacing();
            Color($"Less than 2400 MP##{key}_mplow", lowColor, false, setLowColor, originalColor);
        });
    }

    internal void DrawWhiteMageBloodLiliesPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 24;
        var settings = plugin.Configuration.JobGauges.WhiteMage;

        Widgets.Card("##card_gauge_whm_blood", 14, () =>
        {
            Widgets.SectionLabel("Blood lilies");

            // One list instead of switches that contradict each other: the number on the lilies (the default), their own row of pips, or both.
            var mode = settings.BloodLilyMode;
            ImGui.SetNextItemWidth(320f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
            if (HudBarEditor.EnumCombo("Show blood lilies as", ref mode, value => value switch
            {
                WhiteMageBloodMode.Number => "Number on the lilies",
                WhiteMageBloodMode.Pips => "Pips",
                _ => "Pips and number"
            }))
            {
                settings.BloodLilyMode = mode;
                plugin.RequestSave();
            }

            if (mode != WhiteMageBloodMode.Pips)
            {
                ImGui.Spacing();

                var hideZero = settings.HideBloodZero;
                if (ImGui.Checkbox("Hide the number while there are no blood lilies##whm_hide_zero", ref hideZero))
                {
                    settings.HideBloodZero = hideZero;
                    plugin.RequestSave();
                }

                var colorMax = settings.ColorBloodNumberAtMax;
                if (ImGui.Checkbox("Change the color at the maximum stacks##whm_blood_max", ref colorMax))
                {
                    settings.ColorBloodNumberAtMax = colorMax;
                    plugin.RequestSave();
                }

                if (colorMax)
                {
                    var maxColor = settings.BloodNumberMaxColor;
                    if (Widgets.ColorSetting("Maximum stacks color", ref maxColor, ExtraPartSettings.DefaultMaxColor))
                    {
                        settings.BloodNumberMaxColor = maxColor;
                        plugin.RequestSave();
                    }
                }

                ImGui.PushID("bloodText");
                if (HudBarEditor.TextControls(settings.BloodText))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            if (mode != WhiteMageBloodMode.Number)
            {
                ImGui.Spacing();

                SizeControls("Blood lilies", plugin.JobGaugeSystem.BloodLilyElement.Layout);
                var bloodGap = settings.BloodLilyGapPx ?? settings.GapPx;
                if (ImGui.SliderInt("Space between blood lilies (px)", ref bloodGap, -1, 30))
                {
                    settings.BloodLilyGapPx = bloodGap;
                    plugin.RequestSave();
                }

                ImGui.Spacing();

                var blood = settings.BloodLilyColor;
                if (Widgets.ColorSetting("Blood lily color", ref blood, Widgets.Default(settings).BloodLilyColor))
                {
                    settings.BloodLilyColor = blood;
                    plugin.RequestSave();
                }
            }
        });
    }

    private void DrawLimitBreak(LimitBreakGaugeSettings settings, LayoutElement element, string id, string title)
    {
        Widgets.Card($"##card_gauge_{id}", 21, () =>
        {
            var enabled = settings.Enabled;
            if (ImGui.Checkbox($"Enabled##{id}", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }
            Widgets.EnabledHint();

            // The Limit Break of PvP is one single bar: it has no levels to write, no space between bars and no text.
            var single = id == "lbpvp";

            if (!single)
            {
                var showLevel = settings.ShowLevel;
                if (ImGui.Checkbox($"Write the level (LB1, LB2, LB3) when a bar is full##{id}", ref showLevel))
                {
                    settings.ShowLevel = showLevel;
                    plugin.RequestSave();
                }
            }

            ImGui.Spacing();

            SizeControls("Gauge", element.Layout);

            ImGui.Spacing();

            if (!single)
            {
                var gap = settings.GapPx;
                if (ImGui.SliderInt($"Space between bars (px)##{id}", ref gap, -1, 30))
                {
                    settings.GapPx = gap;
                    plugin.RequestSave();
                }

                ImGui.Spacing();

                ImGui.PushID("gaugeText");
                if (HudBarEditor.TextControls(settings.Text))
                    plugin.RequestSave();
                ImGui.PopID();

                ImGui.Spacing();
            }

            var fill = settings.FillColor;
            if (Widgets.ColorSetting($"{(single ? "Filling color" : "Filling bar color")}##{id}", ref fill, Widgets.Default(settings).FillColor))
            {
                settings.FillColor = fill;
                plugin.RequestSave();
            }

            var full = settings.FullColor;
            if (Widgets.ColorSetting($"{(single ? "Full color" : "Full bar color")}##{id}", ref full, Widgets.Default(settings).FullColor))
            {
                settings.FullColor = full;
                plugin.RequestSave();
            }

            var readyFrame = settings.ReadyFrameColor;
            if (Widgets.ColorSetting($"{(single ? "Border when full" : "Border of a full bar")}##{id}", ref readyFrame, Widgets.Default(settings).ReadyFrameColor))
            {
                settings.ReadyFrameColor = readyFrame;
                plugin.RequestSave();
            }

            if (HudBarEditor.BackgroundAndBorder($"bgbd2_{id}", "Empty bar color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    // The two pages of the Paladin on the Jobs page (one tab each).
    internal void DrawPaladinOathPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 19;
        DrawBarGauge("Paladin", "pld", plugin.Configuration.JobGauges.Paladin, plugin.JobGaugeSystem.PaladinElement, "Oath Gauge");
    }

    internal void DrawPaladinComboPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 19;
        DrawPaladinCombo(plugin.Configuration.JobGauges.Paladin);
    }

    internal void DrawReaperComboPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 39;
        DrawReaperCombo(plugin.Configuration.JobGauges.Reaper);
    }

    internal void DrawNinjaComboPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 30;
        DrawNinjaCombo(plugin.Configuration.JobGauges.Ninja);
    }

    // The combo pips of the Ninja (like the Dark Knight's): 3 after Spinning Edge, 2 after Death Blossom.
    private void DrawNinjaCombo(NinjaGaugeSettings settings)
    {
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_nin_combo", 11, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 for the single-target combo, 2 for the area combo)##nin_combo", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo##nin_combo_outline", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            Check("Start the combo pips from the right: the first step is the one on the right (all combos)##nin_combo_right", plugin.Configuration.JobGauges.ComboFromRight, v => plugin.Configuration.JobGauges.ComboFromRight = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.NinjaComboElement.Layout);
            Slider("Space between the combo pips (px)##nin_combo_gap", settings.ComboGapPx, 20, v => settings.ComboGapPx = v);
            ImGui.Spacing();

            Color("Pip color (Spinning Edge combo)##nin_combo_color", settings.ComboPipColor, false, v => settings.ComboPipColor = v, original.ComboPipColor);
            Color("Area combo pip color (Death Blossom, Hakke Mujinsatsu)##nin_aoe_color", settings.AoeColor, false, v => settings.AoeColor = v, original.AoeColor);
        });
    }

    internal void DrawDragoonComboPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 22;
        DrawDragoonCombo(plugin.Configuration.JobGauges.Dragoon);
    }

    // The combo pips of the Dragoon (like the Reaper's).
    private void DrawDragoonCombo(DragoonGaugeSettings settings)
    {
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_drg_combo", 11, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (up to 5 for the single-target combo, 3 for the area combo)", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            Check("Start the combo pips from the right: the first step is the one on the right (all combos)", plugin.Configuration.JobGauges.ComboFromRight, v => plugin.Configuration.JobGauges.ComboFromRight = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.DragoonComboElement.Layout);
            Slider("Space between the combo pips (px)", settings.ComboGapPx, 20, v => settings.ComboGapPx = v);
            ImGui.Spacing();

            var color = settings.ComboPipColor;
            if (Widgets.ColorSetting("Pip color (Vorpal Thrust line)##drg_combo", ref color, original.ComboPipColor))
            {
                settings.ComboPipColor = color;
                plugin.RequestSave();
            }

            // The other single-target line (Disembowel, Chaos Thrust, Wheeling Thrust): its pips have this color from the second step.
            var disembowelColor = settings.DisembowelColor;
            if (Widgets.ColorSetting("Pip color (Disembowel line)##drg_disembowel", ref disembowelColor, original.DisembowelColor))
            {
                settings.DisembowelColor = disembowelColor;
                plugin.RequestSave();
            }

            // The area combo (Doom Spike, Sonic Thrust, Coerthan Torment): three pips in another color.
            var aoeColor = settings.AoeColor;
            if (Widgets.ColorSetting("AoE pip color##drg_aoe", ref aoeColor, original.AoeColor))
            {
                settings.AoeColor = aoeColor;
                plugin.RequestSave();
            }
        });
    }

    // The combo pips of the Reaper (like the Paladin's).
    private void DrawReaperCombo(ReaperGaugeSettings settings)
    {
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_rpr_combo", 12, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 after Slice, 2 after Spinning Scythe, 2 with Soul Reaver or in Enshroud)", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            Check("Start the combo pips from the right: the first step is the one on the right (all combos)", plugin.Configuration.JobGauges.ComboFromRight, v => plugin.Configuration.JobGauges.ComboFromRight = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.ReaperComboElement.Layout);
            Slider("Space between the combo pips (px)", settings.ComboGapPx, 20, v => settings.ComboGapPx = v);
            ImGui.Spacing();

            var color = settings.ComboColor;
            if (Widgets.ColorSetting("Pip color##rpr_combo", ref color, original.ComboColor))
            {
                settings.ComboColor = color;
                plugin.RequestSave();
            }

            // The area combo (Spinning Scythe, Nightmare Scythe): two pips in another color.
            var aoeColor = settings.AoeColor;
            if (Widgets.ColorSetting("AoE pip color##rpr_aoe", ref aoeColor, original.AoeColor))
            {
                settings.AoeColor = aoeColor;
                plugin.RequestSave();
            }

            // Soul Reaver or Executioner: two pips, left Gallows and right Gibbet, the enhanced one lit (both when neither is).
            var reaverColor = settings.ReaverColor;
            if (Widgets.ColorSetting("Soul Reaver pip color##rpr_reaver", ref reaverColor, original.ReaverColor))
            {
                settings.ReaverColor = reaverColor;
                plugin.RequestSave();
            }

            // Enshrouded: the same two pips, left Cross Reaping and right Void Reaping, in another color.
            var enshroudColor = settings.EnshroudColor;
            if (Widgets.ColorSetting("Enshroud pip color##rpr_enshroud", ref enshroudColor, original.EnshroudColor))
            {
                settings.EnshroudColor = enshroudColor;
                plugin.RequestSave();
            }
        });
    }

    // The combo pips of the Paladin (like the Warrior's).
    private void DrawPaladinCombo(PaladinGaugeSettings settings)
    {
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_pld_combo", 13, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 after Fast Blade, 2 after Total Eclipse)", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            Check("Start the combo pips from the right: the first step is the one on the right (all combos)", plugin.Configuration.JobGauges.ComboFromRight, v => plugin.Configuration.JobGauges.ComboFromRight = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.PaladinComboElement.Layout);
            Slider("Space between the combo pips (px)", settings.ComboGapPx, 20, v => settings.ComboGapPx = v);
            ImGui.Spacing();

            Color("Pip color (Fast Blade combo)##pld_combo", settings.ComboPipColor, false, v => settings.ComboPipColor = v, original.ComboPipColor);
            Color("Area combo pip color (Total Eclipse, Prominence)##pld_aoe", settings.AoeColor, false, v => settings.AoeColor = v, original.AoeColor);
        });
    }

    // The small helpers of the healer cards.
    private void Check(string label, bool value, Action<bool> set)
    {
        if (ImGui.Checkbox(label, ref value))
        {
            set(value);
            plugin.RequestSave();
        }
    }

    private void Slider(string label, int value, int max, Action<int> set)
    {
        if (ImGui.SliderInt(label, ref value, -1, max))
        {
            set(value);
            plugin.RequestSave();
        }
    }

    private void Color(string label, Vector4 value, bool alpha, Action<Vector4> set, Vector4 original)
    {
        if (Widgets.ColorSetting(label, ref value, original, alpha))
        {
            set(value);
            plugin.RequestSave();
        }
    }

    private void DrawScholar(ScholarGaugeSettings settings)
    {
        Widgets.Card("##card_gauge_sch", 22, () =>
        {
            Widgets.SectionLabel("Aetherflow, Faerie Gauge");

            Check("Enabled##sch", settings.Enabled, v => settings.Enabled = v);
            Widgets.EnabledHint();
            Check("Write the Faerie Gauge (or the seconds of the Seraph) on the bar##sch", settings.ShowNumber, v => settings.ShowNumber = v);

            ImGui.Spacing();
            SizeControls("Aetherflow", plugin.JobGaugeSystem.AetherflowElement.Layout);
            SizeControls("Faerie Gauge", plugin.JobGaugeSystem.FaerieElement.Layout);

            ImGui.Spacing();
            Slider("Space between pips (px)##sch", settings.GapPx, 20, v => settings.GapPx = v);
            ImGui.Spacing();
            ImGui.PushID("schText");
            if (HudBarEditor.TextControls(settings.Text))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();
            Color("Aetherflow color##sch", settings.AetherflowColor, false, v => settings.AetherflowColor = v, Widgets.Default(settings).AetherflowColor);
            Color("Faerie Gauge color##sch", settings.FaerieColor, false, v => settings.FaerieColor = v, Widgets.Default(settings).FaerieColor);
            Color("Seraph color##sch", settings.SeraphColor, false, v => settings.SeraphColor = v, Widgets.Default(settings).SeraphColor);
            if (HudBarEditor.BackgroundAndBorder("bgbd5", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    private void DrawAstrologian(AstrologianGaugeSettings settings)
    {
        Widgets.Card("##card_gauge_ast", 20, () =>
        {
            Widgets.SectionLabel("Cards, Crown card");

            Check("Enabled##ast", settings.Enabled, v => settings.Enabled = v);
            Widgets.EnabledHint();
            Check("Show the Crown card (Lord or Lady of Crowns)##ast", settings.ShowCrown, v => settings.ShowCrown = v);

            ImGui.Spacing();
            SizeControls("Cards", plugin.JobGaugeSystem.CardsElement.Layout);
            SizeControls("Crown card", plugin.JobGaugeSystem.CrownElement.Layout);

            ImGui.Spacing();
            Slider("Space between cards (px)##ast", settings.GapPx, 20, v => settings.GapPx = v);
            ImGui.Spacing();
            Color("Astral Draw color##ast", settings.AstralColor, false, v => settings.AstralColor = v, Widgets.Default(settings).AstralColor);
            Color("Umbral Draw color##ast", settings.UmbralColor, false, v => settings.UmbralColor = v, Widgets.Default(settings).UmbralColor);
            Color("Lord of Crowns color##ast", settings.LordColor, false, v => settings.LordColor = v, Widgets.Default(settings).LordColor);
            Color("Lady of Crowns color##ast", settings.LadyColor, false, v => settings.LadyColor = v, Widgets.Default(settings).LadyColor);
            if (HudBarEditor.BackgroundAndBorder("bgbd6", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    // The page of a job with a generic gauge (melee, physical ranged and casters): the same controls for all of them, one block for each row.
    /// <summary>The only switch of the Rattling Coil row of the Viper (the Jobs page draws it where the Show of the other rows is): hidden, the pips, a number on the Serpent Offering bar, or both.
    /// The number and the pips only differ from the level of the Serpent Offering bar; before it the pips are what there is.</summary>
    internal void DrawCoilMode()
    {
        var partSettings = plugin.Configuration.JobGauges.Extra.For("VPR").Part("coil");
        string[] names = { "Hidden", "Pips", "Number on the Serpent Offering bar", "Pips and number" };
        var current = !partSettings.Show ? 0 : partSettings.CoilMode switch { VprCoilMode.Pips => 1, VprCoilMode.Number => 2, _ => 3 };

        ImGui.SetNextItemWidth(320f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("Show Rattling Coil as##vpr_coil_mode", names[current]))
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (!ImGui.Selectable(names[i], i == current))
                    continue;

                partSettings.Show = i != 0;
                if (i != 0)
                    partSettings.CoilMode = i == 1 ? VprCoilMode.Pips : i == 2 ? VprCoilMode.Number : VprCoilMode.Both;

                plugin.RequestSave();
            }

            ImGui.EndCombo();
        }
    }

    /// <summary>How the Umbral Hearts and the Polyglot rows of the Black Mage are shown: the pips, a number on the MP bar, a number on the Astral Fire / Umbral Ice bar, or both (the Show switch of the row is the usual one).</summary>
    internal void DrawBlackMageNumberMode(string partId, string label)
    {
        var partSettings = plugin.Configuration.JobGauges.Extra.For("BLM").Part(partId);
        string[] names = { "Pips", "Number on the MP bar", "Number on the Astral Fire / Umbral Ice bar", "Pips and number" };
        var current = partSettings.NumberMode switch { PartNumberMode.Pips => 0, PartNumberMode.NumberOnMana => 1, PartNumberMode.Number => 2, _ => 3 };

        ImGui.SetNextItemWidth(320f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo($"Show {label} as##blm_number_{partId}", names[current]))
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (!ImGui.Selectable(names[i], i == current))
                    continue;

                partSettings.NumberMode = i == 0 ? PartNumberMode.Pips : i == 1 ? PartNumberMode.NumberOnMana : i == 2 ? PartNumberMode.Number : PartNumberMode.Both;
                plugin.RequestSave();
            }

            ImGui.EndCombo();
        }
    }

    // The options of the number of the Umbral Hearts or the Polyglot (shown when the row is a number, or pips and number).
    private void DrawBlackMageNumberOptions(string id, string partId, ExtraPartSettings partSettings)
    {
        ImGui.Spacing();
        Widgets.SectionLabel("Number");
        Check($"Hide the number while there are none##{id}{partId}hidenum0", partSettings.HideNumberZero, v => partSettings.HideNumberZero = v);

        if (partId == "polyglot")
        {
            Check($"Change the color at the maximum stacks##{id}{partId}maxnum", partSettings.NumberColorAtMax, v => partSettings.NumberColorAtMax = v);
            if (partSettings.NumberColorAtMax)
                Color($"Maximum stacks color##{id}{partId}maxnumcolor", partSettings.NumberMaxColor, false, v => partSettings.NumberMaxColor = v, ExtraPartSettings.DefaultMaxColor);
        }

        ImGui.PushID($"{id}{partId}NumberText");
        if (HudBarEditor.TextControls(partSettings.NumberText))
            plugin.RequestSave();
        ImGui.PopID();
    }

    /// <summary>The settings of ONE row of a generic gauge (size, space between pips and colours), for the Jobs page. Its switch is on the list.</summary>
    internal void DrawGaugePart(uint jobId, string partId)
    {
        plugin.JobGaugeSystem.PreviewJobId = jobId;

        if (!ExtraGauges.ByJob.TryGetValue(jobId, out var def))
            return;

        var index = Array.FindIndex(def.Parts, p => p.Id == partId);
        if (index < 0)
            return;

        var part = def.Parts[index];
        var settings = plugin.Configuration.JobGauges.Extra.For(def.Abbr);
        var partSettings = settings.Part(part.Id);
        var id = def.Abbr.ToLowerInvariant();
        var element = plugin.JobGaugeSystem.ElementsOf(def.Abbr)[index];

        var blackMageNumber = def.Abbr == "BLM" && (part.Id == "hearts" || part.Id == "polyglot");
        var numberOnly = blackMageNumber && (partSettings.NumberMode == PartNumberMode.NumberOnMana || (partSettings.NumberMode == PartNumberMode.Number && settings.Part("element").Show));
        var soulOnBar = def.Abbr == "BLM" && part.Id == "soul" && partSettings.OnElementBar && settings.Part("element").Show;

        Widgets.Card($"##card_part_{id}{part.Id}", (numberOnly ? 22 : 30 + part.Colors.Length * 2 + (blackMageNumber && partSettings.NumberMode == PartNumberMode.Both ? 22 : 0)) + (part.Id == "sight" || (part.Id == "ogcd" && def.Abbr == "VPR") || (part.Id == "fury" && def.Abbr == "MNK") ? 2 : 0) + (part.Id == "offering" && def.Abbr == "VPR" ? 26 : 0) + (part.Id == "soul" && def.Abbr == "BLM" ? 22 : 0) + (part.Id == "element" && def.Abbr == "BLM" && settings.Part("soul").Show && settings.Part("soul").OnElementBar ? 22 : 0), () =>
        {
            // Only a number: the row does not exist (the number is on the Astral Fire / Umbral Ice bar), so its size and colours are not offered.
            if (numberOnly)
            {
                DrawBlackMageNumberOptions(id, part.Id, partSettings);
                return;
            }

            // The Astral Soul can be drawn on the Astral Fire bar while you are in Astral Fire (its own row is then not there).
            if (def.Abbr == "BLM" && part.Id == "soul")
                Check($"Show it on the Astral Fire bar while in Astral Fire##{id}{part.Id}onbar", partSettings.OnElementBar, v => partSettings.OnElementBar = v);

            // The Astral Fire stacks as a number while this bar is drawing the Astral Soul: only offered when the Soul is set to be drawn here.
            if (def.Abbr == "BLM" && part.Id == "element" && settings.Part("soul").Show && settings.Part("soul").OnElementBar)
            {
                Check($"Show the Astral Fire stacks while the Astral Soul is shown here##{id}{part.Id}firestacks", partSettings.FireStacksOnSoul, v => partSettings.FireStacksOnSoul = v);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("While this bar shows the Astral Soul, the Astral Fire stacks are hidden.\nThis writes them as a number in the middle when they are not 3 (1 or 2).");
            }

            // The Astral Soul on the Astral Fire bar has no row of its own: the size is the one of that bar.
            if (soulOnBar)
                ImGui.TextDisabled("Drawn on the Astral Fire bar: its size is the one of that bar.");
            else
                SizeControls(part.Label, element.Layout);

            // Only the rows of pips or slots have space between their parts (the bars do not).
            if (def.Sample.FirstOrDefault(p => p.Id == part.Id)?.Kind != GaugePartKind.Bar)
                Slider($"Space between pips (px)##{id}{part.Id}gap", partSettings.GapPx ?? settings.GapPx, 20, v => partSettings.GapPx = v);

            // The Vipersight: swap the places of the two pips of every pair.
            if (part.Id == "sight")
                Check($"Swap left and right##{id}{part.Id}swap", partSettings.SwapSides, v => partSettings.SwapSides = v);

            // The Viper's row of coils: reverse the order of Serpent's Tail, Twinfang and Twinblood when they light up.
            if (part.Id == "ogcd" && def.Abbr == "VPR")
                Check($"Reverse the order of Serpent's Tail, Twinfang and Twinblood##{id}{part.Id}swap", partSettings.SwapSides, v => partSettings.SwapSides = v);

            // The Summoner's primals: reverse the order (Garuda first, Ifrit last).
            if (part.Id == "primals" && def.Abbr == "SMN")
                Check($"Reverse the order (Garuda first, Ifrit last)##{id}{part.Id}swap", partSettings.SwapSides, v => partSettings.SwapSides = v);

            // The Monk's Fury stacks: reverse the order (Coeurl's first, Opo-opo's last).
            if (part.Id == "fury" && def.Abbr == "MNK")
                Check($"Reverse the order (Coeurl first, Opo-opo last)##{id}{part.Id}swap", partSettings.SwapSides, v => partSettings.SwapSides = v);

            // A row with a refresh warning (the DoTs): from how many seconds left the bar changes colour (and where its mark is).
            if (part.WarnSeconds > 0f)
            {
                var warn = (int)MathF.Round(partSettings.WarnSeconds ?? part.WarnSeconds);
                if (ImGui.SliderInt($"Change colour at (seconds left)##{id}{part.Id}warn", ref warn, 1, 30))
                {
                    partSettings.WarnSeconds = warn;
                    plugin.RequestSave();
                }
            }

            for (var c = 0; c < part.Colors.Length; c++)
            {
                var colorIndex = c;
                Color($"{part.ColorNames[c]} color##{id}{part.Id}{c}", settings.ColorOf(part, c), false, v => partSettings.Colors[colorIndex] = v, part.Colors[c]);
            }

            // The look of this row alone: the writing on it (only the rows that have some: the bars), its background and its border (and the marks, if it has any).
            ImGui.Spacing();
            var sample = def.Sample.FirstOrDefault(p => p.Id == part.Id);
            if (sample is null || sample.Kind == GaugePartKind.Bar || sample.Text is not null)
            {
                ImGui.PushID($"{id}{part.Id}Text");
                if (HudBarEditor.TextControls(partSettings.Text))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            // The Serpent Offering bar has a second text: the seconds of Ready to Reawaken.
            if (part.Id == "offering" && def.Abbr == "VPR")
            {
                ImGui.Spacing();
                Widgets.SectionLabel("Ready to Reawaken (seconds left)");
                ImGui.PushID($"{id}{part.Id}Text2");
                if (HudBarEditor.TextControls(partSettings.Text2))
                    plugin.RequestSave();
                ImGui.PopID();

                ImGui.Spacing();
                Widgets.SectionLabel("Rattling Coil (stacks)");
                Check($"Hide the number while there are no stacks##{id}{part.Id}hidecoil0", partSettings.HideCoilZero, v => partSettings.HideCoilZero = v);
                Check($"Change the color at the maximum stacks##{id}{part.Id}maxcoil", partSettings.ColorAtMax, v => partSettings.ColorAtMax = v);
                if (partSettings.ColorAtMax)
                    Color($"Maximum stacks color##{id}{part.Id}maxcolor", partSettings.MaxColor, false, v => partSettings.MaxColor = v, ExtraPartSettings.DefaultMaxColor);
                ImGui.PushID($"{id}{part.Id}Text3");
                if (HudBarEditor.TextControls(partSettings.Text3))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            // Umbral Hearts and Polyglot with "Pips and number": the number sits on the pips.
            if (blackMageNumber && partSettings.NumberMode == PartNumberMode.Both)
                DrawBlackMageNumberOptions(id, part.Id, partSettings);

            // The Soul Voice bar has a number of its own: the codas (it is only there when there is one).
            if (part.Id == "soulvoice" && def.Abbr == "BRD")
            {
                ImGui.Spacing();
                Widgets.SectionLabel("Codas (number)");
                ImGui.PushID($"{id}{part.Id}Text3");
                if (HudBarEditor.TextControls(partSettings.Text3))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            ImGui.Spacing();
            if (HudBarEditor.BackgroundAndBorder($"bgbd7_{id}{part.Id}", "Background color", "Border color",
                partSettings.CustomBackground, partSettings.BackgroundColor, onBg => partSettings.CustomBackground = onBg, colBg => partSettings.BackgroundColor = colBg,
                partSettings.CustomBorder, partSettings.BorderColor, onBd => partSettings.CustomBorder = onBd, colBd => partSettings.BorderColor = colBd))
                plugin.RequestSave();

            if (part.Marks is not null)
                Check($"Show a mark on the bar (where a spender can be used)##{id}{part.Id}showmarks", partSettings.ShowMarks, v => partSettings.ShowMarks = v);

            if (part.Marks is not null || part.WarnSeconds > 0f)
                Color($"Mark color##{id}{part.Id}mk", partSettings.MarkColor, true, v => partSettings.MarkColor = v, Widgets.Default(partSettings).MarkColor);
        });
    }

    private void DrawSage(SageGaugeSettings settings)
    {
        Widgets.Card("##card_gauge_sge", 22, () =>
        {
            Widgets.SectionLabel("Addersgall, Addersting");

            Check("Enabled##sge", settings.Enabled, v => settings.Enabled = v);
            Widgets.EnabledHint();
            Check("Show the Addersting##sge", settings.ShowAddersting, v => settings.ShowAddersting = v);
            Check("Show the seconds until the next Addersgall##sge", settings.ShowTimer, v => settings.ShowTimer = v);

            ImGui.Spacing();
            SizeControls("Addersgall", plugin.JobGaugeSystem.AddersgallElement.Layout);
            SizeControls("Addersting", plugin.JobGaugeSystem.AdderstingElement.Layout);

            ImGui.Spacing();
            Slider("Space between pips (px)##sge", settings.GapPx, 20, v => settings.GapPx = v);
            ImGui.Spacing();
            ImGui.PushID("sgeText");
            if (HudBarEditor.TextControls(settings.Text))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();
            Color("Addersgall color##sge", settings.AddersgallColor, false, v => settings.AddersgallColor = v, Widgets.Default(settings).AddersgallColor);
            Color("Addersting color##sge", settings.AdderstingColor, false, v => settings.AdderstingColor = v, Widgets.Default(settings).AdderstingColor);
            if (HudBarEditor.BackgroundAndBorder("bgbd8", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    private void DrawGunbreaker(GunbreakerGaugeSettings settings)
    {
        const string id = "gnb";
        Widgets.Card("##card_gauge_gnb", 12, () =>
        {
            Widgets.SectionLabel("Cartridges");

            var enabled = settings.Enabled;
            if (ImGui.Checkbox($"Enabled##{id}", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }
            Widgets.EnabledHint();

            ImGui.Spacing();

            SizeControls("Cartridges", plugin.JobGaugeSystem.GunbreakerElement.Layout);

            ImGui.Spacing();

            var gap = settings.GapPx;
            if (ImGui.SliderInt($"Space between cartridges (px)##{id}", ref gap, -1, 30))
            {
                settings.GapPx = gap;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            var color = settings.CartridgeColor;
            if (Widgets.ColorSetting($"Cartridge color##{id}", ref color, Widgets.Default(settings).CartridgeColor))
            {
                settings.CartridgeColor = color;
                plugin.RequestSave();
            }

            if (HudBarEditor.BackgroundAndBorder($"bgbd3_{id}", "Empty cartridge color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    // The Dark Knight: one page each (combo, MP bar, Darkside bar, Blood Gauge) on the Jobs page; the old Gauge page shows them in the same order.
    private void DrawDarkKnight(DarkKnightGaugeSettings settings)
    {
        DrawDarkKnightCombo(settings);
        DrawDarkKnightMpPage();
        DrawDarkKnightDarkside(settings);
        DrawDarkKnightBlood(settings);
    }

    internal void DrawDarkKnightComboPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 32;
        DrawDarkKnightCombo(plugin.Configuration.JobGauges.DarkKnight);
    }

    internal void DrawDarkKnightBloodPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 32;
        DrawDarkKnightBlood(plugin.Configuration.JobGauges.DarkKnight);
    }

    internal void DrawDarkKnightDarksidePage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 32;
        DrawDarkKnightDarkside(plugin.Configuration.JobGauges.DarkKnight);
    }

    // The MP bar of the Dark Knight: marks every 3000 MP and a color while there is less than that (the bar itself is on the Frames page).
    internal void DrawDarkKnightMpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 32;
        var settings = plugin.Configuration.JobGauges.DarkKnight;
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_drk_mp", 8, () =>
        {
            Widgets.SectionLabel("MP bar");
            Check("Marks on the MP bar every 3000 MP (what Edge of Shadow, Flood of Shadow and The Blackest Night cost)##drk_mpmarks", settings.ShowMpMarks, v => settings.ShowMpMarks = v);
            Check("Color the MP bar while there is less than 3000 MP##drk_mpcolor", settings.ColorMpBar, v => settings.ColorMpBar = v);
            Check("Color the MP bar from 9000 MP up (about to cap)##drk_mpovercap", settings.ColorMpOvercap, v => settings.ColorMpOvercap = v);

            ImGui.Spacing();
            Color("Less than 3000 MP##drk_mplow", settings.MpLowColor, false, v => settings.MpLowColor = v, original.MpLowColor);
            Color("9000 MP or more##drk_mpovercapcolor", settings.MpOvercapColor, false, v => settings.MpOvercapColor = v, original.MpOvercapColor);
        });
    }

    // The combo pips of the Dark Knight (like the Paladin's): 3 after Hard Slash, 2 after Unleash.
    private void DrawDarkKnightCombo(DarkKnightGaugeSettings settings)
    {
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_drk_combo", 13, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 after Hard Slash, 2 after Unleash)##drk_combo", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo##drk_combo_outline", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            Check("Start the combo pips from the right: the first step is the one on the right (all combos)##drk_combo_right", plugin.Configuration.JobGauges.ComboFromRight, v => plugin.Configuration.JobGauges.ComboFromRight = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.DarkComboElement.Layout);
            Slider("Space between the combo pips (px)##drk_combo_gap", settings.ComboGapPx, 20, v => settings.ComboGapPx = v);
            ImGui.Spacing();

            Color("Pip color (Hard Slash combo)##drk_combo_color", settings.ComboPipColor, false, v => settings.ComboPipColor = v, original.ComboPipColor);
            Color("Area combo pip color (Unleash, Stalwart Soul)##drk_aoe_color", settings.AoeColor, false, v => settings.AoeColor = v, original.AoeColor);
        });
    }

    // The Blood Gauge: a bar (Bloodspiller and Quietus cost 50 and 50; it appears once Bloodspiller is learned).
    private void DrawDarkKnightBlood(DarkKnightGaugeSettings settings)
    {
        const string id = "drk";
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_drk_blood", 20, () =>
        {
            Widgets.SectionLabel("Blood Gauge");

            Check("Enabled##drk_on", settings.Enabled, v => settings.Enabled = v);
            Widgets.EnabledHint();
            Check("Show the number on the Blood bar##drk_number", settings.ShowNumber, v => settings.ShowNumber = v);
            Check("Show a mark at 50##drk_mark", settings.ShowThreshold, v => settings.ShowThreshold = v);
            Check("Change color from 50 up (a spender is ready)##drk_ready", settings.HighlightWhenReady, v => settings.HighlightWhenReady = v);

            ImGui.Spacing();
            SizeControls("Blood bar", plugin.JobGaugeSystem.DarkBloodElement.Layout);

            ImGui.Spacing();
            ImGui.TextColored(Theme.TextMuted, "Blood bar number");
            ImGui.PushID("gaugeText");
            if (HudBarEditor.TextControls(settings.Text))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();

            Color("Blood color##drk_bar", settings.BarColor, false, v => settings.BarColor = v, original.BarColor);
            Color("Blood color from 50 up##drk_barready", settings.ReadyColor, false, v => settings.ReadyColor = v, original.ReadyColor);
            if (HudBarEditor.BackgroundAndBorder($"bgbd9_{id}", "Empty bar color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
            Color("Mark color##drk_markcolor", settings.ThresholdColor, true, v => settings.ThresholdColor = v, original.ThresholdColor);
        });
    }

    // The Darkside bar: the time left of Darkside, with Dark Arts as its frame and the seconds of Living Shadow.
    private void DrawDarkKnightDarkside(DarkKnightGaugeSettings settings)
    {
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_drk_darkside", 22, () =>
        {
            Widgets.SectionLabel("Darkside");

            Check("Show the Darkside bar (the Darkside is tracked in the Rotation row by default)##drk_darkside", settings.ShowDarksideBar, v => settings.ShowDarksideBar = v);
            Check("Show the seconds on the Darkside bar##drk_darkside_secs", settings.ShowDarksideSeconds, v => settings.ShowDarksideSeconds = v);
            Check("Frame the Darkside bar while Dark Arts is active##drk_darkarts", settings.ShowDarkArts, v => settings.ShowDarkArts = v);
            Check("Show the seconds of Living Shadow on the Darkside bar##drk_shadow", settings.ShowLivingShadow, v => settings.ShowLivingShadow = v);

            ImGui.Spacing();
            SizeControls("Darkside bar", plugin.JobGaugeSystem.DarksideElement.Layout);

            if (settings.ShowDarksideSeconds)
            {
                ImGui.Spacing();
                ImGui.TextColored(Theme.TextMuted, "Darkside bar seconds");
                ImGui.PushID("darksideText");
                if (HudBarEditor.TextControls(settings.DarksideText))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            if (settings.ShowLivingShadow)
            {
                ImGui.Spacing();
                ImGui.TextColored(Theme.TextMuted, "Living Shadow seconds");
                ImGui.PushID("livingShadowText");
                if (HudBarEditor.TextControls(settings.LivingShadowText, original.LivingShadowText.Color))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            ImGui.Spacing();

            Color("Darkside color##drk_darksidecolor", settings.DarksideColor, false, v => settings.DarksideColor = v, original.DarksideColor);
            Color("Dark Arts frame color##drk_darkartscolor", settings.DarkArtsColor, false, v => settings.DarkArtsColor = v, original.DarkArtsColor);
        });
    }

    // The Red Mage is one tab each on the Jobs page (see JobsEditor.BuildItems): the mana bars (what they share, then the Black Mana bar and the White Mana bar) and the Mana Stacks.
    private void RedMageCheck(string label, bool value, Action<bool> set)
    {
        if (ImGui.Checkbox($"{label}##rdm", ref value))
        {
            set(value);
            plugin.RequestSave();
        }
    }

    private void RedMagePick(string label, Vector4 value, bool alpha, Action<Vector4> set, Vector4 original)
    {
        if (Widgets.ColorSetting($"{label}##rdm", ref value, original, alpha))
        {
            set(value);
            plugin.RequestSave();
        }
    }

    // Each mana bar has its own number (place, size, color). The first time, the Black Mana one is a copy of the White Mana one, so nothing moves.
    private void RedMageSeparateBlackText(RedMageGaugeSettings settings)
    {
        if (settings.SeparateBlackText)
            return;

        var from = settings.Text;
        var to = settings.BlackText;
        to.Enabled = from.Enabled;
        to.Anchor = from.Anchor;
        to.OffsetX = from.OffsetX;
        to.OffsetY = from.OffsetY;
        to.TextSize = from.TextSize;
        to.CustomColor = from.CustomColor;
        to.Color = from.Color;
        settings.SeparateBlackText = true;
        plugin.RequestSave();
    }

    // The Mana bars tab: what both bars share (the numbers, the mark, the colors of the melee combo, the color of the mana that is ahead, the background and the border), then each bar
    // (Black Mana first, the one the Red Mage learns first, then White Mana).
    internal void DrawRedMageBarsPage()
    {
        DrawRedMageSharedCard();
        DrawRedMageManaPage(false);
        DrawRedMageManaPage(true);
    }

    private void DrawRedMageSharedCard()
    {
        plugin.JobGaugeSystem.PreviewJobId = 35;
        var settings = plugin.Configuration.JobGauges.RedMage;
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_rdm_bars", 12, () =>
        {
            Widgets.SectionLabel("Mana bars");
            RedMageCheck("Show the number on the bars", settings.ShowNumbers, v => settings.ShowNumbers = v);
            RedMageCheck("Show a mark on each bar where it has the mana for the melee combo", settings.ShowThreshold, v => settings.ShowThreshold = v);
            RedMageCheck("Change the color of a bar when it has the mana for the melee combo", settings.ColorWhenReady, v => settings.ColorWhenReady = v);
            RedMageCheck("Same color on both bars when the gap grows too large (the color of the lower mana)", settings.ColorWhenAhead, v => settings.ColorWhenAhead = v);

            ImGui.Spacing();

            RedMagePick("Mark color", settings.ThresholdColor, true, v => settings.ThresholdColor = v, original.ThresholdColor);
            if (HudBarEditor.BackgroundAndBorder("bgbd10_rdm", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    // One of the two bars: its size, its number, its color and the glow color for when it is the one that is ahead.
    internal void DrawRedMageManaPage(bool white)
    {
        plugin.JobGaugeSystem.PreviewJobId = 35;
        var settings = plugin.Configuration.JobGauges.RedMage;
        var original = Widgets.Default(settings);
        RedMageSeparateBlackText(settings);

        var name = white ? "White Mana" : "Black Mana";
        Widgets.Card(white ? "##card_gauge_rdm_white" : "##card_gauge_rdm_black", 9, () =>
        {
            // One title for the whole card: the size, the number and the colors of the bar, one after the other.
            Widgets.SectionLabel($"{name} Bar");
            SizeControls(name, white ? plugin.JobGaugeSystem.RedWhiteElement.Layout : plugin.JobGaugeSystem.RedBlackElement.Layout);
            ImGui.PushID(white ? "gaugeTextWhite" : "gaugeTextBlack");
            if (HudBarEditor.TextControls(white ? settings.Text : settings.BlackText))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();

            if (white)
            {
                RedMagePick("White Mana color", settings.WhiteColor, false, v => settings.WhiteColor = v, original.WhiteColor);
                RedMagePick("Color with the mana for the melee combo", settings.WhiteReadyColor, false, v => settings.WhiteReadyColor = v, original.WhiteReadyColor);
            }
            else
            {
                RedMagePick("Black Mana color", settings.BlackColor, false, v => settings.BlackColor = v, original.BlackColor);
                RedMagePick("Color with the mana for the melee combo", settings.BlackReadyColor, false, v => settings.BlackReadyColor = v, original.BlackReadyColor);
            }
        });
    }

    // The Mana Stacks (from level 68): size, space between them and color. The switch of the tab is "Show the Mana Stacks".
    internal void DrawRedMageStacksPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 35;
        var settings = plugin.Configuration.JobGauges.RedMage;
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_rdm_stacks", 10, () =>
        {
            Widgets.SectionLabel("Mana Stacks");
            SizeControls("Mana Stacks", plugin.JobGaugeSystem.RedStackElement.Layout);

            var gap = settings.GapPx;
            if (ImGui.SliderInt("Space between stacks (px)##rdm_stacks", ref gap, -1, 30))
            {
                settings.GapPx = gap;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            RedMageCheck("Tell what to press: the color of the lower mana with three stacks (Verflare or Verholy), and a countdown of Scorch and Resolution", settings.StackHints, v => settings.StackHints = v);

            RedMagePick("Mana Stack color (while they are earned)", settings.StackColor, false, v => settings.StackColor = v, original.StackColor);

            RedMageCheck("Show the free steps of Manafication (Magicked Swordplay): the three stacks in their own color, one less with each step", settings.SwordplayStacks, v => settings.SwordplayStacks = v);
            RedMagePick("Magicked Swordplay color", settings.SwordplayColor, false, v => settings.SwordplayColor = v, original.SwordplayColor);
        });
    }

    // The MP bar of the Red Mage: it turns red below 2400 MP (the cost of Verraise). The bar itself is on the Frames page.
    internal void DrawRedMageMpPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 35;
        var settings = plugin.Configuration.JobGauges.RedMage;
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_rdm_mp", 5, () =>
        {
            Widgets.SectionLabel("MP bar");
            Check("Color the MP bar while there is less than 2400 MP (what Verraise costs)##rdm_mpcolor", settings.ColorMpBar, v => settings.ColorMpBar = v);

            ImGui.Spacing();
            Color("Less than 2400 MP##rdm_mplow", settings.MpLowColor, false, v => settings.MpLowColor = v, original.MpLowColor);
        });
    }

    // The pages of the Warrior on the Jobs page, one tab each (see JobsEditor.BuildItems).
    internal void DrawWarriorBeastPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 21;
        DrawBarGauge("Warrior", "war", plugin.Configuration.JobGauges.Warrior, plugin.JobGaugeSystem.WarriorElement, "Beast Gauge", extra: () => DrawWarriorBeastExtras(plugin.Configuration.JobGauges.Warrior), extraRows: 11);
    }

    /// <param name="part">"release" or "combo".</param>
    internal void DrawWarriorPage(string part)
    {
        plugin.JobGaugeSystem.PreviewJobId = 21;
        DrawWarriorExtras(plugin.Configuration.JobGauges.Warrior, part);
    }

    // The Warrior is drawn as one card per piece, each with its own settings: the Beast Gauge (its flash is inside that card, see
    // DrawWarriorBeastExtras), the Inner Release pips and the combo pips. With <only> just that card is drawn.
    private void DrawWarriorExtras(WarriorGaugeSettings settings, string? only = null)
    {
        const string id = "warx";
        var original = Widgets.Default(settings);

        void Check(string label, bool value, Action<bool> set)
        {
            if (ImGui.Checkbox($"{label}##{id}", ref value))
            {
                set(value);
                plugin.RequestSave();
            }
        }

        void Pick(string label, Vector4 value, Action<Vector4> set, Vector4 defaultValue)
        {
            if (Widgets.ColorSetting($"{label}##{id}", ref value, defaultValue))
            {
                set(value);
                plugin.RequestSave();
            }
        }

        void Slider(string label, int value, int min, int max, Action<int> set)
        {
            if (ImGui.SliderInt($"{label}##{id}", ref value, min, max))
            {
                set(value);
                plugin.RequestSave();
            }
        }

        if (only is null or "release")
        Widgets.Card("##card_gauge_war_release", 17, () =>
        {
            Widgets.SectionLabel("Inner Release");
            Check("Show Inner Release", settings.ShowInnerRelease, v => settings.ShowInnerRelease = v);

            // One list: the pips (the default), the number of stacks, or both.
            var mode = settings.InnerReleaseMode;
            ImGui.SetNextItemWidth(320f * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale);
            if (HudBarEditor.EnumCombo("Show Inner Release as##warrelease", ref mode, value => value switch
            {
                WarriorReleaseMode.Pips => "Pips",
                WarriorReleaseMode.Number => "Number on the Beast Gauge",
                _ => "Pips and number"
            }))
            {
                settings.InnerReleaseMode = mode;
                plugin.RequestSave();
            }

            ImGui.Spacing();
            // With the number only there is no row: the number sits on the Beast Gauge (its size is on its own tab).
            if (mode != WarriorReleaseMode.Number)
                SizeControls("Inner Release", plugin.JobGaugeSystem.WarriorReleaseElement.Layout);

            if (mode != WarriorReleaseMode.Number)
            {
                Slider("Space between the pips (px)", settings.InnerReleaseGapPx, -1, 20, v => settings.InnerReleaseGapPx = v);
                ImGui.Spacing();
                Pick("Pip color", settings.InnerReleaseColor, v => settings.InnerReleaseColor = v, original.InnerReleaseColor);
            }

            if (mode != WarriorReleaseMode.Pips)
            {
                ImGui.Spacing();
                Check("Hide the number while there are no stacks", settings.HideInnerReleaseZero, v => settings.HideInnerReleaseZero = v);
                ImGui.PushID("releaseText");
                if (HudBarEditor.TextControls(settings.InnerReleaseText))
                    plugin.RequestSave();
                ImGui.PopID();
            }
        });

        if (only is null or "combo")
        Widgets.Card("##card_gauge_war_combo", 13, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 after Heavy Swing, 2 after Overpower)", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            Check("Start the combo pips from the right: the first step is the one on the right (all combos)", plugin.Configuration.JobGauges.ComboFromRight, v => plugin.Configuration.JobGauges.ComboFromRight = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.WarriorComboElement.Layout);
            Slider("Space between the combo pips (px)", settings.ComboGapPx, -1, 20, v => settings.ComboGapPx = v);
            ImGui.Spacing();
            Pick("Pip color (Heavy Swing combo)", settings.ComboColor, v => settings.ComboColor = v, original.ComboColor);
            Pick("Area combo pip color (Overpower, Mythril Tempest)", settings.AoeColor, v => settings.AoeColor = v, original.AoeColor);
        });
    }

    /// <summary>The colors of the Black Mage's MP bar when the MP no longer reaches for Fire or Flare (the bar itself is on the Frames page).</summary>
    internal void DrawBlackMageMpBar()
    {
        var settings = plugin.Configuration.JobGauges.BlackMage;

        Widgets.Card("##card_gauge_blm_mp", 13, () =>
        {
            // The MP bar shows its states one after the other while this page is open (out of combat). In order of cost: Fire II, Fire, Flare / Despair.
            BlackMageMp.PreviewAt = Environment.TickCount64;

            Color("Not enough for Fire II / High Fire II##blmmpa", settings.MpAreaColor, false, c => settings.MpAreaColor = c, new Vector4(0.98f, 0.75f, 0.20f, 1f));
            Color("Not enough for Fire##blmmpw", settings.MpWarningColor, false, c => settings.MpWarningColor = c, new Vector4(0.97f, 0.52f, 0.18f, 1f));
            Color("Not enough for Flare / Despair##blmmpe", settings.MpEmptyColor, false, c => settings.MpEmptyColor = c, new Vector4(0.92f, 0.22f, 0.22f, 1f));
        });
    }

    private static void PushMutedText() => ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);

    // What goes inside the card of the Beast Gauge: the flash while Nascent Chaos is on (it changes the Beast Gauge, so it lives there).
    private void DrawWarriorBeastExtras(WarriorGaugeSettings settings)
    {
        ImGui.Spacing();

        var flash = settings.ShowNascentChaosFlash;
        if (ImGui.Checkbox("Flash while Nascent Chaos##warflash", ref flash))
        {
            settings.ShowNascentChaosFlash = flash;
            plugin.RequestSave();
        }

        var color = settings.NascentChaosFlashColor;
        if (Widgets.ColorSetting("Flash color##warflash", ref color, Widgets.Default(settings).NascentChaosFlashColor))
        {
            settings.NascentChaosFlashColor = color;
            plugin.RequestSave();
        }

        ImGui.Spacing();

        var seconds = settings.ShowNascentChaosSeconds;
        if (ImGui.Checkbox("Show the seconds left of Nascent Chaos on the bar##warseconds", ref seconds))
        {
            settings.ShowNascentChaosSeconds = seconds;
            plugin.RequestSave();
        }

        if (seconds)
        {
            ImGui.PushID("nascentText");
            if (HudBarEditor.TextControls(settings.NascentChaosText))
                plugin.RequestSave();
            ImGui.PopID();
        }
    }

    // The card of a job whose gauge is one bar from 0 to 100 (Warrior, Paladin). <id> keeps the control ids apart.
    private void DrawBarGauge(string title, string id, BarGaugeSettings settings, LayoutElement element, string gaugeName, bool hasThreshold = true, Action? extra = null, int extraRows = 3)
    {
        Widgets.Card($"##card_gauge_{id}", extra is null ? 22 : 22 + extraRows, () =>
        {
            Widgets.SectionLabel(gaugeName);

            var enabled = settings.Enabled;
            if (ImGui.Checkbox($"Enabled##{id}", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }
            Widgets.EnabledHint();

            var showNumber = settings.ShowNumber;
            if (ImGui.Checkbox($"Show the number on the bar##{id}", ref showNumber))
            {
                settings.ShowNumber = showNumber;
                plugin.RequestSave();
            }

            if (hasThreshold)
            {
                var showThreshold = settings.ShowThreshold;
                if (ImGui.Checkbox($"Show a mark at 50##{id}", ref showThreshold))
                {
                    settings.ShowThreshold = showThreshold;
                    plugin.RequestSave();
                }

                var highlight = settings.HighlightWhenReady;
                if (ImGui.Checkbox($"Change color from 50 up (a spender is ready)##{id}", ref highlight))
                {
                    settings.HighlightWhenReady = highlight;
                    plugin.RequestSave();
                }
            }

            ImGui.Spacing();

            SizeControls("Bar", element.Layout);

            ImGui.Spacing();

            ImGui.Spacing();

            ImGui.PushID("gaugeText");
            if (HudBarEditor.TextControls(settings.Text))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();

            var bar = settings.BarColor;
            if (Widgets.ColorSetting($"Bar color##{id}", ref bar, Widgets.Default(settings).BarColor))
            {
                settings.BarColor = bar;
                plugin.RequestSave();
            }

            if (hasThreshold)
            {
                var ready = settings.ReadyColor;
                if (Widgets.ColorSetting($"Color from 50 up##{id}", ref ready, Widgets.Default(settings).ReadyColor))
                {
                    settings.ReadyColor = ready;
                    plugin.RequestSave();
                }
            }

            if (HudBarEditor.BackgroundAndBorder($"bgbd4_{id}", "Empty bar color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();

            if (hasThreshold)
            {
                var mark = settings.ThresholdColor;
                if (Widgets.ColorSetting($"Mark color##{id}", ref mark, Widgets.Default(settings).ThresholdColor, true))
                {
                    settings.ThresholdColor = mark;
                    plugin.RequestSave();
                }
            }

            extra?.Invoke();
        });
    }

    // Width and height of one row. They are stored in the layout element, so unlock mode and this page agree.
    private void SizeControls(string rowName, ElementLayout layout)
    {
        var width = layout.Width;
        if (NahjaUI.Core.Ui.CommitInput.Int($"{rowName} width (px)", ref width, 1, 10))
        {
            layout.Width = Math.Clamp(width, 1, 4000);
            plugin.RequestSave();
        }

        var height = layout.Height;
        if (NahjaUI.Core.Ui.CommitInput.Int($"{rowName} height (px)", ref height, 1, 10))
        {
            layout.Height = Math.Clamp(height, 1, 1000);
            plugin.RequestSave();
        }
    }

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
