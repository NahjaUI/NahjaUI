using Dalamud.Bindings.ImGui;
using NahjaUI.Game;

namespace NahjaUI.Core.Layout;

/// <summary>The "Use a different position for this job" choice of an element. One place draws it for the Layout page and for unlock mode.</summary>
internal static class JobPositionControl
{
    /// <summary>Draws the checkbox and, when other jobs have a position of their own, the list to copy one. Returns true when the choice changed (the caller saves the configuration).</summary>
    public static bool Draw(LayoutManager layout, LayoutElement element)
    {
        if (layout.CurrentJob == 0)
            return false;

        var own = layout.HasOwnPosition(element);
        var changed = false;

        if (ImGui.Checkbox($"Use a different position for this job##own_{element.Id}", ref own))
        {
            layout.SetOwnPosition(element, own);
            changed = true;
        }

        // Copy the position another job has for this element. Only jobs with a position of their own are offered: the others use the common one.
        var others = layout.OtherJobsWithOwnPosition(element);
        if (others.Count == 0)
            return changed;

        if (ImGui.BeginCombo($"Copy from another job##copy_{element.Id}", "Choose a job"))
        {
            foreach (var job in others)
            {
                if (ImGui.Selectable($"{GameNames.JobAbbreviation(job)}##copyjob_{element.Id}_{job}"))
                {
                    layout.CopyPositionFromJob(element, job);
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }
}
