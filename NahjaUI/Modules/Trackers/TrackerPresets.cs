using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;
using NahjaUI.Core.Layout;
using NahjaUI.Game;
using ActionSheet = Lumina.Excel.Sheets.Action;

namespace NahjaUI.Modules.Trackers;

/// <summary>
/// Ready-made sets of trackers for a job. They are written by NAME (statuses and abilities) and the ids are looked up in the game's
/// data when the preset is applied, so they are always the ids of the installed game version. What is created is ordinary
/// groups and trackers: they can be edited, moved or deleted like any other.
/// </summary>
internal static class TrackerPresets
{
    /// <summary>The preset of a job, or null when it has none (yet).</summary>
    public static string? NameForJob(uint jobId) => JobSetups.NameOfJob(jobId);

    // Every job with a setup, in the order of the game's job list.
    public static readonly string[] Names = JobSetups.Names.ToArray();

    /// <summary>Creates the groups and trackers of a preset. Returns a short report to show to the user.</summary>
    public static string Apply(TrackerEngine engine, string name, bool positions)
    {
        // From the button: what is already there is kept as it is; what was deleted comes back. The positions only if the user asked for them.
        return JobSetups.Names.Contains(name) ? JobSetups.Apply(engine.Plugin, engine, name, restore: true, positions: positions) : "Unknown preset.";
    }

    /// <summary>Imports the presets of every job again (the trackers that were deleted come back, the ones that exist are not touched).</summary>
    public static string ApplyAll(TrackerEngine engine, bool positions)
    {
        var done = 0;
        foreach (var name in Names)
        {
            JobSetups.Apply(engine.Plugin, engine, name, restore: true, positions: positions);
            done++;
        }

        return positions
            ? $"Presets of {done} jobs imported again. The trackers you had are untouched; the ones that were missing came back, and every job is in the standard column."
            : $"Presets of {done} jobs imported again. The trackers you had are untouched; only the ones that were missing came back. No position was changed.";
    }

    // ---------------------------------------------------------------- builder

    internal sealed class Builder
    {
        private readonly TrackerEngine engine;
        private readonly uint jobId;
        private readonly List<uint> jobIds;
        private readonly List<TrackerGroupRuntime> groups = new();


        /// <summary>The trackers are for PvP: they load only there and look up the PvP version of every action and status.</summary>
        public bool Pvp { get; init; }

        private TrackerPvpMode Where => Pvp ? TrackerPvpMode.PvpOnly : TrackerPvpMode.PveOnly;

        public Builder(TrackerEngine engine, uint jobId)
        {
            this.engine = engine;
            this.jobId = jobId;
            jobIds = new List<uint> { jobId };
        }

        /// <summary>For trackers of every job (Sprint): they have no job filter.</summary>
        public Builder(TrackerEngine engine)
        {
            this.engine = engine;
            jobIds = new List<uint>();
        }

        /// <summary>For trackers shared by several jobs (a role): they load on all of them.</summary>
        public Builder(TrackerEngine engine, params uint[] jobs)
        {
            this.engine = engine;
            jobId = jobs[0];
            jobIds = new List<uint>(jobs);
        }

        // ---- The NahjaUI way of laying out a job (see "Job setups" in the project brief): a column of rows, each one at its own height (no anchors between them: the user can move them freely).

        /// <summary>Puts a layout at the top of a column: its top centre at the given height below the middle of the screen.</summary>
        public static void AttachToScreenTop(ElementLayout layout, int topY)
        {
            layout.AttachTo = null;
            layout.ScreenAnchor = AnchorPoint.Center;
            layout.SelfAnchor = AnchorPoint.Top;
            layout.OffsetX = 0;
            layout.OffsetY = topY;
        }

        /// <summary>A row of icons (32x24, rounded, trimmed, growing from the centre). Its place in the column is set afterwards.</summary>
        public TrackerGroupRuntime Row(string name, int spacing)
        {
            var group = engine.AddGroup();
            var definition = group.Definition;
            definition.Name = name;
            definition.Growth = GroupGrowth.FromCenterHorizontal;
            definition.Spacing = spacing;
            definition.IconWidth = 32;
            definition.IconHeight = 24;

            var template = definition.Template ??= new TrackerDefinition();
            template.Load.JobIds = new List<uint>(jobIds);
            template.Load.Where = Where;

            group.Element.Layout.Width = 32;
            group.Element.Layout.Height = 24;
            groups.Add(group);
            return group;
        }

