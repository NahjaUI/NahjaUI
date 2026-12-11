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
                DrawRedMage(plugin.Configuration.JobGauges.RedMage);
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
                DrawBarGauge("Warrior", "war", plugin.Configuration.JobGauges.Warrior, plugin.JobGaugeSystem.WarriorElement, "Beast Gauge", extra: () => DrawWarriorBeastExtras(plugin.Configuration.JobGauges.Warrior));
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

    // The two rows of the lily gauge of the White Mage on the Jobs page, one tab each (the Dia bar is a row of the generic gauge, see DrawGaugePart).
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

            // The background and the border are the same for the lilies and the blood lilies.
            if (HudBarEditor.BackgroundAndBorder("bgbd1", "Background color (lilies and blood lilies)", "Border color (lilies and blood lilies)",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
        });
    }

    internal void DrawWhiteMageBloodLiliesPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 24;
        var settings = plugin.Configuration.JobGauges.WhiteMage;

        Widgets.Card("##card_gauge_whm_blood", 9, () =>
        {
            Widgets.SectionLabel("Blood lilies");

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

    // The combo pips of the Reaper (like the Paladin's).
    private void DrawReaperCombo(ReaperGaugeSettings settings)
    {
        var original = Widgets.Default(settings);

        Widgets.Card("##card_gauge_rpr_combo", 11, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 after Slice, 2 after Spinning Scythe, 2 with Soul Reaver or in Enshroud)", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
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

        Widgets.Card("##card_gauge_pld_combo", 11, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 after Fast Blade, 2 after Total Eclipse)", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.PaladinComboElement.Layout);
            Slider("Space between the combo pips (px)", settings.ComboGapPx, 20, v => settings.ComboGapPx = v);
            ImGui.Spacing();

            var color = settings.ComboColor;
            if (Widgets.ColorSetting("Pip color##pld_combo", ref color, original.ComboColor))
            {
                settings.ComboColor = color;
                plugin.RequestSave();
            }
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

        Widgets.Card($"##card_part_{id}{part.Id}", 30 + part.Colors.Length * 2 + (part.Id == "sight" || (part.Id == "ogcd" && def.Abbr == "VPR") ? 2 : 0) + (part.Id == "offering" && def.Abbr == "VPR" ? 26 : 0), () =>
        {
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

            ImGui.Spacing();
            if (HudBarEditor.BackgroundAndBorder($"bgbd7_{id}{part.Id}", "Background color", "Border color",
                partSettings.CustomBackground, partSettings.BackgroundColor, onBg => partSettings.CustomBackground = onBg, colBg => partSettings.BackgroundColor = colBg,
                partSettings.CustomBorder, partSettings.BorderColor, onBd => partSettings.CustomBorder = onBd, colBd => partSettings.BorderColor = colBd))
                plugin.RequestSave();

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

    private void DrawDarkKnight(DarkKnightGaugeSettings settings)
    {
        const string id = "drk";
        Widgets.Card("##card_gauge_drk", 30, () =>
        {
            Widgets.SectionLabel("Blood, Darkside");

            void Check(string label, bool value, Action<bool> set)
            {
                if (ImGui.Checkbox($"{label}##{id}", ref value))
                {
                    set(value);
                    plugin.RequestSave();
                }
            }

            void Pick(string label, Vector4 value, bool alpha, Action<Vector4> set, Vector4 original)
            {
                if (Widgets.ColorSetting($"{label}##{id}", ref value, original, alpha))
                {
                    set(value);
                    plugin.RequestSave();
                }
            }

            Check("Enabled", settings.Enabled, v => settings.Enabled = v);
            Widgets.EnabledHint();
            Check("Show the number on the Blood bar", settings.ShowNumber, v => settings.ShowNumber = v);
            Check("Show a mark at 50", settings.ShowThreshold, v => settings.ShowThreshold = v);
            Check("Change color from 50 up (a spender is ready)", settings.HighlightWhenReady, v => settings.HighlightWhenReady = v);
            Check("Show the Darkside bar", settings.ShowDarkside, v => settings.ShowDarkside = v);
            Check("Show the seconds on the Darkside bar", settings.ShowDarksideSeconds, v => settings.ShowDarksideSeconds = v);
            Check("Frame the Darkside bar while Dark Arts is active", settings.ShowDarkArts, v => settings.ShowDarkArts = v);
            Check("Show the seconds of Living Shadow on the Darkside bar", settings.ShowLivingShadow, v => settings.ShowLivingShadow = v);

            ImGui.Spacing();

            SizeControls("Blood bar", plugin.JobGaugeSystem.DarkBloodElement.Layout);
            SizeControls("Darkside bar", plugin.JobGaugeSystem.DarksideElement.Layout);

            ImGui.Spacing();

            ImGui.Spacing();

            ImGui.TextColored(Theme.TextMuted, "Blood bar number");
            ImGui.PushID("gaugeText");
            if (HudBarEditor.TextControls(settings.Text))
                plugin.RequestSave();
            ImGui.PopID();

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
                if (HudBarEditor.TextControls(settings.LivingShadowText, Widgets.Default(settings).LivingShadowText.Color))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            ImGui.Spacing();

            Pick("Blood color", settings.BarColor, false, v => settings.BarColor = v, Widgets.Default(settings).BarColor);
            Pick("Blood color from 50 up", settings.ReadyColor, false, v => settings.ReadyColor = v, Widgets.Default(settings).ReadyColor);
            Pick("Darkside color", settings.DarksideColor, false, v => settings.DarksideColor = v, Widgets.Default(settings).DarksideColor);
            Pick("Dark Arts frame color", settings.DarkArtsColor, false, v => settings.DarkArtsColor = v, Widgets.Default(settings).DarkArtsColor);
            if (HudBarEditor.BackgroundAndBorder($"bgbd9_{id}", "Empty bar color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
            Pick("Mark color", settings.ThresholdColor, true, v => settings.ThresholdColor = v, Widgets.Default(settings).ThresholdColor);
        });
    }

    private void DrawRedMage(RedMageGaugeSettings settings)
    {
        const string id = "rdm";
        Widgets.Card("##card_gauge_rdm", 26, () =>
        {
            Widgets.SectionLabel("White Mana, Black Mana, Mana Stacks");

            void Check(string label, bool value, Action<bool> set)
            {
                if (ImGui.Checkbox($"{label}##{id}", ref value))
                {
                    set(value);
                    plugin.RequestSave();
                }
            }

            void Pick(string label, Vector4 value, bool alpha, Action<Vector4> set, Vector4 original)
            {
                if (Widgets.ColorSetting($"{label}##{id}", ref value, original, alpha))
                {
                    set(value);
                    plugin.RequestSave();
                }
            }

            Check("Enabled", settings.Enabled, v => settings.Enabled = v);
            Widgets.EnabledHint();
            Check("Show the number on the bar", settings.ShowNumbers, v => settings.ShowNumbers = v);
            Check("Show a mark where the combo can be done", settings.ShowThreshold, v => settings.ShowThreshold = v);
            Check("Show the Mana Stacks", settings.ShowStacks, v => settings.ShowStacks = v);
            Check("Glow the bars when the melee combo can be used", settings.FrameWhenReady, v => settings.FrameWhenReady = v);

            ImGui.Spacing();

            SizeControls("White Mana", plugin.JobGaugeSystem.RedWhiteElement.Layout);
            SizeControls("Black Mana", plugin.JobGaugeSystem.RedBlackElement.Layout);
            SizeControls("Mana Stacks", plugin.JobGaugeSystem.RedStackElement.Layout);

            ImGui.Spacing();

            var gap = settings.GapPx;
            if (ImGui.SliderInt($"Space between stacks (px)##{id}", ref gap, -1, 30))
            {
                settings.GapPx = gap;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            // Each mana bar has its own number (place, size, color). The first time, the Black Mana one is a copy of the White Mana one, so
            // nothing moves.
            if (!settings.SeparateBlackText)
            {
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

            Widgets.SectionLabel("White Mana number");
            ImGui.PushID("gaugeTextWhite");
            if (HudBarEditor.TextControls(settings.Text))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();

            Widgets.SectionLabel("Black Mana number");
            ImGui.PushID("gaugeTextBlack");
            if (HudBarEditor.TextControls(settings.BlackText))
                plugin.RequestSave();
            ImGui.PopID();

            ImGui.Spacing();

            Pick("White Mana color", settings.WhiteColor, false, v => settings.WhiteColor = v, Widgets.Default(settings).WhiteColor);
            Pick("Black Mana color", settings.BlackColor, false, v => settings.BlackColor = v, Widgets.Default(settings).BlackColor);
            Pick("Mana Stack color", settings.StackColor, false, v => settings.StackColor = v, Widgets.Default(settings).StackColor);
            Pick("Glow color (balanced)", settings.ReadyFrameColor, false, v => settings.ReadyFrameColor = v, Widgets.Default(settings).ReadyFrameColor);
            Pick("Glow color (White Mana ahead)", settings.WhiteGlowColor, false, v => settings.WhiteGlowColor = v, Widgets.Default(settings).WhiteGlowColor);
            Pick("Glow color (Black Mana ahead)", settings.BlackGlowColor, false, v => settings.BlackGlowColor = v, Widgets.Default(settings).BlackGlowColor);
            if (HudBarEditor.BackgroundAndBorder($"bgbd10_{id}", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();
            Pick("Mark color", settings.ThresholdColor, true, v => settings.ThresholdColor = v, Widgets.Default(settings).ThresholdColor);
        });
    }

    // The pages of the Warrior on the Jobs page, one tab each (see JobsEditor.BuildItems).
    internal void DrawWarriorBeastPage()
    {
        plugin.JobGaugeSystem.PreviewJobId = 21;
        DrawBarGauge("Warrior", "war", plugin.Configuration.JobGauges.Warrior, plugin.JobGaugeSystem.WarriorElement, "Beast Gauge", extra: () => DrawWarriorBeastExtras(plugin.Configuration.JobGauges.Warrior));
    }

    /// <param name="part">"release", "tempest" or "combo".</param>
    internal void DrawWarriorPage(string part)
    {
        plugin.JobGaugeSystem.PreviewJobId = 21;
        DrawWarriorExtras(plugin.Configuration.JobGauges.Warrior, part);
    }

    // The Warrior is drawn as one card per piece, each with its own settings: the Beast Gauge (its flash is inside that card, see
    // DrawWarriorBeastExtras), the Inner Release pips, the Surging Tempest bar and the combo pips. With <only> just that card is drawn.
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
        Widgets.Card("##card_gauge_war_release", 8, () =>
        {
            Widgets.SectionLabel("Inner Release");
            Check("Show the Inner Release pips", settings.ShowInnerRelease, v => settings.ShowInnerRelease = v);
            ImGui.Spacing();
            SizeControls("Inner Release pips", plugin.JobGaugeSystem.WarriorReleaseElement.Layout);
            Slider("Space between the pips (px)", settings.InnerReleaseGapPx, -1, 20, v => settings.InnerReleaseGapPx = v);
            ImGui.Spacing();
            Pick("Pip color", settings.InnerReleaseColor, v => settings.InnerReleaseColor = v, original.InnerReleaseColor);
        });

        if (only is null or "tempest")
        Widgets.Card("##card_gauge_war_tempest", 14, () =>
        {
            Widgets.SectionLabel("Surging Tempest");
            Check("Show the Surging Tempest bar", settings.ShowSurgingTempest, v => settings.ShowSurgingTempest = v);
            Check("Show the seconds on the bar", settings.ShowSurgingTempestSeconds, v => settings.ShowSurgingTempestSeconds = v);
            ImGui.Spacing();
            SizeControls("Surging Tempest bar", plugin.JobGaugeSystem.WarriorTempestElement.Layout);

            if (settings.ShowSurgingTempestSeconds)
            {
                ImGui.Spacing();
                ImGui.TextColored(Theme.TextMuted, "Seconds text (size and offset)");
                ImGui.PushID("tempestText");
                if (HudBarEditor.TextControls(settings.SurgingTempestText))
                    plugin.RequestSave();
                ImGui.PopID();
            }

            ImGui.Spacing();
            Pick("Bar color", settings.SurgingTempestColor, v => settings.SurgingTempestColor = v, original.SurgingTempestColor);
        });

        if (only is null or "combo")
        Widgets.Card("##card_gauge_war_combo", 13, () =>
        {
            Widgets.SectionLabel("Combo");
            Check("Show the combo pips (3 after Heavy Swing, 2 after Overpower)", settings.ShowCombo, v => settings.ShowCombo = v);
            Check("Show empty combo pips while there is no combo", settings.ShowComboOutline, v => settings.ShowComboOutline = v);
            ImGui.Spacing();
            SizeControls("Combo pips", plugin.JobGaugeSystem.WarriorComboElement.Layout);
            Slider("Space between the combo pips (px)", settings.ComboGapPx, -1, 20, v => settings.ComboGapPx = v);
            Slider("Last pip changes color when Surging Tempest has less than (seconds, 0 = off)", settings.ComboRefreshSeconds, 0, 60, v => settings.ComboRefreshSeconds = v);
            ImGui.Spacing();
            Pick("Pip color", settings.ComboColor, v => settings.ComboColor = v, original.ComboColor);
            Pick("Last pip color when Surging Tempest is low", settings.ComboRefreshColor, v => settings.ComboRefreshColor = v, original.ComboRefreshColor);
        });
    }

    /// <summary>The colors of the Black Mage's MP bar when the MP no longer reaches for Fire or Flare (the bar itself is on the Frames page).</summary>
    internal void DrawBlackMageMpBar()
    {
        var settings = plugin.Configuration.JobGauges.BlackMage;

        Widgets.Card("##card_gauge_blm_mp", 9, () =>
        {
            // The MP bar shows the three states one after the other while this page is open (out of combat).
            BlackMageMp.PreviewAt = Environment.TickCount64;

            Color("Not enough for Fire##blmmpw", settings.MpWarningColor, false, c => settings.MpWarningColor = c, new Vector4(0.98f, 0.75f, 0.20f, 1f));
            Color("Not enough for Flare##blmmpe", settings.MpEmptyColor, false, c => settings.MpEmptyColor = c, new Vector4(0.92f, 0.22f, 0.22f, 1f));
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
    }

    // The card of a job whose gauge is one bar from 0 to 100 (Warrior, Paladin). <id> keeps the control ids apart.
    private void DrawBarGauge(string title, string id, BarGaugeSettings settings, LayoutElement element, string gaugeName, bool hasThreshold = true, Action? extra = null)
    {
        Widgets.Card($"##card_gauge_{id}", extra is null ? 22 : 25, () =>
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
