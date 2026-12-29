using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Modules.HudBars;
using NahjaUI.Core.Ui;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// Draws the job gauges: White Mage (lilies), Warrior (Beast Gauge), Paladin (Oath Gauge) and Red Mage (mana). It also hides the game's own gauge. It only reads the game snapshot.
/// </summary>
internal sealed partial class JobGaugeModule : IDisposable
{
    // The game's own White Mage gauge.
    private const string NativeWhiteMageGauge = "JobHudWHM0";

    // The game's own Warrior gauge.
    private const string NativeWarriorGauge = "JobHudWAR0";

    // Job ids of the game (White Mage 24, Warrior 21).
    private const uint WhiteMageJobId = 24;
    private const uint WarriorJobId = 21;
    private const uint BlackMageJobId = 25;

    // The game's own Paladin gauge.
    private const string NativePaladinGauge = "JobHudPLD0";

    private const uint PaladinJobId = 19;

    private const uint ReaperJobId = 39;

    private const uint DragoonJobId = 22;

    private const uint NinjaJobId = 30;

    // The game's own Red Mage gauge.
    private const string NativeRedMageGauge = "JobHudRDM0";

    private const uint RedMageJobId = 35;
    private const uint DancerJobId = 38;

    // The game's own Dark Knight gauge.
    private const string NativeDarkKnightGauge = "JobHudDRK0";

    private const uint DarkKnightJobId = 32;

    // The game's Dark Knight window with the Darkside gauge, Dark Arts and the Living Shadow time (the Blood gauge is JobHudDRK0).
    private const string NativeDarkside = "JobHudDRK1";

    // The game's own Gunbreaker gauge.
    private const string NativeGunbreakerGauge = "JobHudGNB0";

    private const uint GunbreakerJobId = 37;

    // The game's own Scholar, Astrologian and Sage gauges.
    private const string NativeScholarGauge = "JobHudSCH0";
    // The second window of the Scholar and the Astrologian (the game splits their gauge in two, like the Sage's): hidden together with the first.
    private const string NativeScholarGauge2 = "JobHudSCH1";
    // The window of the Arcanist family: the game uses it for Scholar (and probably Summoner).
    private const string NativeArcanistGauge = "JobHudACN0";
    private const uint SummonerJobId = 27;
    private const string NativeAstrologianGauge = "JobHudAST0";
    private const string NativeAstrologianGauge2 = "JobHudAST1";
    private const string NativeSageGauge = "JobHudGFF0";
    private const string NativeSageGauge2 = "JobHudGFF1";

    private const uint ScholarJobId = 28;
    private const uint AstrologianJobId = 33;
    private const uint SageJobId = 40;

    // The Seraph stays 22 seconds.
    private const float SeraphMaxMs = 22000f;

    // The Darkside bar is full at 60 seconds.
    private const float DarksideMaxMs = 60000f;

    // The game's own Limit Break gauge. It is not a job: this id is only the page entry.
    private const string NativeLimitBreak = "_LimitBreak";

    internal const uint LimitBreakPageId = 0xFFFF;

    // The page entry of the PvP Limit Break gauge.
    internal const uint LimitBreakPvpPageId = 0xFFFD;

    // The game's own Frontline gauge (PvP). It is not a job: this id is only the page entry.
    private const string NativeFrontline = "PvPFrontlineGauge";

    internal const uint FrontlinePageId = 0xFFFE;

    private static readonly string[] NativeGauges = new[] { NativeWhiteMageGauge, NativeWarriorGauge, NativePaladinGauge, NativeRedMageGauge, NativeDarkKnightGauge, NativeDarkside, NativeGunbreakerGauge, NativeScholarGauge, NativeScholarGauge2, NativeArcanistGauge, NativeAstrologianGauge, NativeAstrologianGauge2, NativeSageGauge, NativeSageGauge2, NativeLimitBreak, NativeFrontline }.Concat(ExtraGauges.NativeWindows).ToArray();

    // A new lily every 20 seconds.
    private const float LilyIntervalMs = 20000f;

    // What is shown in the preview: two lilies and a third one filling up, and a full set of blood lilies.
    private static readonly WhiteMageGaugeSnapshot Sample = new(2, 3, 11000f);

    // Preview of the Warrior: enough gauge for one spender.
    private static readonly WarriorGaugeSnapshot WarriorSample = new(70);

    // Preview of the Paladin: enough gauge for one spender.
    private static readonly PaladinGaugeSnapshot PaladinSample = new(70);

    // Preview of the Dark Knight: enough Blood for one spender, 40 seconds of Darkside and Dark Arts active.
    private static readonly DarkKnightGaugeSnapshot DarkKnightSample = new(70, 40000, true, 18000);

    // Preview of the Gunbreaker: two cartridges.
    private static readonly GunbreakerGaugeSnapshot GunbreakerSample = new(2);

    // Preview of the Scholar: two Aetherflow, a Faerie Gauge at 60.
    private static readonly ScholarGaugeSnapshot ScholarSample = new(2, 60, 0);

    // Preview of the Astrologian: two cards of the Astral Draw and a Lord of Crowns.
    private static readonly AstrologianGaugeSnapshot AstrologianSample = new(true, true, false, false, 1);

    // Preview of the Sage: two Addersgall and a third one filling up, one Addersting.
    private static readonly SageGaugeSnapshot SageSample = new(2, 11000, 1);

    // Preview of the Red Mage: both manas past 50 and two stacks.
    private static readonly RedMageGaugeSnapshot RedMageSample = new(72, 58, 2);

    // Preview of the Limit Break: one bar full and the next one half.
    private static readonly LimitBreakSnapshot LimitBreakSample = new(15000, 10000, 3);

    // Preview of the Limit Break of PvP: a single bar (every job has one ability in it), half full.
    private static readonly LimitBreakSnapshot LimitBreakPvpSample = new(5000, 10000, 1);

    // Preview of the Frontline gauge.
    private static readonly FrontlineGaugeSnapshot FrontlineSample = new(49, 100);

    private readonly Plugin plugin;
    private readonly NativeWindowHider hider = new();

    public JobGaugeModule(Plugin plugin)
    {
        this.plugin = plugin;

        LoadAuraTextures();

        LilyElement = plugin.Layout.Register("gauge.whm.lily", "White Mage lilies", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 190,
            Width = 156,
            Height = 14
        });