        /// <summary>A row that every job shares (Rotation, CDs, Defensive CDs, Role Actions): it is made once; the trackers added to it keep the job(s) of this builder.</summary>
        public TrackerGroupRuntime SharedRow(string id)
        {
            var group = engine.EnsureSharedGroup(id);
            if (!groups.Contains(group))
                groups.Add(group);

            return group;
        }

        // A short enhancement or a ready action: shown only while it is on you, with its time (and stacks) and a glow.
        // iconAbility: show the icon of this ability instead of the icon of the status (the game's status icon can carry its own stack count).
        public void Enhancement(TrackerGroupRuntime group, string statusName, bool stacks = false, string? iconAbility = null, bool enabled = true, bool glow = true)
        {
            StatusTracker(group, statusName, glow: glow, stacks: stacks, iconAbility: iconAbility, enabled: enabled);
        }

        // An enfeeblement that is yours on the target and must always be up (a DoT, the Bard's poisons): always shown, with its time, red and dimmed while it
        // is missing. An enfeeblement that is replaced as the job levels up (Aero, Aero II, Dia) is ONE tracker named like the newest; the names go newest first.
        public void Enfeeblement(TrackerGroupRuntime group, params string[] statusNames)
        {
            var tracker = NewTracker(group, statusNames[0]);
            AddUpkeepRules(tracker, TrackerUnit.Target, statusNames);
        }

        // The same, shown only while an enemy is targeted (a debuff has nobody to land on without a target: Chaotic Spring).
        public void TargetedEnfeeblement(TrackerGroupRuntime group, params string[] statusNames)
        {
            var tracker = NewTracker(group, statusNames[0]);
            AddUpkeepRules(tracker, TrackerUnit.Target, statusNames);
            tracker.Load.Target = TrackerTargetMode.EnemyTargetedOnly;
        }

        // The same, made switched off or on (enabled false: the tracker is there but off, for a job whose gauge already follows the debuff).
        public void Enfeeblement(TrackerGroupRuntime group, bool enabled, params string[] statusNames)
        {
            var tracker = NewTracker(group, statusNames[0]);
            AddUpkeepRules(tracker, TrackerUnit.Target, statusNames);
            tracker.Enabled = enabled;
        }

        // A step of a combo: shown only while the game makes it glow (its button changes into it). No text.
        // A step that the game upgrades by level (Rage of Halone into Royal Authority) is ONE tracker: it follows the lowest ability (the game
        // upgrades the button by itself) and is named like the newest one (shownName).
        public void Step(TrackerGroupRuntime group, string abilityName, string? shownName = null, bool withTime = false, bool enabled = true)
        {
            var tracker = NewTracker(group, shownName ?? abilityName);
            tracker.Enabled = enabled;
            var id = FindAction(abilityName, jobId, Pvp);
            if (id == 0)
                Missing.Add($"ability \"{abilityName}\"");

            var rule = new TrackerRule { Kind = ConditionKind.AbilityHighlighted, ActionId = id, Glow = true };

            // withTime: the time of the ability is drawn over the icon while the game lights it (Goring Blade).
            if (withTime)
                rule.Texts.Add(TimeText());

            tracker.Rules.Add(rule);
        }

        // The steps of a chain that is always the same button (Scarlet Delirium, Comeuppance, Torcleaver): ONE tracker.
        // The game lights the first step all the time (and the button in its normal form, Bloodspiller, glows with gauge), so the first step
        // cannot be read from the game's highlight. Instead: the later steps are read from the combo of the game (like Confiteor), newest first,
        // and the first step is shown while the status that enables the chain is on you (with the icon of the first step). The icon then follows the button.
        public void Chain(TrackerGroupRuntime group, string enablingStatus, params string[] stepNames)
            => ChainCore(group, true, enablingStatus, stepNames);

        // The same, made switched off or on (enabled false: the tracker is there but off, for a job whose aura already shows the chain).
        public void Chain(TrackerGroupRuntime group, bool enabled, string enablingStatus, params string[] stepNames)
            => ChainCore(group, enabled, enablingStatus, stepNames);

