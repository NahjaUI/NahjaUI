using System;
using System.Collections.Generic;

namespace NahjaUI.Modules.JobGauges;

internal sealed partial class JobGaugeModule
{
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
