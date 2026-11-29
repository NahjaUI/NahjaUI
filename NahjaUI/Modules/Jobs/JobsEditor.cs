using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.JobGauges;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.Jobs;

/// <summary>
/// The "Jobs" page. One job at a time, in PvE or in PvP, with three tabs: Gauge (the job gauge, row by row in the order the job learns them), Trackers
/// (the groups and icons that follow buffs, debuffs and cooldowns, which is the tracker editor) and Auras (the drawings that show a proc). In Gauge there is one
/// "Active" switch, then a drop-down with the rows and, below it, the settings of the one picked (using the whole width). Auras are only a list of switches (their place
/// and size are set with "Place everything"). A tab with nothing in it is not shown. PvP has its own Gauge tab (Frontline, Limit Break and MP bar) and the trackers. It does not own any data: it reads and writes the settings of the gauges, the auras and the trackers.
/// </summary>
internal sealed class JobsEditor
{
    private sealed record Item(string Key, string Label, Func<bool>? Get, Action<bool>? Set, Action? Draw = null, bool NeedsGauge = true, string? Tip = null);

    // An aura: only its switch, named like the aura. The tip, when it is needed, shows over the switch.
    private sealed record AuraSwitch(string Label, Func<bool> Get, Action<bool> Set, string? Tip = null);

    // The switch of a gauge that NahjaUI draws instead of the game's: off, nothing of the gauge is listed (the items that do not need it stay).
    private sealed record Master(Func<bool> Get, Action<bool> Set, string Label = "Active");

    private readonly Plugin plugin;

    // The jobs with a gauge page first, then the others that have a preset (Blue Mage, Beastmaster, crafters and gatherers), by game id.
    private (uint JobId, string Name)[]? allJobs;

    // The job picked by hand, or 0 to follow the job being played.
    private uint chosenJob;
    private uint lastShownJob;
    private string? selectedKey;
    private string? appliedKey;

    // PvE and PvP of a job are two different sets of things (nothing is shared between them), so the page shows one at a time.
    private bool pvpMode;

    public JobsEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    private (uint JobId, string Name)[] AllJobs()
    {
        // The order of the game's job list: tanks, healers, melee (the Beastmaster after the Viper), ranged, casters (the Blue Mage after the Pictomancer), crafters, gatherers.
        return allJobs ??= JobSetups.AllJobs().Select(job => (job.Id, job.Name)).ToArray();
    }

    public void Draw()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var jobs = AllJobs();
        var current = GameNames.ProfileJobId(plugin.GameData.Current.Player?.JobId ?? 0);
        var currentIndex = Array.FindIndex(jobs, entry => entry.JobId == current);
        var shownIndex = chosenJob != 0 ? Array.FindIndex(jobs, entry => entry.JobId == chosenJob) : currentIndex;
        if (shownIndex < 0)
            shownIndex = 0;

        var jobId = jobs[shownIndex].JobId;
        if (jobId != lastShownJob)
        {
            selectedKey = null;
            lastShownJob = jobId;
        }

        ImGui.SetNextItemWidth(220f * scale);
        if (ImGui.BeginCombo("Job##jobs_page", jobs[shownIndex].Name))
        {
            // The job being played goes first, then the rest in the order of the game's job list.
            if (currentIndex >= 0)
            {
                if (ImGui.Selectable($"{jobs[currentIndex].Name} (current)", currentIndex == shownIndex))
                    chosenJob = 0;

                ImGui.Separator();
            }

            for (var i = 0; i < jobs.Length; i++)
            {
                if (i == currentIndex)
                    continue;

                if (ImGui.Selectable(jobs[i].Name, i == shownIndex))
                    chosenJob = jobs[i].JobId;
            }

            ImGui.EndCombo();
        }

        // PvE or PvP: the same job, but as if they were two different jobs.
        ImGui.SameLine();
        if (ImGui.RadioButton("PvE##jobs_mode", !pvpMode) && pvpMode)
        {
            pvpMode = false;
            selectedKey = null;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("PvP##jobs_mode", pvpMode) && !pvpMode)
        {
            pvpMode = true;
            selectedKey = null;
        }

        ImGui.SameLine();
        if (Widgets.PrimaryButton("Place everything"))
        {
            // Unlock mode offers the elements of the job and the mode (PvE or PvP) shown here, even when another one is being played.
            plugin.Layout.UnlockMode = true;
            plugin.Layout.UnlockJobId = jobId == current && pvpMode == plugin.GameData.Current.Context.InPvP ? 0u : jobId;
            plugin.Layout.UnlockPvp = pvpMode;
        }