        private void ChainCore(TrackerGroupRuntime group, bool enabled, string enablingStatus, string[] stepNames)
        {
            var tracker = NewTracker(group, stepNames[0]);
            tracker.Enabled = enabled;

            for (var i = stepNames.Length - 1; i >= 1; i--)
            {
                var id = FindAction(stepNames[i], jobId, Pvp);
                if (id == 0)
                    Missing.Add($"ability \"{stepNames[i]}\"");
                else
                    TrackedActions.Add(id);

                tracker.Rules.Add(new TrackerRule { Kind = ConditionKind.AbilityHighlighted, ActionId = id, Glow = true });
            }

            // The first step is shown with the icon of the status (automatic).
            var first = StatusRule(enablingStatus, glow: true);
            tracker.Rules.Add(first);
        }

        // The stance of a tank (Iron Will, Defiance, Grit, Royal Guard): shown only while it is off (red and dimmed), no text.
        public void Stance(TrackerGroupRuntime group, string statusName)
        {
            var tracker = NewTracker(group, statusName);
            var id = FindStatus(statusName, Pvp);
            if (id == 0)
                Missing.Add($"status \"{statusName}\"");

            tracker.Rules.Add(new TrackerRule
            {
                // Only there while the status is missing (red and dimmed); when it is on, the tracker is not shown at all.
                Kind = ConditionKind.StatusMissing,
                Unit = TrackerUnit.Player,
                StatusId = id,
                Red = true,
                Dim = true,
            });

            // Closed Position needs a dance partner: with nobody in the party there is nothing to warn about.
            tracker.Load.OnlyInParty = statusName == "Closed Position";

            // Soulsow (Reaper) is thrown before the pull to have Harvest Moon ready: it takes five seconds, so in combat there is nothing to warn about.
            if (statusName == "Soulsow")
                tracker.Load.Combat = TrackerCombatMode.OutOfCombatOnly;
        }

        // The pet of a job (Carbuncle): shown only while there is none out (red and dimmed, the icon of the ability that summons it), no text. Like the stance of a tank.
        public void PetMissing(TrackerGroupRuntime group, string abilityName)
        {
            var tracker = NewTracker(group, abilityName);
            var rule = new TrackerRule { Kind = ConditionKind.PetMissing, Red = true, Dim = true };
            UseAbilityIcon(rule, abilityName);
            tracker.Rules.Add(rule);
        }

        // An enhancement of yours to keep up (Surging Tempest): always shown, with its time; red and dimmed while it is missing.
        // The names that replace each other as the job levels up go newest first, in one tracker.
        public void Upkeep(TrackerGroupRuntime group, params string[] statusNames)
        {
            var tracker = NewTracker(group, statusNames[0]);
            AddUpkeepRules(tracker, TrackerUnit.Player, statusNames);
        }

        // A buff of yours to keep up, quiet like a DoT: washed out with its time small while it has time left, in full colour with the time big when
        // few seconds are left (time to renew). It is only there while an enemy is targeted or you are in combat: out of a fight, with nobody (or a friend) targeted, nothing shown.
        public void QuietUpkeep(TrackerGroupRuntime group, params string[] statusNames)
        {
            var tracker = NewTracker(group, statusNames[0]);
            AddUpkeepRules(tracker, TrackerUnit.Player, statusNames, quiet: true);
            tracker.Load.Target = TrackerTargetMode.EnemyTargetedOrInCombat;
        }

        // The quiet upkeep made switched off or on.
        public void QuietUpkeep(TrackerGroupRuntime group, bool enabled, params string[] statusNames)
        {
            var tracker = NewTracker(group, statusNames[0]);
            AddUpkeepRules(tracker, TrackerUnit.Player, statusNames, quiet: true);
            tracker.Load.Target = TrackerTargetMode.EnemyTargetedOrInCombat;
            tracker.Enabled = enabled;
        }

        // The same, made switched off or on (enabled false: the tracker is there but off, for a job whose gauge already follows the status).
        public void Upkeep(TrackerGroupRuntime group, bool enabled, params string[] statusNames)
        {
            var tracker = NewTracker(group, statusNames[0]);
            AddUpkeepRules(tracker, TrackerUnit.Player, statusNames);
            tracker.Enabled = enabled;
        }

