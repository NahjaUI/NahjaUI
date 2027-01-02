using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace NahjaUI.Modules.Filters;

/// <summary>
/// The filters the interface starts with: the defensive ones (invulnerabilities, mitigation, shields and barriers, sustained healing, raise,
/// movement, dance partner) and "Rotation upkeep" (the damage over time of each job). The statuses are written by their English name and
/// looked up in the game's own table, so the ids are always the real ones. The names that the game does not know are reported.
/// </summary>
internal static class DefaultFilters
{
    internal sealed record Definition(string Id, string Name, string[] Statuses);

    public const string InvulnerabilitiesId = "defensive-invulnerabilities";
    public const string MitigationId = "defensive-mitigation";
    public const string ShieldsId = "defensive-shields";
    public const string HealingId = "defensive-sustained-healing";

    // The HoT status of Medica III (White Mage, level 96): checked in the game, added by id to the healing filter.
    public const uint MedicaIiiHotId = 3880;
    public const string RaiseId = "defensive-raise";
    public const string MovementId = "defensive-movement";
    public const string DancePartnerId = "defensive-dance-partner";
    public const string RotationId = "rotation-upkeep";

    public static readonly Definition[] All =
    {
        new(InvulnerabilitiesId, "Invulnerabilities", new[]
        {
            "Hallowed Ground", "Holmgang", "Living Dead", "Walking Dead", "Superbolide"
        }),
        new(MitigationId, "Mitigation", new[]
        {
            // Tanks
            "Rampart", "Sentinel", "Guardian", "Vengeance", "Damnation", "Shadow Wall", "Shadowed Vigil", "Dark Mind", "Dark Missionary",
            "Camouflage", "Nebula", "Great Nebula", "Heart of Light", "Heart of Stone", "Heart of Corundum", "Sheltron", "Holy Sheltron",
            "Knight's Resolve", "Passage of Arms", "Intervention", "Cover", "Oblation", "Raw Intuition", "Bloodwhetting", "Stem the Flow",
            "Nascent Flash", "Nascent Glint", "Aurora", "Clarity of Corundum", "Catharsis of Corundum", "Arm's Length", "Bulwark",
            // Healers
            "Sacred Soil", "Kerachole", "Holos", "Collective Unconscious", "Exaltation", "Neutral Sect", "Temperance", "Divine Grace",
            "Expedient", "Seraphic Veil", "Fey Illumination", "Aquaveil", "Taurochole", "Krasis", "Zoe", "Philosophia", "Macrocosmos",
            "#1219", // Confession (Plenary Indulgence), by id
            // Role actions of the DPS (the first ones are on your party; Feint, Addle, Reprisal and Dismantled are on the enemy)
            "Troubadour", "Tactician", "Shield Samba", "Magick Barrier", "Tengentsu", "Tengentsu's Foresight",
            // "+Reprisal": the game table has more than one status with that name and the lowest id is an old one that never appears
            // on the enemy; the "+" takes all of them (the one that is really on the enemy, and any other that a trait could add).
            "Feint", "Addle", "+Reprisal", "Dismantled"
        }),
        new(ShieldsId, "Shields", new[]
        {
            "Divine Veil", "Shake It Off", "The Blackest Night", "Stem the Tide", "Brutal Shell", "Divine Benison", "Galvanize", "Catalyze",
            "Eukrasian Diagnosis", "Eukrasian Prognosis", "Haima", "Panhaima", "Haimatinon", "Panhaimatinon", "Radiant Aegis", "Shade Shift",
            "Manaward", "Consolation", "Sun Sign", "Eukrasian Prognosis II"
        }),
        new(HealingId, "HoTs", new[]
        {
            "Regen", "Medica II", "Asylum", "Aspected Benefic", "Aspected Helios", "Whispering Dawn", "Excogitation", "Wheel of Fortune",
            "Physis II", "Fey Union", "Equilibrium", "Thrill of Battle", "Kardia", "Soteria", "Embrace", "Eukrasian Diagnosis (HoT)",
            "Helios Conjunction", "Lustrate",
            "#3904" // Divine Aura (by id: "#" is a status id, not a name)
        }),
        new(RaiseId, "Raise", new[] { "Raise" }),
        // Only the "Dance Partner" that the partner carries (the "+" means every status with that name). The Dancer's own Closed Position is not
        // here: the Dancer already knows that they have it, and the Closed Position tracker warns when it is missing.
        new(DancePartnerId, "Dance Partner", new[] { "+Dance Partner" }),
        new(MovementId, "Movement", new[] { "Sprint", "Peloton", "Jog" }),
        // ONLY the damage over time that a job has to keep on the enemy all the time (100% uptime, renewed over and over, the ones the
        // trackers paint red when they are missing). A damage over time that is applied by pressing its cooldown (Sonic Break, Bow Shock)
        // does not belong here. The "+" is every status with that name; the old names are for the low levels.
        new(RotationId, "Rotation upkeep", new[]
        {
            "+Dia", "+Aero II", "+Aero",                                     // White Mage
            "+Biolysis", "+Bio II", "+Bio",                                  // Scholar
            "+Combust III", "+Combust II", "+Combust",                       // Astrologian
            "+Eukrasian Dosis III", "+Eukrasian Dosis II", "+Eukrasian Dosis", // Sage
            "+Chaotic Spring", "+Chaos Thrust",                              // Dragoon
            "+Higanbana",                                                    // Samurai
            "+Death's Design",                                               // Reaper
            "+Stormbite", "+Windbite", "+Caustic Bite", "+Venomous Bite",    // Bard
            "+High Thunder", "+High Thunder II", "+Thunder III", "+Thunder IV", "+Thunder II", "+Thunder", // Black Mage (only one Thunder can be on an enemy: they replace each other)
            "+Demolish"                                                      // Monk
        })
    };

