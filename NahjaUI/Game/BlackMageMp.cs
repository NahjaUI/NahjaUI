using System;
using Dalamud.Game.ClientState.JobGauge.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Game;

/// <summary>What the MP bar of the Black Mage says while in Astral Fire.</summary>
internal enum BlackMageMpState
{
    /// <summary>The MP is enough for Fire (or there is no Astral Fire).</summary>
    Normal,

    /// <summary>Not enough for Fire any more, but enough for Flare: time for the finisher.</summary>
    Warning,

    /// <summary>Not enough even for Flare: time for ice.</summary>
    Empty,

    /// <summary>Not enough for Fire II (High Fire II) any more, but still enough for Fire: the area filler is over.</summary>
    AreaWarning
}

/// <summary>
/// The state of the MP of a Black Mage in Astral Fire, read from the game: the cost that the game itself gives for Fire (the filler) and Flare (the finisher)
/// right now, with Astral Fire and the Umbral Hearts already counted, against the MP of the player. It is not "can the action be used": that is false during
/// the recast of the global cooldown and the bar would flicker with every spell. The two reference actions are the same at every level
/// (Fire costs what Fire IV costs and Flare what Despair costs). Each color only exists once its action is learned (no red before Flare).
/// </summary>
internal static class BlackMageMp
{
    private const uint BlackMageId = 25;
    private const uint ThaumaturgeId = 7;

    private static uint fireId;
    private static uint flareId;
    private static uint fireIiId;
    private static uint highFireIiId;
    private static bool idsFound;

    private static long checkedAt;
    private static BlackMageMpState cached;

    /// <summary>The cost the game gave for Fire and Flare the last time (0 when it was not asked). Only for the line of the page.</summary>
    public static int LastFireCost { get; private set; }

    public static int LastFlareCost { get; private set; }

    /// <summary>The Black Mage page was drawn a moment ago: the MP bar shows the three states one after the other.</summary>
    public static long PreviewAt { get; set; }

    public static bool IsPreviewing => Environment.TickCount64 - PreviewAt < 400;

    /// <summary>The state shown by the preview of the page: normal, not enough for Fire II, not enough for Fire and empty, one after the other.</summary>
    public static BlackMageMpState PreviewState
        => new[] { BlackMageMpState.Normal, BlackMageMpState.AreaWarning, BlackMageMpState.Warning, BlackMageMpState.Empty }[Environment.TickCount64 / 1500 % 4];

    /// <summary>The preview also moves the fill of the bar, so each state is seen with a different amount of MP.</summary>
    public static float PreviewFraction => PreviewState switch
    {
        BlackMageMpState.Normal => 0.6f,
        BlackMageMpState.AreaWarning => 0.35f,
        BlackMageMpState.Warning => 0.18f,
        _ => 0.05f
    };

    public static BlackMageMpState Current(UnitSnapshot? player)
    {
        if (player is null || player.JobId is not (BlackMageId or ThaumaturgeId))
            return BlackMageMpState.Normal;

        var now = Environment.TickCount64;
        if (now - checkedAt < 100)
            return cached;

        checkedAt = now;
        cached = Compute(player);
        return cached;
    }

    private static BlackMageMpState Compute(UnitSnapshot player)
    {
        try
        {
            var gauge = Plugin.JobGauges.Get<BLMGauge>();
            if (!gauge.InAstralFire)
                return BlackMageMpState.Normal;

            if (!idsFound)
            {
                fireId = TrackerPresets.FindAction("Fire", BlackMageId);
                flareId = TrackerPresets.FindAction("Flare", BlackMageId);
                idsFound = true;
            }

            // A color only exists once its action is learned (with the sync, the level of the moment): Fire first.
            if (fireId == 0 || GameNames.ActionLevel(fireId) > player.Level || !GameNames.ActionUsableBy(player.JobId, fireId))
                return BlackMageMpState.Normal;

            var fireCost = Cost(fireId);
            LastFireCost = fireCost;

            // If the game gives nothing, the bar keeps its color.
            if (fireCost <= 0)
                return BlackMageMpState.Normal;

            if (player.Mp >= fireCost)
                return AreaWarning(player) ? BlackMageMpState.AreaWarning : BlackMageMpState.Normal;

            // The last state: the MP does not reach for Flare (Despair costs the same, so one is enough). Without Flare learned (before level 50, or the sync lowers
            // the level) there is no red: the bar stays in the Fire color.
            if (flareId == 0 || GameNames.ActionLevel(flareId) > player.Level || !GameNames.ActionUsableBy(player.JobId, flareId))
                return BlackMageMpState.Warning;

            var flareCost = Cost(flareId);
            LastFlareCost = flareCost;
            return flareCost <= 0 || player.Mp >= flareCost ? BlackMageMpState.Warning : BlackMageMpState.Empty;
        }
        catch
        {
            return BlackMageMpState.Normal;
        }
    }

    // The area filler: the MP still reaches for Fire but no longer for Fire II (High Fire II from level 82). Only the MP decides (the game's own cost, with Astral Fire and the
    // Umbral Hearts counted): the bar does not try to tell a single-target rotation from an area one. Not being in this state means Fire II can still be cast.
    private static bool AreaWarning(UnitSnapshot player)
    {
        if (fireIiId == 0)
        {
            fireIiId = TrackerPresets.FindAction("Fire II", BlackMageId);
            highFireIiId = TrackerPresets.FindAction("High Fire II", BlackMageId);
        }

        // The newest one the player has (High Fire II replaces Fire II).
        var area = highFireIiId != 0 && GameNames.ActionLevel(highFireIiId) <= player.Level ? highFireIiId : fireIiId;
        if (area == 0 || GameNames.ActionLevel(area) > player.Level || !GameNames.ActionUsableBy(player.JobId, area))
            return false;

        var cost = Cost(area);
        return cost > 0 && player.Mp < cost;
    }

    // The MP that the game asks for this action now.
    private static int Cost(uint actionId) => ActionManager.GetActionCost(ActionType.Action, actionId, 0, 0, 0, 0);
}