        // One name: a single rule that is always shown. Several names: one rule for each while it is on (the icon is the one of the status
        // that is there), and a last one that is red while none of them is on, with the icon of the newest.
        private void AddUpkeepRules(TrackerDefinition tracker, TrackerUnit unit, string[] statusNames, bool quiet = false)
        {
            var ids = new uint[statusNames.Length];
            for (var i = 0; i < statusNames.Length; i++)
            {
                ids[i] = FindStatus(statusNames[i], Pvp);
                if (ids[i] == 0)
                    Missing.Add($"status \"{statusNames[i]}\"");
            }

            TrackerRule Make(ConditionKind kind, uint id)
            {
                return new TrackerRule
                {
                    Kind = kind,
                    Unit = unit,
                    StatusId = id,
                    OnlyMine = unit == TrackerUnit.Target,
                };
            }

            // A status of yours on the TARGET (a DoT) is kept up all the time, so it stays quiet while there is time left and calls for attention only when it
            // is about to run out. The triggers are tried in order and the first one that matches decides, so they go in two blocks:
            // 1. For each name, newest first, the two triggers of the status being on: with RefreshWindowSeconds left or fewer, the icon in full
            //    color with the time big in the center (time to refresh); with more, the icon dimmed and washed out with the time small.
            // 2. Then, for each name, newest first, the red warning while it is missing.
            // All the "present" triggers come before any red warning on purpose: when several versions of a DoT can be on the enemy (the Black Mage Thunders:
            // the single-target and the area ones are learned at the same time and only one can be on), the warning of a version that is not on must never
            // win over the version that is. The engine skips the warnings whose ability is not available yet (Dia at level 72, Aero II at 46...), so below the
            // newest level the warning is the one of the version of the DoT that the player has.
            if (unit == TrackerUnit.Target || quiet)
            {
                foreach (var id in ids)
                {
                    var refresh = Make(ConditionKind.StatusPresent, id);
                    refresh.MaxRemaining = quiet ? QuietRefreshWindowSeconds : RefreshWindowSeconds;
                    refresh.Texts.Add(TimeText());
                    tracker.Rules.Add(refresh);

                    var steady = Make(ConditionKind.StatusPresent, id);
                    steady.Dim = true;
                    steady.Desaturate = true;
                    steady.Texts.Add(SmallTimeText());
                    tracker.Rules.Add(steady);
                }

                foreach (var id in ids)
                {
                    var missing = Make(ConditionKind.StatusMissing, id);
                    missing.Red = true;
                    missing.Dim = true;
                    tracker.Rules.Add(missing);
                }

                return;
            }

            if (ids.Length == 1)
            {
                var onlyPresent = Make(ConditionKind.StatusPresent, ids[0]);
                onlyPresent.Texts.Add(TimeText());
                tracker.Rules.Add(onlyPresent);

                var onlyMissing = Make(ConditionKind.StatusMissing, ids[0]);
                onlyMissing.Red = true;
                onlyMissing.Dim = true;
                tracker.Rules.Add(onlyMissing);
                return;
            }

            foreach (var id in ids)
            {
                var present = Make(ConditionKind.StatusPresent, id);
                present.Texts.Add(TimeText());
                tracker.Rules.Add(present);
            }

            // One warning for each name, newest first: the engine skips the ones whose ability is not available yet (Dia at level 72, Aero II at 46...),
            // so below the newest level the warning is for the version of the DoT that the player has.
            foreach (var id in ids)
            {
                var missing = Make(ConditionKind.StatusMissing, id);
                missing.Red = true;
                missing.Dim = true;
                tracker.Rules.Add(missing);
            }
        }

