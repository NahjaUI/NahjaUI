using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.Trackers;

/// <summary>
/// The NahjaUI way of laying out a job, one button per job (Trackers > Presets). One column of rows centred under the character:
/// the top row (normally Rotation) sits at a fixed height and every other row hangs 6 px under the one above it, so the column
/// grows downwards. Tanks: Rotation, gauge, CDs, Defensive CDs, Tank Role, progress bar. Jobs that cast a lot (healers, casters):
/// Rotation, gauge, MP bar, progress bar, CDs, Defensive CDs. Rows are 32x24 icons that grow from the centre; bars are 240 wide.
/// The groups are ordinary groups and trackers: they can be edited, moved or deleted afterwards. Names are looked up in the game's data,
/// so a name that does not exist is reported and its tracker does nothing.
/// </summary>
internal static class JobSetups
{
    // The abilities every job of a role shares are one row for the whole role ("Tank Role", "Melee Role"...).
    private sealed record Role(string Name, uint[] Jobs, Action<TrackerPresets.Builder, TrackerGroupRuntime> Fill);

    private static readonly Role[] Roles =
    {
        new("Tank Role", new uint[] { 19, 21, 32, 37 }, TankRole),
        new("Healer Role", new uint[] { 24, 28, 33, 40 }, HealerRole),
        new("Melee Role", new uint[] { 20, 22, 30, 34, 39, 41 }, MeleeRole),
        new("Physical Ranged Role", new uint[] { 23, 31, 38 }, PhysicalRangedRole),
        new("Magical Ranged Role", new uint[] { 25, 27, 35, 42 }, MagicalRangedRole),
    };

    // The height of the top of the column, from the middle of the screen (the top of the Warrior's Rotation row).
    private const int TopY = 180;

    // Where the first piece of the column goes: 3 px under the Rotation row (centred on TopY, 24 px high), measured from the middle of the screen. It is a place
    // on the screen and NOT hung from the row, so the gauge stays where it is even if the row has no icons (and does not climb over the character).
    private const int RotationBottomY = TopY + 12 + ColumnGap;

    // The first piece under the Rotation row, as a place on the screen anchored by its CENTRE (the middle of the screen is the anchor of Y): its top edge is at RotationBottomY,
    // so a 6 px bar has its centre at 198 and the progress bar (18 px) at 204. It is the same place as before for a bar, only anchored by the centre, so it stays put if the height changes.
    private static void PlaceFirstUnderRotation(ElementLayout layout, int height)
    {
        layout.AttachTo = null;
        layout.ScreenAnchor = AnchorPoint.Center;
        layout.SelfAnchor = AnchorPoint.Center;
        layout.OffsetX = 0;
        layout.OffsetY = RotationBottomY + height / 2f;
    }

    // The space between two bars (gauges, MP bar and progress bar) one under the other. Everything else in the column is 6 px apart.
    private const int BarGap = 1;

    // The vertical space between any two pieces of the column (rows, gauge parts, MP bar, progress bar): 3 px everywhere.
    private const int ColumnGap = 3;

    // A movement ability without damage: it goes next to Sprint in the group "General". Charges are read from the game too.
    private sealed record Move(string Name, bool Charges = false, string? Effect = null, bool ShowWhenReady = true);

    private sealed record Job(
        uint Id,
        string Abbreviation,
        Func<Plugin, LayoutElement[]> Gauge,
        Action<TrackerPresets.Builder, TrackerGroupRuntime> Rotation,
        Action<TrackerPresets.Builder, TrackerGroupRuntime> Cooldowns,
        Action<TrackerPresets.Builder, TrackerGroupRuntime> Defensives,
        bool MpBar = false,
        Move[]? Moves = null,
        string? Stance = null,
        string? Pet = null,
        bool Spellbook = false,
        bool Hand = false,
        int BarGapPx = 0);

    // The Beastmaster came in patch 7.56: its id is read from the game's data (43 if it is not there).
    private static readonly uint BeastmasterId = GameNames.JobIdByAbbreviation("BST", 43);

    // Crafters and gatherers: no gauge, no rotation, no cooldowns (nothing to track). They get the general row (Sprint, Jog...), the CP / GP bar and the progress bar.
    private static Job HandJob(uint id, string abbreviation)
        => new(id, abbreviation, _ => Array.Empty<LayoutElement>(), NoAbilities, NoAbilities, NoAbilities, MpBar: true, Spellbook: true, Hand: true);

    // The gauge elements go from the top one to the bottom one. What the job learns first goes at the bottom and what it learns later goes above it
    // (the White Mage learns the lilies before the blood lilies: lilies at the bottom, blood lilies on top, hung from the Rotation row).
    // The rows that are learned at the same level keep the order they have in the settings of the job. Single-row jobs (PLD, WAR, GNB) have no order.
    //   DRK: Blood (62) (the Darkside is a tracker, not a gauge row). DNC: Esprit, Feathers, Standard Finish, Steps. VPR: Vipersight, Serpent's Tail / Twinfang / Twinblood, Serpent Offering, Rattling Coil (by importance, the most watched nearest the centre). SCH: Aetherflow, Faerie. SGE: Addersgall, Addersting. BRD: Soul Voice, Songs, DoTs (the Repertoire is not in the column). PCT: Paint, Palette, Motifs. RDM: Mana stacks, White Mana, Black Mana.
    private static readonly Dictionary<string, Job> Jobs = new()
    {
        ["Paladin"] = new Job(19, "PLD", p => new[] { p.JobGaugeSystem.PaladinComboElement, p.JobGaugeSystem.PaladinElement }, PaladinRotation, PaladinCooldowns, PaladinDefensives, Stance: "Iron Will"),
        ["Warrior"] = new Job(21, "WAR", p => new[] { p.JobGaugeSystem.WarriorComboElement, p.JobGaugeSystem.WarriorElement, p.JobGaugeSystem.WarriorReleaseElement }, WarriorRotation, WarriorCooldowns, WarriorDefensives, Stance: "Defiance"),
        ["Dark Knight"] = new Job(32, "DRK", p => new[] { p.JobGaugeSystem.DarkComboElement, p.JobGaugeSystem.DarkBloodElement }, DarkKnightRotation, DarkKnightCooldowns, DarkKnightDefensives, MpBar: true, Moves: new[] { new Move("Shadowstride", true) }, Stance: "Grit"),
        ["Gunbreaker"] = new Job(37, "GNB", p => new[] { p.JobGaugeSystem.GunbreakerElement }, GunbreakerRotation, GunbreakerCooldowns, GunbreakerDefensives, Moves: new[] { new Move("Trajectory", true) }, Stance: "Royal Guard"),
        ["White Mage"] = new Job(24, "WHM", p => new[] { p.JobGaugeSystem.BloodLilyElement, p.JobGaugeSystem.LilyElement }, WhiteMageRotation, WhiteMageCooldowns, WhiteMageDefensives, Moves: new[] { new Move("Aetherial Shift") }),
        ["Scholar"] = new Job(28, "SCH", p => new[] { p.JobGaugeSystem.AetherflowElement, p.JobGaugeSystem.FaerieElement }, ScholarRotation, ScholarCooldowns, ScholarDefensives),
        ["Astrologian"] = new Job(33, "AST", p => new[] { p.JobGaugeSystem.CrownElement, p.JobGaugeSystem.CardsElement }, AstrologianRotation, AstrologianCooldowns, AstrologianDefensives),
        ["Sage"] = new Job(40, "SGE", p => new[] { p.JobGaugeSystem.AddersgallElement, p.JobGaugeSystem.AdderstingElement }, SageRotation, SageCooldowns, SageDefensives, Moves: new[] { new Move("Icarus") }),
        ["Monk"] = new Job(20, "MNK", p => p.JobGaugeSystem.ElementsOf("MNK"), MonkRotation, MonkCooldowns, MonkDefensives, Moves: new[] { new Move("Thunderclap", true) }),
        ["Dragoon"] = new Job(22, "DRG", p => BottomUp(p.JobGaugeSystem.ElementsOf("DRG")).Prepend(p.JobGaugeSystem.DragoonComboElement).ToArray(), DragoonRotation, DragoonCooldowns, NoAbilities, Moves: new[] { new Move("Winged Glide", true), new Move("Elusive Jump") }),
        ["Ninja"] = new Job(30, "NIN", p => BottomUp(p.JobGaugeSystem.ElementsOf("NIN")).Prepend(p.JobGaugeSystem.NinjaComboElement).ToArray(), NinjaRotation, NinjaCooldowns, NinjaDefensives, Moves: new[] { new Move("Shukuchi", true) }),
        ["Samurai"] = new Job(34, "SAM", p => BottomUp(p.JobGaugeSystem.ElementsOf("SAM")), SamuraiRotation, SamuraiCooldowns, SamuraiDefensives),
        ["Reaper"] = new Job(39, "RPR", p => BottomUp(p.JobGaugeSystem.ElementsOf("RPR")).Append(p.JobGaugeSystem.ReaperComboElement).ToArray(), ReaperRotation, ReaperCooldowns, ReaperDefensives, Moves: new[] { new Move("Hell's Ingress", Effect: "Threshold") }, Stance: "Soulsow"),
        ["Viper"] = new Job(41, "VPR", p => Pick(p.JobGaugeSystem.ElementsOf("VPR"), 0, 1, 3, 2), ViperRotation, ViperCooldowns, NoAbilities, Moves: new[] { new Move("Slither", true) }),
        ["Bard"] = new Job(23, "BRD", p => Pick(p.JobGaugeSystem.ElementsOf("BRD"), 0, 2), BardRotation, BardCooldowns, BardDefensives, Moves: new[] { new Move("Repelling Shot") }),
        ["Machinist"] = new Job(31, "MCH", p => BottomUp(p.JobGaugeSystem.ElementsOf("MCH")), MachinistRotation, MachinistCooldowns, MachinistDefensives),
        ["Dancer"] = new Job(38, "DNC", p => Pick(p.JobGaugeSystem.ElementsOf("DNC"), 3, 2, 0, 1), DancerRotation, DancerCooldowns, DancerDefensives, Moves: new[] { new Move("En Avant", true) }, Stance: "Closed Position"),
        ["Black Mage"] = new Job(25, "BLM", p => BottomUp(p.JobGaugeSystem.ElementsOf("BLM")), BlackMageRotation, BlackMageCooldowns, BlackMageDefensives, Moves: new[] { new Move("Retrace"), new Move("Aetherial Manipulation"), new Move("Between the Lines") }),
        ["Summoner"] = new Job(27, "SMN", p => Pick(p.JobGaugeSystem.ElementsOf("SMN"), 1, 2, 0), SummonerRotation, SummonerCooldowns, SummonerDefensives, Pet: "Summon Carbuncle"),
        ["Red Mage"] = new Job(35, "RDM", p => new[] { p.JobGaugeSystem.RedStackElement, p.JobGaugeSystem.RedWhiteElement, p.JobGaugeSystem.RedBlackElement }, RedMageRotation, RedMageCooldowns, RedMageDefensives),
        ["Pictomancer"] = new Job(42, "PCT", p => Pick(p.JobGaugeSystem.ElementsOf("PCT"), 1, 0, 2), PictomancerRotation, PictomancerCooldowns, PictomancerDefensives, Moves: new[] { new Move("Smudge") }),
        // The Blue Mage has no gauge and a spellbook of about 120 spells: only the ones chosen below get a tracker (no safety net).
        // The Beastmaster has no gauge here yet and cannot use role actions: its cooldowns are the ones the game says have a recharge.
        ["Beastmaster"] = new Job(BeastmasterId, "BST", p => Array.Empty<LayoutElement>(), NoAbilities, NoAbilities, NoAbilities),
        ["Carpenter"] = HandJob(8, "CRP"),
        ["Blacksmith"] = HandJob(9, "BSM"),
        ["Armorer"] = HandJob(10, "ARM"),
        ["Goldsmith"] = HandJob(11, "GSM"),
        ["Leatherworker"] = HandJob(12, "LTW"),
        ["Weaver"] = HandJob(13, "WVR"),
        ["Alchemist"] = HandJob(14, "ALC"),
        ["Culinarian"] = HandJob(15, "CUL"),
        ["Miner"] = HandJob(16, "MIN"),
        ["Botanist"] = HandJob(17, "BTN"),
        ["Fisher"] = HandJob(18, "FSH"),
        ["Blue Mage"] = new Job(36, "BLU", p => Array.Empty<LayoutElement>(), BlueMageRotation, BlueMageCooldowns, BlueMageDefensives, MpBar: true, Spellbook: true),
    };

