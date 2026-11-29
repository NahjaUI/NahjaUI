using System;
using System.Collections.Generic;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The data of Resonant Arrow Ready of the Bard (Barrage grants it: Resonant Arrow becomes usable for 30 seconds). It has no box of its own: its arch of green
/// wind and arrows is drawn in the box of Hawk's Eye (see JobGaugeModule.HawksEye.cs), after Barrage and before Hawk's Eye.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The duration of the status (the time left over this is the part in color).
    private const float ResonantArrowSeconds = 30f;

    private long resonantArrowFirstSeen;
    private bool resonantArrowTimeKnown;
    private float resonantArrowLastRemaining;

    private static HashSet<uint>? resonantArrowIds;

    // The ids of every status with this English name (the table can have an old one with the same name: whichever is on the player counts).
    private static HashSet<uint> StatusIdsNamed(string name)
    {
        var ids = new HashSet<uint>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English))
        {
            if (string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                ids.Add(row.RowId);
        }

        return ids;
    }
}