        // An ability: while its follow-up can be used, the follow-up; while its effect is on you, the time of the effect; otherwise its cooldown (dimmed while it cannot be used).
        // Alternative names (an ability that is replaced at a higher level) go newest first: the engine skips the ones not learned.
        public void Cd(TrackerGroupRuntime group, string trackerName, string[] abilities, string[]? effects = null, bool charges = false, bool glow = true, bool effectStacks = false, bool abilityIcon = false, bool spender = false, bool effectOnlyMine = false, string? followUp = null, bool showWhenReady = true, bool enabled = true, bool litFirst = false)
        {
            // The abilities that the game turns into each other as the job levels up (Sheltron into Holy Sheltron, Berserk into Inner Release) are ONE ability: the one
            // learned first. The game gives the current form of it by itself (and its icon), so two triggers are enough (on cooldown, off cooldown), and the tracker
            // is named like it. Abilities of the same level (Astral Draw and Umbral Draw) are two buttons, not one that is replaced: they stay as they are.
            var names = abilities;
            if (abilities.Length > 1)
            {
                var levels = abilities.Select(name => ActionLevel(FindAction(name, 0))).ToArray();
                if (levels.All(level => level > 0) && levels.Distinct().Count() == levels.Length)
                    abilities = new[] { abilities[Array.IndexOf(levels, levels.Min())] };
            }

            if (trackerName != abilities[0] && (names.Contains(trackerName) || (effects?.Contains(trackerName) ?? false)))
                trackerName = abilities[0];

            var tracker = NewTracker(group, trackerName);

            // followUp: another ability with its own cooldown that the game lights up after this one (Salt and Darkness after Salted Earth).
            // While it can be used it is shown first, with glow; the rest of the time the tracker is the main ability (its effect, then its cooldown).
            if (followUp is not null)
            {
                // It glows: it is the one to press now (it can be used once for each cast of the main ability).
                var follow = AbilityRule(followUp, ConditionKind.AbilityUsable);
                follow.Glow = true;
                tracker.Rules.Add(follow);

                // Its own cooldown does not matter (it can only be used inside the window of the effect of the main ability): the text is the time left of that effect.
                var window = effects?.FirstOrDefault();
                if (window is not null)
                {
                    var windowId = StatusRule(window, glow: false).StatusId;
                    if (windowId != 0)
                    {
                        var text = TimeText();
                        text.Sources[0] = new TrackerTextSource { Source = TextSource.StatusTime, StatusId = windowId };
                        follow.Texts.Add(text);
                    }
                }
            }

            foreach (var effect in effects ?? Array.Empty<string>())
            {
                var effectRule = StatusRule(effect, glow: false);

                // effectOnlyMine: the effect counts only if you applied it (another player of your job can put the same one on you).
                effectRule.OnlyMine = effectOnlyMine;

                // abilityIcon: while the effect is on, the icon is the one of the ability (not the one of the status).
                if (abilityIcon)
                    UseAbilityIcon(effectRule, abilities[0]);

                effectRule.Texts.Add(TimeText());

                if (effectStacks)
                    effectRule.Texts.Add(StacksText());

                // An ability with charges (Oblation): while its effect is on, the charges still shown are the ones of the ability.
                else if (charges)
                {
                    var chargesText = StacksText();
                    chargesText.Sources[0] = new TrackerTextSource { Source = TextSource.AbilityCharges, ActionId = FindAction(abilities[0], jobId, Pvp) };
                    effectRule.Texts.Add(chargesText);
                }

                tracker.Rules.Add(effectRule);
            }

            // The abilities of the list are versions of the same one (Berserk and Inner Release, Sentinel and Guardian): one tracker, with one rule
            // for each, the newest first. An ability that is not learned yet is skipped, so the tracker follows the right version at every level
            // (the versions do not always share their cooldown, so following only the oldest one is wrong).
            // The tracker keeps the name it was given (the newest version).
            var chosen = NewestFirst(abilities);

            // An ability that the game says stores several charges shows them even when the preset did not say so.
            if (!charges)
                charges = chosen.Any(name => HasCharges(FindAction(name, jobId, Pvp)));

            foreach (var abilityName in chosen)
            {
                // Newest version first; for each one: highlighted by the game (glow), on cooldown (dimmed), off cooldown.
                if (glow)
                {
                    var highlighted = AbilityRule(abilityName, ConditionKind.AbilityHighlighted);
                    highlighted.Glow = true;
                    AddCooldownTexts(highlighted, charges);
                    tracker.Rules.Add(highlighted);
                }

                // litFirst (with spender): the lit rule goes before the cooldown one, so while the game lights the button it is shown as it is even if the cooldown is running.
                if (spender && litFirst)
                {
                    var litBefore = AbilityRule(abilityName, ConditionKind.AbilityHighlighted);
                    if (charges)
                        AddCooldownTexts(litBefore, charges);
                    tracker.Rules.Add(litBefore);
                }

                var onCooldown = AbilityRule(abilityName, ConditionKind.AbilityOnCooldown);
                onCooldown.Dim = true;
                AddCooldownTexts(onCooldown, charges);
                tracker.Rules.Add(onCooldown);

                // spender: the ability costs gauge and the game lights its button only while there is enough. Lit = shown as it is (no glow);
                // ready but not lit = not enough gauge: dimmed.
                // With charges the lit one also shows them (and the recharge time while one is coming back).
                if (spender && !litFirst)
                {
                    var lit = AbilityRule(abilityName, ConditionKind.AbilityHighlighted);
                    if (charges)
                        AddCooldownTexts(lit, charges);
                    tracker.Rules.Add(lit);
                }

                // Ready: no text (only the charges of an ability that has them: with all of them, nothing else is drawn).
                // showWhenReady = false (Sprint): no rule for it, so the tracker is hidden while the ability is ready.
                if (showWhenReady)
                {
                    var offCooldown = AbilityRule(abilityName, ConditionKind.AbilityOffCooldown);
                    offCooldown.Dim = spender;
                    if (charges)
                        AddCooldownTexts(offCooldown, charges);
                    tracker.Rules.Add(offCooldown);
                }
            }

            tracker.Enabled = enabled;
        }