    // The order of the filters on the party list: a dead player with a Raise on first, movement last.
    private static readonly string[] RowOrder = { RaiseId, InvulnerabilitiesId, MitigationId, ShieldsId, HealingId, DancePartnerId, MovementId };

    /// <summary>The names the last build did not find (shown on the Filters page).</summary>
    public static IReadOnlyList<string> LastMissing { get; private set; } = Array.Empty<string>();

    /// <summary>Creates the starting filters once, and puts them on the party list.</summary>
    public static void EnsureCreated(Configuration configuration)
    {
        var filters = configuration.Filters;
        if (filters.DefensivesCreated)
            return;

        filters.DefensivesCreated = true;

        var ids = BuildIds();
        var missing = new List<string>();
        foreach (var definition in All)
        {
            if (filters.Find(definition.Id) is not null)
                continue;

            var filter = new StatusFilter { Id = definition.Id, Name = definition.Name };
            filters.Filters.Add(filter);
            Fill(filter, definition, ids, missing);
        }

        // The partner carries "Dance Partner".
        var dancePartner = filters.Find(DancePartnerId);
        if (dancePartner is not null)
        {
            foreach (var id in IdsNamed("Dance Partner"))
            {
                if (!dancePartner.StatusIds.Contains(id))
                    dancePartner.StatusIds.Add(id);
            }
        }

        LastMissing = missing;

        var party = configuration.HudBars.Party;
        var enhancements = party.Enhancements;

        // The enhancements row shows only these filters, in this order; the enfeeblements row shows all of them with a border on the
        // ones a cleanse can remove.
        enhancements.Filter = NahjaUI.Modules.PartyListBar.StatusRowFilter.OnlyListed;
        enhancements.StatusIds.Clear();
        enhancements.OnlyMine = false;
        enhancements.MaxIcons = 6;
        enhancements.PriorityByFilter = true;
        enhancements.FilterIds = new List<string>(RowOrder);
        enhancements.OnlyMineFilterIds = new List<string> { HealingId, DancePartnerId };

        var enfeeblements = party.Enfeeblements;
        enfeeblements.Filter = NahjaUI.Modules.PartyListBar.StatusRowFilter.All;
        enfeeblements.OnlyMine = false;
    }

    /// <summary>
    /// Once, for the configurations saved before the Thunders were all in the filter: adds every Thunder of the Black Mage (Thunder, II, III,
    /// IV, High Thunder and High Thunder II) to the saved "Rotation upkeep" filter. Only those are added: whatever else the user took out of
    /// the filter stays out. If the user deleted the filter, it is not created again.
    /// </summary>
    public static bool AddMissingThunders(FiltersSettings filters)
    {
        if (filters.RotationThundersAdded)
            return false;

        filters.RotationThundersAdded = true;

        var filter = filters.Find(RotationId);
        if (filter is null)
            return true;

        foreach (var name in new[] { "High Thunder", "High Thunder II", "Thunder III", "Thunder IV", "Thunder II", "Thunder" })
        {
            foreach (var id in IdsNamed(name))
            {
                if (!filter.StatusIds.Contains(id))
                    filter.StatusIds.Add(id);
            }
        }

        return true;
    }

