using System;
using NahjaUI.Core.Layout;
using NahjaUI.Modules.HudBars;
using NahjaUI.Modules.PartyListBar;

namespace NahjaUI.Modules.AllianceList;

/// <summary>
/// The alliance list: one grid with the members of the other parties of the alliance, side by side. The size of one cell and the
/// position of the grid belong to the layout element. The colors (role colors, background, border) come from the shared settings.
/// </summary>
[Serializable]
public class AllianceListSettings
{
    /// <summary>Draws NahjaUI's grid and hides the game's alliance lists.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Columns of the grid. The rows follow from it (and the other way round in the settings page).</summary>
    public int Columns { get; set; } = 4;

    /// <summary>Space between two cells, in pixels.</summary>
    public int SpacingPx { get; set; } = 4;

    /// <summary>The job icon of each member, inside the cell at its left.</summary>
    public bool ShowJobIcon { get; set; } = true;

    public PartyJobIconStyle JobIconStyle { get; set; } = PartyJobIconStyle.Plain;

    /// <summary>Size of the icon in pixels.</summary>
    public int JobIconSizePx { get; set; } = 18;

    // Where the icon goes, like the free icons of the other frames: one position, the same point of the cell and of the icon (JobIconBarAnchor),
    // then the offsets move it (the saved Y counts downwards).
    public AnchorPoint JobIconBarAnchor { get; set; } = AnchorPoint.Left;

    public int JobIconOffsetX { get; set; } = 3;

    public int JobIconOffsetY { get; set; }

    /// <summary>The letter of each party of the alliance (A, B, C), written over the first cell of its block.</summary>
    public bool ShowLetters { get; set; }

    public FrameTextSettings Letter { get; set; } = new() { Anchor = AnchorPoint.TopLeft, OffsetX = 3, OffsetY = 1, TextSize = 14 };

    /// <summary>Old place of the letter of your own party: it now lives in the Party List settings. Only read once, to move what was saved.</summary>
    public bool ShowOwnLetter { get; set; }

    public FrameTextSettings OwnLetter { get; set; } = new() { Anchor = AnchorPoint.TopLeft, OffsetX = -16, OffsetY = 0, TextSize = 14 };

    /// <summary>"Dead" over the cell of a dead member (place, size, color). Members who are only away get no text. It ends in "..." if the cell is too narrow.</summary>
    public FrameTextSettings DeadText { get; set; } = new() { Anchor = AnchorPoint.Center, OffsetX = 0, OffsetY = 0, TextSize = 11 };

    /// <summary>Size of the Raise icon in pixels (the game's own icon, on a dead member who already has a Raise waiting for him), a square like in the party list.</summary>
    public int RaiseIconSizePx { get; set; } = 18;

    // Where it goes: one position, the same point of the cell and of the icon (RaiseIconBarAnchor), then the offsets (the saved Y counts downwards).
    public AnchorPoint RaiseIconBarAnchor { get; set; } = AnchorPoint.TopRight;

    public int RaiseIconOffsetX { get; set; } = -2;

    public int RaiseIconOffsetY { get; set; } = 2;
}