        private static void AddCooldownTexts(TrackerRule rule, bool charges)
        {
            rule.Texts.Add(TimeText());

            if (charges)
                rule.Texts.Add(StacksText());
        }

        // A spell of the Blue Mage's spellbook: it is shown ONLY while its effect is on you or while it recharges, and it is hidden the rest of
        // the time (a spell that is not in the active set never recharges and never gives an effect, so it never appears).
        // The global cooldown does not count as a recharge.
        public void Spell(TrackerGroupRuntime group, string spellName, string? effectName = null)
        {
            var tracker = NewTracker(group, spellName);

            if (effectName is not null)
            {
                var effectRule = StatusRule(effectName, glow: false);
                effectRule.Texts.Add(TimeText());
                tracker.Rules.Add(effectRule);
            }

            var rule = AbilityRule(spellName, ConditionKind.AbilityOnCooldown);
            rule.Dim = true;
            rule.Texts.Add(TimeText());
            tracker.Rules.Add(rule);
        }

        // A group that was created and turned out to be empty (and was deleted) is not styled at the end.
        public void Forget(TrackerGroupRuntime group) => groups.Remove(group);

        public int Count { get; private set; }

        /// <summary>The abilities (action ids) that have a tracker made by this builder.</summary>
        public HashSet<uint> TrackedActions { get; } = new();

        /// <summary>Adds the result of another builder (trackers created and names not found) to this report.</summary>
        public void Add(int count, IEnumerable<string> missing)
        {
            Count += count;
            Missing.AddRange(missing);
        }
        public List<string> Missing { get; } = new();

        // An enhancement or a ready action: shown only while the status is on you. Text: its time (and, optionally, its stacks).
        public void StatusTracker(TrackerGroupRuntime group, string statusName, bool glow = false, bool stacks = false, string? iconAbility = null, bool enabled = true)
        {
            var tracker = NewTracker(group, statusName);
            tracker.Enabled = enabled;
            var rule = StatusRule(statusName, glow);
            UseAbilityIcon(rule, iconAbility);
            rule.Texts.Add(TimeText());

            if (stacks)
                rule.Texts.Add(StacksText());

            tracker.Rules.Add(rule);
        }

        // A status that only needs to be seen: shown while it is up, no text and it never glows (Jog: the game gives it when Sprint ends and
        // takes it away in combat or when the area changes).
        public void PlainStatus(TrackerGroupRuntime group, string statusName)
        {
            var tracker = NewTracker(group, statusName);
            tracker.Rules.Add(StatusRule(statusName, false));
        }

        // The look of the groups is copied into every tracker once they all exist.
        public void Finish()
        {
            foreach (var group in groups)
                engine.ApplyGroupStyle(group);
        }