        BloodLilyElement = plugin.Layout.Register("gauge.whm.bloodlily", "White Mage blood lilies", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 208,
            Width = 156,
            Height = 8
        });

        WarriorElement = plugin.Layout.Register("gauge.war.beast", "Warrior Beast Gauge", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 156,
            Height = 14
        });

        RegisterWarriorElements();
        RegisterThunderheadElement();
        RegisterSummonerAuraElements();
        RegisterSacredSightElement();
        RegisterFreeCureElement();
        RegisterDivineGraceElement();
        RegisterBardAuraElements();
        RegisterGoringBladeElement();
        RegisterDivineMightElement();
        RegisterAtonementElement();
        RegisterConfiteorElement();
        RegisterDarkKnightAuraElements();
        RegisterRedMageAuraElement();
        RegisterDancerAuraElements();

        PaladinElement = plugin.Layout.Register("gauge.pld.oath", "Paladin Oath Gauge", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 156,
            Height = 14
        });

        RegisterPaladinComboElement();
        RegisterReaperComboElement();
        RegisterDarkKnightComboElement();
        RegisterDragoonComboElement();
        RegisterNinjaComboElement();
        RegisterNinjaAuraElements();
        RegisterDragoonAuraElements();

        DarkBloodElement = plugin.Layout.Register("gauge.drk.blood", "Dark Knight Blood", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 240,
            Height = 6
        });

        DarksideElement = plugin.Layout.Register("gauge.drk.darkside", "Dark Knight Darkside", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 242,
            Width = 240,
            Height = 6
        });

        GunbreakerElement = plugin.Layout.Register("gauge.gnb.cartridges", "Gunbreaker Cartridges", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 240,
            Height = 6
        });

        AetherflowElement = plugin.Layout.Register("gauge.sch.aetherflow", "Scholar Aetherflow", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 240,
            Height = 6
        });

        FaerieElement = plugin.Layout.Register("gauge.sch.faerie", "Scholar Faerie Gauge", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 237,
            Width = 240,
            Height = 6
        });

        CardsElement = plugin.Layout.Register("gauge.ast.cards", "Astrologian Cards", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 240,
            Height = 6
        });

        CrownElement = plugin.Layout.Register("gauge.ast.crown", "Astrologian Crown card", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 237,
            Width = 240,
            Height = 6
        });

        AddersgallElement = plugin.Layout.Register("gauge.sge.addersgall", "Sage Addersgall", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 240,
            Height = 6
        });

        AdderstingElement = plugin.Layout.Register("gauge.sge.addersting", "Sage Addersting", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 237,
            Width = 240,
            Height = 6
        });

        RedWhiteElement = plugin.Layout.Register("gauge.rdm.white", "Red Mage White Mana", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 200,
            Width = 156,
            Height = 10
        });

        RedBlackElement = plugin.Layout.Register("gauge.rdm.black", "Red Mage Black Mana", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 214,
            Width = 156,
            Height = 10
        });

        RedStackElement = plugin.Layout.Register("gauge.rdm.stacks", "Red Mage Mana Stacks", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 229,
            Width = 156,
            Height = 8
        });

        LimitBreakElement = plugin.Layout.Register("gauge.limitbreak", "Limit Break gauge", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -460,
            Width = 240,
            Height = 9
        });

        LimitBreakPvpElement = plugin.Layout.Register("gauge.limitbreak.pvp", "Limit Break gauge (PvP)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Top,
            SelfAnchor = AnchorPoint.Top,
            OffsetX = 0,
            OffsetY = 56,
            Width = 156,
            Height = 10
        });

        FrontlineElement = plugin.Layout.Register("gauge.frontline", "Frontline gauge (PvP)", new ElementLayout
        {
            // In PvP there are no job gauges: it works as one, on top of the MP bar of PvP (1 px apart, like the other stacked bars).
            // The presets set its place for each job.
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Top,
            OffsetX = 0,
            OffsetY = 217,
            Width = 240,
            Height = 6
        });

        RegisterExtraElements();

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, NativeGauges, OnNativePreDraw);
    }

    public LayoutElement LilyElement { get; }

    public LayoutElement BloodLilyElement { get; }

    public LayoutElement WarriorElement { get; }

    public LayoutElement PaladinElement { get; }

    public LayoutElement FrontlineElement { get; }

    public LayoutElement LimitBreakElement { get; }

    public LayoutElement LimitBreakPvpElement { get; }

    public LayoutElement DarkBloodElement { get; }

    public LayoutElement DarksideElement { get; }

    public LayoutElement GunbreakerElement { get; }

    public LayoutElement AetherflowElement { get; }

    public LayoutElement FaerieElement { get; }

    public LayoutElement CardsElement { get; }

    public LayoutElement CrownElement { get; }

    public LayoutElement AddersgallElement { get; }

    public LayoutElement AdderstingElement { get; }

    public LayoutElement RedWhiteElement { get; }

    public LayoutElement RedBlackElement { get; }

    public LayoutElement RedStackElement { get; }

    /// <summary>
    /// Set by the settings page every frame it is open, to the job being edited: that gauge then shows sample values so its look can be adjusted
    /// without being a White Mage in combat. (Unlock mode shows the sample too.)
    /// </summary>
    public uint PreviewJobId { get; set; }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, NativeGauges, OnNativePreDraw);
        hider.ShowAll();
        DisposeAuraTextures();
    }

    // ---------------------------------------------------------------- hiding the game's gauge

    // Runs right before the game draws its own gauge. Skipping the drawing hides it completely, even during its animations.
    private void OnNativePreDraw(AddonEvent type, AddonArgs args)
    {
        if (!HidesNative(args.AddonName))
            return;

        hider.Hide(args);
    }

    // The section of the game data that holds what each game gauge window shows.
    private string GaugeSection(string windowName)
    {
        if (windowName == NativeFrontline)
            return "frontline";

        if (windowName == NativeLimitBreak)
            return "limit break";

        if (ExtraGauges.JobOfWindow.ContainsKey(windowName))
            return "extra gauge";

        return windowName switch
        {
            NativeWarriorGauge => "warrior gauge",
            NativePaladinGauge => "paladin gauge",
            NativeRedMageGauge => "red mage gauge",
            NativeDarkKnightGauge or NativeDarkside => "dark knight gauge",
            NativeGunbreakerGauge => "gunbreaker gauge",
            NativeArcanistGauge => plugin.GameData.Current.Player?.JobId == SummonerJobId ? "extra gauge" : "scholar gauge",
            NativeScholarGauge or NativeScholarGauge2 => "scholar gauge",
            NativeAstrologianGauge or NativeAstrologianGauge2 => "astrologian gauge",
            NativeSageGauge or NativeSageGauge2 => "sage gauge",
            _ => "white mage gauge"
        };
    }

    // Does this module want the game's gauge window hidden right now?
    private bool HidesNative(string windowName)
    {
        // The game's gauge stays when this module is not working or the data of that gauge could not be read.
        if (!plugin.CanHideNative("job gauges", GaugeSection(windowName)))
            return false;

        // The Frontline gauge only exists in PvP, and only while ours is really drawn (the game gave us its values).
        if (windowName == NativeFrontline)
            return plugin.GameData.Current.Context.InPvPMatch && plugin.Configuration.JobGauges.Frontline is { Enabled: true }
                && plugin.GameData.Current.Frontline is not null;

        // The PvP Limit Break: only while ours is really drawn (the game gave us the gauge), so a failed reading never leaves the screen without one.
        if (windowName == NativeLimitBreak && plugin.GameData.Current.Context.InPvP)
            return plugin.Configuration.JobGauges.LimitBreakPvp is { Enabled: true } && plugin.GameData.Current.LimitBreak is not null;

        // In PvP the game's gauges are the PvP ones and ours do not apply: the game's stay.
        if (plugin.GameData.Current.Context.InPvP)
            return false;

        var gauges = plugin.Configuration.JobGauges;

        // The windows of the melee, physical ranged and caster jobs: hidden while the generic gauge of the job is on.
        if (ExtraGauges.JobOfWindow.TryGetValue(windowName, out var extraJob))
            return gauges.Extra.For(extraJob).Enabled;

        return windowName switch
        {
            NativeWarriorGauge => gauges.Warrior is { Enabled: true },
            NativePaladinGauge => gauges.Paladin is { Enabled: true },
            NativeRedMageGauge => gauges.RedMage is { Enabled: true },
            NativeDarkKnightGauge => gauges.DarkKnight is { Enabled: true },

            // The Darkside is a tracker of the Rotation row now: the game's Darkside window is always hidden while our Dark Knight gauge is on.
            NativeDarkside => gauges.DarkKnight is { Enabled: true },
            NativeGunbreakerGauge => gauges.Gunbreaker is { Enabled: true },
            NativeArcanistGauge => plugin.GameData.Current.Player?.JobId switch
            {
                ScholarJobId => gauges.Scholar is { Enabled: true },
                SummonerJobId => gauges.Extra.For("SMN").Enabled,
                _ => false
            },
            NativeScholarGauge or NativeScholarGauge2 => gauges.Scholar is { Enabled: true },
            NativeAstrologianGauge or NativeAstrologianGauge2 => gauges.Astrologian is { Enabled: true },
            NativeSageGauge or NativeSageGauge2 => gauges.Sage is { Enabled: true },

            // Only while ours is really drawn (the game gave us the gauge), so a failed reading never leaves the screen without one.
            NativeLimitBreak => gauges.LimitBreak is { Enabled: true } && plugin.GameData.Current.LimitBreak is not null,
            _ => gauges.WhiteMage is { Enabled: true }
        };
    }

    // ---------------------------------------------------------------- drawing

    public void Draw()
    {
        // The preview of a page of the menu is shown in combat too (what the user asks for is what is drawn), and while it is shown the "show when" conditions of the gauges are ignored.
        var previewing = PreviewJobId != 0;
        LayoutManager.PreviewNow = previewing;

        try
        {
            DrawGauges();
            FlushTexts();
        }
        finally
        {
            queuedTexts.Clear();
            LayoutManager.PreviewNow = false;
        }
    }

    // Texts of the gauges are not drawn when asked: they wait here and are drawn after EVERY gauge, so that no bar covers a number.
    private readonly List<(Vector2 Pos, Vector2 Size, Action Draw)> queuedTexts = new();

    private void QueueText(ImDrawListPtr drawList, string text, FrameTextSettings settings, Vector2 pos, Vector2 size)
    {
        queuedTexts.Add((pos, size, () => plugin.HudBarSystem.DrawText(drawList, text, settings, pos, size, OverlayFont.NahjaDisplayBold)));
    }

    private void FlushTexts()
    {
        if (queuedTexts.Count == 0)
            return;

        var pending = queuedTexts.ToArray();
        queuedTexts.Clear();

        foreach (var (pos, size, draw) in pending)
            plugin.GameCover.Draw(pos, size, 120f * UiScale.Overlay, draw);
    }

    /// <summary>Gives the game's window back when ours is off or not working. Runs every frame from Plugin.Draw, even while our Draw is resting after a failure.</summary>
    public void RestoreNative() => hider.ShowAgain(HidesNative);

    private void DrawGauges()
    {
        var snapshot = plugin.GameData.Current;

        // Unlock mode started from the Jobs page: everything behaves as in PvE or in PvP, as that page asked, whatever the player is doing.
        if (plugin.Layout.UnlockMode && plugin.Layout.UnlockJobId != 0)
        {
            var pvp = plugin.Layout.UnlockPvp;
            snapshot = snapshot with { Context = snapshot.Context with { InPvP = pvp, InPvPMatch = pvp } };
        }

        var player = snapshot.IsLoggedIn ? snapshot.Player : null;
        var previewJob = PreviewJobId;
        PreviewJobId = 0;

        var unlockJob = plugin.Layout.UnlockMode && player is not null && player.JobId != plugin.Layout.UnlockJobId ? plugin.Layout.UnlockJobId : 0u;
        if (unlockJob != 0)
            previewJob = unlockJob;

        // The page of ANOTHER job is open: the gauge of the job being played is not drawn, so the two never pile up in the same place.
        // (The pages of the Limit Break and of the Frontline gauge are special ids, not jobs, and do not hide anything.)
        if (previewJob != 0 && previewJob < FrontlinePageId && player is not null && player.JobId != previewJob)
        {
            snapshot = snapshot with
            {
                WhiteMage = null, Warrior = null, Paladin = null, DarkKnight = null, Gunbreaker = null,
                Scholar = null, Astrologian = null, Sage = null, RedMage = null, ExtraGauge = null
            };
        }

        // Unlock mode started from the Jobs page for another job: its gauges and auras show as samples and the played job's are left out.
        if (unlockJob != 0 && player is not null)
            player = player with { JobId = unlockJob };

        // The job gauges are for PvE: in PvP only the Frontline gauge is drawn (unlock mode still shows all of them so they can be placed).
        var frontline = plugin.Configuration.JobGauges.Frontline;

        // Unlock mode only offers what is in use: the Frontline gauge in PvP, the job gauges in PvE.
        FrontlineElement.IsHidden = !snapshot.Context.InPvPMatch;

        if (frontline.Enabled)
        {
            var frontlineGauge = snapshot.Context.InPvPMatch ? snapshot.Frontline : null;
            frontlineGauge ??= previewJob == FrontlinePageId || (plugin.Layout.UnlockMode && snapshot.Context.InPvPMatch) ? FrontlineSample : null;
            if (frontlineGauge is not null)
            {
                var frontlineValue = (byte)Math.Clamp(frontlineGauge.Max == 0 ? 0 : frontlineGauge.Value * 100f / frontlineGauge.Max, 0f, 100f);
                Cover(!(snapshot.Context.InPvPMatch && snapshot.Frontline is not null), () => DrawBar(frontline, FrontlineElement, frontlineValue, (int)frontlineGauge.Value), FrontlineElement);
            }
        }

        // The Limit Break of PvP has its own bar; unlock mode only offers it in PvP.
        LimitBreakPvpElement.IsHidden = !snapshot.Context.InPvP;
        var limitBreakPvp = plugin.Configuration.JobGauges.LimitBreakPvp;
        if (limitBreakPvp.Enabled && (snapshot.Context.InPvP || previewJob == LimitBreakPvpPageId))
        {
            var pvpGauge = snapshot.Context.InPvP ? snapshot.LimitBreak : null;
            pvpGauge ??= previewJob == LimitBreakPvpPageId || plugin.Layout.UnlockMode ? LimitBreakPvpSample : null;
            if (pvpGauge is not null)
                Cover(!(snapshot.Context.InPvP && snapshot.LimitBreak is not null), () => DrawLimitBreak(limitBreakPvp, pvpGauge, LimitBreakPvpElement, 1), LimitBreakPvpElement);
        }

        if (snapshot.Context.InPvP)
        {
            LilyElement.IsHidden = true;
            BloodLilyElement.IsHidden = true;
            WarriorElement.IsHidden = true;
            WarriorReleaseElement.IsHidden = true;
            WarriorComboElement.IsHidden = true;
            WarriorRendElement.IsHidden = true;
            WarriorRuinationElement.IsHidden = true;
            WarriorWrathElement.IsHidden = true;
            ThunderheadElement.IsHidden = true;
            FirestarterElement.IsHidden = true;
            ParadoxElement.IsHidden = true;
            SummonerEnkindleElement.IsHidden = true;
            SummonerAstralFlowElement.IsHidden = true;
            SummonerRuinIVElement.IsHidden = true;
            SummonerSearingFlashElement.IsHidden = true;
            SacredSightElement.IsHidden = true;
            FreeCureElement.IsHidden = true;
            DivineGraceElement.IsHidden = true;
            BarrageElement.IsHidden = true;
            BlastArrowElement.IsHidden = true;
            RadiantEncoreElement.IsHidden = true;
            ResonantArrowElement.IsHidden = true;
            RedProcAurasElement.IsHidden = true;
            RedPrefulgenceElement.IsHidden = true;
            RedThornedElement.IsHidden = true;
            ThreefoldElement.IsHidden = true;
            FourfoldElement.IsHidden = true;
            LastDanceElement.IsHidden = true;
            PaladinElement.IsHidden = true;
            PaladinComboElement.IsHidden = true;
            DarkComboElement.IsHidden = true;
            DeliriumElement.IsHidden = true;
            DisesteemElement.IsHidden = true;
            SaltAndDarknessElement.IsHidden = true;
            DarkArtsElement.IsHidden = true;
            ReaperComboElement.IsHidden = true;
            DragoonComboElement.IsHidden = true;
            NinjaComboElement.IsHidden = true;
            RaijuElement.IsHidden = true;
            PhantomKamaitachiElement.IsHidden = true;
            TenriJindoElement.IsHidden = true;
            ShadowWalkerElement.IsHidden = true;
            NastrondElement.IsHidden = true;
            StardiverElement.IsHidden = true;
            RiseOfTheDragonElement.IsHidden = true;
            MirageDiveElement.IsHidden = true;
            EnhancedHarpeElement.IsHidden = true;
            ReaperInnerAuraElement.IsHidden = true;
            GoringBladeElement.IsHidden = true;
            DivineMightElement.IsHidden = true;
            AtonementElement.IsHidden = true;
            ConfiteorElement.IsHidden = true;
            DarkBloodElement.IsHidden = true;
            DarksideElement.IsHidden = true;
            GunbreakerElement.IsHidden = true;
            AetherflowElement.IsHidden = true;
            FaerieElement.IsHidden = true;
            CardsElement.IsHidden = true;
            CrownElement.IsHidden = true;
            AddersgallElement.IsHidden = true;
            AdderstingElement.IsHidden = true;
            LimitBreakElement.IsHidden = true;
            RedWhiteElement.IsHidden = true;
            RedBlackElement.IsHidden = true;
            RedStackElement.IsHidden = true;
            HideExtraGauges();

            // In PvP nothing of the PvE gauge is placed: nothing gives its place back.
            foreach (var element in plugin.Layout.Elements)
            {
                if (element.Id.StartsWith("gauge.", StringComparison.Ordinal))
                    element.Collapsed = false;
            }

            return;
        }

        LimitBreakElement.IsHidden = false;

        // Unlock mode only offers the gauge of the job you are playing (all of them while the job is unknown).
        var isWhiteMage = player is null || player.JobId == WhiteMageJobId;
        var isWarrior = player is null || player.JobId == WarriorJobId;
        LilyElement.IsHidden = !isWhiteMage;
        // With the blood lilies as a number only, their row is not there and gives its place back.
        BloodLilyElement.IsHidden = !isWhiteMage || plugin.Configuration.JobGauges.WhiteMage.BloodLilyMode == WhiteMageBloodMode.Number;
        WarriorElement.IsHidden = !isWarrior;
        var warriorSettings = plugin.Configuration.JobGauges.Warrior;
        // With the stacks as a number only, their row is not there (the number is written on the Beast Gauge) and gives its place back.
        WarriorReleaseElement.IsHidden = !isWarrior || !warriorSettings.ShowInnerRelease || warriorSettings.InnerReleaseMode == WarriorReleaseMode.Number;
        WarriorComboElement.IsHidden = !isWarrior || !warriorSettings.ShowCombo;
        WarriorRendElement.IsHidden = !isWarrior || !warriorSettings.ShowRendAura;
        WarriorRuinationElement.IsHidden = !isWarrior || !warriorSettings.ShowRuinationAura;
        SyncAspectWidth(WarriorRendElement, PrimalAspect);
        SyncAspectWidth(WarriorRuinationElement, PrimalAspect);
        WarriorWrathElement.IsHidden = !isWarrior || !warriorSettings.ShowWrathAura;

        // Thunderhead comes before the job does, so the Thaumaturge shows its aura too (the gauge of the job does not exist until the job).
        var isBlackMage = player is null || NahjaUI.Game.GameNames.ProfileJobId(player.JobId) == BlackMageJobId;
        var blackMageAura = plugin.Configuration.JobGauges.BlackMage;
        ThunderheadElement.IsHidden = !isBlackMage || !blackMageAura.ShowThunderheadAura;
        FirestarterElement.IsHidden = !isBlackMage || !blackMageAura.ShowFirestarterAura;
        ParadoxElement.IsHidden = !isBlackMage || !blackMageAura.ShowParadoxAura;
        SyncAspectWidth(FirestarterElement, PrimalAspect);
        SyncAspectWidth(ParadoxElement, PrimalAspect);
        var summonerAura = plugin.Configuration.JobGauges.SummonerAura;
        var isSummoner = player is null || player.JobId == SummonerJobId;
        SummonerEnkindleElement.IsHidden = !isSummoner || !summonerAura.AnyEnkindle;
        SummonerAstralFlowElement.IsHidden = !isSummoner || !summonerAura.AnyAstralFlow;
        SummonerRuinIVElement.IsHidden = !isSummoner || !summonerAura.ShowRuinIVAura;
        SummonerSearingFlashElement.IsHidden = !isSummoner || !summonerAura.ShowSearingFlashAura;
        SyncAspectWidth(SummonerAstralFlowElement, PrimalAspect);
        SyncAspectWidth(SummonerSearingFlashElement, PrimalAspect);
        SacredSightElement.IsHidden = !isWhiteMage || !plugin.Configuration.JobGauges.WhiteMageAura.ShowSacredSightAura;
        SyncAspectWidth(SacredSightElement, SacredSightAspect);
        FreeCureElement.IsHidden = !IsWhiteMageOrConjurer(player) || !plugin.Configuration.JobGauges.WhiteMageAura.ShowFreeCureAura;
        DivineGraceElement.IsHidden = !isWhiteMage || !plugin.Configuration.JobGauges.WhiteMageAura.ShowDivineGraceAura;
        var bardAuras = plugin.Configuration.JobGauges.BardAura;
        var isBardOrArcher = IsBardOrArcher(player);
        BarrageElement.IsHidden = !isBardOrArcher || !(bardAuras.ShowBarrageAura || bardAuras.ShowHawksEyeAura);
        BlastArrowElement.IsHidden = !isBardOrArcher || !bardAuras.ShowBlastArrowAura;
        RadiantEncoreElement.IsHidden = !isBardOrArcher || !bardAuras.ShowRadiantEncoreAura;
        ResonantArrowElement.IsHidden = !isBardOrArcher || !bardAuras.ShowResonantArrowAura;

        var isPaladin = player is null || player.JobId == PaladinJobId;
        PaladinElement.IsHidden = !isPaladin;
        PaladinComboElement.IsHidden = !isPaladin || !plugin.Configuration.JobGauges.Paladin.ShowCombo;
        GoringBladeElement.IsHidden = !isPaladin || !plugin.Configuration.JobGauges.Paladin.ShowGoringBladeAura;
        DivineMightElement.IsHidden = !isPaladin || !plugin.Configuration.JobGauges.Paladin.ShowDivineMightAura;
        AtonementElement.IsHidden = !isPaladin || !plugin.Configuration.JobGauges.Paladin.ShowAtonementAura;
        ConfiteorElement.IsHidden = !isPaladin || !plugin.Configuration.JobGauges.Paladin.ShowConfiteorAura;
        SyncAspectWidth(AtonementElement, AtonementAspect);
        SyncAspectWidth(ConfiteorElement, ConfiteorAspect);

        var isDragoon = player is null || player.JobId == DragoonJobId;
        DragoonComboElement.IsHidden = !isDragoon || !plugin.Configuration.JobGauges.Dragoon.ShowCombo;

        var isNinja = player is null || player.JobId == NinjaJobId;
        NinjaComboElement.IsHidden = !isNinja || !plugin.Configuration.JobGauges.Ninja.ShowCombo;

        var ninjaAuras = plugin.Configuration.JobGauges.Ninja;
        RaijuElement.IsHidden = !isNinja || !ninjaAuras.ShowRaijuAura;
        PhantomKamaitachiElement.IsHidden = !isNinja || !ninjaAuras.ShowPhantomKamaitachiAura;
        TenriJindoElement.IsHidden = !isNinja || !ninjaAuras.ShowTenriJindoAura;
        ShadowWalkerElement.IsHidden = !isNinja || !ninjaAuras.ShowShadowWalkerAura;
        var dragoonAuras = plugin.Configuration.JobGauges.Dragoon;
        NastrondElement.IsHidden = !isDragoon || !dragoonAuras.ShowNastrondAura;
        StardiverElement.IsHidden = !isDragoon || !(dragoonAuras.ShowStardiverAura || dragoonAuras.ShowStarcrossAura);
        RiseOfTheDragonElement.IsHidden = !isDragoon || !dragoonAuras.ShowRiseOfTheDragonAura;
        MirageDiveElement.IsHidden = !isDragoon || !dragoonAuras.ShowMirageDiveAura;
        SyncAspectWidth(NastrondElement, DragoonLateralAspect);
        SyncAspectWidth(StardiverElement, DragoonLateralAspect);

        var isReaper = player is null || player.JobId == ReaperJobId;
        ReaperComboElement.IsHidden = !isReaper || !plugin.Configuration.JobGauges.Reaper.ShowCombo;
        var reaperAuras = plugin.Configuration.JobGauges.Reaper;
        EnhancedHarpeElement.IsHidden = !isReaper || !reaperAuras.ShowEnhancedHarpeAura;
        ReaperInnerAuraElement.IsHidden = !isReaper || !(reaperAuras.ShowIdealHostAura || reaperAuras.ShowSacrificiumAura || reaperAuras.ShowPerfectioParataAura || reaperAuras.ShowPlentifulHarvestAura);

        var isDarkKnight = player is null || player.JobId == DarkKnightJobId;
        // Each bar appears when it is worth it: the Blood Gauge with Bloodspiller (before that it only tells whether Grit is on), the Darkside bar with Flood of Darkness.
        DarkComboElement.IsHidden = !isDarkKnight || !plugin.Configuration.JobGauges.DarkKnight.ShowCombo;
        DarkBloodElement.IsHidden = !isDarkKnight || snapshot.DarkKnight is { BloodLearned: false };
        DeliriumElement.IsHidden = !isDarkKnight || !plugin.Configuration.JobGauges.DarkKnight.ShowDeliriumAura;
        DisesteemElement.IsHidden = !isDarkKnight || !plugin.Configuration.JobGauges.DarkKnight.ShowDisesteemAura;
        SaltAndDarknessElement.IsHidden = !isDarkKnight || !plugin.Configuration.JobGauges.DarkKnight.ShowSaltAndDarknessAura;
        DarkArtsElement.IsHidden = !isDarkKnight || !plugin.Configuration.JobGauges.DarkKnight.ShowDarkArtsAura;
        SyncAspectWidth(DeliriumElement, DeliriumAspect);
        SyncAspectWidth(DisesteemElement, DisesteemAspect);
        DarksideElement.IsHidden = !isDarkKnight || !plugin.Configuration.JobGauges.DarkKnight.ShowDarksideBar || snapshot.DarkKnight is { DarksideLearned: false };

        var isGunbreaker = player is null || player.JobId == GunbreakerJobId;
        GunbreakerElement.IsHidden = !isGunbreaker;

        var isScholar = player is null || player.JobId == ScholarJobId;
        AetherflowElement.IsHidden = !isScholar;
        FaerieElement.IsHidden = !isScholar;

        var isAstrologian = player is null || player.JobId == AstrologianJobId;
        CardsElement.IsHidden = !isAstrologian;
        CrownElement.IsHidden = !isAstrologian || !plugin.Configuration.JobGauges.Astrologian.ShowCrown;

        var isSage = player is null || player.JobId == SageJobId;
        AddersgallElement.IsHidden = !isSage;
        AdderstingElement.IsHidden = !isSage || !plugin.Configuration.JobGauges.Sage.ShowAddersting;

        var isRedMage = player is null || player.JobId == RedMageJobId;
        RedWhiteElement.IsHidden = !isRedMage;
        RedBlackElement.IsHidden = !isRedMage;
        RedStackElement.IsHidden = !isRedMage;
        RedProcAurasElement.IsHidden = !isRedMage || !plugin.Configuration.JobGauges.RedMage.ShowProcAuras;
        SyncAspectWidth(RedProcAurasElement, RedMageAuraAspect);
        RedPrefulgenceElement.IsHidden = !isRedMage || !plugin.Configuration.JobGauges.RedMage.ShowPrefulgenceAura;
        RedThornedElement.IsHidden = !isRedMage || !plugin.Configuration.JobGauges.RedMage.ShowViceOfThornsAura;

        var isDancerJob = player is null || player.JobId == DancerJobId;
        ThreefoldElement.IsHidden = !isDancerJob || !plugin.Configuration.JobGauges.Dancer.ShowThreefoldAura;
        FourfoldElement.IsHidden = !isDancerJob || !plugin.Configuration.JobGauges.Dancer.ShowFourfoldAura;
        LastDanceElement.IsHidden = !isDancerJob || !plugin.Configuration.JobGauges.Dancer.ShowLastDanceAura;

        var unlock = plugin.Layout.UnlockMode;

        var whiteMage = plugin.Configuration.JobGauges.WhiteMage;
        if (whiteMage.Enabled)
        {
            // The gauge only exists while the player is a White Mage. The settings page shows a sample of the job being edited,
            // unlock mode only for the job you are playing.
            var gauge = snapshot.WhiteMage ?? (previewJob == WhiteMageJobId || (unlock && isWhiteMage) ? Sample : null);
            if (gauge is not null)
                Cover(snapshot.WhiteMage is null, () => DrawWhiteMage(whiteMage, gauge), LilyElement, BloodLilyElement);
        }

        var warrior = plugin.Configuration.JobGauges.Warrior;
        if (warrior.Enabled)
        {
            var gauge = snapshot.Warrior ?? (previewJob == WarriorJobId || (unlock && isWarrior) ? WarriorSample : null);
            if (gauge is not null)
            {
                // The statuses are the real ones, except while the page is open or the elements are unlocked: then a sample, so every piece can be placed.
                var sample = snapshot.Warrior is null || previewJob == WarriorJobId;
                var warriorState = !sample && !unlock && player is not null ? ReadWarriorState(player, snapshot.Combo) : WarriorStateSample();
                var (coverMin, coverMax) = WarriorCoverBounds(warrior);
                CoverBox(sample, () => DrawWarrior(warrior, gauge, warriorState), coverMin, coverMax);
            }
        }

        // The auras of the Black Mage procs (Thunderhead and Firestarter) and of its Paradox marker.
        DrawBlackMageAuras(blackMageAura, player, previewJob, unlock, isBlackMage, ParadoxActive(snapshot));

        // The auras of the Summoner: Enkindle (top) and Astral Flow (first lateral) in the form the game gives the button.
        DrawSummonerAuras(summonerAura, snapshot, player, previewJob, unlock, isSummoner);

        // The aura of Sacred Sight of the White Mage.
        DrawSacredSightAura(plugin.Configuration.JobGauges.WhiteMageAura, player, previewJob, unlock, isWhiteMage);

        // The aura of Freecure (the next Cure II costs no MP) of the White Mage.
        DrawFreeCureAura(plugin.Configuration.JobGauges.WhiteMageAura, player, previewJob, unlock);

        // The aura of Divine Grace (30 seconds after Temperance: Divine Caress can follow) of the White Mage.
        DrawDivineGraceAura(plugin.Configuration.JobGauges.WhiteMageAura, player, previewJob, unlock);

        // The auras of the Bard (Barrage / Hawk's Eye, Blast Arrow, Radiant Encore, Resonant Arrow).
        DrawBardAuras(plugin.Configuration.JobGauges.BardAura, player, previewJob, unlock);

        // The auras of Verfire Ready and Verstone Ready of the Red Mage.
        DrawRedMageProcAuras(plugin.Configuration.JobGauges.RedMage, player, previewJob, unlock, isRedMage);
        DrawRedMageBurstAuras(plugin.Configuration.JobGauges.RedMage, player, previewJob, unlock, isRedMage);

        // The auras of Threefold Fan Dance and Fourfold Fan Dance of the Dancer.
        DrawDancerAuras(plugin.Configuration.JobGauges.Dancer, player, previewJob, unlock, isDancerJob);

        // The aura of Goring Blade Ready (30 seconds after Fight or Flight) of the Paladin.
        DrawGoringBladeAura(plugin.Configuration.JobGauges.Paladin, player, previewJob, unlock);

        // The aura of Divine Might (the next Holy Spirit or Holy Circle is instant and stronger) and the three of the Atonement combo.
        DrawDivineMightAura(plugin.Configuration.JobGauges.Paladin, player, previewJob, unlock);
        DrawAtonementAura(plugin.Configuration.JobGauges.Paladin, player, previewJob, unlock);

        // The auras of the Confiteor combo (Confiteor, Blade of Faith, Truth and Valor) and of Blade of Honor.
        DrawConfiteorAura(plugin.Configuration.JobGauges.Paladin, player, snapshot, previewJob, unlock);

        // The auras of the Dark Knight: Delirium (its stacks), Disesteem (Scorn), Salt and Darkness (Salted Earth, with the ability ready) and Dark Arts.
        DrawDarkKnightAuras(plugin.Configuration.JobGauges.DarkKnight, snapshot, player, previewJob, unlock, isDarkKnight);

        var paladin = plugin.Configuration.JobGauges.Paladin;
        if (paladin.Enabled)
        {
            var gauge = snapshot.Paladin ?? (previewJob == PaladinJobId || (unlock && isPaladin) ? PaladinSample : null);
            if (gauge is not null)
            {
                // The combo: the real one, or a sample while the page is open or the elements are unlocked (two of three steps).
                var paladinSample = snapshot.Paladin is null || unlock;
                var (readLength, readDone) = paladinSample ? (3, 2) : ReadPaladinCombo(snapshot.Combo);
                var comboLevel = paladinSample ? 100 : (int)(player?.Level ?? 100);
                var (comboSteps, comboLength, comboDone, comboAoe) = LimitComboToLevel(comboLevel, readLength, readDone, PaladinSecondStepLevel, PaladinThirdStepLevel, PaladinAoeSecondStepLevel);
                var covered = paladin.ShowCombo && comboSteps > 0 ? new[] { PaladinElement, PaladinComboElement } : new[] { PaladinElement };
                Cover(snapshot.Paladin is null, () =>
                {
                    DrawBar(paladin, PaladinElement, gauge.OathGauge);
                    DrawPaladinCombo(paladin, comboSteps, comboLength, comboDone, comboAoe);
                }, covered);
            }
        }

        DrawEnhancedHarpeAura(plugin.Configuration.JobGauges.Reaper, player, previewJob, unlock, isReaper);
        DrawReaperSideAuras(plugin.Configuration.JobGauges.Reaper, player, previewJob, unlock, isReaper);
        DrawReaperComboPips(snapshot, player, previewJob, unlock, isReaper);
        DrawDragoonComboPips(snapshot, player, previewJob, unlock, isDragoon);
        DrawNinjaComboPips(snapshot, player, previewJob, unlock, isNinja);
        DrawDragoonAuras(plugin.Configuration.JobGauges.Dragoon, snapshot, player, previewJob, unlock, isDragoon);
        DrawNinjaAuras(plugin.Configuration.JobGauges.Ninja, player, previewJob, unlock, isNinja);

        var darkKnight = plugin.Configuration.JobGauges.DarkKnight;
        if (darkKnight.Enabled)
        {
            var gauge = snapshot.DarkKnight ?? (previewJob == DarkKnightJobId || (unlock && isDarkKnight) ? DarkKnightSample : null);
            if (gauge is not null)
            {
                // The combo: the real one, or a sample while the page is open or the elements are unlocked (two of three steps).
                var darkSample = snapshot.DarkKnight is null || unlock;
                var (readLength, readDone) = darkSample ? (3, 2) : ReadDarkKnightCombo(snapshot.Combo);
                var comboLevel = darkSample ? 100 : (int)(player?.Level ?? 100);
                var (comboSteps, comboLength, comboDone, comboAoe) = LimitComboToLevel(comboLevel, readLength, readDone, DarkKnightSecondStepLevel, DarkKnightThirdStepLevel, DarkKnightAoeSecondStepLevel);
                var covered = darkKnight.ShowCombo && comboSteps > 0 ? new[] { DarkComboElement, DarkBloodElement, DarksideElement } : new[] { DarkBloodElement, DarksideElement };
                Cover(snapshot.DarkKnight is null, () =>
                {
                    DrawDarkKnight(darkKnight, gauge);
                    DrawDarkKnightCombo(darkKnight, comboSteps, comboLength, comboDone, comboAoe);
                }, covered);
            }
        }

        var gunbreaker = plugin.Configuration.JobGauges.Gunbreaker;
        if (gunbreaker.Enabled)
        {
            var gauge = snapshot.Gunbreaker ?? (previewJob == GunbreakerJobId || (unlock && isGunbreaker) ? GunbreakerSample : null);
            if (gauge is not null)
                Cover(snapshot.Gunbreaker is null, () => DrawGunbreaker(gunbreaker, gauge), GunbreakerElement);
        }

        var scholar = plugin.Configuration.JobGauges.Scholar;
        if (scholar.Enabled)
        {
            var gauge = snapshot.Scholar ?? (previewJob == ScholarJobId || (unlock && isScholar) ? ScholarSample : null);
            if (gauge is not null)
                Cover(snapshot.Scholar is null, () => DrawScholar(scholar, gauge), AetherflowElement, FaerieElement);
        }

        var astrologian = plugin.Configuration.JobGauges.Astrologian;
        if (astrologian.Enabled)
        {
            var gauge = snapshot.Astrologian ?? (previewJob == AstrologianJobId || (unlock && isAstrologian) ? AstrologianSample : null);
            if (gauge is not null)
                Cover(snapshot.Astrologian is null, () => DrawAstrologian(astrologian, gauge), CardsElement, CrownElement);
        }

        var sage = plugin.Configuration.JobGauges.Sage;
        if (sage.Enabled)
        {
            var gauge = snapshot.Sage ?? (previewJob == SageJobId || (unlock && isSage) ? SageSample : null);
            if (gauge is not null)
                Cover(snapshot.Sage is null, () => DrawSage(sage, gauge), AddersgallElement, AdderstingElement);
        }

        var limitBreak = plugin.Configuration.JobGauges.LimitBreak;
        if (limitBreak.Enabled)
        {
            var gauge = snapshot.LimitBreak ?? (previewJob == LimitBreakPageId || unlock ? LimitBreakSample : null);
            if (gauge is not null)
                Cover(snapshot.LimitBreak is null, () => DrawLimitBreak(limitBreak, gauge, LimitBreakElement), LimitBreakElement);
        }

        var redMage = plugin.Configuration.JobGauges.RedMage;
        if (redMage.Enabled)
        {
            var gauge = snapshot.RedMage ?? (previewJob == RedMageJobId || (unlock && isRedMage) ? RedMageSample : null);
            if (gauge is not null)
                Cover(snapshot.RedMage is null, () => DrawRedMage(redMage, gauge, snapshot.RedMage is null || unlock ? 100 : player?.Level ?? 100), RedWhiteElement, RedBlackElement, RedStackElement);
        }

        CollapseHiddenGaugeElements(unlock);
        DrawExtraGauges(snapshot, player, previewJob, unlock);
    }

    // A piece of the gauge that is hidden (switched off in its page, or of another job) gives its place back: what hangs from it takes its anchor, so the column
    // closes the gap. The rows of the generic gauge do it themselves (DrawExtraGauges). Not in unlock mode, so everything can be placed.
    private void CollapseHiddenGaugeElements(bool unlock)
    {
        var rows = new HashSet<LayoutElement>();
        foreach (var elements in extraElements.Values)
            rows.UnionWith(elements);

        foreach (var element in plugin.Layout.Elements)
        {
            if (!element.Id.StartsWith("gauge.", StringComparison.Ordinal) || rows.Contains(element))
                continue;

            element.Collapsed = !unlock && element.IsHidden;
        }
    }

    // Draws a gauge so that the game's windows stay over it: the box around its elements is cut around those windows.
    // sample: what is drawn is made up (the preview of the menu), so it is marked.
    private void Cover(bool sample, Action draw, params LayoutElement[] elements)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);

        foreach (var element in elements)
        {
            var (pos, size) = LayoutManager.GetRect(element.Layout);
            min = Vector2.Min(min, pos);
            max = Vector2.Max(max, pos + size);
        }

        CoverBox(sample, draw, min, max);
    }

    // The same, for a box that is not made of the boxes of elements (a pair of arcs where one is the mirror of the other).
    private void CoverBox(bool sample, Action draw, Vector2 min, Vector2 max)
    {
        if (max.X < min.X)
        {
            draw();
            return;
        }

        plugin.GameCover.Draw(min, max - min, 120f * UiScale.Overlay, draw);

        if (sample && !plugin.Layout.UnlockMode)
            PreviewBadge.Draw(ImGui.GetBackgroundDrawList(), min);
    }

    // An aura never loses the proportion of its image: the height of its box is its size and the width follows it.
    private static void SyncAspectWidth(LayoutElement element, float aspect)
    {
        var width = Math.Max(1, (int)MathF.Round(element.Layout.Height * aspect));
        if (element.Layout.Width != width)
            element.Layout.Width = width;
    }

    // The vertical axis that a pair of mirrored arcs is symmetric about: the middle of the screen (where the character is), the middle of the element
    // the aura hangs from, or, if it hangs from another mirrored aura, the axis of that aura.
    private float MirrorAxisX(LayoutElement element, int depth = 0)
    {
        var attach = element.Layout.AttachTo;
        if (!string.IsNullOrEmpty(attach) && depth < 8)
        {
            foreach (var other in plugin.Layout.Elements)
            {
                if (other.Id != attach || ReferenceEquals(other, element))
                    continue;

                // Hung from another mirrored aura (the left arc of another one): both mirror about the SAME axis, the one of that aura, not about the middle of its box.
                if (ReferenceEquals(other, SacredSightElement) || ReferenceEquals(other, AtonementElement) || ReferenceEquals(other, ConfiteorElement)
                    || ReferenceEquals(other, WarriorRendElement) || ReferenceEquals(other, WarriorRuinationElement)
                    || ReferenceEquals(other, DeliriumElement) || ReferenceEquals(other, DisesteemElement) || ReferenceEquals(other, RedProcAurasElement)
                    || ReferenceEquals(other, NastrondElement) || ReferenceEquals(other, StardiverElement)
                    || ReferenceEquals(other, RaijuElement) || ReferenceEquals(other, PhantomKamaitachiElement)
                    || ReferenceEquals(other, BarrageElement) || ReferenceEquals(other, BlastArrowElement)
                    || ReferenceEquals(other, FirestarterElement) || ReferenceEquals(other, ParadoxElement) || ReferenceEquals(other, SummonerAstralFlowElement))
                    return MirrorAxisX(other, depth + 1);

                var (otherPos, otherSize) = LayoutManager.GetRect(other.Layout);
                return otherPos.X + otherSize.X / 2f;
            }
        }

        var viewport = ImGui.GetMainViewport();
        return viewport.Pos.X + viewport.Size.X / 2f;
    }

    // As many bars as the content has (1 to 3), side by side: each one fills from the left; a full bar has the "full" colour. The level (LB1...) is written over it.
    // The width of the box is the width of THREE bars: with one or two bars each keeps the size it would have with three, and they stay centered in the box.
    // maxBars: the bars the element has room for. The Limit Break of PvP is always one single bar (the one ability of the job), so it takes the whole width.
    private void DrawLimitBreak(LimitBreakGaugeSettings settings, LimitBreakSnapshot gauge, LayoutElement element, int maxBars = 3)
    {
        if (gauge.BarUnits == 0 || !LayoutManager.IsShownNow(element))
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var scale = UiScale.Overlay;
        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var bars = Math.Clamp(gauge.Bars, 1, maxBars);
        var gap = GapPixels(settings.GapPx, scale);
        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        var MaxBars = maxBars;
        var barWidth = MathF.Floor((size.X - gap * (MaxBars - 1)) / MaxBars);
        if (barWidth < 1f)
            return;

        var total = SlotAt(bars - 1, MaxBars, size.X, gap).Offset + SlotAt(bars - 1, MaxBars, size.X, gap).Width;
        var left = pos.X + MathF.Round((size.X - total) / 2f);

        var amount = gauge.Units / (float)gauge.BarUnits;
        var fullBars = Math.Min((int)amount, bars);

        for (var i = 0; i < bars; i++)
        {
            var a = new Vector2(left + SlotAt(i, MaxBars, size.X, gap).Offset, pos.Y);
            var b = new Vector2(a.X + SlotAt(i, MaxBars, size.X, gap).Width, pos.Y + size.Y);

            drawList.AddRectFilled(a, b, ImGui.GetColorU32(settings.BackgroundColor), rounding);

            var fill = Math.Clamp(amount - i, 0f, 1f);
            if (fill > 0f)
            {
                var color = fill >= 1f ? settings.FullColor : settings.FillColor;
                drawList.PushClipRect(a, new Vector2(a.X + MathF.Round(SlotAt(i, MaxBars, size.X, gap).Width * fill), b.Y), true);
                BarGradient.Fill(drawList, a, b, ImGui.GetColorU32(color), rounding, ImDrawFlags.None, a.X, a.X + MathF.Round(SlotAt(i, MaxBars, size.X, gap).Width * fill));
                drawList.PopClipRect();
            }

            // A full bar (a level you can use) has its own border color.
            BorderStyle.BarRect(drawList, a, b, ImGui.GetColorU32(fill >= 1f ? settings.ReadyFrameColor : settings.BorderColor), rounding, ImDrawFlags.None, thickness, fill >= 1f);
        }

        if (settings.ShowLevel && maxBars > 1 && fullBars >= 1)
        {
            DrawCenteredText(drawList, settings.Text, pos, size, $"LB{fullBars}");
        }
    }

    // Blood is a bar like the Warrior's. Under it, the Darkside time: a bar that empties (60 seconds when full), the seconds written on it,
    // and a frame around it while Dark Arts is active.
    private void DrawDarkKnight(DarkKnightGaugeSettings settings, DarkKnightGaugeSnapshot gauge)
    {
        if (gauge.BloodLearned)
            DrawBar(settings, DarkBloodElement, gauge.Blood);

        if (!gauge.DarksideLearned || !settings.ShowDarksideBar || !LayoutManager.IsShownNow(DarksideElement))
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var scale = UiScale.Overlay;
        var (pos, size) = LayoutManager.GetRect(DarksideElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));
        var end = pos + size;

        drawList.AddRectFilled(pos, end, ImGui.GetColorU32(settings.BackgroundColor), rounding);

        var amount = Math.Clamp(gauge.DarksideMs / DarksideMaxMs, 0f, 1f);
        var fillWidth = MathF.Round(size.X * amount);
        if (fillWidth > 0f)
        {
            drawList.PushClipRect(pos, new Vector2(pos.X + fillWidth, end.Y), true);
            BarGradient.Fill(drawList, pos, end, ImGui.GetColorU32(settings.DarksideColor), rounding, ImDrawFlags.None, pos.X, pos.X + fillWidth);
            drawList.PopClipRect();
        }

        // Dark Arts is the border painted in its color: it never leaves the bar.
        var darkArts = settings.ShowDarkArts && gauge.DarkArts;
        BorderStyle.BarRect(drawList, pos, end, ImGui.GetColorU32(darkArts ? settings.DarkArtsColor : settings.BorderColor), rounding, ImDrawFlags.None, thickness, darkArts);

        if (settings.ShowDarksideSeconds && gauge.DarksideMs > 0)
        {
            DrawCenteredText(drawList, settings.DarksideText, pos, size, ((int)MathF.Ceiling(gauge.DarksideMs / 1000f)).ToString());
        }

        if (settings.ShowLivingShadow && gauge.LivingShadowMs > 0)
            DrawCenteredText(drawList, settings.LivingShadowText, pos, size, ((int)MathF.Ceiling(gauge.LivingShadowMs / 1000f)).ToString());
    }

    // The Cartridges: three pips side by side.
    private void DrawGunbreaker(GunbreakerGaugeSettings settings, GunbreakerGaugeSnapshot gauge)
    {
        if (!LayoutManager.IsShownNow(GunbreakerElement))
            return;

        const int count = 3;
        var drawList = ImGui.GetBackgroundDrawList();
        var (pos, size) = LayoutManager.GetRect(GunbreakerElement.Layout);
        var scale = UiScale.Overlay;
        var gap = GapPixels(settings.GapPx, scale);
        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        var pipWidth = MathF.Floor((size.X - gap * (count - 1)) / count);
        if (pipWidth < 1f || size.Y < 1f)
            return;

        var total = SlotsTotal(count, size.X, gap);
        var left = pos.X + MathF.Round((size.X - total) / 2f);
        var background = ImGui.GetColorU32(settings.BackgroundColor);
        var fill = ImGui.GetColorU32(settings.CartridgeColor);
        var border = ImGui.GetColorU32(settings.BorderColor);
        var filled = Math.Min((int)gauge.Cartridges, count);

        for (var i = 0; i < count; i++)
        {
            var a = new Vector2(left + SlotAt(i, count, size.X, gap).Offset, pos.Y);
            var b = new Vector2(a.X + SlotAt(i, count, size.X, gap).Width, pos.Y + size.Y);
            if (i < filled)
                BarGradient.Fill(drawList, a, b, fill, rounding, ImDrawFlags.None, left, left + total);
            else
                drawList.AddRectFilled(a, b, background, rounding);
            BorderStyle.BarRect(drawList, a, b, border, rounding, ImDrawFlags.None, thickness);
        }
    }

    // When one mana is MORE than this far ahead of the other, the gauge is unbalanced (the crystal of the game's gauge changes color and the lesser mana is
    // harder to build). The job guide gives no number; 30 is the value known from the game. The bar that is ahead is painted in the color of the other mana.
    private const int RedMageImbalanceGap = 30;

    // The mana the melee combo needs of each color, by level: Riposte 20, plus Zwerchhau 15 (from 35), plus Redoublement 15 (from 50).
    private static int RedMageComboMana(int level) => level >= 50 ? 50 : level >= 35 ? 35 : 20;

    private void DrawRedMage(RedMageGaugeSettings settings, RedMageGaugeSnapshot gauge, int level)
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var white = Math.Clamp((int)gauge.WhiteMana, 0, 100);
        var black = Math.Clamp((int)gauge.BlackMana, 0, 100);
        var threshold = RedMageComboMana(level);

        // Each bar changes color by itself as soon as it has the mana for the melee combo, so it can be seen without the number.
        var whiteReady = settings.ColorWhenReady && white >= threshold;
        var blackReady = settings.ColorWhenReady && black >= threshold;
        var whiteColor = whiteReady ? settings.WhiteReadyColor : settings.WhiteColor;
        var blackColor = blackReady ? settings.BlackReadyColor : settings.BlackColor;

        // The mana that is more than 30 ahead of the other one is painted in the color of the OTHER mana (the one to build), so both bars are the same color: the
        // one to cast. Each bar keeps its own shade: the pale one without the mana for the melee combo, the one of the game with it.
        if (settings.ColorWhenAhead)
        {
            if (white - black > RedMageImbalanceGap)
                whiteColor = whiteReady ? settings.BlackReadyColor : settings.BlackColor;
            else if (black - white > RedMageImbalanceGap)
                blackColor = blackReady ? settings.WhiteReadyColor : settings.WhiteColor;
        }

        DrawMana(drawList, settings, RedWhiteElement, white, whiteColor, threshold, settings.Text);
        DrawMana(drawList, settings, RedBlackElement, black, blackColor, threshold, settings.SeparateBlackText ? settings.BlackText : settings.Text);

        // The pips show from level 60, when Manafication is learned (its three free steps use them), empty until the Mana Stacks trait of level 68 fills them.
        var swordplay = settings.SwordplayStacks ? Math.Min((int)gauge.SwordplayStacks, 3) : 0;
        if (settings.ShowStacks && level >= 60)
        {
            // Earning them (gold), the three of them (the color of the lower mana: it says whether Verflare or Verholy is the one to press), and the countdown
            // after Verflare / Verholy (the color of the one cast: Scorch is next with 2 pips, Resolution with 1). A color is the mana's own: the color of the
            // game's gauge, the one the bar takes when it has the mana for the combo.
            var filled = Math.Min((int)gauge.ManaStacks, 3);
            var stackColor = settings.StackColor;
            if (swordplay > 0)
            {
                redMagePreviousThree = false;
                redMagePreviousCountdown = 0;
                redMageResolutionHoldUntil = 0d;

                // Manafication: the free steps that are left, in a color of their own (one pip is lost with each one that is spent). With the last one the
                // pips go back to the Mana Stacks of the game, which have been earned by the same steps.
                filled = swordplay;
                stackColor = settings.SwordplayColor;
            }
            else if (settings.StackHints)
            {
                var now = ImGui.GetTime();
                if (filled > 0)
                    redMageResolutionHoldUntil = 0d;

                if (gauge.CountdownPips > 0)
                {
                    redMagePreviousCountdown = gauge.CountdownPips;
                    redMagePreviousThree = false;
                    redMageResolutionHoldUntil = 0d;

                    // The countdown keeps the color chosen with the three stacks, whatever is pressed afterwards (Verflare or Verholy, right or wrong: it does not
                    // matter for Scorch and Resolution). Only if the plugin did not see the three stacks does it use the side of the one that was cast.
                    filled = gauge.CountdownPips;
                    stackColor = redMageChosenStack ?? (gauge.CountdownBlack ? settings.BlackReadyColor : settings.WhiteReadyColor);
                }
                else if (HoldFinisherPips(level, filled, now) is var held and > 0)
                {
                    // The step has just been spent (Verflare or Verholy: the three stacks are gone; Scorch: the two pips are gone) and the game has not made the next one
                    // glow yet (it takes a moment to notice): the pips of that next step stay lit instead of going out and coming back. If it does not glow within the
                    // grace time, the combo is over and they go out.
                    filled = held;
                    stackColor = redMageChosenStack ?? (gauge.CountdownBlack ? settings.BlackReadyColor : settings.WhiteReadyColor);
                }
                else if (filled >= 3)
                {
                    // Only while the game makes Verflare or Verholy glow: with only one of them, its color; with both, the one that raises the lower mana
                    // (the lower one is Black: Verflare); with equal mana, the gold. Without a glow the three stacks stay gold. The color shown is kept.
                    Vector4? chosen = null;
                    if (gauge.VerflareReady && !gauge.VerholyReady)
                        chosen = settings.BlackReadyColor;
                    else if (gauge.VerholyReady && !gauge.VerflareReady)
                        chosen = settings.WhiteReadyColor;
                    else if (gauge.VerflareReady && gauge.VerholyReady && white != black)
                        chosen = black < white ? settings.BlackReadyColor : settings.WhiteReadyColor;

                    if (chosen is { } color)
                        stackColor = color;

                    redMageChosenStack = chosen;
                }
                else if (filled > 0)
                {
                    // A new combo starts earning them: the color of the last one is forgotten. (With none and no countdown it is kept: the countdown can start a
                    // moment after the three stacks are spent.)
                    redMageChosenStack = null;
                }
            }

            DrawStacks(drawList, settings, filled, stackColor);
        }
    }

    // One mana bar: rounded, filled from the left, optional mark at 50, optional number.
    private void DrawMana(ImDrawListPtr drawList, RedMageGaugeSettings settings, LayoutElement element, int value, Vector4 color, int threshold, FrameTextSettings text)
    {
        if (!LayoutManager.IsShownNow(element))
            return;

        var scale = UiScale.Overlay;
        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));
        var end = pos + size;

        drawList.AddRectFilled(pos, end, ImGui.GetColorU32(settings.BackgroundColor), rounding);

        var fillWidth = MathF.Round(size.X * value / 100f);
        if (fillWidth > 0f)
        {
            drawList.PushClipRect(pos, new Vector2(pos.X + fillWidth, end.Y), true);
            BarGradient.Fill(drawList, pos, end, ImGui.GetColorU32(color), rounding, ImDrawFlags.None, pos.X, pos.X + fillWidth);
            drawList.PopClipRect();
        }

        if (settings.ShowThreshold)
        {
            var x = pos.X + MathF.Round(size.X * threshold / 100f);
            drawList.AddLine(new Vector2(x, pos.Y), new Vector2(x, end.Y), ImGui.GetColorU32(settings.ThresholdColor), thickness);
        }

        BorderStyle.BarRect(drawList, pos, end, ImGui.GetColorU32(settings.BorderColor), rounding, ImDrawFlags.None, thickness, false);

        if (settings.ShowNumbers)
        {
            DrawCenteredText(drawList, text, pos, size, value.ToString());
        }
    }

    // The Mana Stacks: three pips side by side.
    // The color the three stacks showed (null if gold): the countdown of Scorch and Resolution keeps it.
    private Vector4? redMageChosenStack;

    // How long the pips of the next step stay lit after a step is spent while the game has not made the next one glow yet. Scorch and Resolution are spells of the
    // global cooldown (2.5 s) and come up as soon as the one before lands, so three seconds cover the next one and the delay of the game; if it has not glowed by
    // then, the combo is over.
    private const double RedMageResolutionGrace = 3d;

    private byte redMagePreviousCountdown;
    private bool redMagePreviousThree;
    private byte redMageHeldPips;
    private double redMageResolutionHoldUntil;

    // The pips to hold (0 for none) while the countdown is off: 2 (Scorch) when the three stacks have just gone, at level 80 or more; 1 (Resolution) when the
    // two pips of Scorch have just gone, at level 90 or more. Only with no new stacks. Called every frame the countdown is off, so it sees the step that has just ended.
    private int HoldFinisherPips(int level, int filled, double now)
    {
        if (filled == 0)
        {
            if (redMagePreviousCountdown == 2 && level >= 90)
            {
                redMageHeldPips = 1;
                redMageResolutionHoldUntil = now + RedMageResolutionGrace;
            }
            else if (redMagePreviousThree && level >= 80)
            {
                redMageHeldPips = 2;
                redMageResolutionHoldUntil = now + RedMageResolutionGrace;
            }
        }

        redMagePreviousCountdown = 0;
        redMagePreviousThree = filled >= 3;
        return filled == 0 && now < redMageResolutionHoldUntil ? redMageHeldPips : 0;
    }

    private void DrawStacks(ImDrawListPtr drawList, RedMageGaugeSettings settings, int filled, Vector4 stackColor)
    {
        if (!LayoutManager.IsShownNow(RedStackElement))
            return;

        const int count = 3;
        var (pos, size) = LayoutManager.GetRect(RedStackElement.Layout);
        var scale = UiScale.Overlay;
        var gap = GapPixels(settings.GapPx, scale);
        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        var pipWidth = MathF.Floor((size.X - gap * (count - 1)) / count);
        if (pipWidth < 1f || size.Y < 1f)
            return;

        var total = SlotsTotal(count, size.X, gap);
        var left = pos.X + MathF.Round((size.X - total) / 2f);
        var background = ImGui.GetColorU32(settings.BackgroundColor);
        var fill = ImGui.GetColorU32(stackColor);
        var border = ImGui.GetColorU32(settings.BorderColor);

        for (var i = 0; i < count; i++)
        {
            var a = new Vector2(left + SlotAt(i, count, size.X, gap).Offset, pos.Y);
            var b = new Vector2(a.X + SlotAt(i, count, size.X, gap).Width, pos.Y + size.Y);
            if (i < filled)
                BarGradient.Fill(drawList, a, b, fill, rounding, ImDrawFlags.None, left, left + total);
            else
                drawList.AddRectFilled(a, b, background, rounding);
            BorderStyle.BarRect(drawList, a, b, border, rounding, ImDrawFlags.None, thickness);
        }
    }

    // One rounded bar from 0 to 100, with an optional mark at 50 and the number in the middle.
    private void DrawBar(BarGaugeSettings settings, LayoutElement element, byte gaugeValue, int? shownNumber = null, Vector4? flash = null)
    {
        if (!LayoutManager.IsShownNow(element))
            return;

        var drawList = ImGui.GetBackgroundDrawList();
        var scale = UiScale.Overlay;
        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var value = Math.Clamp((int)gaugeValue, 0, 100);
        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));
        var end = pos + size;

        var ready = settings.HighlightWhenReady && value >= 50;
        var color = ready ? settings.ReadyColor : settings.BarColor;

        // The fill changes to the flash color and back, over and over.
        if (flash is { } flashColor)
            color = Vector4.Lerp(color, flashColor, 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 8f));

        drawList.AddRectFilled(pos, end, ImGui.GetColorU32(settings.BackgroundColor), rounding);

        var fillWidth = MathF.Round(size.X * value / 100f);
        if (fillWidth > 0f)
        {
            // Clipped to the bar so the fill keeps the rounded outline of the bar, not its own rounded end.
            drawList.PushClipRect(pos, new Vector2(pos.X + fillWidth, end.Y), true);
            BarGradient.Fill(drawList, pos, end, ImGui.GetColorU32(color), rounding, ImDrawFlags.None, pos.X, pos.X + fillWidth);
            drawList.PopClipRect();
        }

        if (settings.ShowThreshold)
        {
            var x = pos.X + MathF.Round(size.X / 2f);
            drawList.AddLine(new Vector2(x, pos.Y), new Vector2(x, end.Y), ImGui.GetColorU32(settings.ThresholdColor), thickness);
        }

        BorderStyle.BarRect(drawList, pos, end, ImGui.GetColorU32(settings.BorderColor), rounding, ImDrawFlags.None, thickness);

        if (settings.ShowNumber)
        {
            DrawCenteredText(drawList, settings.Text, pos, size, (shownNumber ?? value).ToString());
        }
    }

    // A number on a gauge, placed like every other text: a point of the box, the offsets, size, font and color of the settings.
    private void DrawCenteredText(ImDrawListPtr drawList, FrameTextSettings text, Vector2 pos, Vector2 size, string value)
    {
        QueueText(drawList, value, text, pos, size);
    }

    private void DrawWhiteMage(WhiteMageGaugeSettings settings, WhiteMageGaugeSnapshot gauge)
    {
        var drawList = ImGui.GetBackgroundDrawList();

        // How far the next lily is. The game counts this timer up from 0 to 20 seconds.
        var lilies = Math.Min((int)gauge.Lily, 3);
        var progress = lilies >= 3 ? 0f : Math.Clamp(gauge.LilyTimerMs / LilyIntervalMs, 0f, 1f);

        var blood = gauge.BloodLiliesUnlocked ? Math.Min((int)gauge.BloodLily, 3) : 0;

        // The lilies change colour to say what to do: red when the three blood lilies are there, yellow when the three lilies are (the next one would be wasted).
        var lilyColor = settings.LilyColor;
        if (settings.ColorLiliesWhenBloodFull && blood >= 3)
            lilyColor = settings.LilyBloodFullColor;
        else if (settings.ColorFullLilies && lilies >= 3)
            lilyColor = settings.LilyFullColor;

        var (lilyPos, lilySize) = LayoutManager.GetRect(LilyElement.Layout);
        var lilyShown = gauge.LiliesUnlocked && LayoutManager.IsShownNow(LilyElement);
        var lilyGap = settings.LilyGapPx ?? settings.GapPx;
        if (lilyShown)
            DrawPips(drawList, lilyGap, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, NahjaUI.Core.Ui.Theme.Gold, lilyPos, lilySize, lilies, progress, lilyColor, false);

        if (lilyShown && settings.ShowTimer && lilies < 3 && progress > 0f)
        {
            var secondsLeft = (int)MathF.Ceiling((1f - progress) * LilyIntervalMs / 1000f);
            DrawPipText(drawList, settings.Text, lilyGap, lilyPos, lilySize, lilies, secondsLeft.ToString());
        }

        if (!gauge.BloodLiliesUnlocked || !settings.ShowBloodLilies)
            return;

        // The blood lilies as a number on the lilies.
        if (lilyShown && settings.BloodLilyMode != WhiteMageBloodMode.Pips && !(settings.HideBloodZero && blood == 0))
        {
            // At the maximum the number takes the colour of the option (a copy: the look the user set is not touched).
            var look = settings.BloodText;
            if (blood >= 3 && settings.ColorBloodNumberAtMax)
            {
                look = new NahjaUI.Modules.HudBars.FrameTextSettings
                {
                    Enabled = look.Enabled,
                    Anchor = look.Anchor,
                    OffsetX = look.OffsetX,
                    OffsetY = look.OffsetY,
                    TextSize = look.TextSize,
                    CustomColor = true,
                    Color = settings.BloodNumberMaxColor
                };
            }

            QueueText(drawList, blood.ToString(), look, lilyPos, lilySize);
        }

        // And/or as their own row of pips.
        if (settings.BloodLilyMode == WhiteMageBloodMode.Number || !LayoutManager.IsShownNow(BloodLilyElement))
            return;

        var (bloodPos, bloodSize) = LayoutManager.GetRect(BloodLilyElement.Layout);
        DrawPips(drawList, settings.BloodLilyGapPx ?? settings.GapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, NahjaUI.Core.Ui.Theme.Gold, bloodPos, bloodSize, blood, 0f, settings.BloodLilyColor, false);
    }

    // Three rounded pips side by side, inside the box of the layout element. The first <filled> are full and the next one
    // is filled by <partial> (0 to 1) from the left, like a small bar.
    // Space between pips in screen pixels. A NEGATIVE value overlaps the pips by exactly one border, so the borders of two pips
    // are the same line instead of a double line.
    // A gap that was asked for never disappears: 1 or more logical pixels is at least one screen pixel (at 50 % a gap of 1 would round to 0).
    // Negative overlaps exactly one border; 0 is no gap.
    private static float GapPixels(int gapPx, float scale)
        => gapPx < 0 ? -MathF.Max(1f, MathF.Round(scale)) : gapPx == 0 ? 0f : MathF.Max(1f, MathF.Round(gapPx * scale));

    // The slots of a row (pips, bars) must fill the box EXACTLY, so a row of pips is as wide as a bar of the same size, whatever the
    // gap (a negative one overlaps them) and whether the width divides by the number of slots: the pixels left over by the division go to
    // the slots in the middle first (the middle pip is one pixel wider than the other two).
    private static (float Offset, float Width) SlotAt(int index, int count, float size, float gap)
    {
        var share = MathF.Floor(size - gap * (count - 1));
        var baseWidth = MathF.Floor(share / count);
        var extra = (int)(share - baseWidth * count);

        var offset = 0f;
        var width = 0f;
        for (var i = 0; i <= index; i++)
        {
            var w = baseWidth + (HasExtraPixel(i, count, extra) ? 1f : 0f);
            if (i == index)
                width = w;
            else
                offset += w + gap;
        }

        return (offset, width);
    }

    // Which slots get an extra pixel, keeping the row SYMMETRIC (it looks odd to the eye otherwise): a lone pixel goes to the middle slot (or,
    // with an even number of slots, to the left one of the two in the middle: the only case that cannot be symmetric), and the rest go in
    // pairs to the slots at the ends, outwards first (3 slots with 2 pixels left over: 81 - 80 - 81).
    private static bool HasExtraPixel(int index, int count, int extra)
    {
        if (extra <= 0)
            return false;

        var remaining = extra;
        if (remaining % 2 == 1)
        {
            if (index == (count - 1) / 2)
                return true;

            remaining--;
        }

        var rank = Math.Min(index, count - 1 - index);
        return rank < remaining / 2;
    }

    // The width of the whole row of slots.
    private static float SlotsTotal(int count, float size, float gap) => MathF.Floor(size - gap * (count - 1)) + gap * (count - 1);

    private static void DrawPips(ImDrawListPtr drawList, int gapPx, int roundingPx, Vector4 backgroundColor, Vector4 borderColor, Vector4 glowFrameColor, Vector2 pos, Vector2 size, int filled, float partial, Vector4 color, bool glow)
    {
        const int count = 3;

        var scale = UiScale.Overlay;
        var gap = GapPixels(gapPx, scale);
        var rounding = MathF.Round(roundingPx * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        // Whole pixels, so every pip has the same sharp edges.
        var pipWidth = MathF.Floor((size.X - gap * (count - 1)) / count);
        if (pipWidth < 1f || size.Y < 1f)
            return;

        var total = SlotsTotal(count, size.X, gap);
        var left = pos.X + MathF.Round((size.X - total) / 2f);

        var background = ImGui.GetColorU32(backgroundColor);
        var fill = ImGui.GetColorU32(color);
        var partialFill = ImGui.GetColorU32(Theme.WithAlpha(color, 0.65f));
        var border = ImGui.GetColorU32(borderColor);
        var glowColor = ImGui.GetColorU32(glowFrameColor);

        for (var i = 0; i < count; i++)
        {
            var a = new Vector2(left + SlotAt(i, count, size.X, gap).Offset, pos.Y);
            var b = new Vector2(a.X + SlotAt(i, count, size.X, gap).Width, pos.Y + size.Y);

            drawList.AddRectFilled(a, b, background, rounding);

            if (i < filled)
            {
                BarGradient.Fill(drawList, a, b, fill, rounding, ImDrawFlags.None, left, left + total);
            }
            else if (i == filled && partial > 0f)
            {
                var right = a.X + MathF.Round(SlotAt(i, count, size.X, gap).Width * partial);
                if (right > a.X)
                    drawList.AddRectFilled(a, new Vector2(right, b.Y), partialFill, rounding);
            }

            // When the gauge is full the pip's own border is painted in the frame color.
            BorderStyle.BarRect(drawList, a, b, glow ? glowColor : border, rounding, ImDrawFlags.None, thickness, glow);
        }
    }

    // A short text (the seconds until the next lily) in the middle of one pip.
    private void DrawPipText(ImDrawListPtr drawList, FrameTextSettings textSettings, int gapPx, Vector2 pos, Vector2 size, int pipIndex, string text)
    {
        var scale = UiScale.Overlay;
        var gap = GapPixels(gapPx, scale);
        if (MathF.Floor((size.X - gap * 2f) / 3f) < 1f)
            return;

        var total = SlotsTotal(3, size.X, gap);
        var left = pos.X + MathF.Round((size.X - total) / 2f);
        var (offset, width) = SlotAt(pipIndex, 3, size.X, gap);

        QueueText(drawList, text, textSettings, new Vector2(left + offset, pos.Y), new Vector2(width, size.Y));
    }

    // ---------------------------------------------------------------- healers: Scholar, Astrologian, Sage

    private void DrawScholar(ScholarGaugeSettings settings, ScholarGaugeSnapshot gauge)
    {
        var drawList = ImGui.GetBackgroundDrawList();

        var (flowPos, flowSize) = LayoutManager.GetRect(AetherflowElement.Layout);
        if (LayoutManager.IsShownNow(AetherflowElement))
            DrawPips(drawList, settings.GapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, default, flowPos, flowSize,
                Math.Min((int)gauge.Aetherflow, 3), 0f, settings.AetherflowColor, false);

        // While the Seraph is out the Faerie Gauge is hers: the bar shows the time she has left.
        var seraph = gauge.SeraphMs > 0;
        var fraction = seraph ? gauge.SeraphMs / SeraphMaxMs : gauge.Faerie / 100f;
        var text = seraph ? ((int)MathF.Ceiling(gauge.SeraphMs / 1000f)).ToString() : gauge.Faerie.ToString();
        DrawFillBar(drawList, FaerieElement, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor,
            seraph ? settings.SeraphColor : settings.FaerieColor, fraction, settings.ShowNumber ? text : null, settings.Text);
    }

    private void DrawAstrologian(AstrologianGaugeSettings settings, AstrologianGaugeSnapshot gauge)
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var cardColor = gauge.Umbral ? settings.UmbralColor : settings.AstralColor;

        DrawSlots(drawList, CardsElement, settings.GapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor,
            new Vector4?[] { gauge.Card1 ? cardColor : null, gauge.Card2 ? cardColor : null, gauge.Card3 ? cardColor : null });

        if (!settings.ShowCrown)
            return;

        Vector4? crown = gauge.Crown == 1 ? settings.LordColor : gauge.Crown == 2 ? settings.LadyColor : null;
        DrawSlots(drawList, CrownElement, settings.GapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, new[] { crown });
    }

    private void DrawSage(SageGaugeSettings settings, SageGaugeSnapshot gauge)
    {
        var drawList = ImGui.GetBackgroundDrawList();

        // Like the lilies of the White Mage: the next stack fills over 20 seconds.
        const float intervalMs = 20000f;
        var stacks = Math.Min((int)gauge.Addersgall, 3);
        var progress = stacks >= 3 ? 0f : Math.Clamp(gauge.AddersgallMs / intervalMs, 0f, 1f);

        var (gallPos, gallSize) = LayoutManager.GetRect(AddersgallElement.Layout);
        var gallShown = LayoutManager.IsShownNow(AddersgallElement);
        if (gallShown)
            DrawPips(drawList, settings.GapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, default, gallPos, gallSize,
                stacks, progress, settings.AddersgallColor, false);

        if (gallShown && settings.ShowTimer && stacks < 3 && progress > 0f)
        {
            var secondsLeft = (int)MathF.Ceiling((1f - progress) * intervalMs / 1000f);
            DrawPipText(drawList, settings.Text, settings.GapPx, gallPos, gallSize, stacks, secondsLeft.ToString());
        }

        if (!settings.ShowAddersting || !LayoutManager.IsShownNow(AdderstingElement))
            return;

        var (stingPos, stingSize) = LayoutManager.GetRect(AdderstingElement.Layout);
        DrawPips(drawList, settings.GapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, default, stingPos, stingSize,
            Math.Min((int)gauge.Addersting, 3), 0f, settings.AdderstingColor, false);
    }

    // Slots side by side inside the box of the element; a slot with a colour is full, one without is empty.
    private static void DrawSlots(ImDrawListPtr drawList, LayoutElement element, int gapPx, int roundingPx, Vector4 backgroundColor, Vector4 borderColor, Vector4?[] slots)
    {
        if (!LayoutManager.IsShownNow(element))
            return;

        var (pos, size) = LayoutManager.GetRect(element.Layout);
        var scale = UiScale.Overlay;
        var gap = GapPixels(gapPx, scale);
        var rounding = MathF.Round(roundingPx * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        var width = MathF.Floor((size.X - gap * (slots.Length - 1)) / slots.Length);
        if (width < 1f || size.Y < 1f)
            return;

        var total = SlotsTotal(slots.Length, size.X, gap);
        var left = pos.X + MathF.Round((size.X - total) / 2f);
        var background = ImGui.GetColorU32(backgroundColor);
        var border = ImGui.GetColorU32(borderColor);

        for (var i = 0; i < slots.Length; i++)
        {
            var a = new Vector2(left + SlotAt(i, slots.Length, size.X, gap).Offset, pos.Y);
            var b = new Vector2(a.X + SlotAt(i, slots.Length, size.X, gap).Width, pos.Y + size.Y);
            if (slots[i] is { } color)
                BarGradient.Fill(drawList, a, b, ImGui.GetColorU32(color), rounding, ImDrawFlags.None, left, left + total);
            else
                drawList.AddRectFilled(a, b, background, rounding);
            BorderStyle.BarRect(drawList, a, b, border, rounding, ImDrawFlags.None, thickness);
        }
    }

    // One rounded bar filled from the left (0 to 1), with an optional text on it.
    private void DrawFillBar(ImDrawListPtr drawList, LayoutElement element, int roundingPx, Vector4 backgroundColor, Vector4 borderColor, Vector4 color, float fraction, string? text, FrameTextSettings textSettings)
    {
        if (!LayoutManager.IsShownNow(element))
            return;

        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var scale = UiScale.Overlay;
        var rounding = MathF.Round(roundingPx * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));
        var end = pos + size;

        drawList.AddRectFilled(pos, end, ImGui.GetColorU32(backgroundColor), rounding);

        var fillWidth = MathF.Round(size.X * Math.Clamp(fraction, 0f, 1f));
        if (fillWidth > 0f)
        {
            drawList.PushClipRect(pos, new Vector2(pos.X + fillWidth, end.Y), true);
            BarGradient.Fill(drawList, pos, end, ImGui.GetColorU32(color), rounding, ImDrawFlags.None, pos.X, pos.X + fillWidth);
            drawList.PopClipRect();
        }

        BorderStyle.BarRect(drawList, pos, end, ImGui.GetColorU32(borderColor), rounding, ImDrawFlags.None, thickness);

        if (text is not null)
            QueueText(drawList, text, textSettings, pos, size);
    }
}
