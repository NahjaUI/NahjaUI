using System;
using System.Numerics;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;
using NahjaUI.Modules.PartyListBar;

namespace NahjaUI.Modules.DamageMeter;

/// <summary>Where a text goes in relation to the text it belongs with: before it, after it (one block with it), or free (its own anchor and offsets).</summary>
public enum AttachedPlacement
{
    Free,
    Before,
    After
}

/// <summary>How a number of the meter is written: in full (32,549) or abbreviated (32.5K, 1.36M), and with how many decimals.</summary>
[Serializable]
public class MeterNumberFormat
{
    public bool Abbreviate { get; set; }

    /// <summary>0 to 2.</summary>
    public int Decimals { get; set; }

    internal string Write(double value)
    {
        var decimals = Math.Clamp(Decimals, 0, 2);
        var inv = System.Globalization.CultureInfo.InvariantCulture;

        if (!Abbreviate)
            return value.ToString("N" + decimals, inv);

        // Millions always keep a decimal, or 1.9M would read as 2M.
        if (value >= 1_000_000)
            return (value / 1_000_000.0).ToString("F" + Math.Max(decimals, 1), inv) + "M";

        if (value >= 1_000)
        {
            var thousands = Math.Round(value / 1_000.0, decimals);

            // 999,999 rounds to 1000K: write it as millions instead.
            return thousands >= 1000.0
                ? (value / 1_000_000.0).ToString("F" + Math.Max(decimals, 1), inv) + "M"
                : thousands.ToString("F" + decimals, inv) + "K";
        }

        return value.ToString("0", inv);
    }
}

/// <summary>
/// Settings of the damage meter: an optional header (the fight, its time, the damage of the group) and one bar per player of the fight, as long as their
/// DPS compared with the best one, colored with the role colors of the frames. The numbers come from IINACT; nothing is calculated here.
/// </summary>
[Serializable]
public class DamageMeterSettings
{
    /// <summary>Off by default: it is a new element, and it needs IINACT.</summary>
    public bool Enabled { get; set; }

    // ------------------------------------------------------------ header

    /// <summary>A first bar over the players. Without it only the damage bars are drawn.</summary>
    public bool ShowHeader { get; set; }

    public int HeaderHeightPx { get; set; } = 18;

    /// <summary>The name of the fight (the boss).</summary>
    public FrameTextSettings HeaderBoss { get; set; } = new()
    {
        Anchor = AnchorPoint.Left,
        OffsetX = 6,
        OffsetY = 0,
        TextSize = 12
    };

    /// <summary>How the DPS and the damage of the group are written in the header.</summary>
    public MeterNumberFormat HeaderDpsFormat { get; set; } = new() { Abbreviate = true };

    public MeterNumberFormat HeaderDamageFormat { get; set; } = new() { Abbreviate = true, Decimals = 1 };

    /// <summary>Where the duration goes: after or before the fight name (one block with it) or free.</summary>
    public AttachedPlacement HeaderTimePlacement { get; set; } = AttachedPlacement.After;

    /// <summary>How long the fight lasts. Its anchor and offsets only count when it is free.</summary>
    public FrameTextSettings HeaderTime { get; set; } = new()
    {
        Anchor = AnchorPoint.Center,
        OffsetX = 0,
        OffsetY = 0,
        TextSize = 12
    };

    /// <summary>The DPS of the whole group. The damage of the group hangs from it (one block): its anchor and offsets move both.</summary>
    public FrameTextSettings HeaderDps { get; set; } = new()
    {
        Anchor = AnchorPoint.Right,
        OffsetX = -6,
        OffsetY = 0,
        TextSize = 12
    };

    /// <summary>Where the damage of the group goes: before or after the DPS of the group (one block with it).</summary>
    public AttachedPlacement HeaderDamagePlacement { get; set; } = AttachedPlacement.Before;

    /// <summary>The damage of the whole group (off until switched on). Its anchor and offsets do not count: it hangs from the DPS of the group.</summary>
    public FrameTextSettings HeaderDamage { get; set; } = new()
    {
        Enabled = false,
        Anchor = AnchorPoint.Right,
        OffsetX = -6,
        OffsetY = 0,
        TextSize = 12
    };

    // ------------------------------------------------------------ bars