        private TrackerDefinition NewTracker(TrackerGroupRuntime group, string name)
        {
            var runtime = engine.AddNew(group);
            var definition = runtime.Definition;
            definition.Name = name;
            definition.Rules.Clear();
            definition.Load.JobIds = new List<uint>(jobIds);
            definition.Load.Where = Where;
            Count++;
            return definition;
        }

        private TrackerRule StatusRule(string statusName, bool glow)
        {
            var id = FindStatus(statusName, Pvp);
            if (id == 0)
                Missing.Add($"status \"{statusName}\"");

            return new TrackerRule
            {
                Kind = ConditionKind.StatusPresent,
                Unit = TrackerUnit.Player,
                StatusId = id,
                Glow = glow,

                // Every trigger of "the effect is active" (a status on the player) pulses.
                Pulse = true,
            };
        }

        // The rule shows the icon of an ability, whatever it tracks.
        private void UseAbilityIcon(TrackerRule rule, string? abilityName)
        {
            if (abilityName is null)
                return;

            var id = FindAction(abilityName, jobId, Pvp);
            if (id == 0)
            {
                Missing.Add($"ability \"{abilityName}\" (for an icon)");
                return;
            }

            rule.Icon = IconSource.Ability;
            rule.IconActionId = id;
        }

        private TrackerRule AbilityRule(string abilityName, ConditionKind kind)
        {
            var id = FindAction(abilityName, jobId, Pvp);
            if (id == 0)
                Missing.Add($"ability \"{abilityName}\"");
            else
                TrackedActions.Add(id);

            return new TrackerRule
            {
                Kind = kind,
                ActionId = id,
            };
        }

        // 12 px, centred, no offset: the time (status time or cooldown of the active trigger).
        // The seconds left at which a status of the target that is kept up (a DoT) turns into the full color "refresh it now" look.
        private const float RefreshWindowSeconds = 6f;

        // The buffs to keep up (Hunter's Instinct, Swiftscaled) call for attention earlier: the Vicewinder combo takes several GCDs and Reawaken does not let them be renewed.
        private const float QuietRefreshWindowSeconds = 12f;

        // The time of a status that is not urgent yet: the same size as the urgent one (12 px), in the center, so the number does not jump in size.
        private static TrackerTextDefinition SmallTimeText() => new()
        {
            Size = 12,
            Anchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Sources = { new TrackerTextSource { Source = TextSource.OwnTime } }
        };

        private static TrackerTextDefinition TimeText() => new()
        {
            Size = 12,
            Anchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Sources = { new TrackerTextSource { Source = TextSource.OwnTime } }
        };

        // 9 px, bottom right, 3 px up (the saved offset counts downwards, so it is -3): the stacks of the status or the charges of the ability.
        private static TrackerTextDefinition StacksText() => new()
        {
            Size = 9,
            Anchor = AnchorPoint.BottomRight,
            OffsetX = 0,
            OffsetY = -3,
            Sources = { new TrackerTextSource { Source = TextSource.OwnStacks } }
        };
    }

    // ---------------------------------------------------------------- lookup by name

    // The abilities from the one learned at the highest level to the lowest (names that do not exist keep their place at the end, so they are reported).
    private static string[] NewestFirst(string[] abilities)
    {
        return abilities
            .OrderByDescending(name => ActionLevel(FindAction(name, 0)))
            .ToArray();
    }

    private static bool HasCharges(uint actionId)
    {
        return actionId != 0 && FFXIVClientStructs.FFXIV.Client.Game.ActionManager.GetMaxCharges(actionId, 100) > 1;
    }

    private static int ActionLevel(uint actionId)
    {
        return actionId != 0 && Plugin.DataManager.GetExcelSheet<ActionSheet>().TryGetRow(actionId, out var row) ? row.ClassJobLevel : 0;
    }