    // The jobs without defensive abilities have no defensives row.
    private static void NoAbilities(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
    }

    // The rows of a gauge as the settings list them (top to bottom) turned upside down: the first one the job learns was listed on top and now goes at the bottom.
    private static LayoutElement[] BottomUp(LayoutElement[] elements) => Enumerable.Reverse(elements).ToArray();

    // The rows in another order (the positions of the list, top to bottom); a row that is not named is left out (the Repertoire of the Bard is not in its column).
    // A list that does not have the rows named is left as it is.
    private static LayoutElement[] Pick(LayoutElement[] elements, params int[] order)
        => order.Max() < elements.Length ? order.Select(index => elements[index]).ToArray() : elements;

    public static string[] Names => Jobs.OrderBy(pair => Array.IndexOf(JobOrder, pair.Value.Id)).Select(pair => pair.Key).ToArray();

    /// <summary>Every job that has a preset: its id and name.</summary>
    public static (uint Id, string Name)[] AllJobs() => Jobs.OrderBy(pair => Array.IndexOf(JobOrder, pair.Value.Id)).Select(pair => (pair.Value.Id, pair.Key)).ToArray();

    public static string? NameOfJob(uint jobId) => Jobs.FirstOrDefault(pair => pair.Value.Id == jobId).Key;