    /// <summary>Height of each bar in logical pixels.</summary>
    public int HeightPx { get; set; } = 18;

    public int SpacingPx { get; set; } = 3;

    /// <summary>The most players the meter shows (the best ones).</summary>
    public int MaxRows { get; set; } = 8;

    /// <summary>
    /// The box of the meter is always as tall as the most players it can show. With this on the bars sit at the bottom of it (the empty places are on top), so with
    /// 4 players the bottom bar stays where it is with 8. Off: they start at the top. Meant for the default place, at the bottom right of the screen.
    /// </summary>
    public bool StartFromBottom { get; set; } = true;

    /// <summary>
    /// Your own bar is always on the meter: when you are not among the bars that are shown (you did little damage, or you scrolled away), it is pinned on top (you rank above the shown ones) or on the last place (below them).
    /// </summary>
    public bool ShowMeAlways { get; set; }

    /// <summary>The place of each player in the damage (1, 2, 3...) before the name. The bar that "Always show me" pins keeps its real place.</summary>
    public bool ShowRank { get; set; }

    /// <summary>Your own bar has the border of the target ring.</summary>
    public bool HighlightYourself { get; set; } = true;

    private Vector4 backgroundColorValue = Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : GlobalColors.Current.Border;
        set => borderColorValue = value;
    }

    /// <summary>The job icon of each player (the game's own icons): next to the name or free over the bar, like in the frames.</summary>
    public FrameJobIconSettings JobIcon { get; set; } = new()
    {
        Enabled = true,
        SizePx = 18
    };

    // The name and the job icon (before or after it) are one block: the anchor and the offsets of the name move both.
    public FrameTextSettings Name { get; set; } = new()
    {
        Anchor = AnchorPoint.Left,
        OffsetX = 6,
        OffsetY = 0,
        TextSize = 12
    };

    /// <summary>How the DPS of a player is written.</summary>
    public MeterNumberFormat DpsFormat { get; set; } = new() { Abbreviate = true };

    /// <summary>Decimals of the share of the damage (0 to 2).</summary>
    public int ShareDecimals { get; set; }

    /// <summary>Old setting (before the share hung from the DPS): where the DPS went in relation to the share. Only read once to move to the new one; null afterwards.</summary>
    public AttachedPlacement? DpsPlacement { get; set; }

    /// <summary>Where the share of the damage goes: before or after the DPS (one block with it).</summary>
    public AttachedPlacement SharePlacement { get; set; } = AttachedPlacement.After;

    /// <summary>The damage per second of the player. The share of the damage hangs from it (one block): its anchor and offsets move both.</summary>
    public FrameTextSettings Dps { get; set; } = new()
    {
        Anchor = AnchorPoint.Right,
        OffsetX = -6,
        OffsetY = 0,
        TextSize = 12
    };

    /// <summary>The share of the damage of the group that the player did. Its anchor and offsets do not count: it hangs from the DPS.</summary>
    public FrameTextSettings Share { get; set; } = new()
    {
        Enabled = false,
        Anchor = AnchorPoint.Right,
        OffsetX = -6,
        OffsetY = 0,
        TextSize = 12
    };

    /// <summary>
    /// Settings saved when the DPS hung from the share: the share was the one with the position, so the DPS takes it and the old "before / after the share" becomes
    /// the share going after / before the DPS. A DPS that was free keeps its own position. Runs once (it clears the old setting).
    /// </summary>
    internal void MigrateLegacy()
    {
        if (DpsPlacement is not { } legacy)
            return;

        DpsPlacement = null;
        if (legacy != AttachedPlacement.Free)
        {
            Dps.Anchor = Share.Anchor;
            Dps.OffsetX = Share.OffsetX;
            Dps.OffsetY = Share.OffsetY;
        }

        SharePlacement = legacy == AttachedPlacement.After ? AttachedPlacement.Before : AttachedPlacement.After;
    }

    // ------------------------------------------------------------ fights

    /// <summary>How many finished fights are kept (the current one is not counted). They are kept while the game runs, never saved.</summary>
    public int SavedFights { get; set; } = 10;

    /// <summary>Seconds after the end of a fight when the meter hides itself. 0 keeps the result on the screen until the next fight.</summary>
    public int HideAfterSeconds { get; set; }
}