    /// <summary>
    /// Once, for the configurations saved before Medica III was in the filter: adds its HoT (id 3880) to the saved "HoTs" filter. Only that one is added:
    /// whatever else the user took out of the filter stays out. If the user deleted the filter, it is not created again.
    /// </summary>
    public static bool AddMedicaIiiToHealing(FiltersSettings filters)
    {
        if (filters.HealingMedicaIiiAdded)
            return false;

        filters.HealingMedicaIiiAdded = true;

        var filter = filters.Find(HealingId);
        if (filter is not null && !filter.StatusIds.Contains(MedicaIiiHotId))
            filter.StatusIds.Add(MedicaIiiHotId);

        return true;
    }

    /// <summary>
    /// Once, for the configurations saved when the "Dance Partner" filter also had the Dancer's own Closed Position: takes the Closed Position
    /// out of that filter, so only the partner's "Dance Partner" shows. If the user puts it back by hand later, it is not taken out again.
    /// </summary>
    public static bool RemoveClosedPositionFromDancePartner(FiltersSettings filters)
    {
        if (filters.DancePartnerClosedRemoved)
            return false;

        filters.DancePartnerClosedRemoved = true;

        var filter = filters.Find(DancePartnerId);
        if (filter is null)
            return true;

        foreach (var id in IdsNamed("Closed Position"))
            filter.StatusIds.Remove(id);

        return true;
    }

    /// <summary>The statuses of crowd control besides the stun: Sleep (3), Bind (13) and Heavy (14), the ones the actions of the game use. Each one is only used when its name in the game's table is the expected one.</summary>
    public static List<uint> CrowdControlExtraIds()
    {
        var result = new List<uint>();
        foreach (var (id, name) in new[] { (3u, "Sleep"), (13u, "Bind"), (14u, "Heavy") })
        {
            if (Game.GameNames.StatusName(id) == name)
                result.Add(id);
        }

        return result;
    }

    /// <summary>
    /// Once, for the configurations saved with the statuses that share the name of Sleep, Bind and Heavy: takes those other ones out of the saved "Crowd control" filter and
    /// leaves Sleep (3), Bind (13) and Heavy (14). Whatever else is in the filter stays. If the user deleted the filter, it is not created again.
    /// </summary>
    public static bool TrimCrowdControl(FiltersSettings filters)
    {
        if (filters.CrowdControlTrimmed)
            return false;

        filters.CrowdControlTrimmed = true;
        filters.CrowdControlExtrasAdded = true;

        var filter = filters.Find(FiltersSettings.CrowdControlId);
        if (filter is null)
            return true;

        var keep = CrowdControlExtraIds();
        foreach (var row in Plugin.DataManager.GetExcelSheet<Status>(Dalamud.Game.ClientLanguage.English))
        {
            var name = row.Name.ToString();
            if (name is "Sleep" or "Bind" or "Heavy" && !keep.Contains(row.RowId))
                filter.StatusIds.Remove(row.RowId);
        }

        foreach (var id in keep)
        {
            if (!filter.StatusIds.Contains(id))
                filter.StatusIds.Add(id);
        }

        return true;
    }

    public const string PvpCrowdControlId = "pvp-crowd-control";

    /// <summary>
    /// Once: the "PvP crowd control" filter, with what the game's PvP actions Purify and Guard name as crowd control: Stun, Heavy, Bind, Silence, Half-asleep, Sleep, Deep Freeze and
    /// Miracle of Nature. The statuses are not written by hand: the game's table keeps the PvP crowd control in its exclusion groups (the column Lumina calls Unknown0) 90 (stun), 91 (heavy), 92 (bind), 94 (silence) and
    /// 95 (sleep, half-asleep) as detrimental statuses, and those are the ones taken; Deep Freeze and Miracle of Nature are taken by name. The "Resistance" statuses (benefits) and Slow
    /// (not in the lists of Purify or Guard) are left out. If the user deleted the filter, it is not created again.
    /// </summary>
    public static bool EnsurePvpCrowdControl(FiltersSettings filters)
    {
        if (filters.PvpCrowdControlCreated)
            return false;

        filters.PvpCrowdControlCreated = true;

        var filter = new StatusFilter { Id = PvpCrowdControlId, Name = "PvP crowd control" };
        foreach (var row in Plugin.DataManager.GetExcelSheet<Status>(Dalamud.Game.ClientLanguage.English))
        {
            if (row.StatusCategory != 2)
                continue;

            var name = row.Name.ToString();
            var inCrowdControlGroup = row.Unknown0 is 90 or 91 or 92 or 94 or 95 && name is "Stun" or "Heavy" or "Bind" or "Silence" or "Sleep" or "Half-asleep";
            if (inCrowdControlGroup || name is "Deep Freeze" or "Miracle of Nature")
                filter.StatusIds.Add(row.RowId);
        }

        filters.Filters.Add(filter);
        return true;
    }