    // The ids of the statuses that were checked in the game, by name (PvE). The filters of statuses use them too.
    internal static readonly Dictionary<string, uint> ConfirmedStatusIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Rampart"] = 1191,
        // The Bard's proc (30 s): the table has an older status with the same name (id 123) that never shows up.
        ["Hawk's Eye"] = 3861,
        ["Arm's Length"] = 1209,
        ["Iron Will"] = 79,
        ["Divine Might"] = 2673,
        ["Requiescat"] = 1368,
        ["Fight or Flight"] = 76,
        ["Hallowed Ground"] = 82,
        ["Cover"] = 80,
        ["Sheltron"] = 1856,
        ["Holy Sheltron"] = 2674,
        ["Passage of Arms"] = 1175,
        ["Divine Veil"] = 1362,
        ["Sentinel"] = 74,
        ["Guardian"] = 3829,
        ["Bulwark"] = 77,
        ["Defiance"] = 91,
        ["Wrathful"] = 3901,
        ["Primal Rend Ready"] = 2624,
        ["Primal Ruination Ready"] = 3834,
        ["Surging Tempest"] = 2677,
        ["Berserk"] = 86,
        ["Inner Release"] = 1177,
        ["Holmgang"] = 409,
        ["Shake It Off"] = 1457,
        ["Nascent Flash"] = 1857,
        ["Vengeance"] = 89,
        ["Damnation"] = 3832,
        ["Thrill of Battle"] = 87,
        ["Equilibrium"] = 2681,
        ["Raw Intuition"] = 735,
        ["Bloodwhetting"] = 2678,
        // The Black Mage Thunders. The game calls both High Thunders "High Thunder" (3871 single target, 3872 area), so the second one has a name of its own here.
        ["Thunder"] = 161,
        ["Thunder II"] = 162,
        ["Thunder III"] = 163,
        ["Thunder IV"] = 1210,
        ["High Thunder"] = 3871,
        ["High Thunder II"] = 3872,
    };

    // The status with exactly this name. Several statuses can share a name (PvP, old versions): the lowest id is taken.
    // For PvP the highest id is taken instead: the PvP version of a status is made after the PvE one of the same name.
    internal static uint FindStatus(string name, bool pvp = false)
    {
        // Names that the game table repeats (an old status with the same name): the id that really appears on the player.
        if (!pvp && ConfirmedStatusIds.TryGetValue(name, out var confirmed))
            return confirmed;

        uint found = 0;
        // The names of the presets are English: they are looked up in the English table whatever the language of the game, and the tracker keeps the id.
        foreach (var row in Plugin.DataManager.GetExcelSheet<Status>(Dalamud.Game.ClientLanguage.English))
        {
            if (!string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!pvp)
                return row.RowId;

            found = row.RowId;
        }

        return found;
    }

    // Every action (not PvP) with exactly this name. Some follow-ups exist several times under one name (Scorch has two rows besides the old one, one for each
    // button it replaces) and the game lights the one of the form that is on the bar, so all of them are watched.
    internal static uint[] FindActions(string name)
    {
        var found = new System.Collections.Generic.List<uint>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<ActionSheet>(Dalamud.Game.ClientLanguage.English))
        {
            if (!row.IsPvP && string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                found.Add(row.RowId);
        }

        return found.ToArray();
    }

    // The action with exactly this name, not PvP, preferring the one of the job.
    // With pvp, the PvP action (of the job, or a common/role one) instead.
    internal static uint FindAction(string name, uint jobId, bool pvp = false)
    {
        uint fallback = 0;
        uint anyMatch = 0;
        uint arcanist = 0;

        foreach (var row in Plugin.DataManager.GetExcelSheet<ActionSheet>(Dalamud.Game.ClientLanguage.English))
        {
            if (pvp)
            {
                if (!row.IsPvP || !string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (row.ClassJob.RowId == jobId)
                    return row.RowId;

                if (fallback == 0)
                    fallback = row.RowId;

                continue;
            }

            if (row.IsPvP || !string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                continue;

            if (row.ClassJob.RowId == jobId)
                return row.RowId;

            // The Summoner's actions of the Arcanist (Energy Drain, Aethercharge) are saved under the Arcanist (26) in the game's data: they come before the fallback,
            // which would find the Scholar's (Energy Drain of the Scholar cannot be used by the Summoner).
            if (jobId == 27 && arcanist == 0 && row.ClassJob.RowId == 26)
                arcanist = row.RowId;

            if (fallback == 0 && row.IsPlayerAction)
                fallback = row.RowId;

            // Some follow-up actions (Blade of Honor) are not flagged as player actions and have no job: the last resort.
            if (anyMatch == 0)
                anyMatch = row.RowId;
        }

        if (arcanist != 0)
            return arcanist;

        return fallback != 0 ? fallback : anyMatch;
    }
}