        // Back to the defaults of this job: its deleted trackers come back and its column goes to the standard place. It asks first, and says nothing afterwards.
        var jobName = JobSetups.NameOfJob(jobId);
        ImGui.SameLine();
        ImGui.BeginDisabled(jobName is null);
        if (ImGui.Button("Default values##jobs_defaults"))
            ImGui.OpenPopup("##jobs_defaults_ask");
        ImGui.EndDisabled();

        if (ImGui.BeginPopup("##jobs_defaults_ask"))
        {
            ImGui.PushTextWrapPos(360f * scale);
            ImGui.TextUnformatted($"Put {jobs[shownIndex].Name} back to its default values?");
            ImGui.Spacing();
            ImGui.TextColored(Theme.TextMuted, "The trackers of the job that you deleted come back, and its gauge, bars and trackers go back to the standard place. The trackers you still have are not changed.");
            ImGui.PopTextWrapPos();
            ImGui.Spacing();

            if (ImGui.Button("Yes##jobs_defaults_yes") && jobName is not null)
            {
                JobSetups.Apply(plugin, plugin.TrackerSystem, jobName, restore: true, positions: true);
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel##jobs_defaults_no"))
                ImGui.CloseCurrentPopup();

            ImGui.EndPopup();
        }

        ImGui.Spacing();

        // The job gauges and auras are for PvE; in PvP there are the Frontline gauge, the Limit Break, the MP bar and the trackers.
        var gaugeItems = new List<Item>();
        var auraItems = new List<AuraSwitch>();
        Master? master = null;
        if (!pvpMode)
        {
            master = BuildItems(jobId, gaugeItems);
            AddAuras(jobId, auraItems);
        }
        else
        {
            BuildPvpItems(gaugeItems);
        }

        if (!ImGui.BeginTabBar("##jobs_tabs"))
            return;

        if ((gaugeItems.Count > 0 || master is not null) && ImGui.BeginTabItem("Gauge##jobs_tab"))
        {
            DrawGaugeTab(gaugeItems, master);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Trackers##jobs_tab"))
        {
            plugin.TrackerEditorPage.DrawForJob(jobId, pvpMode);
            ImGui.EndTabItem();
        }

        if (auraItems.Count > 0 && ImGui.BeginTabItem("Auras##jobs_tab"))
        {
            DrawAuras(jobId, auraItems);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // The gauge tab: the switch (NahjaUI's gauge or the game's) and, while it is on, each row with its own settings.
    private void DrawGaugeTab(List<Item> items, Master? master)
    {
        var shown = items;

        if (master is not null)
        {
            var on = master.Get();
            if (ImGui.Checkbox($"{master.Label}##jobs_master", ref on))
            {
                master.Set(on);
                plugin.RequestSave();
            }

            Widgets.EnabledHint();
            ImGui.Spacing();

            if (!on)
                shown = items.Where(item => !item.NeedsGauge).ToList();
        }

        if (shown.Count > 0)
            DrawItems(shown);
    }

    // The auras of the job: one switch each. The preview shows them while the page is open.
    private void DrawAuras(uint jobId, List<AuraSwitch> auras)
    {
        plugin.JobGaugeSystem.PreviewJobId = jobId;

        foreach (var aura in auras)
        {
            var on = aura.Get();
            if (ImGui.Checkbox($"{aura.Label}##jobs_aura_{aura.Label}", ref on))
            {
                aura.Set(on);
                plugin.RequestSave();
            }

            if (aura.Tip is not null && ImGui.IsItemHovered())
                ImGui.SetTooltip(aura.Tip);
        }
    }

    // A drop-down with the items and, below it, the settings of the picked one. With only one item there is no drop-down.
    private void DrawItems(List<Item> items)
    {
        if (items.All(item => item.Key != selectedKey))
            selectedKey = items[0].Key;

        // One item: its settings alone. Several: one tab each (the rows of a gauge are few), the tab of a row that is off in a muted colour.
        if (items.Count == 1)
        {
            DrawItemBody(items[0]);
            return;
        }

        if (!ImGui.BeginTabBar("##jobs_item_tabs", ImGuiTabBarFlags.FittingPolicyScroll))
            return;

        // The tab to show was chosen from outside (the job or the mode changed): it is selected once; after that the user's clicks decide.
        var forced = appliedKey != selectedKey;
        foreach (var item in items)
        {
            var off = item.Get is not null && !item.Get();
            var flags = forced && item.Key == selectedKey ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;

            bool open;
            using (ImRaii.PushColor(ImGuiCol.Text, off ? Theme.TextMuted : Theme.Text))
                open = ImGui.BeginTabItem($"{item.Label}##jobs_item_{item.Key}", flags);

            if (!open)
                continue;

            if (!forced)
                selectedKey = item.Key;

            DrawItemBody(item);
            ImGui.EndTabItem();
        }

        appliedKey = selectedKey;
        ImGui.EndTabBar();
    }

    // The switch of a row and its settings.
    private void DrawItemBody(Item selected)
    {
        ImGui.Spacing();

        // The switch of the row (hide a row of the gauge) sits with its settings, not as a tick in a list.
        if (selected.Get is not null && selected.Set is not null)
        {
            var on = selected.Get();
            if (ImGui.Checkbox($"{(selected.Key.StartsWith("g:", StringComparison.Ordinal) ? "Show" : "Active")}##jobs_on_{selected.Key}", ref on))
            {
                selected.Set(on);
                plugin.RequestSave();
            }

            if (selected.Tip is not null && ImGui.IsItemHovered())
                ImGui.SetTooltip(selected.Tip);

            ImGui.Spacing();
        }

        // The pages of PvP have their title in the tab: their card has no header (and no arrow to fold it).
        Widgets.HideCardTitle = selected.Key.StartsWith("pvp:", StringComparison.Ordinal);
        try
        {
            DrawOpen(() => selected.Draw?.Invoke());
        }
        finally
        {
            Widgets.HideCardTitle = false;
        }
    }

    // Draws the cards of a gauge or an aura open, even if they were folded before (they go back to folded afterwards).
    private static void DrawOpen(Action draw)
    {
        var folded = Widgets.Collapsed.Where(card => card.StartsWith("##card_gauge_", StringComparison.Ordinal) || card.StartsWith("##card_part_", StringComparison.Ordinal)).ToList();
        foreach (var card in folded)
            Widgets.Collapsed.Remove(card);

        try
        {
            draw();
        }
        finally
        {
            foreach (var card in folded)
                Widgets.Collapsed.Add(card);
        }
    }

    // ---------------------------------------------------------------- what the job has

    // Fills the list of the Gauge tab. Returns the switch of the gauge when it is a generic one (null for the others, that have it inside).
    private Master? BuildItems(uint jobId, List<Item> gauge)
    {
        var settings = plugin.Configuration.JobGauges;
        var editor = plugin.JobGaugeEditorPage;
        Master? master = null;

        if (ExtraGauges.ByJob.TryGetValue(jobId, out var def))
        {
            // A generic gauge: one switch, and each row with its own switch and settings, in the order the job learns them.
            var job = settings.Extra.For(def.Abbr);
            master = new Master(() => job.Enabled, value => job.Enabled = value);

            foreach (var part in def.Parts.Where(row => row.Listed).OrderBy(row => row.Level))
            {
                var partSettings = job.Part(part.Id);
                var partId = part.Id;
                gauge.Add(new Item($"g:{partId}", part.Label, () => partSettings.Show, value => partSettings.Show = value, () => editor.DrawGaugePart(jobId, partId)));
            }
        }
        else if (JobGaugeEditor.HasCards(jobId))
        {
            // Jobs with a gauge of their own (tanks, healers, Red Mage, Warrior...): one item that opens its cards. The other jobs (crafters, gatherers,
            // Beastmaster, Blue Mage) have no gauge.
            gauge.Add(new Item("gauge", "Gauge", null, null, () => editor.DrawJobCards(jobId)));
        }

        // The MP bar itself is on the Frames page; this is only what the Black Mage's one does with its MP.
        if (jobId == 25)
        {
            var blackMage = settings.BlackMage;
            gauge.Add(new Item("mp", "MP bar colors", () => blackMage.ColorMpBar, value => blackMage.ColorMpBar = value, () => editor.DrawBlackMageMpBar(), NeedsGauge: false));
        }

        return master;
    }

    // The gauge tab of PvP (the same for every job): the Frontline gauge, the Limit Break of PvP and the MP bar of PvP, in the order of their column.
    private void BuildPvpItems(List<Item> gauge)
    {
        var settings = plugin.Configuration.JobGauges;
        var editor = plugin.JobGaugeEditorPage;
        var player = plugin.Configuration.HudBars.Player;

        gauge.Add(new Item("pvp:frontline", "Frontline gauge", null, null, () => editor.DrawFrontlinePage(), NeedsGauge: false));
        gauge.Add(new Item("pvp:limitbreak", "Limit Break", null, null, () => editor.DrawLimitBreakPvpPage(), NeedsGauge: false));
        gauge.Add(new Item("pvp:mp", "MP bar", () => player.ShowMpInPvp, value => player.ShowMpInPvp = value, null, NeedsGauge: false, Tip: "Show the MP bar in PvP. Set it up in Player MP on the Frames page."));
    }

    // The auras of each job, with the switch of each one.
    private void AddAuras(uint jobId, List<AuraSwitch> auras)
    {
        var settings = plugin.Configuration.JobGauges;

        switch (jobId)
        {
            case 21:
                var warrior = settings.Warrior;
                auras.Add(new AuraSwitch("Primal Rend and Primal Ruination", () => warrior.ShowProcAuras, value => warrior.ShowProcAuras = value));
                auras.Add(new AuraSwitch("Primal Wrath", () => warrior.ShowWrathAura, value => warrior.ShowWrathAura = value));
                break;
            case 23:
                // In the order the Bard learns them: Hawk's Eye, Barrage (38), Pitch Perfect (52), Blast Arrow (86), Resonant Arrow (96), Radiant Encore (100).
                var bard = settings.BardAura;
                auras.Add(new AuraSwitch("Hawk's Eye", () => bard.ShowHawksEyeAura, value => bard.ShowHawksEyeAura = value, "Refulgent Arrow and Shadowbite ready"));
                auras.Add(new AuraSwitch("Barrage", () => bard.ShowBarrageAura, value => bard.ShowBarrageAura = value, "It takes the place of Hawk's Eye while it lasts"));
                auras.Add(new AuraSwitch("Pitch Perfect", () => bard.ShowPitchPerfectAura, value => bard.ShowPitchPerfectAura = value, "Three orbs, one for each stack of the Minuet"));
                auras.Add(new AuraSwitch("Blast Arrow", () => bard.ShowBlastArrowAura, value => bard.ShowBlastArrowAura = value));
                auras.Add(new AuraSwitch("Resonant Arrow", () => bard.ShowResonantArrowAura, value => bard.ShowResonantArrowAura = value));
                auras.Add(new AuraSwitch("Radiant Encore", () => bard.ShowRadiantEncoreAura, value => bard.ShowRadiantEncoreAura = value));
                break;
            case 24:
                var whiteMage = settings.WhiteMageAura;
                auras.Add(new AuraSwitch("Sacred Sight", () => whiteMage.ShowSacredSightAura, value => whiteMage.ShowSacredSightAura = value));
                auras.Add(new AuraSwitch("Freecure", () => whiteMage.ShowFreeCureAura, value => whiteMage.ShowFreeCureAura = value, "The next Cure II costs no MP"));
                break;
            case 25:
                var blackMage = settings.BlackMage;
                auras.Add(new AuraSwitch("Thunderhead", () => blackMage.ShowThunderheadAura, value => blackMage.ShowThunderheadAura = value));
                auras.Add(new AuraSwitch("Firestarter", () => blackMage.ShowFirestarterAura, value => blackMage.ShowFirestarterAura = value));
                auras.Add(new AuraSwitch("Paradox", () => blackMage.ShowParadoxAura, value => blackMage.ShowParadoxAura = value));
                break;
            case 35:
                var redMage = settings.RedMage;
                auras.Add(new AuraSwitch("Verfire and Verstone", () => redMage.ShowProcAuras, value => redMage.ShowProcAuras = value));
                break;
            case 38:
                var dancer = settings.Dancer;
                auras.Add(new AuraSwitch("Threefold Fan Dance", () => dancer.ShowThreefoldAura, value => dancer.ShowThreefoldAura = value));
                auras.Add(new AuraSwitch("Fourfold Fan Dance", () => dancer.ShowFourfoldAura, value => dancer.ShowFourfoldAura = value));
                break;
        }
    }
}