    /// <summary>Recreates the default filters that are missing (same ids, so what uses them finds them again). The ones that exist are not touched.</summary>
    public static int RestoreMissing(FiltersSettings filters)
    {
        var restored = 0;

        if (filters.Find(FiltersSettings.CrowdControlId) is null)
        {
            var crowdControl = new StatusFilter { Id = FiltersSettings.CrowdControlId, Name = "Crowd control" };
            if (Game.GameNames.StatusName(2) == "Stun")
                crowdControl.StatusIds.Add(2);

            crowdControl.StatusIds.AddRange(CrowdControlExtraIds());

            filters.Filters.Add(crowdControl);
            restored++;
        }

        var ids = BuildIds();
        var missing = new List<string>();
        foreach (var definition in All)
        {
            if (filters.Find(definition.Id) is not null)
                continue;

            var filter = new StatusFilter { Id = definition.Id, Name = definition.Name };
            filters.Filters.Add(filter);
            Fill(filter, definition, ids, missing);
            restored++;
        }

        LastMissing = missing;
        return restored;
    }

    /// <summary>Fills a filter again with its default statuses (the other statuses the user added are kept).</summary>
    public static void Restore(FiltersSettings filters, string filterId)
    {
        var definition = Array.Find(All, d => d.Id == filterId);
        var filter = filters.Find(filterId);
        if (definition is null || filter is null)
            return;

        var missing = new List<string>();
        Fill(filter, definition, BuildIds(), missing);
        LastMissing = missing;
    }

    private static void Fill(StatusFilter filter, Definition definition, Dictionary<string, uint> ids, List<string> missing)
    {
        foreach (var name in definition.Statuses)
        {
            // "#3904" is the id of a status, for the ones that the name does not give (or that share it with an old one).
            if (name.StartsWith('#') && uint.TryParse(name.AsSpan(1), out var fixedId))
            {
                if (!filter.StatusIds.Contains(fixedId))
                    filter.StatusIds.Add(fixedId);

                continue;
            }

            if (name.StartsWith('+'))
            {
                var every = IdsNamed(name.Substring(1));
                if (every.Count == 0)
                    missing.Add($"{definition.Name}: {name.Substring(1)}");

                foreach (var one in every)
                {
                    if (!filter.StatusIds.Contains(one))
                        filter.StatusIds.Add(one);
                }

                continue;
            }

            if (ids.TryGetValue(name, out var id))
            {
                if (!filter.StatusIds.Contains(id))
                    filter.StatusIds.Add(id);
            }
            else
            {
                missing.Add($"{definition.Name}: {name}");
            }
        }

        // The HoT of Medica III goes in by id (the healing filter).
        if (definition.Id == HealingId && !filter.StatusIds.Contains(MedicaIiiHotId))
            filter.StatusIds.Add(MedicaIiiHotId);
    }

    // Every status with this exact name (PvP versions included: they are harmless in a filter).
    private static List<uint> IdsNamed(string name)
    {
        var result = new List<uint>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<Status>(Dalamud.Game.ClientLanguage.English))
        {
            if (string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                result.Add(row.RowId);
        }

        return result;
    }

    // Every status name of the English table with its lowest id (the PvE one: PvP statuses are made later).
    private static Dictionary<string, uint> BuildIds()
    {
        var ids = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Plugin.DataManager.GetExcelSheet<Status>(Dalamud.Game.ClientLanguage.English))
        {
            var name = row.Name.ToString();
            if (name.Length > 0 && !ids.ContainsKey(name))
                ids[name] = row.RowId;
        }

        // The ids checked in the game win over the lowest one of the name (an old status can share the name).
        foreach (var pair in NahjaUI.Modules.Trackers.TrackerPresets.ConfirmedStatusIds)
            ids[pair.Key] = pair.Value;

        return ids;
    }
}