    /// <summary>True when the job already has trackers in the shared rows (Rotation, CDs, Defensive CDs).</summary>
    public static bool IsSetUp(TrackerEngine engine, string jobName)
    {
        if (!Jobs.TryGetValue(jobName, out var job))
            return false;

        var rows = new[] { TrackerEngine.SharedRotationId, TrackerEngine.SharedCdsId, TrackerEngine.SharedDefensiveId };
        return engine.Trackers.Any(t => t.Definition.GroupId is { } groupId && Array.IndexOf(rows, groupId) >= 0
                                        && t.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid)));
    }

    /// <param name="restore">The job is set up again even if it already has trackers: the ones that are missing come back, the ones that exist are kept.</param>
    /// <param name="positions">The positions are put in the standard column too (see ArrangeColumn). False: only the trackers are made, no position is touched.</param>
    public static string Apply(Plugin plugin, TrackerEngine engine, string jobName, bool restore = false, bool positions = true)
    {
        if (!Jobs.TryGetValue(jobName, out var job))
            return "Unknown job.";

        // What exists before: a tracker made again that is already there (same name, same row, same job) is dropped at the end.
        var existing = restore ? engine.Trackers.Select(t => t.Definition).ToHashSet() : null;
        var wasSetUp = restore && IsSetUp(engine, jobName);

        // The rows are shared by every job (Rotation, CDs, Defensive CDs, Role Actions): the trackers of the job are in them with the job as their filter.
        // If the job already has trackers there, they are only put in their place in the column (the trackers are not touched).
        var sharedRows = new[] { TrackerEngine.SharedRotationId, TrackerEngine.SharedCdsId, TrackerEngine.SharedDefensiveId };
        var relayout = !restore && engine.Trackers.Any(t => t.Definition.GroupId is { } groupId && Array.IndexOf(sharedRows, groupId) >= 0 && t.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid)));

        var builder = new TrackerPresets.Builder(engine, job.Id);
        var added = new List<string>();

        TrackerGroupRuntime? Find(string name) => engine.Groups.FirstOrDefault(g => g.Definition.Name == name);

        // The stance of a tank (its enmity tracker) goes in "General", first of the job: it only says whether the stance is on. It is also added
        // when the job was set up before, if it is missing.
        if (job.Stance is not null)
        {
            var general = Find("General") ?? CreateGeneral(plugin, engine, builder);
            var exists = engine.MembersOf(general).Any(a => a.Definition.Name == job.Stance && a.Definition.Load.JobIds.Contains(job.Id));
            if (!exists)
            {
                builder.Stance(general, job.Stance);
                PutInJobOrder(engine, general, job.Id);
            }
        }

        // The pet of the Summoner (its warning, like the stance of a tank): in "General", only there while the pet is not out. Also added when the job was set up before.
        if (job.Pet is not null)
        {
            var general = Find("General") ?? CreateGeneral(plugin, engine, builder);
            var exists = engine.MembersOf(general).Any(a => a.Definition.Name == job.Pet && a.Definition.Load.JobIds.Contains(job.Id));
            if (!exists)
            {
                builder.PetMissing(general, job.Pet);
                PutInJobOrder(engine, general, job.Id);
            }
        }

        // Jog (every job) goes in "General" right after Sprint. It is also added when "General" was made before it existed.
        {
            var general = Find("General") ?? CreateGeneral(plugin, engine, builder);
            if (!engine.MembersOf(general).Any(a => a.Definition.Name == "Jog"))
            {
                var all = new TrackerPresets.Builder(engine);
                all.PlainStatus(general, "Jog");
                all.Finish();
                builder.Add(all.Count, all.Missing);

                var jog = engine.Trackers.LastOrDefault(a => a.Definition.GroupId == general.Definition.Id);
                var sprint = engine.MembersOf(general).FirstOrDefault(a => a.Definition.Name == "Sprint");
                if (jog is not null && sprint is not null && jog != sprint)
                    engine.MoveTrackerIntoGroup(jog, general, sprint, true);
            }
        }

        // Peloton: ONE tracker for every job (an empty job list) that is shown while the enhancement is on you, whoever gave it (another player's or
        // your own). The jobs with the ability themselves (Bard, Machinist, Dancer) also get a dimmed cooldown of it (see Moves), only while it recharges.
        {
            var general = Find("General") ?? CreateGeneral(plugin, engine, builder);

            // The cooldown of Peloton (5 seconds) is not tracked any more: the ones made before go. Only the enhancement stays.
            foreach (var oldCooldown in engine.MembersOf(general).Where(a => a.Definition.Name == "Peloton" && a.Definition.Rules.Any(rule => rule.IsAbility)).ToList())
                engine.Remove(oldCooldown);

            // The ones made for one job alone (older presets made one for each job) are the same thing as the general one: they go.
            var universal = engine.MembersOf(general).FirstOrDefault(a => a.Definition.Name == "Peloton" && a.Definition.Load.JobIds.Count == 0
                && a.Definition.Rules.All(rule => rule.Kind == ConditionKind.StatusPresent));

            if (universal is null)
            {
                builder.StatusTracker(general, "Peloton", glow: false); // Peloton never glows
                universal = engine.Trackers.LastOrDefault(a => a.Definition.GroupId == general.Definition.Id && a.Definition.Name == "Peloton");
                if (universal is not null)
                {
                    universal.Definition.Load.JobIds.Clear();
                    var anchor = engine.MembersOf(general).FirstOrDefault(a => a.Definition.Name == "Jog")
                                 ?? engine.MembersOf(general).FirstOrDefault(a => a.Definition.Name == "Sprint");
                    if (anchor is not null && anchor != universal)
                        engine.MoveTrackerIntoGroup(universal, general, anchor, true);
                }
            }

            if (universal is not null)
            {
                foreach (var extra in engine.MembersOf(general).Where(a => a != universal && a.Definition.Name == "Peloton" && a.Definition.Load.JobIds.Count > 0
                                                                           && a.Definition.Rules.All(rule => rule.Kind == ConditionKind.StatusPresent)).ToList())
                    engine.Remove(extra);
            }
        }

        TrackerGroupRuntime? rotation, cooldowns, defensives;
        if (relayout)
        {
            rotation = engine.EnsureSharedGroup(TrackerEngine.SharedRotationId);
            cooldowns = engine.EnsureSharedGroup(TrackerEngine.SharedCdsId);
            defensives = engine.EnsureSharedGroup(TrackerEngine.SharedDefensiveId);

            // A job without defensive abilities has none in the shared row.
            var defensivesId = defensives.Definition.Id;
            if (!engine.Trackers.Any(t => t.Definition.GroupId == defensivesId && t.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid))))
                defensives = null;
        }
        else
        {
            rotation = builder.SharedRow(TrackerEngine.SharedRotationId);
            job.Rotation(builder, rotation);

            cooldowns = builder.SharedRow(TrackerEngine.SharedCdsId);
            job.Cooldowns(builder, cooldowns);

            defensives = builder.SharedRow(TrackerEngine.SharedDefensiveId);
            job.Defensives(builder, defensives);

            // A job without defensive abilities (Dragoon, Viper) has nothing in the shared row, and no slot in its column.
            var defensivesId = defensives.Definition.Id;
            if (!engine.Trackers.Any(t => t.Definition.GroupId == defensivesId && t.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid))))
                defensives = null;

            // The movement abilities without damage (Shadowstride, Aetherial Shift) go next to Sprint in the group "General"
            // (the ones that hit stay in the CDs). They are tracked here, before the safety net below, so they are not added twice.
            // They never light up: they are almost always ready, so a glow would be on all the time.
            if (job.Moves is not null)
            {
                var general = Find("General") ?? CreateGeneral(plugin, engine, builder);
                var known = GameNames.AbilitiesOfJob(job.Id, 100);

                foreach (var move in job.Moves)
                {
                    // A tracker of the same name that already loads on this job (the default settings have one Peloton for many jobs) is
                    // replaced by this one, not doubled: the job is taken out of the other one (or the other one goes if it was only for this job).
                    foreach (var other in engine.MembersOf(general).Where(a => a.Definition.Name == move.Name && a.Definition.Load.JobIds.Contains(job.Id)).ToList())
                    {
                        if (other.Definition.Load.JobIds.Count <= 1)
                            engine.Remove(other);
                        else
                            other.Definition.Load.JobIds.Remove(job.Id);
                    }

                    var stores = known.Any(info => info.Name == move.Name && (info.MaxCharges > 1 || ActionManager.GetMaxCharges(info.Id, 100) > 1));
                    builder.Cd(general, move.Name, new[] { move.Name }, move.Effect is null ? null : new[] { move.Effect }, charges: move.Charges || stores, glow: false, showWhenReady: move.ShowWhenReady);

                    // The cooldown of Peloton goes BEFORE its enhancement (the general one, the same for every job): first what you can press, then what is on you.
                    var enhancement = move.Name == "Peloton"
                        ? engine.MembersOf(general).FirstOrDefault(a => a.Definition.Name == "Peloton" && a.Definition.Load.JobIds.Count == 0
                                                                        && a.Definition.Rules.All(rule => rule.Kind == ConditionKind.StatusPresent))
                        : null;
                    var made = engine.Trackers.LastOrDefault(a => a.Definition.GroupId == general.Definition.Id);
                    if (enhancement is not null && made is not null && made != enhancement)
                        engine.MoveTrackerIntoGroup(made, general, enhancement, false);
                    else
                        PutInJobOrder(engine, general, job.Id);
                }
            }

            // Every ability of the job that has a cooldown must have a tracker (so the hotbars can be hidden): what the lists above
            // missed is read from the game's data and added to the CDs row.
            // Abilities that share their cooldown (use one and the other recharges too) count as one: a single tracker is enough.
            var trackedGroups = new HashSet<int>(builder.TrackedActions.Select(RecastGroup).Where(group => group >= 0));

            foreach (var info in job.Spellbook || ExactPresetJobs.Contains(job.Id) ? Array.Empty<ActionInfo>() : GameNames.AbilitiesOfJob(job.Id, 100))
            {
                var group = RecastGroup(info.Id);
                if (info.Id == GameNames.SprintId || NeverTracked.Contains(info.Name) || builder.TrackedActions.Contains(info.Id) || (group >= 0 && trackedGroups.Contains(group)))
                    continue;

                // The preset may have made a tracker under this name for another button of the same ability (Inner Release is the button Berserk turns into, with its
                // own recast group): one tracker is enough.
                if (engine.MembersOf(cooldowns).Any(a => a.Definition.Name == info.Name && a.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid))))
                    continue;

                builder.Cd(cooldowns, info.Name, new[] { info.Name }, charges: Math.Max(info.MaxCharges, (int)ActionManager.GetMaxCharges(info.Id, 100)) > 1);
                added.Add(info.Name);

                if (group >= 0)
                    trackedGroups.Add(group);
            }
        }

        // The abilities every job of a role shares are one row for the whole role.
        TrackerGroupRuntime? roleRow = null;
        var roleIsNew = false;
        var role = Roles.FirstOrDefault(r => r.Jobs.Contains(job.Id));
        if (role is not null)
        {
            // The role actions are made once for all the jobs of the role (the trackers load on all of them), inside the shared row "Role Actions".
            var sharedRole = engine.EnsureSharedGroup(TrackerEngine.SharedRoleId);
            roleRow = sharedRole;
            var roleGroupId = sharedRole.Definition.Id;
            if (restore || !engine.Trackers.Any(t => t.Definition.GroupId == roleGroupId && t.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid))))
            {
                roleIsNew = true;
                var shared = new TrackerPresets.Builder(engine, role.Jobs);
                var sharedRow = shared.SharedRow(TrackerEngine.SharedRoleId);
                role.Fill(shared, sharedRow);
                shared.Finish();
                builder.Add(shared.Count, shared.Missing);
            }
        }

        // The list of trackers keeps the order of the game's job list: tanks, healers, melee, physical ranged, magical ranged, each job with its
        // Rotation, CDs and Defensive CDs, the row of the role after its last job, and "General" (Sprint, for every job) at the end.
        // The user can move them afterwards; this only decides where a preset puts what it creates.
        if (!relayout)
        {
            PlaceInOrder(engine, rotation);
            PlaceInOrder(engine, cooldowns);
            PlaceInOrder(engine, defensives);

            if (roleIsNew)
                PlaceInOrder(engine, roleRow);

            PlaceInOrder(engine, Find("General"));
        }

        // Whatever happened to the groups (one deleted and made again goes to the end of the list), they end up in the standard order.
        NormalizeSharedOrder(engine);

        // The trackers made again that were already there (same name, same row, same job) are dropped; the rest came back. Returns how many came back.
        int DropRestoredDuplicates()
        {
            if (existing is null)
                return 0;

            var back = 0;
            foreach (var fresh in engine.Trackers.Where(x => !existing.Contains(x.Definition)).ToList())
            {
                var duplicate = engine.Trackers.Any(old => existing.Contains(old.Definition)
                                                           && old.Definition.GroupId == fresh.Definition.GroupId
                                                           && old.Definition.Name == fresh.Definition.Name
                                                           && old.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid)));
                if (duplicate)
                    engine.Remove(fresh);
                else
                    back++;
            }

            return back;
        }

        // A job that was already set up keeps its positions: only the trackers that were missing come back.
        if (wasSetUp)
        {
            var came = DropRestoredDuplicates();
            builder.Finish();

            // Asked for the positions: the whole column of the job is put in its place again (the user said yes to losing the ones it had).
            if (positions)
                Arrange(plugin, engine, jobName);

            plugin.RequestSave();
            return positions ? $"{jobName}: {came} trackers came back; its positions are in the standard column." : $"{jobName}: {came} trackers came back.";
        }

        // Only the trackers were asked for: no position is touched.
        if (!positions)
        {
            var onlyRestored = DropRestoredDuplicates();
            builder.Finish();
            plugin.RequestSave();
            return restore
                ? $"{jobName}: {onlyRestored} trackers came back. The positions were not changed."
                : $"{jobName} setup added: {builder.Count} trackers. The positions were not changed.";
        }

        // The standard column of the job, all of it hung from the Rotation row (see ArrangeColumn). From the button (restore) the places are written
        // even if they were there already: the user asked for them.
        var showsMp = ArrangeColumn(plugin, job, rotation, cooldowns, defensives, roleRow, restore);

        // PvP has its own column (see ArrangePvpColumn); every job has the same one.
        ArrangePvpColumn(plugin, job, rotation, restore);

        var restored = DropRestoredDuplicates();

        builder.Finish();
        plugin.RequestSave();

        var report = restore
            ? $"{jobName}: {restored} trackers came back."
            : relayout
            ? $"{jobName} setup applied. The progress bar{(showsMp ? " and the MP bar were" : " was")} moved too."
            : $"{jobName} setup added: {builder.Count} trackers. The progress bar{(showsMp ? " and the MP bar were" : " was")} moved too.";


        if (added.Count > 0)
            report += $" Also added to the CDs row because the game says they have a cooldown: {string.Join(", ", added)}.";

        if (builder.Missing.Count > 0)
            report += $" Not found in the game data, so those triggers do nothing: {string.Join(", ", builder.Missing.Distinct())}.";

        return report;
    }

    /// <summary>
    /// Puts the column of a job that already has its trackers in the standard place (the same as <see cref="Apply"/> does when it makes them).
    /// Used when the presets are imported on a new install: the default settings bring the jobs set up, but each with its own old places.
    /// </summary>
    public static void Arrange(Plugin plugin, TrackerEngine engine, string jobName)
    {
        if (!Jobs.TryGetValue(jobName, out var job))
            return;

        // A shared row counts only if the job has trackers in it (a job without defensives has no slot there).
        TrackerGroupRuntime? RowOf(string id)
        {
            var group = engine.EnsureSharedGroup(id);
            var groupId = group.Definition.Id;
            return engine.Trackers.Any(t => t.Definition.GroupId == groupId && t.Definition.Load.JobIds.Any(jid => GameNames.JobMatches(job.Id, jid))) ? group : null;
        }

        var rotationRow = engine.EnsureSharedGroup(TrackerEngine.SharedRotationId);
        ArrangeColumn(plugin, job, rotationRow, RowOf(TrackerEngine.SharedCdsId), RowOf(TrackerEngine.SharedDefensiveId), RowOf(TrackerEngine.SharedRoleId), true);
        ArrangePvpColumn(plugin, job, rotationRow, true);
        plugin.RequestSave();
    }

    // The column of PvP, from the Rotation row down, each piece hung from the one above (the same for every job; there are no job gauges in PvP):
    //   Rotation / the Frontline gauge (3 px under it) / the Limit Break of PvP (0 px) / the MP bar of PvP (0 px) / the progress bar (0 px).
    // The CDs and Defensive CDs rows are hung from the progress bar, so in PvP they follow it down. All of them 240 px wide.
    private static void ArrangePvpColumn(Plugin plugin, Job job, TrackerGroupRuntime? rotation, bool force)
    {
        var column = new (LayoutElement Element, int Height)[]
        {
            (plugin.JobGaugeSystem.FrontlineElement, 6),
            (plugin.JobGaugeSystem.LimitBreakPvpElement, 6),
            (plugin.HudBarSystem.MpPvpElement, 6),
            (plugin.ProgressBarSystem.PlayerElement, 18)
        };

        LayoutElement? above = rotation?.Element;
        var gap = ColumnGap;

        foreach (var (element, height) in column)
        {
            var hangFrom = above;
            var hangGap = gap;

            void PlacePvp(ElementLayout layout)
            {
                if (hangFrom is null)
                {
                    TrackerPresets.Builder.AttachToScreenTop(layout, TopY);
                }
                else if (rotation is not null && ReferenceEquals(hangFrom, rotation.Element))
                {
                    // The first piece under the Rotation row is not hung from it (see RotationBottomY).
                    layout.Locked = false;
                    PlaceFirstUnderRotation(layout, height);
                }
                else
                {
                    layout.Locked = false;
                    layout.AttachTo = hangFrom.Id;
                    layout.ScreenAnchor = AnchorPoint.Bottom;
                    layout.SelfAnchor = AnchorPoint.Top;
                    layout.OffsetX = 0;
                    layout.OffsetY = hangGap;
                }

                layout.Width = 240;
                layout.Height = height;
            }

            plugin.Layout.PlaceForJob(element, job.Id, true, PlacePvp, PlacePvp, force);
            above = element;
            gap = ColumnGap;
        }
    }

    // The standard column of every job, from the top, each piece hung from the one above (the user can still move any of them):
    //   Rotation (fixed: the middle of the screen, 180 px up) / the parts of the job gauge (3 px under the Rotation row and 3 px between them) / the MP bar, if the job shows it (the same gap) / the progress bar (the same gap) / CDs (3 px) /
    //   Defensive CDs (3 px) / Role Actions (3 px).
    // A job without gauge parts or MP bar hangs the next piece from the Rotation row (3 px). A job without defensives hangs the role row from the CDs.
    // The rows are shared by every job (one common place); what is different in a job (the progress bar and the MP bar hang from other bars) is saved for that job.
    // The pieces that depend on the gauge of the job (the gauge parts, the MP bar, the progress bar) are saved for the job ("Use a different position
    // for this job" is on for them); the rows are common to every job. Nothing is locked. <paramref name="force"/>: the common places are written even if they were
    // there already (the default settings of a new install). Returns whether the MP bar is shown for the job.
    private static bool ArrangeColumn(Plugin plugin, Job job, TrackerGroupRuntime? rotation, TrackerGroupRuntime? cooldowns, TrackerGroupRuntime? defensives, TrackerGroupRuntime? roleRow, bool force)
    {
        // Dark Knight is the one tank that also needs its MP (Edge of Shadow, The Blackest Night).
        if (job.MpBar)
            plugin.Configuration.HudBars.Player.SetMpOn(job.Id, true);

        var showsMp = plugin.Configuration.HudBars.Player.IsMpOn(job.Id);
        var layouts = plugin.Layout;

        // Hangs a layout under another element, centred, with the given gap. Without an element above it goes where the Rotation row would.
        void Under(ElementLayout layout, LayoutElement? above, int gap, int height)
        {
            if (above is null)
            {
                TrackerPresets.Builder.AttachToScreenTop(layout, TopY);
                return;
            }

            layout.Locked = false;

            // The first piece under the Rotation row is not hung from it: it goes to the place 3 px under the row (see RotationBottomY), so it does not climb when the row is empty.
            if (rotation is not null && ReferenceEquals(above, rotation.Element))
            {
                PlaceFirstUnderRotation(layout, height);
                return;
            }

            layout.AttachTo = above.Id;
            layout.ScreenAnchor = AnchorPoint.Bottom;
            layout.SelfAnchor = AnchorPoint.Top;
            layout.OffsetX = 0;
            layout.OffsetY = gap;
        }

        // The Rotation row: in the middle of the screen, 180 px up (saved as +180: the field shows it upwards).
        if (rotation is not null)
        {
            layouts.PlaceForAllJobs(rotation.Element, job.Id, layout =>
            {
                layout.Locked = false;
                layout.AttachTo = null;
                layout.ScreenAnchor = AnchorPoint.Center;
                layout.SelfAnchor = AnchorPoint.Center;
                layout.OffsetX = 0;
                layout.OffsetY = TopY;
            }, force);
        }

        // Crafters and gatherers have no Rotation row: their bars start at the top of the column.
        var above = job.Hand ? null : rotation?.Element;

        // The parts of the job gauge, from the top one down.
        foreach (var part in job.Gauge(plugin))
        {
            var partAbove = above;
            var partGap = ColumnGap;
            layouts.PlaceOnlyForJob(part, job.Id, layout =>
            {
                Under(layout, partAbove, partGap, 6);
                layout.Width = 240;
                layout.Height = 6;
            });

            above = part;
        }

        if (showsMp)
        {
            var mpAbove = above;
            var mpGap = ColumnGap;
            layouts.PlaceOnlyForJob(plugin.HudBarSystem.MpElement, job.Id, layout =>
            {
                Under(layout, mpAbove, mpGap, 6);
                layout.Width = 240;
                layout.Height = 6;
            });

            above = plugin.HudBarSystem.MpElement;
        }

        var castAbove = above;
        var castGap = ColumnGap;
        var cast = plugin.ProgressBarSystem.PlayerElement;
        layouts.PlaceOnlyForJob(cast, job.Id, layout =>
        {
            Under(layout, castAbove, castGap, 18);
            layout.Width = 240;
            layout.Height = 18;
        });

        above = cast;

        // A row under the one above it, 3 px apart. If the job has what the common place expects above it, the place is the common one.
        void Row(TrackerGroupRuntime? row, LayoutElement? commonAbove)
        {
            if (row is null)
                return;

            var rowAbove = above;
            void Place(ElementLayout layout) => Under(layout, rowAbove, ColumnGap, 24);

            if (rowAbove == commonAbove)
                layouts.PlaceForAllJobs(row.Element, job.Id, Place, force);
            else
                layouts.PlaceOnlyForJob(row.Element, job.Id, Place);

            above = row.Element;
        }

        Row(cooldowns, cast);
        Row(defensives, cooldowns?.Element);
        Row(roleRow, defensives?.Element);

        return showsMp;
    }

    // The jobs in the order of the game's job list: tanks, healers, melee, physical ranged, magical ranged. Used to order the movement abilities
    // of the group "General" (Sprint, which every job has, goes first).
    private static readonly uint[] JobOrder =
    {
        19, 21, 32, 37, 24, 28, 33, 40, 20, 22, 30, 34, 39, 41, BeastmasterId, 23, 31, 38, 25, 27, 35, 42, 36,
        8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18
    };

    private static int OrderOf(TrackerDefinition tracker)
    {
        if (tracker.Load.JobIds.Count == 0)
            return -1;

        var index = Array.IndexOf(JobOrder, tracker.Load.JobIds[0]);
        return index < 0 ? JobOrder.Length : index;
    }

    // The tracker just added to the group (the last of it) goes after the last tracker of a job that comes before its own, or of every job.
    private static void PutInJobOrder(TrackerEngine engine, TrackerGroupRuntime group, uint jobId)
    {
        var members = engine.Trackers.Where(a => a.Definition.GroupId == group.Definition.Id).ToList();
        if (members.Count < 2)
            return;

        var added = members[^1];
        var order = Array.IndexOf(JobOrder, jobId);
        var neighbour = members.Take(members.Count - 1).LastOrDefault(a => OrderOf(a.Definition) <= order);
        if (neighbour is null)
            return;

        engine.MoveTrackerIntoGroup(added, group, neighbour, true);
    }

    // The five groups every job shares in their standard order: Rotation, CDs, Defensive CDs, Role Actions and General last. They take the places in the list that
    // those groups already had (what is between them, the user's own groups and loose trackers, does not move).
    private static void NormalizeSharedOrder(TrackerEngine engine)
    {
        var order = engine.Plugin.Configuration.RootOrder;
        var standard = new[] { TrackerEngine.SharedRotationId, TrackerEngine.SharedCdsId, TrackerEngine.SharedDefensiveId, TrackerEngine.SharedRoleId };

        int Rank(TrackerGroupRuntime group)
        {
            var shared = Array.IndexOf(standard, group.Definition.Id);
            if (shared >= 0)
                return shared;

            return group.Definition.Name == "General" ? standard.Length : -1;
        }

        var slots = new List<int>();
        var groups = new List<(int Rank, string Key)>();
        for (var i = 0; i < order.Count; i++)
        {
            if (!order[i].StartsWith("group:", StringComparison.Ordinal))
                continue;

            var group = engine.FindGroup(order[i]["group:".Length..]);
            var rank = group is null ? -1 : Rank(group);
            if (rank < 0)
                continue;

            slots.Add(i);
            groups.Add((rank, order[i]));
        }

        var sorted = groups.OrderBy(entry => entry.Rank).Select(entry => entry.Key).ToList();
        var changed = false;
        for (var i = 0; i < slots.Count; i++)
        {
            if (order[slots[i]] != sorted[i])
            {
                order[slots[i]] = sorted[i];
                changed = true;
            }
        }

        if (changed)
            engine.Plugin.RequestSave();
    }

    // Where a group goes in the list of trackers: a number that follows the order of the game's job list. -1 for groups that are not
    // from a preset (the user's own groups stay where they are).
    private static int RankOf(string name)
    {
        if (name == "General")
            return 100000;

        var role = Roles.FirstOrDefault(r => r.Name == name);
        if (role is not null)
            return role.Jobs.Max(id => Array.IndexOf(JobOrder, id)) * 10 + 5;

        foreach (var (jobName, job) in Jobs)
        {
            var order = Array.IndexOf(JobOrder, job.Id) * 10;
            if (name == $"{job.Abbreviation} Rotation")
                return order;

            if (name == $"{job.Abbreviation} CDs")
                return order + 1;

            if (name == $"{job.Abbreviation} Defensive CDs")
                return order + 2;
        }

        return -1;
    }

    // Puts a group in the top-level list after the last group that comes before it in the job order (or before the first that comes after).
    private static void PlaceInOrder(TrackerEngine engine, TrackerGroupRuntime? group)
    {
        if (group is null)
            return;

        var rank = RankOf(group.Definition.Name);
        if (rank < 0)
            return;

        var order = engine.Plugin.Configuration.RootOrder;
        var key = TrackerEngine.GroupKey(group.Definition);
        order.Remove(key);

        var after = -1;
        var before = -1;
        for (var i = 0; i < order.Count; i++)
        {
            if (!order[i].StartsWith("group:", StringComparison.Ordinal))
                continue;

            var other = engine.FindGroup(order[i]["group:".Length..]);
            var otherRank = other is null ? -1 : RankOf(other.Definition.Name);
            if (otherRank < 0)
                continue;

            if (otherRank <= rank)
                after = i + 1;
            else if (before < 0)
                before = i;
        }

        if (after >= 0)
            order.Insert(after, key);
        else if (before >= 0)
            order.Insert(before, key);
        else
            order.Add(key);

        engine.Plugin.RequestSave();
    }

    // The group "General": Sprint and Jog (every job) and the movement of the jobs that have one without damage. Left of the player frame, growing to the left.
    // It is placed with its own offsets, not attached to the player frame.
    private static TrackerGroupRuntime CreateGeneral(Plugin plugin, TrackerEngine engine, TrackerPresets.Builder report)
    {
        var all = new TrackerPresets.Builder(engine);
        var group = all.Row("General", 3);
        group.Definition.Growth = GroupGrowth.ToLeft;

        // The only group that does not grow from the center: it hangs from the left of the player's frame (its right side 3 px from it) and grows to the left.
        var layout = group.Element.Layout;
        layout.Locked = false;
        layout.AttachTo = plugin.HudBarSystem.PlayerElement.Id;
        layout.ScreenAnchor = AnchorPoint.Left;
        layout.SelfAnchor = AnchorPoint.Right;
        layout.OffsetX = -3;
        layout.OffsetY = 0;

        // Sprint is shown only while it is on you or on cooldown: ready, it would just take room for nothing.
        all.Cd(group, "Sprint", new[] { "Sprint" }, new[] { "Sprint" }, showWhenReady: false);
        all.PlainStatus(group, "Jog");
        all.Finish();
        report.Add(all.Count, all.Missing);
        return group;
    }

    // The cooldown group the game uses for an ability: abilities of the same group share their cooldown. -1 when unknown.
    private static unsafe int RecastGroup(uint actionId)
    {
        var manager = ActionManager.Instance();
        return manager == null ? -1 : manager->GetRecastGroup((int)ActionType.Action, actionId);
    }

    // ---------------------------------------------------------------- tanks

    private static void TankRole(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Shirk (the odd one), then the defensive ones, then the crowd control, each from the longest cooldown to the shortest.
        b.Cd(row, "Shirk", new[] { "Shirk" }, glow: false);
        b.Cd(row, "Arm's Length", new[] { "Arm's Length" }, new[] { "Arm's Length" }, glow: false);
        b.Cd(row, "Reprisal", new[] { "Reprisal" }, glow: false);
        b.Cd(row, "Rampart", new[] { "Rampart" }, new[] { "Rampart" }, glow: false);
        b.Cd(row, "Provoke", new[] { "Provoke" }, glow: false);
        b.Cd(row, "Interject", new[] { "Interject" }, glow: false);
        b.Cd(row, "Low Blow", new[] { "Low Blow" }, glow: false);
    }

    private static void HealerRole(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The order chosen by the owner: Surecast, Rescue, Swiftcast, Lucid Dreaming.
        // None of them lights up: the game does not highlight them for a healer in any case worth showing.
        b.Cd(row, "Surecast", new[] { "Surecast" }, new[] { "Surecast" }, glow: false);
        b.Cd(row, "Rescue", new[] { "Rescue" }, glow: false);
        b.Cd(row, "Swiftcast", new[] { "Swiftcast" }, new[] { "Swiftcast" }, glow: false);
        b.Cd(row, "Lucid Dreaming", new[] { "Lucid Dreaming" }, new[] { "Lucid Dreaming" }, glow: false);
    }

    private static void MeleeRole(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The order of the owner's setup (read from the right: Leg Sweep and Bloodbath are the ones used most). Only the cooldown, dimmed while it recharges: no glow and no effect.
        b.Cd(row, "Arm's Length", new[] { "Arm's Length" }, glow: false);
        b.Cd(row, "Feint", new[] { "Feint" }, glow: false);
        b.Cd(row, "True North", new[] { "True North" }, charges: true, glow: false);
        b.Cd(row, "Second Wind", new[] { "Second Wind" }, glow: false);
        b.Cd(row, "Bloodbath", new[] { "Bloodbath" }, glow: false);
        b.Cd(row, "Leg Sweep", new[] { "Leg Sweep" }, glow: false);
    }

    private static void PhysicalRangedRole(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The defensive ones (Arm's Length is shared with the tanks, the melee and the Bard, Machinist and Dancer), then the crowd control
        // (Peloton is in "General", next to Sprint). None of them lights up.
        b.Cd(row, "Arm's Length", new[] { "Arm's Length" }, new[] { "Arm's Length" }, glow: false);
        b.Cd(row, "Second Wind", new[] { "Second Wind" }, glow: false);
        b.Cd(row, "Foot Graze", new[] { "Foot Graze" }, glow: false);
        b.Cd(row, "Head Graze", new[] { "Head Graze" }, glow: false);
        b.Cd(row, "Leg Graze", new[] { "Leg Graze" }, glow: false);
    }

    private static void MagicalRangedRole(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The rest from the longest cooldown to the shortest. Addle is an enfeeblement on the enemy: only its cooldown is shown.
        // None of them lights up.
        // Only the cooldowns: the active state is not tracked for these jobs.
        b.Cd(row, "Surecast", new[] { "Surecast" }, glow: false);
        b.Cd(row, "Addle", new[] { "Addle" }, glow: false);
        b.Cd(row, "Swiftcast", new[] { "Swiftcast" }, glow: false);
        b.Cd(row, "Lucid Dreaming", new[] { "Lucid Dreaming" }, glow: false);
    }

    // ---- Paladin

    private static void PaladinRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // They are all made switched off: the Paladin auras and the combo pips of the gauge already show everything here. The order is the one of the
        // switches of the Auras tab: Goring Blade, Divine Might, the Atonement combo, the Confiteor combo (Confiteor, then Blade of Honor) and, last, the
        // Royal Authority combo that the pips show (Royal Authority, Riot Blade, Prominence).
        // Atonement (then Supplication, Sepulchre) and Confiteor (then Blade of Faith, Truth, Valor) are ONE button each that changes
        // into the next step: one tracker each, named after the button.
        b.Step(row, "Goring Blade", withTime: true, enabled: false);
        b.Enhancement(row, "Divine Might", enabled: false);
        b.Step(row, "Atonement", enabled: false);
        b.Step(row, "Confiteor", enabled: false);
        b.Step(row, "Blade of Honor", enabled: false);

        // Rage of Halone is upgraded into Royal Authority by the game: one tracker, named after the newest.
        b.Step(row, "Rage of Halone", "Royal Authority", enabled: false);
        b.Step(row, "Riot Blade", enabled: false);

        // The AoE combo (Total Eclipse, then Prominence): only the second step, after the single-target ones.
        b.Step(row, "Prominence", enabled: false);
    }

    private static void PaladinCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // From the longest cooldown to the shortest. No abilities light up here (no glow): the game turns the button of Requiescat into
        // Imperator by itself, so one ability is enough; its icon is shown while the effect is on, and the effect counts its stacks.
        b.Cd(row, "Imperator", new[] { "Requiescat" }, new[] { "Requiescat" }, glow: false, effectStacks: true);
        b.Cd(row, "Fight or Flight", new[] { "Fight or Flight" }, new[] { "Fight or Flight" }, glow: false);
        b.Cd(row, "Circle of Scorn", new[] { "Circle of Scorn" }, glow: false);
        b.Cd(row, "Expiacion", new[] { "Spirits Within" }, glow: false);
        b.Cd(row, "Intervene", new[] { "Intervene" }, charges: true, glow: false);
    }

    private static void PaladinDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Defensives go from the longest cooldown to the shortest inside each kind: the big one, the ones that spend the gauge,
        // the ones that also cover the party, and the individual ones.
        b.Cd(row, "Hallowed Ground", new[] { "Hallowed Ground" }, new[] { "Hallowed Ground" }, glow: false);

        // They cost Oath Gauge (spender): dimmed while the game does not light them (not enough gauge), shown as they are when it does.
        // Cover can be cast on you by another Paladin, so only its effect applied by you counts. Intervention leaves its effect on the target only.
        b.Cd(row, "Cover", new[] { "Cover" }, new[] { "Cover" }, glow: false, spender: true, effectOnlyMine: true);
        b.Cd(row, "Intervention", new[] { "Intervention" }, glow: false, spender: true);
        b.Cd(row, "Holy Sheltron", new[] { "Sheltron" }, new[] { "Sheltron", "Holy Sheltron" }, glow: false, spender: true);

        b.Cd(row, "Passage of Arms", new[] { "Passage of Arms" }, new[] { "Passage of Arms" }, glow: false);

        // Another Paladin can put Divine Veil on you: only the one applied by you counts.
        b.Cd(row, "Divine Veil", new[] { "Divine Veil" }, new[] { "Divine Veil" }, glow: false, effectOnlyMine: true);

        // The game turns the button of Sentinel into Guardian by itself: one ability, and an effect for each version.
        b.Cd(row, "Guardian", new[] { "Sentinel" }, new[] { "Sentinel", "Guardian" }, glow: false);
        b.Cd(row, "Bulwark", new[] { "Bulwark" }, new[] { "Bulwark" }, glow: false);
    }

    // ---- Warrior (the owner's own setup, as the model)

    private static void WarriorRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // In the order the Warrior learns them, like the tabs of the menu: Primal Rend (90), Primal Wrath (96) and Primal Ruination (100), then the combo
        // (the last step first) and Surging Tempest (the upkeep: always shown, red while it is missing).
        // The auras and the combo steps are made switched off (the Warrior gauge already shows them); Surging Tempest is on and quiet: the only place that shows its time.
        b.Enhancement(row, "Primal Rend Ready", enabled: false);
        b.Enhancement(row, "Wrathful", enabled: false);
        b.Enhancement(row, "Primal Ruination Ready", enabled: false);

        // The steps of a combo go in reverse: the last one first.
        foreach (var step in new[] { "Storm's Path", "Maim", "Mythril Tempest" })
            b.Step(row, step, enabled: false);

        b.QuietUpkeep(row, true, "Surging Tempest");
    }

    private static void WarriorCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Infuriate first: it is the one tied to the Beast Gauge, like a separate option. No abilities light up here (no glow).
        b.Cd(row, "Infuriate", new[] { "Infuriate" }, charges: true, glow: false);

        // The game turns the button of Berserk into Inner Release by itself: one ability, and an effect for each version.
        // Its icon is shown while the effect is on, and the effect counts its stacks.
        b.Cd(row, "Inner Release", new[] { "Berserk" }, new[] { "Berserk", "Inner Release" }, glow: false, effectStacks: true);
        b.Cd(row, "Upheaval", new[] { "Upheaval" }, glow: false);
        b.Cd(row, "Onslaught", new[] { "Onslaught" }, charges: true, glow: false);
    }

    private static void WarriorDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Holmgang", new[] { "Holmgang" }, new[] { "Holmgang" }, glow: false);

        // The ones that also cover the party. Another Warrior can put Shake It Off on you: only the one applied by you counts.
        b.Cd(row, "Shake It Off", new[] { "Shake It Off" }, new[] { "Shake It Off" }, glow: false, effectOnlyMine: true);
        b.Cd(row, "Nascent Flash", new[] { "Nascent Flash" }, new[] { "Nascent Flash" }, glow: false);

        // The individual ones. The game turns Vengeance into Damnation and Raw Intuition into Bloodwhetting by itself: one ability each,
        // and an effect for each version.
        b.Cd(row, "Damnation", new[] { "Vengeance" }, new[] { "Vengeance", "Damnation" }, glow: false);
        b.Cd(row, "Thrill of Battle", new[] { "Thrill of Battle" }, new[] { "Thrill of Battle" }, glow: false);
        b.Cd(row, "Equilibrium", new[] { "Equilibrium" }, new[] { "Equilibrium" }, glow: false);
        b.Cd(row, "Bloodwhetting", new[] { "Raw Intuition" }, new[] { "Raw Intuition", "Bloodwhetting" }, glow: false);
    }

    // ---- Dark Knight (Blood is the gauge; Darkside is an upkeep and Dark Arts a proc, both trackers of the Rotation row; the Darkside bar is off by default)

    private static void DarkKnightRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The priority of The Balance guide: Disesteem (the Scorn status) and the Scarlet Delirium chain (Comeuppance and Torcleaver are
        // the same button) go under the enhancements, then the combo. Bloodspiller and Edge of Shadow have no
        // glow of their own and the gauge shows when to spend them.
        b.Enhancement(row, "Scorn");
        b.Chain(row, false, "Delirium", "Scarlet Delirium", "Comeuppance", "Torcleaver");

        // Dark Arts: a proc (a free Edge of Shadow), not always the top priority.
        b.Enhancement(row, "Dark Arts");

        foreach (var step in new[] { "Souleater", "Syphon Strike", "Stalwart Soul" })
            b.Step(row, step);

        // The Darkside: the upkeep (always shown while fighting, quiet like Surging Tempest). Its status is 751 and its icon is 213106.
        b.QuietUpkeep(row, true, "Darkside");
    }

    private static void DarkKnightCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Living Shadow and Salted Earth first, then Delirium, then the rest. No abilities light up here (no glow).
        b.Cd(row, "Living Shadow", new[] { "Living Shadow" }, glow: false);
        b.Cd(row, "Salted Earth", new[] { "Salted Earth" }, new[] { "Salted Earth" }, glow: false, followUp: "Salt and Darkness");

        // The game turns the button of Blood Weapon into Delirium by itself: one ability, and an effect for each version.
        // Its icon is shown while the effect is on, and the effect counts its stacks.
        b.Cd(row, "Delirium", new[] { "Blood Weapon" }, glow: false);

        // Carve and Spit and Abyssal Drain are two buttons that share their cooldown: only the single-target one is tracked
        // (like Upheaval for the Warrior, which has Orogeny as its AoE twin).
        b.Cd(row, "Carve and Spit", new[] { "Carve and Spit" }, glow: false);
        b.Cd(row, "Shadowbringer", new[] { "Shadowbringer" }, charges: true, glow: false);
    }

    private static void DarkKnightDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Living Dead", new[] { "Living Dead" }, new[] { "Living Dead", "Walking Dead" }, glow: false);

        // The one that also covers the party. Another Dark Knight can put it on you: only the one applied by you counts.
        b.Cd(row, "Dark Missionary", new[] { "Dark Missionary" }, new[] { "Dark Missionary" }, glow: false, effectOnlyMine: true);

        // The individual ones. Another Dark Knight can put Oblation on you: only the one applied by you counts.
        b.Cd(row, "Oblation", new[] { "Oblation" }, new[] { "Oblation" }, charges: true, glow: false, effectOnlyMine: true);

        // The game turns Shadow Wall into Shadowed Vigil by itself: one ability, and an effect for each version.
        b.Cd(row, "Shadowed Vigil", new[] { "Shadow Wall" }, new[] { "Shadow Wall", "Shadowed Vigil" }, glow: false);
        b.Cd(row, "Dark Mind", new[] { "Dark Mind" }, new[] { "Dark Mind" }, glow: false);

        // It spends MP, but the game does not light it (no spender). Another Dark Knight can put it on you: only the one applied by you counts.
        b.Cd(row, "The Blackest Night", new[] { "The Blackest Night" }, new[] { "Blackest Night" }, glow: false, effectOnlyMine: true);
    }

    // ---- Gunbreaker (the Cartridges are in the gauge)

    private static void GunbreakerRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The ready actions: first the Continuation ones (oGCD, they run out fast and come after each step of the chain, so the last step first),
        // then the ones of the GCDs of the burst (Reign of Beasts, then Sonic Break: the guide spends Reign first when GCDs are lost).
        // The Gnashing Fang chain (Savage Claw, Wicked Talon) is the Gnashing Fang tracker of the CDs and the Reign chain (Noble Blood,
        // Lion Heart) is Ready To Reign.
        foreach (var ready in new[] { "Ready To Gouge", "Ready To Tear", "Ready To Rip", "Ready To Blast", "Ready To Raze", "Ready To Reign", "Ready To Break" })
            b.Enhancement(row, ready);

        // The combo goes in reverse (the last step first), the AoE one after the single-target ones.
        foreach (var step in new[] { "Solid Barrel", "Brutal Shell", "Demon Slaughter" })
            b.Step(row, step);
    }

    private static void GunbreakerCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The ones that cost Cartridges first (Double Down, Gnashing Fang: the game lights their button only while there are enough), then the rest.
        // None lights up.
        b.Cd(row, "Double Down", new[] { "Double Down" }, glow: false, spender: true);
        b.Cd(row, "Gnashing Fang", new[] { "Gnashing Fang" }, charges: true, glow: false, spender: true);
        b.Cd(row, "Bloodfest", new[] { "Bloodfest" }, glow: false);
        b.Cd(row, "No Mercy", new[] { "No Mercy" }, new[] { "No Mercy" }, glow: false);
        b.Cd(row, "Bow Shock", new[] { "Bow Shock" }, glow: false);
        b.Cd(row, "Blasting Zone", new[] { "Danger Zone", "Blasting Zone" }, glow: false);
    }

    private static void GunbreakerDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Superbolide", new[] { "Superbolide" }, new[] { "Superbolide" }, glow: false);

        // The ones that also cover the party.
        b.Cd(row, "Heart of Light", new[] { "Heart of Light" }, new[] { "Heart of Light" }, glow: false);
        b.Cd(row, "Aurora", new[] { "Aurora" }, new[] { "Aurora" }, charges: true, glow: false);

        // The individual ones: Heart of Corundum (the one that is always up), then Great Nebula and Camouflage.
        b.Cd(row, "Heart of Corundum", new[] { "Heart of Stone", "Heart of Corundum" }, new[] { "Heart of Stone", "Heart of Corundum" }, glow: false);
        b.Cd(row, "Great Nebula", new[] { "Nebula", "Great Nebula" }, new[] { "Nebula", "Great Nebula" }, glow: false);
        b.Cd(row, "Camouflage", new[] { "Camouflage" }, new[] { "Camouflage" }, glow: false);
    }

    // ---- White Mage (Lilies and Blood Lilies are in the gauge; Dia is a tracker)

    private static void WhiteMageRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Dia (Aero, level 4) is followed by this tracker, on. The others are covered by an aura, so their trackers are made switched off, in the order the job
        // learns them (the order of the tabs of the Jobs page): Freecure (32), Divine Grace (80: the Temperance aura; Divine Caress follows it) and
        // Sacred Sight (92: Glare IV, with its stacks).
        b.Enfeeblement(row, "Dia", "Aero II", "Aero");
        b.Enhancement(row, "Freecure", enabled: false);
        b.Enhancement(row, "Divine Grace", enabled: false);
        b.Enhancement(row, "Sacred Sight", stacks: true, enabled: false);
    }

    private static void WhiteMageCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Presence of Mind", new[] { "Presence of Mind" }, new[] { "Presence of Mind" }, glow: false);
        b.Cd(row, "Thin Air", new[] { "Thin Air" }, new[] { "Thin Air" }, charges: true, glow: false);
        b.Cd(row, "Assize", new[] { "Assize" }, glow: false);
    }

    private static void WhiteMageDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The ones that cover the party (Plenary Indulgence gives the status Confession), then Benediction, then the individual ones.
        b.Cd(row, "Liturgy of the Bell", new[] { "Liturgy of the Bell" }, new[] { "Liturgy of the Bell" }, glow: false, effectStacks: true);
        b.Cd(row, "Temperance", new[] { "Temperance" }, new[] { "Temperance" }, glow: false);
        b.Cd(row, "Asylum", new[] { "Asylum" }, new[] { "Asylum" }, glow: false);
        b.Cd(row, "Plenary Indulgence", new[] { "Plenary Indulgence" }, new[] { "Confession" }, glow: false);
        b.Cd(row, "Benediction", new[] { "Benediction" }, glow: false);

        b.Cd(row, "Aquaveil", new[] { "Aquaveil" }, new[] { "Aquaveil" }, glow: false);
        b.Cd(row, "Tetragrammaton", new[] { "Tetragrammaton" }, charges: true, glow: false);
        b.Cd(row, "Divine Benison", new[] { "Divine Benison" }, new[] { "Divine Benison" }, charges: true, glow: false);
    }

    private static void ScholarRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Biolysis always up, then what Chain Stratagem gives (Baneful Impaction) and Consolation, which only works while the Seraph is out.
        b.Enfeeblement(row, "Biolysis", "Bio II", "Bio");
        b.Enhancement(row, "Impact Imminent");
        b.Cd(row, "Consolation", new[] { "Consolation" }, charges: true);
    }

    private static void ScholarCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The ones that fill the Aetherflow first, then the rest from the longest cooldown to the shortest.
        b.Cd(row, "Dissipation", new[] { "Dissipation" }, new[] { "Dissipation" });
        b.Cd(row, "Aetherflow", new[] { "Aetherflow" });
        b.Cd(row, "Seraphism", new[] { "Seraphism" }, new[] { "Seraphism" });
        b.Cd(row, "Summon Seraph", new[] { "Summon Seraph" });
        b.Cd(row, "Chain Stratagem", new[] { "Chain Stratagem" });
        b.Cd(row, "Recitation", new[] { "Recitation" }, new[] { "Recitation" });
    }

    private static void ScholarDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The ones that spend Aetherflow (the stacks already show it: no glow), then the ones that cover the party, then the individual ones.
        b.Cd(row, "Excogitation", new[] { "Excogitation" }, new[] { "Excogitation" }, glow: false);
        b.Cd(row, "Sacred Soil", new[] { "Sacred Soil" }, new[] { "Sacred Soil" }, glow: false);
        b.Cd(row, "Indomitability", new[] { "Indomitability" }, glow: false);

        b.Cd(row, "Expedient", new[] { "Expedient" }, new[] { "Expedience" });
        b.Cd(row, "Deployment Tactics", new[] { "Deployment Tactics" });
        b.Cd(row, "Fey Illumination", new[] { "Fey Illumination" }, new[] { "Fey Illumination" });
        b.Cd(row, "Whispering Dawn", new[] { "Whispering Dawn" }, new[] { "Whispering Dawn" });
        b.Cd(row, "Fey Blessing", new[] { "Fey Blessing" });

        b.Cd(row, "Protraction", new[] { "Protraction" }, new[] { "Protraction" });
        b.Cd(row, "Emergency Tactics", new[] { "Emergency Tactics" }, new[] { "Emergency Tactics" });
    }

    private static void AstrologianRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Combust always up, then what the other cooldowns give and runs out: Divining (the Oracle, after Divination) and Suntouched (Sun Sign, after Neutral Sect).
        b.Enfeeblement(row, "Combust III", "Combust II", "Combust");
        b.Enhancement(row, "Divining");
        b.Enhancement(row, "Suntouched");
    }

    private static void AstrologianCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The ones that give cards first (Astral Draw and Minor Arcana, the gauge shows them), then the rest from the longest cooldown to the shortest.
        b.Cd(row, "Astral Draw", new[] { "Astral Draw", "Umbral Draw" });
        b.Cd(row, "Minor Arcana", new[] { "Minor Arcana" });
        b.Cd(row, "Divination", new[] { "Divination" }, new[] { "Divination" });
        b.Cd(row, "Lightspeed", new[] { "Lightspeed" }, new[] { "Lightspeed" }, charges: true);
    }

    private static void AstrologianDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The big one, then the ones that cover the party, then the individual ones.
        b.Cd(row, "Macrocosmos", new[] { "Macrocosmos" }, new[] { "Macrocosmos" });

        b.Cd(row, "Neutral Sect", new[] { "Neutral Sect" }, new[] { "Neutral Sect" });
        b.Cd(row, "Collective Unconscious", new[] { "Collective Unconscious" }, new[] { "Collective Unconscious" });
        b.Cd(row, "Celestial Opposition", new[] { "Celestial Opposition" });
        b.Cd(row, "Earthly Star", new[] { "Earthly Star" }, new[] { "Earthly Dominance", "Giant Dominance" });
        b.Cd(row, "Horoscope", new[] { "Horoscope" }, new[] { "Horoscope", "Horoscope Helios" });

        b.Cd(row, "Synastry", new[] { "Synastry" }, new[] { "Synastry" });
        b.Cd(row, "Exaltation", new[] { "Exaltation" }, new[] { "Exaltation" });
        b.Cd(row, "Essential Dignity", new[] { "Essential Dignity" }, charges: true);
        b.Cd(row, "Celestial Intersection", new[] { "Celestial Intersection" }, charges: true);
    }

    private static void SageRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The DoT always up, then Kardia (always on someone). Eukrasia is not tracked: it only changes Dosis, which is pressed anyway,
        // and the DoT shows red while it is missing.
        b.Enfeeblement(row, "Eukrasian Dosis III", "Eukrasian Dosis II", "Eukrasian Dosis");
        b.Upkeep(row, "Kardia");
    }

    private static void SageCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Rhizomata gives Addersgall (the gauge shows it): first. Then the rest from the longest cooldown to the shortest.
        b.Cd(row, "Rhizomata", new[] { "Rhizomata" });
        b.Cd(row, "Psyche", new[] { "Psyche" });
        b.Cd(row, "Phlegma III", new[] { "Phlegma III", "Phlegma II", "Phlegma" }, charges: true);
    }

    private static void SageDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The big one, then the ones that spend Addersgall (the stacks already show it: no glow), then the ones that cover the party,
        // then the individual ones.
        b.Cd(row, "Philosophia", new[] { "Philosophia" }, new[] { "Eudaimonia" });

        b.Cd(row, "Taurochole", new[] { "Taurochole" }, glow: false);
        b.Cd(row, "Kerachole", new[] { "Kerachole" }, new[] { "Kerachole" }, glow: false);
        b.Cd(row, "Ixochole", new[] { "Ixochole" }, glow: false);

        b.Cd(row, "Panhaima", new[] { "Panhaima" }, new[] { "Panhaima" });
        b.Cd(row, "Holos", new[] { "Holos" }, new[] { "Holos" });
        b.Cd(row, "Physis II", new[] { "Physis II" }, new[] { "Physis II" });

        b.Cd(row, "Haima", new[] { "Haima" }, new[] { "Haima" });
        b.Cd(row, "Soteria", new[] { "Soteria" }, new[] { "Soteria" }, effectStacks: true);
        b.Cd(row, "Zoe", new[] { "Zoe" }, new[] { "Zoe" });
        b.Cd(row, "Krasis", new[] { "Krasis" }, new[] { "Krasis" });
        b.Cd(row, "Pepsis", new[] { "Pepsis" });
    }

    // ================================================================ melee

    // ---- Monk 

    private static void MonkRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The follow-ups of the Riddles (Fire's Reply, Wind's Reply) are time-limited: first. Earth's Reply is the one of the defensive Riddle.
        // The Fury stacks (Opo-opo's, Raptor's and Coeurl's) are on the job gauge. Disciplined Fist, Demolish and the forms do not exist since Dawntrail.
        b.Enhancement(row, "Fire's Rumination");
        b.Enhancement(row, "Wind's Rumination");
        b.Enhancement(row, "Earth's Rumination");
    }

    private static void MonkCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Perfect Balance feeds the Masterful Blitz: first. Then from the longest cooldown to the shortest.
        // The Forbidden Chakra / Enlightenment (they spend Chakra) have no cooldown of their own.
        b.Cd(row, "Perfect Balance", new[] { "Perfect Balance" }, new[] { "Perfect Balance" }, charges: true, effectStacks: true);
        b.Cd(row, "Brotherhood", new[] { "Brotherhood" }, new[] { "Brotherhood" });
        b.Cd(row, "Riddle of Wind", new[] { "Riddle of Wind" }, new[] { "Riddle of Wind" });
        b.Cd(row, "Riddle of Fire", new[] { "Riddle of Fire" }, new[] { "Riddle of Fire" });
    }

    private static void MonkDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The one that covers the party, then the individual one.
        b.Cd(row, "Mantra", new[] { "Mantra" }, new[] { "Mantra" });
        b.Cd(row, "Riddle of Earth", new[] { "Riddle of Earth" }, new[] { "Earth's Resolve" });
    }

    // ---- Dragoon (Winged Glide and Elusive Jump have no damage: they are in "General")

    private static void DragoonRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The DoT first (Chaotic Spring, Chaos Thrust below level 86): quiet while it has time, full color with 6 seconds or less, red while it is missing. Then Power Surge
        // (the one that always has to be up; quiet like Surging Tempest of the Warrior: only while an enemy is targeted or you are in combat). The combo tracker shows the steps
        // (Wheeling Thrust, Fang and Claw, Full Thrust, Coerthan Torment...); Draconian Fire, Dive Ready, Nastrond Ready, Starcross Ready and Firstminds' Focus are not wanted as trackers.
        b.TargetedEnfeeblement(row, "Chaotic Spring", "Chaos Thrust");
        b.QuietUpkeep(row, true, "Power Surge");
    }

    private static void DragoonCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // From the longest cooldown to the shortest. The jumps hit, so they stay here. Only the cooldown, no glow and no effect (the gauge and the combo say the rest).
        b.Cd(row, "Dragonfire Dive", new[] { "Dragonfire Dive" }, glow: false);
        b.Cd(row, "Battle Litany", new[] { "Battle Litany" }, glow: false);
        b.Cd(row, "Lance Charge", new[] { "Lance Charge" }, glow: false);
        b.Cd(row, "Geirskogul", new[] { "Geirskogul" }, glow: false);
        b.Cd(row, "Life Surge", new[] { "Life Surge" }, charges: true, glow: false);
        b.Cd(row, "High Jump", new[] { "Jump", "High Jump" }, glow: false);
    }

    // ---- Ninja

    private static void NinjaRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // What the other buttons give and runs out (Raiju, Phantom Kamaitachi, Tenri Jindo). The combo (Armor Crush, Aeolian Edge, Hakke Mujinsatsu)
        // is in the combo pips. Bhavacakra, Zesho Meppo and the Hellfrog/Deathfrog Medium spend Ninki: the gauge will show it.
        // As Sandro has them (2026-12-20): no glow, and switched off (the auras show them).
        b.Enhancement(row, "Shadow Walker", enabled: false, glow: false);
        b.Enhancement(row, "Tenri Jindo Ready", enabled: false, glow: false);
        b.Enhancement(row, "Phantom Kamaitachi Ready", enabled: false, glow: false);
        b.Enhancement(row, "Raiju Ready", stacks: true, enabled: false, glow: false);
    }

    private static void NinjaCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // As Sandro has them (2026-12-19): Meisui and Bunshin (they spend Ninki) first, then the rest. Ten is the only mudra (Chi and Jin share its recast),
        // Dream Within a Dream is also Assassinate, and Hide is in "General" (see NeverTracked).
        // Only the cooldown (dimmed) and the ready icon: no glow and no effect rule. Kunai's Bane follows Trick Attack (it is what it turns into at level 92, and it does not
        // need Shadow Walker to show: the ready icon of the new name would not match at a lower level or when synced down).
        b.Cd(row, "Meisui", new[] { "Meisui" }, glow: false);
        b.Cd(row, "Bunshin", new[] { "Bunshin" }, glow: false);
        b.Cd(row, "Ten Chi Jin", new[] { "Ten Chi Jin" }, glow: false);
        b.Cd(row, "Dokumori", new[] { "Dokumori" }, glow: false);
        b.Cd(row, "Dream Within a Dream", new[] { "Dream Within a Dream" }, glow: false);
        b.Cd(row, "Kunai's Bane", new[] { "Trick Attack" }, glow: false);
        b.Cd(row, "Kassatsu", new[] { "Kassatsu" }, glow: false);
        b.Cd(row, "Ten", new[] { "Ten" }, glow: false);
    }

    private static void NinjaDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Shade Shift", new[] { "Shade Shift" }, glow: false);
    }

    // ---- Samurai

    private static void SamuraiRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Fugetsu and Fuka always up, then Higanbana on the target, then what the other buttons give (Ogi Namikiri and its Kaeshi, Zanshin),
        // then the finishers of the combos: the single-target ones first, then the AoE ones.
        b.Upkeep(row, "Fugetsu");
        b.Upkeep(row, "Fuka");
        b.Enfeeblement(row, "Higanbana");
        b.Enhancement(row, "Ogi Namikiri Ready");
        b.Enhancement(row, "Kaeshi: Namikiri Ready");
        b.Enhancement(row, "Zanshin Ready");

        foreach (var step in new[] { "Yukikaze", "Kasha", "Gekko", "Oka", "Mangetsu" })
            b.Step(row, step);
    }

    private static void SamuraiCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Ikishoten gives Kenki and Senei spends it (no glow: the gauge will show it): first. Then from the longest cooldown to the shortest.
        // Guren shares its cooldown with Senei, so one tracker is enough. Gyoten hits, so it stays here.
        b.Cd(row, "Ikishoten", new[] { "Ikishoten" });
        b.Cd(row, "Hissatsu: Senei", new[] { "Hissatsu: Senei" }, glow: false);
        b.Cd(row, "Meikyo Shisui", new[] { "Meikyo Shisui" }, new[] { "Meikyo Shisui" }, charges: true, effectStacks: true);
        b.Cd(row, "Hissatsu: Gyoten", new[] { "Hissatsu: Gyoten" }, glow: false);
    }

    private static void SamuraiDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Tengentsu", new[] { "Third Eye", "Tengentsu" }, new[] { "Third Eye", "Tengentsu" });
    }

    // ---- Reaper (Hell's Ingress is in "General", with the Threshold window; its twin Hell's Egress shares the recast and is not tracked; Soulsow too: the warning is only out of combat)

    private static void ReaperRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Death's Design is the only one that is on (the gauge has no bar for it): always shown, with its time, and red while it is missing on the target.
        b.Enfeeblement(row, "Death's Design");

        // The rest is switched off: Soul Reaver, Executioner and the Enhanced statuses are shown by the two pips of the combo, Enhanced Harpe by its aura, and the buttons
        // of Plentiful Harvest and Perfectio change on the hotbar by themselves. They are in the order of the owner's setup.
        b.Enhancement(row, "Soul Reaver", stacks: true, enabled: false);
        b.Enhancement(row, "Immortal Sacrifice", stacks: true, enabled: false);
        b.Enhancement(row, "Executioner", stacks: true, enabled: false);
        b.Enhancement(row, "Perfectio Parata", enabled: false);
        b.Enhancement(row, "Enhanced Gibbet", enabled: false);
        b.Enhancement(row, "Enhanced Gallows", enabled: false);

        // The steps of the combos are shown by the combo pips of the gauge, so they are made switched off.
        foreach (var step in new[] { "Waxing Slice", "Infernal Slice", "Nightmare Scythe" })
            b.Step(row, step, enabled: false);
    }

    private static void ReaperCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Read from the right: Soul Slice (the one used most) is the last. No glow and no effect: only the cooldown, dimmed while it recharges.
        // Enshroud has no tracker: the Shroud bar says when there is enough gauge and the Death Gauge shows the window (see NeverTracked).
        b.Cd(row, "Arcane Circle", new[] { "Arcane Circle" }, glow: false);
        b.Cd(row, "Gluttony", new[] { "Gluttony" }, glow: false);
        b.Cd(row, "Soul Slice", new[] { "Soul Slice" }, charges: true, glow: false);
    }

    private static void ReaperDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Arcane Crest", new[] { "Arcane Crest" }, glow: false);
    }

    // ---- Viper (Slither is in "General")

    private static void ViperRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Only the two buffs to keep up (damage and speed). The rest of the rotation is on the gauge: the Vipersight follows the combos and Reawaken,
        // the next row lights Serpent's Tail, Twinfang and Twinblood, and the Serpent Offering bar pulses with Ready to Reawaken.
        b.QuietUpkeep(row, "Hunter's Instinct");
        b.QuietUpkeep(row, "Swiftscaled");
    }

    private static void ViperCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Serpent's Ire gives Rattling Coils: first. Vicepit shares its cooldown with Vicewinder, so one tracker is enough.
        b.Cd(row, "Serpent's Ire", new[] { "Serpent's Ire" });
        b.Cd(row, "Vicewinder", new[] { "Vicewinder" }, charges: true);
    }

    // ================================================================ physical ranged

    // ---- Bard (Repelling Shot is in "General")

    private static void BardRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The two DoTs are the usual trackers (the gauge has no row for them any more). The five statuses that have an aura of their own are covered by the
        // auras, so their trackers are there but switched off (switch one on to see it). In the order the auras go.
        b.Enfeeblement(row, "Stormbite", "Windbite");
        b.Enfeeblement(row, "Caustic Bite", "Venomous Bite");
        b.Enhancement(row, "Radiant Encore Ready", enabled: false);
        b.Enhancement(row, "Blast Arrow Ready", enabled: false);
        b.Enhancement(row, "Hawk's Eye", enabled: false);
        b.Enhancement(row, "Resonant Arrow Ready", enabled: false);
        b.Enhancement(row, "Barrage", enabled: false);
    }

    private static void BardCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The three songs, one tracker each (the game names the Minuet "the Wanderer's Minuet"), switched off: the gauge already shows them. Then the party
        // buffs and the rest from the longest cooldown to the shortest.
        b.Cd(row, "the Wanderer's Minuet", new[] { "the Wanderer's Minuet" }, enabled: false);
        b.Cd(row, "Army's Paeon", new[] { "Army's Paeon" }, enabled: false);
        b.Cd(row, "Mage's Ballad", new[] { "Mage's Ballad" }, enabled: false);
        b.Cd(row, "Radiant Finale", new[] { "Radiant Finale" }, new[] { "Radiant Finale" });
        b.Cd(row, "Battle Voice", new[] { "Battle Voice" }, new[] { "Battle Voice" });
        b.Cd(row, "Raging Strikes", new[] { "Raging Strikes" }, new[] { "Raging Strikes" });
        b.Cd(row, "Barrage", new[] { "Barrage" }, new[] { "Barrage" });
        b.Cd(row, "Sidewinder", new[] { "Sidewinder" });
        b.Cd(row, "Empyreal Arrow", new[] { "Empyreal Arrow" });
        // Rain of Death shares its charges with Bloodletter: one tracker.
        b.Cd(row, "Heartbreak Shot", new[] { "Bloodletter", "Heartbreak Shot" }, charges: true);
    }

    private static void BardDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The individual one first, then the one that covers the party.
        b.Cd(row, "Nature's Minne", new[] { "Nature's Minne" }, new[] { "Nature's Minne" });
        b.Cd(row, "Troubadour", new[] { "Troubadour" }, new[] { "Troubadour" });
        b.Cd(row, "The Warden's Paean", new[] { "The Warden's Paean" });
    }

    // ---- Machinist

    private static void MachinistRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // What the other buttons give and runs out (Full Metal Field, Excavator, a free Hypercharge) and the finisher of the combo.
        b.Enhancement(row, "Full Metal Machinist");
        b.Enhancement(row, "Excavator Ready");
        b.Enhancement(row, "Hypercharged");
        b.Step(row, "Clean Shot", "Heated Clean Shot");
    }

    private static void MachinistCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The ones tied to Heat and Battery first (Barrel Stabilizer gives Heat, Hypercharge and the Automaton Queen spend them: no glow),
        // then from the longest cooldown to the shortest.
        b.Cd(row, "Barrel Stabilizer", new[] { "Barrel Stabilizer" });
        b.Cd(row, "Hypercharge", new[] { "Hypercharge" }, new[] { "Overheated" }, glow: false, effectStacks: true);
        b.Cd(row, "Automaton Queen", new[] { "Rook Autoturret", "Automaton Queen" }, glow: false);
        b.Cd(row, "Wildfire", new[] { "Wildfire" });
        b.Cd(row, "Chain Saw", new[] { "Chain Saw" });
        b.Cd(row, "Reassemble", new[] { "Reassemble" }, new[] { "Reassembled" }, charges: true);
        b.Cd(row, "Air Anchor", new[] { "Air Anchor" });
        b.Cd(row, "Double Check", new[] { "Gauss Round", "Double Check" }, charges: true);
        b.Cd(row, "Checkmate", new[] { "Ricochet", "Checkmate" }, charges: true);
        b.Cd(row, "Drill", new[] { "Drill" }, charges: true);
    }

    private static void MachinistDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The one that covers the party, then the individual one.
        b.Cd(row, "Tactician", new[] { "Tactician" }, new[] { "Tactician" });
        b.Cd(row, "Dismantle", new[] { "Dismantle" });
    }

    // ---- Dancer (En Avant is in "General")

    private static void DancerRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Standard Finish always up, then what the other buttons give, the most important first (Dance of the Dawn, Tillana, Starfall Dance,
        // Last Dance, Finishing Move, the Fan Dances and the ready actions of the combos).
        // Standard Finish has its bar in the gauge (the first way to follow it), so its tracker is made switched off: whoever turns the bar off can switch it on.
        b.Upkeep(row, false, "Standard Finish");
        b.Enhancement(row, "Dance of the Dawn Ready");
        b.Enhancement(row, "Flourishing Finish");
        b.Enhancement(row, "Flourishing Starfall");
        // Last Dance Ready has an aura of its own (see the Dancer gauge), so its tracker is made switched off.
        b.Enhancement(row, "Last Dance Ready", enabled: false);
        b.Enhancement(row, "Finishing Move Ready");
        // Fourfold and Threefold Fan Dance have an aura of their own (see the Dancer gauge), so their trackers are made switched off.
        b.Enhancement(row, "Fourfold Fan Dance", enabled: false);
        b.Enhancement(row, "Threefold Fan Dance", enabled: false);
        b.Enhancement(row, "Silken Flow");
        b.Enhancement(row, "Silken Symmetry");
        b.Enhancement(row, "Flourishing Flow");
        b.Enhancement(row, "Flourishing Symmetry");
    }

    private static void DancerCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The steps first (Standard, then Technical), then Devilment and Flourish (it gives the Fan Dance ready actions). None lights up.
        b.Cd(row, "Standard Step", new[] { "Standard Step" }, glow: false);
        b.Cd(row, "Technical Step", new[] { "Technical Step" }, new[] { "Technical Finish" }, glow: false);
        b.Cd(row, "Devilment", new[] { "Devilment" }, new[] { "Devilment" }, glow: false);
        b.Cd(row, "Flourish", new[] { "Flourish" }, glow: false);
    }

    private static void DancerDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // All of them cover the party: from the longest cooldown to the shortest.
        b.Cd(row, "Improvisation", new[] { "Improvisation" }, new[] { "Improvisation" }, glow: false);
        b.Cd(row, "Shield Samba", new[] { "Shield Samba" }, new[] { "Shield Samba" }, glow: false);
        b.Cd(row, "Curing Waltz", new[] { "Curing Waltz" }, glow: false);
    }

    // ================================================================ magical ranged

    // ---- Black Mage (Aetherial Manipulation is in "General")

    private static void BlackMageRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The Thunder DoT always up, then what the other buttons give (Firestarter, Thunderhead) and Paradox.
        // Only one Thunder can be on an enemy at a time: the single-target ones and the area ones (Thunder II, Thunder IV, High Thunder II) replace
        // each other, so they are all in this one tracker (newest first; the icon is the one of the Thunder that is on).
        // Flare Star and the Polyglot spells depend on the gauge.
        b.Enfeeblement(row, "High Thunder", "High Thunder II", "Thunder III", "Thunder IV", "Thunder II", "Thunder");
        // Firestarter, Thunderhead and Paradox have an aura of their own (see the Black Mage gauge), so their trackers are made switched off: whoever
        // turns the auras off can switch the trackers on.
        b.Enhancement(row, "Firestarter", enabled: false);
        b.Enhancement(row, "Thunderhead", enabled: false);
        b.Step(row, "Paradox", enabled: false);
    }

    // Jobs whose preset is exactly what is listed above: the safety net that adds every ability with a cooldown does not run for them (the Ninja and the Bard, as Sandro has them).
    private static readonly HashSet<uint> ExactPresetJobs = new() { 30, 23 };

    // Abilities that are never installed as a tracker, not even by the safety net that adds every ability with a cooldown.
    // Orogeny shares its cooldown with Upheaval (only Upheaval is tracked), and Damnation and Bloodwhetting are only tracked as defensives.
    // Six-sided Star (Monk) is not wanted as a tracker, nor are the Dragoon's Spineshatter Dive, Stardiver, Wyrmwind Thrust, Mirage Dive, Nastrond, Starcross and Piercing Talon (Sandro's default configuration does not have them). The Ninja's Chi and Jin (Ten is tracked: same recast), Assassinate (it is Dream Within a Dream) and Hide (it is in "General") are not wanted either.
    private static readonly HashSet<string> NeverTracked = new(StringComparer.OrdinalIgnoreCase) { "Transpose", "Closed Position", "Orogeny", "Damnation", "Bloodwhetting", "Engagement", "Enshroud", "Six-sided Star", "Spineshatter Dive", "Stardiver", "Wyrmwind Thrust", "Mirage Dive", "Nastrond", "Starcross", "Piercing Talon", "Chi", "Jin", "Assassinate", "Hide" };

    private static void BlackMageCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Amplifier (gives Polyglot), Ley Lines, Manafont (gives MP) and Triplecast. None lights up. Retrace and Between the Lines (the follow-ups of
        // Ley Lines) are in "General" with Aetherial Manipulation (see Moves), not here.
        b.Cd(row, "Amplifier", new[] { "Amplifier" }, glow: false);
        b.Cd(row, "Ley Lines", new[] { "Ley Lines" }, new[] { "Ley Lines" }, glow: false);
        b.Cd(row, "Manafont", new[] { "Manafont" }, glow: false);
        b.Cd(row, "Triplecast", new[] { "Triplecast" }, new[] { "Triplecast" }, glow: false, effectStacks: true);
    }

    private static void BlackMageDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Manaward", new[] { "Manaward" }, new[] { "Manaward" }, glow: false);
    }

    // ---- Summoner

    private static void SummonerRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // What the summons and the other buttons give and runs out. The favors of the primals and Crimson Strike Ready have an aura of their own
        // (see the Summoner gauge: Crimson Cyclone, Crimson Strike, Mountain Buster and Slipstream), and Further Ruin has the Ruin IV aura, so their trackers are made switched off.
        b.Enhancement(row, "Crimson Strike Ready", enabled: false);
        b.Enhancement(row, "Garuda's Favor", enabled: false);
        b.Enhancement(row, "Titan's Favor", enabled: false);
        b.Enhancement(row, "Ifrit's Favor", enabled: false);
        b.Enhancement(row, "Further Ruin", stacks: true, enabled: false);
    }

    private static void SummonerCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Aethercharge (the demi-summons share it), Searing Light, Enkindle Bahamut and Energy Drain, none of them lit up.
        b.Cd(row, "Aethercharge", new[] { "Aethercharge" }, glow: false);
        b.Cd(row, "Searing Light", new[] { "Searing Light" }, glow: false);
        b.Cd(row, "Enkindle Bahamut", new[] { "Enkindle Bahamut" }, glow: false);
        b.Cd(row, "Energy Drain", new[] { "Energy Drain" }, glow: false);
    }

    private static void SummonerDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The one that covers the party, then the individual one.
        b.Cd(row, "Lux Solaris", new[] { "Lux Solaris" }, glow: false);
        b.Cd(row, "Radiant Aegis", new[] { "Radiant Aegis" }, charges: true, glow: false);
    }

    // ---- Red Mage (White and Black Mana and the stacks are in the gauge)

    private static void RedMageRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // What the other buttons give and runs out, in the order of the Red Mage that plays it: Prefulgence, Thorned Flourish, Grand Impact.
        // Verfire Ready and Verstone Ready have an aura of their own (see the Red Mage gauge), so their trackers are made switched off.
        // Verflare, Verholy, Scorch and Resolution are not tracked: the Mana Stacks of the gauge tell which one to press.
        // Dualcast is not tracked: it only makes the next spell instant, which the progress bar already shows.
        // Prefulgence Ready and Thorned Flourish have an aura of their own (see the Red Mage gauge), so their trackers are made switched off.
        b.Enhancement(row, "Prefulgence Ready", enabled: false);
        b.Enhancement(row, "Thorned Flourish", enabled: false);
        b.Enhancement(row, "Grand Impact Ready");
        b.Enhancement(row, "Verfire Ready", enabled: false);
        b.Enhancement(row, "Verstone Ready", enabled: false);
    }

    private static void RedMageCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // The order of the Red Mage that plays it: Manafication, Displacement, Corps-a-corps, Embolden, Acceleration, Contre Sixte and Fleche.
        // Only Manafication lights up (the others do not). Engagement is not tracked: it shares its charges with Displacement, so Displacement alone is enough.
        b.Cd(row, "Manafication", new[] { "Manafication" }, glow: false);
        b.Cd(row, "Displacement", new[] { "Displacement" }, charges: true, glow: false);
        b.Cd(row, "Corps-a-corps", new[] { "Corps-a-corps" }, charges: true, glow: false);
        b.Cd(row, "Embolden", new[] { "Embolden" }, glow: false);
        b.Cd(row, "Acceleration", new[] { "Acceleration" }, new[] { "Acceleration" }, charges: true, glow: false);
        b.Cd(row, "Contre Sixte", new[] { "Contre Sixte" }, glow: false);
        b.Cd(row, "Fleche", new[] { "Fleche" }, glow: false);
    }

    private static void RedMageDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Cd(row, "Magick Barrier", new[] { "Magick Barrier" }, new[] { "Magick Barrier" }, glow: false);
    }

    // ---- Pictomancer (Smudge is in "General")

    private static void PictomancerRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // What the Muses and the other buttons give and runs out, the most important first.
        b.Enhancement(row, "Starstruck");
        b.Enhancement(row, "Hammer Time", stacks: true);
        b.Enhancement(row, "Rainbow Bright");
        b.Enhancement(row, "Hyperphantasia", stacks: true);
        b.Enhancement(row, "Monochrome Tones");
        b.Enhancement(row, "Subtractive Spectrum");
    }

    private static void PictomancerCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // From the longest cooldown to the shortest.
        b.Cd(row, "Starry Muse", new[] { "Starry Muse" }, new[] { "Starry Muse" });
        b.Cd(row, "Striking Muse", new[] { "Striking Muse" }, charges: true);
        b.Cd(row, "Living Muse", new[] { "Living Muse" }, charges: true);
    }

    private static void PictomancerDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Tempera Grassa shares its cooldown with it and is only its follow-up.
        b.Cd(row, "Tempera Coat", new[] { "Tempera Coat" }, new[] { "Tempera Coat" });
    }

    // ---- Blue Mage (the spells of the solo build; a spell that is not in the active set never shows)

    private static void BlueMageRotation(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // What stays on you while you play: shown only while it is on, no glow (they are on almost all the time).
        b.StatusTracker(row, "Aetheric Mimicry: Tank");
        b.StatusTracker(row, "Basic Instinct");
        b.StatusTracker(row, "Mighty Guard");
        b.StatusTracker(row, "Devour");
        b.StatusTracker(row, "Rehydration");
    }

    private static void BlueMageCooldowns(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        // Shown only while the effect is on or the spell recharges. The vibe check first (The Ram's Voice, then Ultravibration), then the rest.
        b.Spell(row, "The Ram's Voice");
        b.Spell(row, "Ultravibration");
        b.Spell(row, "Doom");
        b.Spell(row, "Peat Pelt");
        b.Spell(row, "Deep Clean");
        b.Spell(row, "Mortal Flame");
        b.Spell(row, "Moon Flute", "Waxing Nocturne");
        b.Spell(row, "Sea Shanty");
        b.Spell(row, "Dimensional Shift");
    }

    private static void BlueMageDefensives(TrackerPresets.Builder b, TrackerGroupRuntime row)
    {
        b.Spell(row, "Dragon Force", "Dragon Force");
        b.Spell(row, "White Wind");
    }
}
