using System;
using System.Collections.Generic;
using System.Numerics;
using NahjaUI.Core.Layout;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Dragoon. Each one is drawn from the ABILITY that the status lets you press (each status opens a single ability):
/// - Nastrond (Lv. 70): Nastrond Ready (30 seconds after Geirskogul, one use). Two arcs at the sides of the character (the right one is the mirror of the left one); the first lateral.
/// - Stardiver (Lv. 80): it has no status: it can be used while Life of the Dragon is on and its cooldown is ready (once for each Life of the Dragon). Timer: Life of the Dragon (20 seconds).
/// - Starcross (Lv. 100): Starcross Ready (20 seconds after Stardiver). It never coincides with Stardiver: both use the same arcs, hung from the ones of Nastrond (if the Nastrond aura is off or
///   not up, they take its place).
/// - Rise of the Dragon (Lv. 92): Dragon's Flight (30 seconds after Dragonfire Dive, one use). An arch above the character.
/// - Mirage Dive (Lv. 68): Dive Ready (15 seconds after Jump or High Jump, one use). An arch hung above the one of Rise of the Dragon.
/// The desaturated drawing is always there and the part in color is cut as the time runs out (the arcs from the top down, the arches from the right toward the left).
/// The drawing helpers are the ones of the Dark Knight auras.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 720).
    private const float DragoonLateralAspect = 360f / 720f;

    // Duration of each status (the time left over this is the part in color).
    private const float NastrondReadySeconds = 30f;
    private const float StarcrossReadySeconds = 20f;
    private const float LifeOfTheDragonSeconds = 20f;
    private const float DragonsFlightSeconds = 30f;
    private const float DiveReadySeconds = 15f;

    // Stardiver is learned at level 80: before that the Life of the Dragon is on, but there is nothing to press.
    private const int StardiverLevel = 80;

    private sealed class AuraTimer
    {
        public long FirstSeen;
        public bool Known;
        public float Last;

        public float Fraction(float remaining, float total)
            => TimedFraction(remaining, total, ref FirstSeen, ref Known, ref Last);

        public void Reset()
        {
            FirstSeen = 0;
            Known = false;
            Last = 0f;
        }
    }

    private static HashSet<uint>? nastrondReadyIds;
    private static HashSet<uint>? starcrossReadyIds;
    private static HashSet<uint>? dragonsFlightIds;
    private static HashSet<uint>? diveReadyIds;
    private static HashSet<uint>? lifeOfTheDragonIds;
    private static uint stardiverActionId;

    private readonly AuraTimer nastrondTimer = new();
    private readonly AuraTimer starcrossTimer = new();
    private readonly AuraTimer lifeTimer = new();
    private readonly AuraTimer riseTimer = new();
    private readonly AuraTimer diveTimer = new();

    public LayoutElement NastrondElement { get; private set; } = null!;

    public LayoutElement StardiverElement { get; private set; } = null!;

    public LayoutElement RiseOfTheDragonElement { get; private set; } = null!;

    public LayoutElement MirageDiveElement { get; private set; } = null!;

    private void RegisterDragoonAuraElements()
    {
        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image); the arc of the right side is its mirror about the
        // middle of the screen. The first lateral of the job is 195 px from the middle, 180 px high.
        NastrondElement = plugin.Layout.Register("gauge.drg.nastrond.left", "Dragoon Nastrond aura (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        // Hung from the one of Nastrond, 30 px further out (the two can be on together); if Nastrond is not up, it takes its place. Stardiver and Starcross never coincide: same place.
        StardiverElement = plugin.Layout.Register("gauge.drg.stardiver.left", "Dragoon Stardiver / Starcross aura (left arc; the right one is its mirror)", new ElementLayout
        {
            AttachTo = "gauge.drg.nastrond.left",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -30,
            OffsetY = 0,
            Width = 90,
            Height = 180
        });

        // Above the character.
        RiseOfTheDragonElement = plugin.Layout.Register("gauge.drg.rise", "Dragoon Rise of the Dragon aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // Hung from the one of Rise of the Dragon, above it (the two can be on together); if Rise of the Dragon is not up, it takes its place.
        MirageDiveElement = plugin.Layout.Register("gauge.drg.miragedive", "Dragoon Mirage Dive aura", new ElementLayout
        {
            AttachTo = "gauge.drg.rise",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -30,
            Width = 150,
            Height = 90
        });
    }

    // The real statuses while playing; a sample while the page is open or the elements are unlocked, so they can be placed.
    private void DrawDragoonAuras(DragoonGaugeSettings settings, GameSnapshot snapshot, UnitSnapshot? player, uint previewJob, bool unlock, bool isDragoon)
    {
        var shown = previewJob == DragoonJobId || (isDragoon && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == DragoonJobId || unlock || player is null;

        if (settings.ShowNastrondAura)
            DrawDragoonStatusSide(sample, player, NastrondElement, "nastrond", settings.NastrondAuraOpacity, nastrondTimer, NastrondReadySeconds, ref nastrondReadyIds, "Nastrond Ready");

        DrawStardiverSlotAura(settings, snapshot, player, sample);

        if (settings.ShowRiseOfTheDragonAura)
            DrawDragoonStatusArch(sample, player, RiseOfTheDragonElement, "rise_of_the_dragon", settings.RiseOfTheDragonAuraOpacity, riseTimer, DragonsFlightSeconds, ref dragonsFlightIds, "Dragon's Flight");

        if (settings.ShowMirageDiveAura)
            DrawDragoonStatusArch(sample, player, MirageDiveElement, "mirage_dive", settings.MirageDiveAuraOpacity, diveTimer, DiveReadySeconds, ref diveReadyIds, "Dive Ready");
    }

    // The first status of the player that has one of the ids: its time left (0 when the game does not report one); false if there is none.
    private static bool FindStatus(UnitSnapshot player, HashSet<uint> ids, out float remaining)
    {
        foreach (var status in player.Statuses)
        {
            if (ids.Contains(status.Id))
            {
                remaining = status.RemainingTime;
                return true;
            }
        }

        remaining = 0f;
        return false;
    }

    private void DrawDragoonStatusSide(bool sample, UnitSnapshot? player, LayoutElement element, string name, float opacity, AuraTimer timer, float seconds, ref HashSet<uint>? ids, string statusName)
    {
        var on = sample;
        var fraction = 1f;
        if (!sample)
        {
            ids ??= StatusIdsNamed(statusName);
            on = FindStatus(player!, ids, out var remaining);
            if (on)
                fraction = timer.Fraction(remaining, seconds);
            else
                timer.Reset();
        }

        if (on)
            DrawDarkKnightSideAura(sample, element, name, opacity, fraction);
    }

    private void DrawDragoonStatusArch(bool sample, UnitSnapshot? player, LayoutElement element, string name, float opacity, AuraTimer timer, float seconds, ref HashSet<uint>? ids, string statusName)
    {
        var on = sample;
        var fraction = 1f;
        if (!sample)
        {
            ids ??= StatusIdsNamed(statusName);
            on = FindStatus(player!, ids, out var remaining);
            if (on)
                fraction = timer.Fraction(remaining, seconds);
            else
                timer.Reset();
        }

        if (on)
            Cover(sample, () => DrawDarkKnightArch(element, name, opacity, fraction), element);
    }

    // Stardiver and Starcross share the arcs: Starcross Ready is the status of Starcross; Stardiver can be used while Life of the Dragon is on and its cooldown is ready.
    private void DrawStardiverSlotAura(DragoonGaugeSettings settings, GameSnapshot snapshot, UnitSnapshot? player, bool sample)
    {
        string? name = null;
        var opacity = 1f;
        var fraction = 1f;

        if (sample)
        {
            // The preview shows each one for four seconds.
            var starcross = (int)(Environment.TickCount64 / 4000 % 2) == 1;
            if (starcross ? settings.ShowStarcrossAura : settings.ShowStardiverAura)
            {
                name = starcross ? "starcross" : "stardiver";
                opacity = starcross ? settings.StarcrossAuraOpacity : settings.StardiverAuraOpacity;
            }
        }
        else
        {
            starcrossReadyIds ??= StatusIdsNamed("Starcross Ready");

            if (FindStatus(player!, starcrossReadyIds, out var remaining))
            {
                if (settings.ShowStarcrossAura)
                {
                    name = "starcross";
                    opacity = settings.StarcrossAuraOpacity;
                    fraction = starcrossTimer.Fraction(remaining, StarcrossReadySeconds);
                }
            }
            else
            {
                starcrossTimer.Reset();

                if (settings.ShowStardiverAura && player!.Level >= StardiverLevel && StardiverReady(snapshot, player, out fraction))
                {
                    name = "stardiver";
                    opacity = settings.StardiverAuraOpacity;
                }
            }
        }

        if (name is not null)
            DrawDarkKnightSideAura(sample, StardiverElement, name, opacity, fraction);
    }

    // Life of the Dragon is on (the bar of the generic gauge, or its status) and Stardiver is off cooldown. The fraction is what is left of Life of the Dragon.
    private bool StardiverReady(GameSnapshot snapshot, UnitSnapshot player, out float fraction)
    {
        fraction = 1f;

        if (stardiverActionId == 0)
        {
            // The ability of the Dragoon (not every row with the same name: a copy that is never on cooldown would keep the aura on all the time).
            stardiverActionId = TrackerPresets.FindAction("Stardiver", DragoonJobId);

            // No tracker has to watch it: the aura reads its cooldown itself.
            if (stardiverActionId != 0)
                plugin.GameData.WatchAlways(new[] { stardiverActionId });
        }

        var lifeOn = false;
        if (snapshot.ExtraGauge is { } extra)
        {
            foreach (var part in extra.Parts)
            {
                if (part.Id == "lotd" && part.Value > 0f && part.Max > 0f)
                {
                    lifeOn = true;
                    fraction = Math.Clamp(part.Value / part.Max, 0f, 1f);
                    break;
                }
            }
        }

        // The gauge may be off (then the snapshot has no bar): the status of Life of the Dragon, if the game lists it, says the same.
        if (!lifeOn)
        {
            lifeOfTheDragonIds ??= StatusIdsNamed("Life of the Dragon");
            lifeOn = FindStatus(player, lifeOfTheDragonIds, out var remaining);
            if (lifeOn)
                fraction = lifeTimer.Fraction(remaining, LifeOfTheDragonSeconds);
            else
                lifeTimer.Reset();
        }

        if (!lifeOn)
            return false;

        if (stardiverActionId == 0 || !snapshot.Cooldowns.TryGetValue(stardiverActionId, out var cooldown))
            return false;

        // The button is Starcross right now (Stardiver was just used): there is nothing to press as Stardiver.
        if (cooldown.CurrentActionId != 0 && cooldown.CurrentActionId != stardiverActionId)
            return false;

        // Off cooldown: no charge spent and no recast running (it recasts for 30 seconds, longer than the 20 of Life of the Dragon: once for each window).
        return !cooldown.IsOnCooldown && !(cooldown.GroupActive && cooldown.Remaining > 0f);
    }
}
