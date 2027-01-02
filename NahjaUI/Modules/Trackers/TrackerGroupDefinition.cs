using System;

namespace NahjaUI.Modules.Trackers;

/// <summary>How the icons of a group line up, starting from the group's box.</summary>
public enum GroupGrowth
{
    /// <summary>The first icon is at the left of the box, the rest follow to the right.</summary>
    ToRight,

    /// <summary>The first icon is at the right of the box, the rest follow to the left.</summary>
    ToLeft,

    /// <summary>The row is always centred on the box, whatever the number of icons.</summary>
    FromCenterHorizontal,

    /// <summary>The first icon is at the top of the box, the rest follow downwards.</summary>
    Down,

    /// <summary>The first icon is at the bottom of the box, the rest follow upwards.</summary>
    Up,

    /// <summary>The column is always centred on the box, whatever the number of icons.</summary>
    FromCenterVertical
}

/// <summary>How the trackers of a group are drawn: each one as an icon (the default) or as a bar.</summary>
public enum GroupDisplay
{
    /// <summary>A row of icons that grows from the box of the group.</summary>
    Icons,

    /// <summary>The trackers stacked as bars, one under the other, all with the same width and height.</summary>
    Bars
}

/// <summary>
/// A group of trackers that are lined up automatically (rotation, defensives, miscellaneous...).
/// Only the group has a position (its box in unlock mode); the icons inside it are placed by the group.
/// </summary>
[Serializable]
public class TrackerGroupDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New group";

    public GroupGrowth Growth { get; set; } = GroupGrowth.FromCenterHorizontal;

    /// <summary>
    /// The groups with the same name here share one position between jobs ("Rotation": the Rotation row of every job). Empty = the group has its own.
    /// A job can still have a position of its own for the group (Layout page, "Use a different position for this job").
    /// </summary>
    public string? PositionGroup { get; set; }

    /// <summary>
    /// True for the groups that every job shares (Rotation, CDs, Defensive CDs, Role Actions). Their trackers keep their own job filter and
    /// their own PvE/PvP setting: the group only gives them where and how they are lined up.
    /// </summary>
    public bool SharedByJobs { get; set; }

    /// <summary>Space between two icons (or two bars), in pixels.</summary>
    public int Spacing { get; set; } = 3;

    /// <summary>Icons (the default) or Bars. In Bars the trackers are stacked as bars and the icon size of the group is not used.</summary>
    public GroupDisplay Display { get; set; } = GroupDisplay.Icons;

    /// <summary>Bars only: the size of every bar of the group, in pixels. The defaults of a group of bars (180 x 15, no icon, growing up) are the ones Sandro chose on 2026-12-22.</summary>
    public int BarWidth { get; set; } = 180;

    public int BarHeight { get; set; } = 15;

    /// <summary>Bars only: the icon of the tracker at the left of the bar (a square of the height of the bar).</summary>
    public bool BarShowIcon { get; set; }

    /// <summary>Bars only: where the stack of bars grows (always vertical: one bar under the other). It is apart from Growth so that going back to Icons loses nothing.</summary>
    public GroupGrowth BarGrowth { get; set; } = GroupGrowth.Up;

    /// <summary>Off: none of the trackers of the group is shown or watched (they keep their own settings).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Filters (Filters page) whose statuses, when the player has them, are added to the group as one more icon each (or bar), after its trackers.
    /// They are drawn with the size of the group and the standard texts (the time and the stacks); nobody has to make a tracker for each status.
    /// </summary>
    /// <summary>
    /// The same settings as the rows of statuses of the frames (the filters ticked, their order, "only mine" per filter, "the first filter goes first" and the order
    /// of the time). Only these four parts are used; the rest of the row settings (position, size...) are not. The jobs it shows on are the ones of the group's load conditions.
    /// </summary>
    public NahjaUI.Modules.PartyListBar.StatusRowSettings StatusFilters { get; set; } = new();

    /// <summary>The first version of the filters of a group (a plain list of ids); read once and moved to <see cref="StatusFilters"/>.</summary>
    public System.Collections.Generic.List<string> StatusFilterIds { get; set; } = new();

    /// <summary>Whether the group is open in the explorer list of the Trackers page.</summary>
    public bool Expanded { get; set; } = true;

    /// <summary>
    /// The icon size chosen for the whole group, in pixels. It is applied to every tracker of the group at once,
    /// and to trackers that join the group later. 0 means "not chosen yet" (an older group): the size of its first tracker is used.
    /// </summary>
    public int IconWidth { get; set; }

    public int IconHeight { get; set; }

    /// <summary>
    /// The display settings and load conditions of the whole group. Only those settings of this tracker are used
    /// (not its name, trigger or status). Changing them rewrites the same settings in every tracker of the group,
    /// and trackers that join the group take them. Null in groups made before this existed.
    /// </summary>
    public TrackerDefinition? Template { get; set; }
}
