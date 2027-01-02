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
    private sealed record Item(string Key, string Label, Func<bool>? Get, Action<bool>? Set, Action? Draw = null, bool NeedsGauge = true, string? Tip = null, Action? Extra = null, bool ExtraReplacesShow = false);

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
            BuildPvpItems(gaugeItems, jobId);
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
        if (selected.ExtraReplacesShow)
        {
            selected.Extra?.Invoke();
            ImGui.Spacing();
        }
        else if (selected.Get is not null && selected.Set is not null)
        {
            var on = selected.Get();
            if (ImGui.Checkbox($"{(selected.Key.StartsWith("g:", StringComparison.Ordinal) ? "Show" : "Active")}##jobs_on_{selected.Key}", ref on))
            {
                selected.Set(on);
                plugin.RequestSave();
            }

            if (selected.Tip is not null && ImGui.IsItemHovered())
                ImGui.SetTooltip(selected.Tip);

            selected.Extra?.Invoke();

            ImGui.Spacing();
        }

        // The pages of PvP have their title in the tab: their card has no header .
        Widgets.HideCardTitle = HidesCardTitle(selected.Key);
        try
        {
            selected.Draw?.Invoke();
        }
        finally
        {
            Widgets.HideCardTitle = false;
        }
    }

    // The tab already says what it is: its card has no title . The rows of a generic gauge (g:...) have none to begin with;
    // the jobs that still have cards with a title are listed here by the prefix of their keys.
    private static bool HidesCardTitle(string key) =>
        key.StartsWith("pvp:", StringComparison.Ordinal) || key.StartsWith("pld:", StringComparison.Ordinal) || key.StartsWith("whm:", StringComparison.Ordinal) || key.StartsWith("war:", StringComparison.Ordinal) || key.StartsWith("rpr:", StringComparison.Ordinal) || key.StartsWith("drk:", StringComparison.Ordinal) || key.StartsWith("rdm:", StringComparison.Ordinal);

    // ---------------------------------------------------------------- what the job has

    // Fills the list of the Gauge tab. Returns the switch of the gauge when it is a generic one (null for the others, that have it inside).
    private Master? BuildItems(uint jobId, List<Item> gauge)
    {
        var settings = plugin.Configuration.JobGauges;
        var editor = plugin.JobGaugeEditorPage;
        Master? master = null;

        if (jobId == 24)
        {
            // The White Mage: one tab each, in the order the job learns them: the MP bar (Raise, level 12), the lilies (52) and the blood lilies (74). Dia is a tracker, not
            // a gauge. The lilies have the "Active" switch of the gauge (off: the game's own gauge is shown) and the blood lilies their own.
            var whiteMage = settings.WhiteMage;
            gauge.Add(new Item("whm:mp", "MP Bar", null, null, () => editor.DrawWhiteMageMpPage(), NeedsGauge: false));
            gauge.Add(new Item("whm:lilies", "Lilies", () => whiteMage.Enabled, value => whiteMage.Enabled = value, () => editor.DrawWhiteMageLiliesPage(), NeedsGauge: false,
                Tip: "Off: the game's own White Mage gauge is shown instead"));
            gauge.Add(new Item("whm:blood", "Blood lilies", () => whiteMage.ShowBloodLilies, value => whiteMage.ShowBloodLilies = value, () => editor.DrawWhiteMageBloodLiliesPage(), NeedsGauge: false));
        }
        else if (ExtraGauges.ByJob.TryGetValue(jobId, out var def))
        {
            // A generic gauge: one switch, and each row with its own switch and settings, in the order the job learns them.
            var job = settings.Extra.For(def.Abbr);
            master = new Master(() => job.Enabled, value => job.Enabled = value);

            // The Black Mage has the colors of its MP bar first: the MP bar is the first thing it learns (the bar itself is on the Frames page).
            if (jobId == 25)
            {
                var blackMageMp = settings.BlackMage;
                gauge.Add(new Item("mp", "MP Bar colors", () => blackMageMp.ColorMpBar, value => blackMageMp.ColorMpBar = value, () => editor.DrawBlackMageMpBar(), NeedsGauge: false));
            }

            // The Summoner has its MP bar tab first (the MP bar is there from level 1); then the primals (Summon Ruby, level 6), the trance (Aethercharge, 6) and Aetherflow (Energy Drain, 10).
            if (jobId == 27)
                gauge.Add(new Item("smn:mp", "MP Bar", null, null, () => editor.DrawSummonerMpPage(), NeedsGauge: false));

            // The Reaper starts with its combo (Slice, level 1), before the Soul gauge.
            if (jobId == 39)
                gauge.Add(new Item("rpr:combo", "Combo", null, null, () => editor.DrawReaperComboPage()));

            // The Dragoon starts with its combo (True Thrust, level 1), before the Life of the Dragon bar.
            if (jobId == 22)
                gauge.Add(new Item("drg:combo", "Combo", null, null, () => editor.DrawDragoonComboPage()));

            // The Ninja starts with its combo (Spinning Edge, level 1), before the Ninki and Kazematoi rows.
            if (jobId == 30)
                gauge.Add(new Item("nin:combo", "Combo", null, null, () => editor.DrawNinjaComboPage()));

            foreach (var part in def.Parts.Where(row => row.Listed).OrderBy(row => row.Level))
            {
                var partSettings = job.Part(part.Id);
                var partId = part.Id;
                // The Rattling Coil of the Viper has one list instead of the Show: hidden, pips, number on the Serpent Offering bar, or both.
                Action? extra = jobId == 41 && partId == "coil" ? () => editor.DrawCoilMode()
                    : jobId == 25 && (partId == "hearts" || partId == "polyglot") ? () => editor.DrawBlackMageNumberMode(partId, part.Label) : null;
                gauge.Add(new Item($"g:{partId}", part.Label, () => partSettings.Show, value => partSettings.Show = value, () => editor.DrawGaugePart(jobId, partId), Extra: extra, ExtraReplacesShow: extra is not null && jobId == 41));
            }
        }
        else if (jobId == 19)
        {
            // The Paladin: one tab each, in the order the job learns them (the combo first, then the Oath Gauge).
            gauge.Add(new Item("pld:combo", "Combo", null, null, () => editor.DrawPaladinComboPage()));
            gauge.Add(new Item("pld:oath", "Oath Gauge", null, null, () => editor.DrawPaladinOathPage()));
        }
        else if (jobId == 32)
        {
            // The Dark Knight: one tab each, in the order the job learns them: the combo (Hard Slash, level 1), the Darkside bar (Flood of Darkness, 30) and the Blood Gauge (Bloodspiller, 62).
            gauge.Add(new Item("drk:combo", "Combo", null, null, () => editor.DrawDarkKnightComboPage()));
            gauge.Add(new Item("drk:mp", "MP Bar", null, null, () => editor.DrawDarkKnightMpPage()));
            gauge.Add(new Item("drk:darkside", "Darkside", null, null, () => editor.DrawDarkKnightDarksidePage()));
            gauge.Add(new Item("drk:blood", "Blood Gauge", null, null, () => editor.DrawDarkKnightBloodPage()));
        }
        else if (jobId == 21)
        {
            // The Warrior: one tab each, in the order the job learns them: the combo (Heavy Swing, level 1), the Beast Gauge (35) and Inner Release (70).
            gauge.Add(new Item("war:combo", "Combo", null, null, () => editor.DrawWarriorPage("combo")));
            gauge.Add(new Item("war:beast", "Beast Gauge", null, null, () => editor.DrawWarriorBeastPage()));
            gauge.Add(new Item("war:release", "Inner Release", null, null, () => editor.DrawWarriorPage("release")));
        }
        else if (jobId == 35)
        {
            // The Red Mage: one tab each: the mana bars (what they share, then the Black Mana bar and the White Mana bar) and
            // the Mana Stacks (level 68, with their own switch). The "Active" switch of the gauge is the one of the whole gauge.
            var redMage = settings.RedMage;
            master = new Master(() => redMage.Enabled, value => redMage.Enabled = value);
            gauge.Add(new Item("rdm:mp", "MP Bar", null, null, () => editor.DrawRedMageMpPage(), NeedsGauge: false));
            gauge.Add(new Item("rdm:bars", "Mana bars", null, null, () => editor.DrawRedMageBarsPage()));
            gauge.Add(new Item("rdm:stacks", "Mana Stacks", () => redMage.ShowStacks, value => redMage.ShowStacks = value, () => editor.DrawRedMageStacksPage()));
        }
        else if (JobGaugeEditor.HasCards(jobId))
        {
            // Jobs with a gauge of their own (tanks, healers, Red Mage, Warrior...): one item that opens its cards. The other jobs (crafters, gatherers,
            // Beastmaster, Blue Mage) have no gauge. The healers that raise (Scholar, Astrologian, Sage) have the MP bar tab first: their raise is learned at level 12, before the gauge.
            if (jobId == 28)
                gauge.Add(new Item("sch:mp", "MP Bar", null, null, () => editor.DrawScholarMpPage(), NeedsGauge: false));
            else if (jobId == 33)
                gauge.Add(new Item("ast:mp", "MP Bar", null, null, () => editor.DrawAstrologianMpPage(), NeedsGauge: false));
            else if (jobId == 40)
                gauge.Add(new Item("sge:mp", "MP Bar", null, null, () => editor.DrawSageMpPage(), NeedsGauge: false));

            gauge.Add(new Item("gauge", "Gauge", null, null, () => editor.DrawJobCards(jobId)));
        }

        return master;
    }

    // The gauge tab of PvP (the same for every job): the MP bar of PvP (first), the Frontline gauge and the Limit Break of PvP.
    private void BuildPvpItems(List<Item> gauge, uint jobId)
    {
        var settings = plugin.Configuration.JobGauges;
        var editor = plugin.JobGaugeEditorPage;
        var player = plugin.Configuration.HudBars.Player;

        gauge.Add(new Item("pvp:mp", "MP Bar", () => player.ShowMpInPvp, value => player.ShowMpInPvp = value, jobId == 24 ? () => editor.DrawWhiteMageMpPvpPage() : null, NeedsGauge: false, Tip: "Show the MP bar in PvP. Set it up in Player MP on the Frames page."));
        gauge.Add(new Item("pvp:frontline", "Frontline gauge", null, null, () => editor.DrawFrontlinePage(), NeedsGauge: false));
        gauge.Add(new Item("pvp:limitbreak", "Limit Break", null, null, () => editor.DrawLimitBreakPvpPage(), NeedsGauge: false));
    }

    // The auras of each job, with the switch of each one.
    private void AddAuras(uint jobId, List<AuraSwitch> auras)
    {
        var settings = plugin.Configuration.JobGauges;

        switch (jobId)
        {
            case 19:
                var paladin = settings.Paladin;
                auras.Add(new AuraSwitch("Goring Blade", () => paladin.ShowGoringBladeAura, value => paladin.ShowGoringBladeAura = value, "Goring Blade Ready, 30 seconds after Fight or Flight"));
                auras.Add(new AuraSwitch("Divine Might", () => paladin.ShowDivineMightAura, value => paladin.ShowDivineMightAura = value, "The next Holy Spirit or Holy Circle is instant and stronger"));
                auras.Add(new AuraSwitch("Atonement, Supplication and Sepulchre", () => paladin.ShowAtonementAura, value => paladin.ShowAtonementAura = value, "One aura for the whole Atonement combo: it stays on while there is a step left to press"));
                auras.Add(new AuraSwitch("Confiteor, Blade of Faith, Truth and Valor, and Blade of Honor", () => paladin.ShowConfiteorAura, value => paladin.ShowConfiteorAura = value, "One aura for the whole Confiteor combo, and another one for Blade of Honor Ready"));
                break;
            case 32:
                // In the order the Dark Knight learns them: Delirium (68), Dark Arts (70, The Blackest Night), Salt and Darkness (86) and Disesteem (100).
                var darkKnight = settings.DarkKnight;
                auras.Add(new AuraSwitch("Delirium", () => darkKnight.ShowDeliriumAura, value => darkKnight.ShowDeliriumAura = value, "Delirium stacks (3, 2 or 1) for Scarlet Delirium, Comeuppance, Torcleaver or Impalement"));
                auras.Add(new AuraSwitch("Dark Arts", () => darkKnight.ShowDarkArtsAura, value => darkKnight.ShowDarkArtsAura = value, "Edge of Shadow and Flood of Shadow cost no MP"));
                auras.Add(new AuraSwitch("Salt and Darkness", () => darkKnight.ShowSaltAndDarknessAura, value => darkKnight.ShowSaltAndDarknessAura = value, "Salted Earth is on and Salt and Darkness is ready: it can be used once for each Salted Earth"));
                auras.Add(new AuraSwitch("Disesteem", () => darkKnight.ShowDisesteemAura, value => darkKnight.ShowDisesteemAura = value, "Scorn is on (30 seconds after Living Shadow): Disesteem can be used"));
                break;
            case 22:
                // In the order the Dragoon learns them: Mirage Dive (68), Nastrond (70), Stardiver (80), Rise of the Dragon (92) and Starcross (100).
                var dragoon = settings.Dragoon;
                auras.Add(new AuraSwitch("Mirage Dive", () => dragoon.ShowMirageDiveAura, value => dragoon.ShowMirageDiveAura = value, "Dive Ready, 15 seconds after Jump or High Jump"));
                auras.Add(new AuraSwitch("Nastrond", () => dragoon.ShowNastrondAura, value => dragoon.ShowNastrondAura = value, "Nastrond Ready, 30 seconds after Geirskogul"));
                auras.Add(new AuraSwitch("Stardiver", () => dragoon.ShowStardiverAura, value => dragoon.ShowStardiverAura = value, "Life of the Dragon is on and Stardiver is ready (the same place as Starcross)"));
                auras.Add(new AuraSwitch("Rise of the Dragon", () => dragoon.ShowRiseOfTheDragonAura, value => dragoon.ShowRiseOfTheDragonAura = value, "Dragon's Flight, 30 seconds after Dragonfire Dive"));
                auras.Add(new AuraSwitch("Starcross", () => dragoon.ShowStarcrossAura, value => dragoon.ShowStarcrossAura = value, "Starcross Ready, 20 seconds after Stardiver (the same place as Stardiver)"));
                break;
            case 30:
                // In the order the Ninja learns them: Shadow Walker (Suiton, 45), Phantom Kamaitachi (82), Raiju (90) and Tenri Jindo (100).
                var ninja = settings.Ninja;
                auras.Add(new AuraSwitch("Shadow Walker", () => ninja.ShowShadowWalkerAura, value => ninja.ShowShadowWalkerAura = value, "Shadow Walker is on after Suiton: Kunai's Bane can be used"));
                auras.Add(new AuraSwitch("Phantom Kamaitachi", () => ninja.ShowPhantomKamaitachiAura, value => ninja.ShowPhantomKamaitachiAura = value, "Phantom Kamaitachi Ready, 30 seconds after Bunshin"));
                auras.Add(new AuraSwitch("Raiju", () => ninja.ShowRaijuAura, value => ninja.ShowRaijuAura = value, "Raiju Ready stacks (3, 2 or 1) for Forked Raiju or Fleeting Raiju"));
                auras.Add(new AuraSwitch("Tenri Jindo", () => ninja.ShowTenriJindoAura, value => ninja.ShowTenriJindoAura = value, "Tenri Jindo Ready, after Ten Chi Jin"));
                break;
            case 21:
                // In the order the Warrior learns them: Primal Rend (90), Primal Wrath (96) and Primal Ruination (100).
                var warrior = settings.Warrior;
                auras.Add(new AuraSwitch("Primal Rend", () => warrior.ShowRendAura, value => warrior.ShowRendAura = value, "Primal Rend Ready, after Inner Release"));
                auras.Add(new AuraSwitch("Primal Wrath", () => warrior.ShowWrathAura, value => warrior.ShowWrathAura = value));
                auras.Add(new AuraSwitch("Primal Ruination", () => warrior.ShowRuinationAura, value => warrior.ShowRuinationAura = value, "Primal Ruination Ready, after Primal Rend"));
                break;
            case 23:
                // In the order the Bard learns them: Hawk's Eye, Barrage (38), Pitch Perfect (52), Blast Arrow (86), Resonant Arrow (96), Radiant Encore (100).
                var bard = settings.BardAura;
                auras.Add(new AuraSwitch("Hawk's Eye", () => bard.ShowHawksEyeAura, value => bard.ShowHawksEyeAura = value, "Refulgent Arrow and Shadowbite ready"));
                auras.Add(new AuraSwitch("Barrage", () => bard.ShowBarrageAura, value => bard.ShowBarrageAura = value, "It takes the place of Hawk's Eye while it lasts"));
                auras.Add(new AuraSwitch("Blast Arrow", () => bard.ShowBlastArrowAura, value => bard.ShowBlastArrowAura = value));
                auras.Add(new AuraSwitch("Resonant Arrow", () => bard.ShowResonantArrowAura, value => bard.ShowResonantArrowAura = value));
                auras.Add(new AuraSwitch("Radiant Encore", () => bard.ShowRadiantEncoreAura, value => bard.ShowRadiantEncoreAura = value));
                break;
            case 24:
                var whiteMage = settings.WhiteMageAura;
                // In the order the White Mage learns them: Freecure (32), Divine Grace (80, Temperance) and Sacred Sight (92, Presence of Mind).
                auras.Add(new AuraSwitch("Freecure", () => whiteMage.ShowFreeCureAura, value => whiteMage.ShowFreeCureAura = value, "The next Cure II costs no MP"));
                auras.Add(new AuraSwitch("Divine Grace", () => whiteMage.ShowDivineGraceAura, value => whiteMage.ShowDivineGraceAura = value, "Temperance grants it for 30 seconds: Divine Caress can follow"));
                auras.Add(new AuraSwitch("Sacred Sight", () => whiteMage.ShowSacredSightAura, value => whiteMage.ShowSacredSightAura = value, "Glare IV, three stacks after Presence of Mind"));
                break;
            case 25:
                var blackMage = settings.BlackMage;
                // In the order the Black Mage learns them: Thunderhead (45, Thunder III), Firestarter (56) and Paradox (90).
                auras.Add(new AuraSwitch("Thunderhead", () => blackMage.ShowThunderheadAura, value => blackMage.ShowThunderheadAura = value, "The next Thunder is instant (30 seconds)"));
                auras.Add(new AuraSwitch("Firestarter", () => blackMage.ShowFirestarterAura, value => blackMage.ShowFirestarterAura = value, "The next Fire III is instant and costs no MP (30 seconds)"));
                auras.Add(new AuraSwitch("Paradox", () => blackMage.ShowParadoxAura, value => blackMage.ShowParadoxAura = value, "Paradox can be cast"));
                break;
            case 27:
                var summoner = settings.SummonerAura;
                // In the order the Summoner learns them: Deathflare (60, Astral Flow), Ruin IV (62), Enkindle Bahamut (70), Enkindle Phoenix and Rekindle (80), the primals' follow-ups (86), Searing Flash (96), Enkindle Solar Bahamut and Sunflare (100).
                auras.Add(new AuraSwitch("Deathflare", () => summoner.ShowDeathflareAura, value => summoner.ShowDeathflareAura = value, "Astral Flow in the Dreadwyrm Trance (Bahamut)"));
                auras.Add(new AuraSwitch("Ruin IV", () => summoner.ShowRuinIVAura, value => summoner.ShowRuinIVAura = value, "Energy Drain and Energy Siphon give Further Ruin (60 seconds): Ruin IV can be used"));
                auras.Add(new AuraSwitch("Enkindle Bahamut", () => summoner.ShowEnkindleBahamutAura, value => summoner.ShowEnkindleBahamutAura = value, "Akh Morn, while Bahamut is out"));
                auras.Add(new AuraSwitch("Enkindle Phoenix", () => summoner.ShowEnkindlePhoenixAura, value => summoner.ShowEnkindlePhoenixAura = value, "Revelation, while Phoenix is out"));
                auras.Add(new AuraSwitch("Rekindle", () => summoner.ShowRekindleAura, value => summoner.ShowRekindleAura = value, "Astral Flow in the Firebird Trance (Phoenix)"));
                auras.Add(new AuraSwitch("Crimson Cyclone", () => summoner.ShowCrimsonCycloneAura, value => summoner.ShowCrimsonCycloneAura = value, "Astral Flow with Ifrit's Favor"));
                auras.Add(new AuraSwitch("Crimson Strike", () => summoner.ShowCrimsonStrikeAura, value => summoner.ShowCrimsonStrikeAura = value, "After Crimson Cyclone"));
                auras.Add(new AuraSwitch("Mountain Buster", () => summoner.ShowMountainBusterAura, value => summoner.ShowMountainBusterAura = value, "Astral Flow with Titan's Favor"));
                auras.Add(new AuraSwitch("Slipstream", () => summoner.ShowSlipstreamAura, value => summoner.ShowSlipstreamAura = value, "Astral Flow with Garuda's Favor"));
                auras.Add(new AuraSwitch("Searing Flash", () => summoner.ShowSearingFlashAura, value => summoner.ShowSearingFlashAura = value, "Searing Light gives Ruby's Glimmer (30 seconds): Searing Flash can be used"));
                auras.Add(new AuraSwitch("Enkindle Solar Bahamut", () => summoner.ShowEnkindleSolarBahamutAura, value => summoner.ShowEnkindleSolarBahamutAura = value, "Exodus, while Solar Bahamut is out"));
                auras.Add(new AuraSwitch("Sunflare", () => summoner.ShowSunflareAura, value => summoner.ShowSunflareAura = value, "Astral Flow in the Lightwyrm Trance (Solar Bahamut)"));
                break;
            case 35:
                var redMage = settings.RedMage;
                // In the order the Red Mage learns them: Verfire and Verstone, Vice of Thorns (92, Embolden) and Prefulgence (100, Manafication).
                auras.Add(new AuraSwitch("Verfire and Verstone", () => redMage.ShowProcAuras, value => redMage.ShowProcAuras = value));
                auras.Add(new AuraSwitch("Vice of Thorns", () => redMage.ShowViceOfThornsAura, value => redMage.ShowViceOfThornsAura = value, "Embolden gives it (30 seconds): Vice of Thorns can be used"));
                auras.Add(new AuraSwitch("Prefulgence", () => redMage.ShowPrefulgenceAura, value => redMage.ShowPrefulgenceAura = value, "Manafication gives it (30 seconds): Prefulgence can be used"));
                break;
            case 38:
                var dancer = settings.Dancer;
                auras.Add(new AuraSwitch("Threefold Fan Dance", () => dancer.ShowThreefoldAura, value => dancer.ShowThreefoldAura = value));
                // In the order the Dancer learns them: Fan Dance III (66), Fan Dance IV (86) and Last Dance (92).
                auras.Add(new AuraSwitch("Fourfold Fan Dance", () => dancer.ShowFourfoldAura, value => dancer.ShowFourfoldAura = value));
                auras.Add(new AuraSwitch("Last Dance", () => dancer.ShowLastDanceAura, value => dancer.ShowLastDanceAura = value, "Last Dance Ready, 30 seconds after Standard Finish or Finishing Move"));
                break;
            case 39:
                var reaper = settings.Reaper;
                // In the order the Reaper learns them: Harpe (15), Plentiful Harvest and Ideal Host (88, together), Sacrificium (92) and Perfectio (100).
                auras.Add(new AuraSwitch("Enhanced Harpe", () => reaper.ShowEnhancedHarpeAura, value => reaper.ShowEnhancedHarpeAura = value, "Hell's Ingress and Hell's Egress make the next Harpe instant (10 s)"));
                auras.Add(new AuraSwitch("Plentiful Harvest", () => reaper.ShowPlentifulHarvestAura, value => reaper.ShowPlentifulHarvestAura = value, "Immortal Sacrifice without Bloodsown Circle: Plentiful Harvest can be used (30 s)"));
                auras.Add(new AuraSwitch("Ideal Host", () => reaper.ShowIdealHostAura, value => reaper.ShowIdealHostAura = value, "Plentiful Harvest gives it (30 s): the next Enshroud costs no Shroud"));
                auras.Add(new AuraSwitch("Sacrificium", () => reaper.ShowSacrificiumAura, value => reaper.ShowSacrificiumAura = value, "Enshroud gives it from level 92 (30 s)"));
                auras.Add(new AuraSwitch("Perfectio", () => reaper.ShowPerfectioParataAura, value => reaper.ShowPerfectioParataAura = value, "After Communio (30 s): Perfectio can be used"));
                break;
        }
    }
}
