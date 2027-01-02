using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Newtonsoft.Json;
using NahjaUI.Core.Ui;

namespace NahjaUI.Core.Layout;

/// <summary>An element that can be positioned: a module registers one of these for each thing it draws.</summary>
internal sealed class LayoutElement
{
    public LayoutElement(string id, string name, ElementLayout defaults, ElementLayout layout)
    {
        Id = id;
        Name = name;
        Defaults = defaults;
        Layout = layout;
    }

    public string Id { get; }
    public string Name { get; set; }
    public ElementLayout Defaults { get; }

    /// <summary>
    /// True when something else (a tracker group) decides where this element is.
    /// Such elements keep their size but cannot be moved, so unlock mode and the Layout page skip them.
    /// </summary>
    public bool IsManaged { get; set; }

    /// <summary>
    /// True when the element belongs to something that does not apply right now (a tracker or gauge of another job).
    /// Hidden elements are left out of unlock mode and the Layout page, so only what you can use is shown.
    /// Their saved position is kept.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>
    /// Set every frame by a module that does not draw this element at the moment (a gauge row the job has not learned yet) so the column keeps its shape:
    /// whatever hangs from a collapsed element takes the place of its parent (it is attached where the parent was attached, with the same anchors and offsets).
    /// </summary>
    public bool Collapsed { get; set; }

    /// <summary>
    /// Set every frame by a module whose drawn area is not the same as its layout box (a tracker group: the box that
    /// unlock mode shows is the whole area covered by its icons). Physical pixels. Null means "use the layout".
    /// </summary>
    public (Vector2 Pos, Vector2 Size)? DisplayRect { get; set; }

    /// <summary>Extra options of this element, drawn in the panel that unlock mode shows under the X and Y fields (null = none).</summary>
    public Action? DrawOptions { get; set; }

    /// <summary>
    /// The elements with the same name here share one position between jobs (the Rotation row of every job, for example):
    /// it is set once and each job shows it. Null = the element has a position of its own.
    /// </summary>
    public string? PositionGroup { get; set; }

    /// <summary>True when only the place (anchors and offsets) is shared between jobs and the size stays the element's own (tracker groups).</summary>
    public bool PlacementOnly { get; set; }

    /// <summary>True when the module decides the size of the element every frame (the status effects, from their icon settings), so unlock mode does not offer width/height fields.</summary>
    public bool SizeIsAutomatic { get; set; }

    /// <summary>True when the module decides the height of the element every frame (a list that is as tall as what it holds) but the width is the user's: unlock mode offers only the width field.</summary>
    public bool HeightIsAutomatic { get; set; }

    /// <summary>True when the element has its own common position in PvP (the progress bars: PvP has another column of bars).</summary>
    public bool SeparatePvp { get; set; }

    /// <summary>The saved, editable layout (it lives inside the plugin configuration).</summary>
    public ElementLayout Layout { get; }

    /// <summary>Back to the default place (what it is attached to, anchors and offsets). The size is chosen in the page of each element, so it is not touched.</summary>
    public void ResetToDefaults()
    {
        Layout.AttachTo = Defaults.AttachTo;
        Layout.ScreenAnchor = Defaults.ScreenAnchor;
        Layout.SelfAnchor = Defaults.SelfAnchor;
        Layout.OffsetX = Defaults.OffsetX;
        Layout.OffsetY = Defaults.OffsetY;
    }
}

/// <summary>
/// Keeps the list of positionable elements and turns an <see cref="ElementLayout"/> into
/// an exact rectangle on the screen.
/// </summary>
internal sealed class LayoutManager
{
    private readonly Configuration config;
    private readonly List<LayoutElement> elements = new();

    public LayoutManager(Configuration config)
    {
        this.config = config;
        Current = this;
    }

    // The manager in use: positions are worked out by a static method that may need the element another one is attached to.
    private static LayoutManager? Current { get; set; }

    // How many attachments are being followed (an element attached to one attached to it would never end).
    private static int attachDepth;

    public IReadOnlyList<LayoutElement> Elements => elements;

    /// <summary>The elements the user can move by hand (those not placed by a group and not belonging to another job).</summary>
    public IReadOnlyList<LayoutElement> Positionable => elements.Where(e => !e.IsManaged && !e.IsHidden).ToList();

    /// <summary>True while the user is moving elements around.</summary>
    public bool UnlockMode
    {
        get => unlockMode;
        set
        {
            unlockMode = value;
            if (!value)
            {
                UnlockJobId = 0;
                UnlockPvp = false;
            }
        }
    }

    private bool unlockMode;

    /// <summary>
    /// The job whose elements unlock mode shows, when it was started from the Jobs page with another job picked than the one being played
    /// (0: the job being played). It goes back to 0 when unlock mode ends.
    /// </summary>
    public uint UnlockJobId { get; set; }

    /// <summary>With <see cref="UnlockJobId"/>: the elements to place are the ones of PvP (true) or of PvE (false), whatever the player is doing now.</summary>
    public bool UnlockPvp { get; set; }

    /// <summary>Whether unlock mode shows the PvP elements (true) or the PvE ones (false): what the "Show PvE / PvP elements" buttons chose, or else what the player is doing (<paramref name="actualPvp"/>).</summary>
    public bool ViewPvp(bool actualPvp) => UnlockMode && UnlockJobId != 0 ? UnlockPvp : actualPvp;

    /// <summary>
    /// Unlock mode shows the elements of PvE or of PvP, whatever the player is doing. It uses the same switch as the Jobs page: the job being played
    /// (or the one already picked there) with the mode asked for. When that is what is being played, the switch goes back to its normal state.
    /// </summary>
    public void SetUnlockView(bool pvp, uint playedJob, bool actualPvp)
    {
        if (UnlockJobId == 0)
        {
            if (pvp == actualPvp || playedJob == 0)
                return;

            UnlockJobId = playedJob;
        }

        UnlockPvp = pvp;
    }

    // The positions and sizes as they were when unlock mode started (as text), to know if something changed and to go back to them.
    private string? unlockSnapshot;

    /// <summary>True while the unlock bar asks whether to save the changes (the user pressed Done and something had changed).</summary>
    public bool ConfirmExitPending { get; set; }

    private sealed class LayoutSnapshot
    {
        public Dictionary<string, ElementLayout> Layouts { get; set; } = new();
        public Dictionary<string, Dictionary<uint, ElementLayout>> CommonLayouts { get; set; } = new();
        public Dictionary<string, Dictionary<uint, ElementLayout>> JobLayouts { get; set; } = new();
    }

    private string SerializeLayouts()
        => JsonConvert.SerializeObject(new LayoutSnapshot { Layouts = config.Layouts, CommonLayouts = config.CommonLayouts, JobLayouts = config.JobLayouts });

    /// <summary>Remembers how everything is placed right now. Called when unlock mode starts.</summary>
    public void TakeUnlockSnapshot()
    {
        unlockSnapshot = SerializeLayouts();
        ConfirmExitPending = false;
    }

    /// <summary>True when something was moved or resized since unlock mode started.</summary>
    public bool HasUnsavedChanges => unlockSnapshot is not null && SerializeLayouts() != unlockSnapshot;

    /// <summary>Leaves unlock mode. When something changed, it asks first (see <see cref="ConfirmExitPending"/>).</summary>
    public void RequestExitUnlock()
    {
        if (!UnlockMode)
            return;

        if (HasUnsavedChanges)
            ConfirmExitPending = true;
        else
            UnlockMode = false;
    }

    /// <summary>Keeps the changes (the plugin saves them) and leaves unlock mode.</summary>
    public void SaveAndExit()
    {
        unlockSnapshot = null;
        ConfirmExitPending = false;
        UnlockMode = false;
    }

    /// <summary>Puts every position and size back as it was when unlock mode started, and leaves unlock mode.</summary>
    public void DiscardAndExit()
    {
        if (unlockSnapshot is not null)
        {
            var saved = JsonConvert.DeserializeObject<LayoutSnapshot>(unlockSnapshot);
            if (saved is not null)
            {
                // The layout objects are changed in place: the elements keep pointing at them.
                foreach (var (id, layout) in saved.Layouts)
                {
                    if (config.Layouts.TryGetValue(id, out var live))
                    {
                        live.CopyPositionFrom(layout);
                        live.Locked = layout.Locked;
                        live.ShowInCombat = layout.ShowInCombat;
                        live.ShowWithWeapon = layout.ShowWithWeapon;
                    }
                    else
                    {
                        config.Layouts[id] = layout;
                    }
                }

                config.CommonLayouts.Clear();
                foreach (var (id, jobs) in saved.CommonLayouts)
                    config.CommonLayouts[id] = jobs;

                config.JobLayouts.Clear();
                foreach (var (id, jobs) in saved.JobLayouts)
                    config.JobLayouts[id] = jobs;
            }
        }

        unlockSnapshot = null;
        ConfirmExitPending = false;
        UnlockMode = false;
    }

    public string? SelectedId { get; set; }

    /// <summary>Set by the Layout page every frame it is shown: the element selected there is then drawn with sample values even if it has nothing to show.</summary>
    public void MarkLayoutPageOpen() => layoutPageFrame = ImGui.GetFrameCount();

    private int layoutPageFrame = -10;

    /// <summary>Is this element the one selected in the Layout page (open right now)? Its module then shows a sample of it, so it can be moved.</summary>
    public bool IsPreviewing(string id)
    {
        if (SelectedId is null || ImGui.GetFrameCount() - layoutPageFrame > 1)
            return false;

        // The selected element, and the ones it is attached to (and those to which they are attached): the position only makes sense if they are seen too.
        var current = SelectedId;
        for (var step = 0; current is not null && step < 8; step++)
        {
            if (current == id)
                return true;

            current = elements.Find(e => e.Id == current)?.Layout.AttachTo;
        }

        return false;
    }

    /// <summary>Gives the general situation (combat, weapon). Set by the plugin once the game data exists.</summary>
    public Func<NahjaUI.Game.ContextSnapshot>? ContextSource { get; set; }

    /// <summary>
    /// Do the "show when" conditions of this element allow drawing it right now? While you move elements (unlock mode) or
    /// edit one on the Layout page it is always shown, so it can be placed.
    /// </summary>
    public bool IsShown(LayoutElement element, bool preview) => preview || IsShown(element);

    /// <summary>
    /// The same, for a module that is showing a preview of itself right now (the page of the menu is open and the player is not in combat):
    /// the conditions are ignored then, so the element can always be placed and adjusted.
    /// </summary>
    public bool IsShown(LayoutElement element)
    {
        var data = element.Layout;
        if (data.HasNoCondition || UnlockMode || IsPreviewing(element.Id))
            return true;

        var context = ContextSource?.Invoke();
        if (context is null)
            return true;

        if (data.ShowInCombat == ShowCombat.InCombat && !context.InCombat)
            return false;

        if (data.ShowInCombat == ShowCombat.OutOfCombat && context.InCombat)
            return false;

        if (data.ShowWithWeapon == ShowWeapon.Drawn && !context.WeaponDrawn)
            return false;

        if (data.ShowWithWeapon == ShowWeapon.Sheathed && context.WeaponDrawn)
            return false;

        return true;
    }

    /// <summary>Like <see cref="IsShown"/>, for code that has no reference to the manager (static drawing helpers).</summary>
    public static bool IsShownNow(LayoutElement element) => PreviewNow || (Current?.IsShown(element) ?? true);

    /// <summary>
    /// True while a module draws the preview of its page of the menu (set by that module around its drawing): the "show when" conditions
    /// are ignored then, also for static drawing helpers that have no reference to the manager.
    /// </summary>
    public static bool PreviewNow { get; set; }

    /// <summary>The label of an option, for the combo boxes.</summary>
    public static string Label(ShowCombat value) => value switch
    {
        ShowCombat.InCombat => "Only in combat",
        ShowCombat.OutOfCombat => "Only out of combat",
        _ => "Always"
    };

    public static string Label(ShowWeapon value) => value switch
    {
        ShowWeapon.Drawn => "Only with the weapon drawn",
        ShowWeapon.Sheathed => "Only with the weapon sheathed",
        _ => "Always"
    };

    public LayoutElement? SelectedElement =>
        SelectedId is null ? null : elements.Find(e => e.Id == SelectedId);

    /// <summary>
    /// Adds an element. If the user already has a saved position for this id it is used,
    /// otherwise a copy of <paramref name="defaults"/> is stored in the configuration.
    /// </summary>
    public LayoutElement Register(string id, string name, ElementLayout defaults)
    {
        if (!config.Layouts.TryGetValue(id, out var saved))
        {
            saved = defaults.Clone();
            config.Layouts[id] = saved;
        }

        var element = new LayoutElement(id, name, defaults, saved);
        elements.Add(element);
        return element;
    }

    /// <summary>Removes an element from the list but keeps its saved position (used when trackers are reloaded).</summary>
    public void Detach(string id)
    {
        elements.RemoveAll(e => e.Id == id);
        loadedFrom.Remove(id);

        if (SelectedId == id)
            SelectedId = null;
    }

    /// <summary>Removes an element and forgets its saved position (used when a tracker is deleted).</summary>
    public void Unregister(string id)
    {
        var element = elements.Find(e => e.Id == id);
        elements.RemoveAll(e => e.Id == id);
        config.Layouts.Remove(id);
        config.JobLayouts.Remove(id);
        loadedFrom.Remove(id);

        // The position a whole kind of group shares stays: other jobs still use it.
        if (element?.PositionGroup is null)
            config.CommonLayouts.Remove(id);

        if (SelectedId == id)
            SelectedId = null;
    }

    // ---------------------------------------------------------------- one position for every job, and a different one for a job

    /// <summary>A position that belongs to a job is saved under a key: the job id, and for PvP (elements with their own PvP position) the job id plus this number.</summary>
    public const uint PvpKeyOffset = 1000;

    // The layout each element currently shows (the common position or the one of the job), to know when it has to change.
    private readonly Dictionary<string, ElementLayout> loadedFrom = new();

    /// <summary>The job being played (0 when not known) and whether it is in PvP.</summary>
    public uint CurrentJob { get; private set; }

    public bool InPvp { get; private set; }

    /// <summary>The key of the job's own position for this element now: the job, or the job in PvP for the elements with their own PvP column.</summary>
    public uint KeyFor(LayoutElement element) => CurrentJob != 0 && element.SeparatePvp && InPvp ? CurrentJob + PvpKeyOffset : CurrentJob;

    // 0 = the common position of PvE, PvpKeyOffset = the common position of PvP (only for the elements with their own).
    private uint CommonKeyFor(LayoutElement element) => element.SeparatePvp && InPvp ? PvpKeyOffset : 0;

    private static string CommonId(LayoutElement element) => element.PositionGroup ?? element.Id;

    /// <summary>True when the job being played has its own position for this element (in this zone, for the elements that tell PvP apart).</summary>
    public bool HasOwnPosition(LayoutElement element) =>
        CurrentJob != 0 && config.JobLayouts.TryGetValue(element.Id, out var own) && own.ContainsKey(KeyFor(element));

    /// <summary>True when some job has its own position for this element.</summary>
    public bool HasAnyOwnPosition(string id) => config.JobLayouts.TryGetValue(id, out var own) && own.Count > 0;

    /// <summary>The other jobs that have their own position for this element (in this zone, for the elements that tell PvP apart), by job id.</summary>
    public List<uint> OtherJobsWithOwnPosition(LayoutElement element)
    {
        var result = new List<uint>();
        if (CurrentJob == 0 || !config.JobLayouts.TryGetValue(element.Id, out var own))
            return result;

        var offset = element.SeparatePvp && InPvp ? PvpKeyOffset : 0u;
        foreach (var key in own.Keys)
        {
            var isPvpKey = key >= PvpKeyOffset;
            if (isPvpKey != (offset != 0))
                continue;

            var job = key - offset;
            if (job != CurrentJob)
                result.Add(job);
        }

        result.Sort();
        return result;
    }

    /// <summary>Gives the job being edited the position that another job has for this element (the job gets its own position if it had none).</summary>
    public void CopyPositionFromJob(LayoutElement element, uint fromJob)
    {
        if (CurrentJob == 0 || !config.JobLayouts.TryGetValue(element.Id, out var own))
            return;

        var offset = element.SeparatePvp && InPvp ? PvpKeyOffset : 0u;
        if (!own.TryGetValue(fromJob + offset, out var source))
            return;

        if (!HasOwnPosition(element))
            SetOwnPosition(element, true);

        // The next SyncJob saves what is shown into the job's own position.
        Show(element, source);
    }

    /// <summary>Drops the own position (PvE) that a job has for an element, so that the job follows the common one.</summary>
    public void ClearOwnPosition(LayoutElement element, uint jobId)
    {
        if (config.JobLayouts.TryGetValue(element.Id, out var own))
        {
            own.Remove(jobId);
            if (own.Count == 0)
                config.JobLayouts.Remove(element.Id);
        }

        loadedFrom.Remove(element.Id);
    }

    /// <summary>
    /// Turns the own position of the job being played on or off. On: the job starts from what is shown now. Off: the job goes back to the common position.
    /// </summary>
    public void SetOwnPosition(LayoutElement element, bool on)
    {
        if (CurrentJob == 0)
            return;

        var key = KeyFor(element);

        if (!on)
        {
            if (config.JobLayouts.TryGetValue(element.Id, out var existing))
            {
                existing.Remove(key);
                if (existing.Count == 0)
                    config.JobLayouts.Remove(element.Id);
            }

            loadedFrom.Remove(element.Id);
            return;
        }

        EnsureCommon(element);

        if (!config.JobLayouts.TryGetValue(element.Id, out var own))
        {
            own = new Dictionary<uint, ElementLayout>();
            config.JobLayouts[element.Id] = own;
        }

        var layout = element.Layout.Clone();
        own[key] = layout;
        loadedFrom[element.Id] = layout;
    }

    // The common positions of an element: the one it shows now, saved the first time it is needed.
    private Dictionary<uint, ElementLayout> EnsureCommon(LayoutElement element)
    {
        var id = CommonId(element);
        if (!config.CommonLayouts.TryGetValue(id, out var common))
        {
            common = new Dictionary<uint, ElementLayout> { [0] = element.Layout.Clone() };
            config.CommonLayouts[id] = common;
        }

        return common;
    }

    private static bool SamePlace(ElementLayout a, ElementLayout b) =>
        a.AttachTo == b.AttachTo && a.ScreenAnchor == b.ScreenAnchor && a.SelfAnchor == b.SelfAnchor && a.OffsetX == b.OffsetX && a.OffsetY == b.OffsetY;

    private static void CopyPlace(ElementLayout from, ElementLayout to)
    {
        to.AttachTo = from.AttachTo;
        to.ScreenAnchor = from.ScreenAnchor;
        to.SelfAnchor = from.SelfAnchor;
        to.OffsetX = from.OffsetX;
        to.OffsetY = from.OffsetY;
    }

    private static void Show(LayoutElement element, ElementLayout source)
    {
        if (element.PlacementOnly)
            CopyPlace(source, element.Layout);
        else
            element.Layout.CopyPositionFrom(source);
    }

    private static void Save(LayoutElement element, ElementLayout target)
    {
        if (element.PlacementOnly)
            CopyPlace(element.Layout, target);
        else
            target.CopyPositionFrom(element.Layout);
    }

    /// <summary>
    /// Places an element for a job from a preset (the job setup). <paramref name="forCommon"/> draws the common place (a column without job
    /// gauges), <paramref name="forJob"/> the place for this job. The common position is set only while it is still where the element
    /// starts (or missing, in PvP). If it is the one of the preset, a job whose place is different (it has gauges) gets its own position.
    /// A common position the user placed is left alone, unless <paramref name="force"/> is set.
    /// </summary>
    public void PlaceForJob(LayoutElement element, uint jobId, bool pvp, Action<ElementLayout> forCommon, Action<ElementLayout> forJob, bool force = false)
    {
        var common = EnsureCommon(element);
        var separate = pvp && element.SeparatePvp;
        var commonKey = separate ? PvpKeyOffset : 0u;
        var jobKey = separate ? jobId + PvpKeyOffset : jobId;

        var presetCommon = common[0].Clone();
        forCommon(presetCommon);

        if (!common.TryGetValue(commonKey, out var commonLayout))
        {
            commonLayout = presetCommon.Clone();
            common[commonKey] = commonLayout;
        }
        else if (force || (!separate && SamePlace(commonLayout, element.Defaults)))
        {
            // Never moved (or force: the default settings of a new install): the preset's column becomes the common one (with the size the preset gives it).
            commonLayout.CopyPositionFrom(presetCommon);
        }

        if (SamePlace(commonLayout, presetCommon))
        {
            var wanted = commonLayout.Clone();
            forJob(wanted);

            if (SamePlace(wanted, commonLayout))
            {
                if (config.JobLayouts.TryGetValue(element.Id, out var existing))
                {
                    existing.Remove(jobKey);
                    if (existing.Count == 0)
                        config.JobLayouts.Remove(element.Id);
                }
            }
            else
            {
                if (!config.JobLayouts.TryGetValue(element.Id, out var own))
                {
                    own = new Dictionary<uint, ElementLayout>();
                    config.JobLayouts[element.Id] = own;
                }

                own[jobKey] = wanted;
            }
        }

        // Shown again from the saved positions on the next frame.
        loadedFrom.Remove(element.Id);
    }

    /// <summary>
    /// Places an element of the standard column for ONE job only (the cast bar, the MP bar... hang from a different element in each job).
    /// The size is the one of the common layout; only the place (what it hangs from, anchors, offsets) is written by <paramref name="place"/>.
    /// </summary>
    public void PlaceOnlyForJob(LayoutElement element, uint jobId, Action<ElementLayout> place)
    {
        var common = EnsureCommon(element);
        var wanted = common[0].Clone();
        place(wanted);

        if (!config.JobLayouts.TryGetValue(element.Id, out var own))
        {
            own = new Dictionary<uint, ElementLayout>();
            config.JobLayouts[element.Id] = own;
        }

        own[jobId] = wanted;
        loadedFrom.Remove(element.Id);
    }

    /// <summary>
    /// Places an element of the standard column for EVERY job (Rotation, CDs...). The common place is written only when nothing was saved
    /// yet, when it is still the place the element started with, or when it is the old fixed place of the first presets (hung from nothing and
    /// anchored by its top). A place the user chose stays, unless <paramref name="force"/> is set (the default settings of a new install). The job's own place, if it had one, is dropped: it follows the common one.
    /// </summary>
    public void PlaceForAllJobs(LayoutElement element, uint jobId, Action<ElementLayout> place, bool force = false)
    {
        var existed = config.CommonLayouts.ContainsKey(CommonId(element));
        var common = EnsureCommon(element);
        var layout = common[0];

        if (force || !existed || SamePlace(layout, element.Defaults) || (layout.AttachTo is null && layout.SelfAnchor == AnchorPoint.Top))
            place(layout);

        if (config.JobLayouts.TryGetValue(element.Id, out var own))
        {
            own.Remove(jobId);
            if (own.Count == 0)
                config.JobLayouts.Remove(element.Id);
        }

        loadedFrom.Remove(element.Id);
    }

    /// <summary>
    /// Call once per frame with the job being played (0 when not known) and whether it is in PvP. Every element shows the position of the
    /// job if the job has its own, and the common one otherwise; what is moved or edited is saved in the position that is shown.
    /// </summary>
    public void SyncJob(uint jobId, bool pvp)
    {
        CurrentJob = jobId;
        InPvp = pvp;

        if (jobId == 0)
            return;

        foreach (var element in elements)
        {
            if (element.IsManaged)
                continue;

            config.JobLayouts.TryGetValue(element.Id, out var own);

            ElementLayout source;
            if (own is not null && own.TryGetValue(KeyFor(element), out var ownLayout))
            {
                source = ownLayout;
                EnsureCommon(element);
            }
            else
            {
                // Only the elements that can differ from one job or zone to the next keep a common position apart from the layout.
                if (own is null && element.PositionGroup is null && !element.SeparatePvp && !config.CommonLayouts.ContainsKey(element.Id))
                {
                    loadedFrom.Remove(element.Id);
                    continue;
                }

                var common = EnsureCommon(element);
                var commonKey = CommonKeyFor(element);
                if (!common.TryGetValue(commonKey, out var commonLayout))
                {
                    // PvP starts from where PvE is.
                    commonLayout = common[0].Clone();
                    common[commonKey] = commonLayout;
                }

                source = commonLayout;
            }

            if (!loadedFrom.TryGetValue(element.Id, out var loaded) || !ReferenceEquals(loaded, source))
            {
                Show(element, source);
                loadedFrom[element.Id] = source;
            }
            else if (element.IsHidden)
            {
                // What belongs to another job is only shown (a group shared by the jobs is changed by the one that is in use).
                Show(element, source);
            }
            else
            {
                Save(element, source);
            }
        }
    }

    /// <summary>The box unlock mode draws for an element: its display rect if the module gave one, else its layout box.</summary>
    public static (Vector2 Pos, Vector2 Size) GetDisplayRect(LayoutElement element) =>
        element.DisplayRect ?? GetRect(element.Layout);

    /// <summary>
    /// Final position and size in physical screen pixels, rounded to whole pixels
    /// so edges and text stay sharp.
    /// </summary>
    /// <summary>
    /// A layout attached to a collapsed element (not drawn right now) is attached where that element was: it takes its anchors and offsets, so the
    /// column closes the gap. It goes up the chain while the parents are collapsed. The saved layout is not changed.
    /// </summary>
    private static ElementLayout InheritFromCollapsed(ElementLayout layout)
    {
        if (Current is null || !Current.config.CollapseHiddenAnchors || string.IsNullOrEmpty(layout.AttachTo))
            return layout;

        for (var step = 0; step < 8 && !string.IsNullOrEmpty(layout.AttachTo); step++)
        {
            var parent = Current.elements.Find(e => e.Id == layout.AttachTo);
            if (parent is null || !parent.Collapsed || ReferenceEquals(parent.Layout, layout))
                break;

            var inherited = layout.Clone();
            inherited.AttachTo = parent.Layout.AttachTo;
            inherited.ScreenAnchor = parent.Layout.ScreenAnchor;
            inherited.SelfAnchor = parent.Layout.SelfAnchor;
            inherited.OffsetX = parent.Layout.OffsetX;
            inherited.OffsetY = parent.Layout.OffsetY;
            layout = inherited;
        }

        return layout;
    }

    /// <summary>The point of the screen (or of the element it is attached to) the anchors of a layout are measured from, in physical pixels.</summary>
    private static Vector2 AnchorScreenPoint(ElementLayout layout)
    {
        var viewport = ImGui.GetMainViewport();

        var screenPoint = viewport.Pos + viewport.Size * layout.ScreenAnchor.Fraction();

        // Attached to another element: the anchor point is a point of that element.
        if (!string.IsNullOrEmpty(layout.AttachTo) && Current is not null && attachDepth < 8)
        {
            var parent = Current.elements.Find(e => e.Id == layout.AttachTo);
            if (parent is not null && !ReferenceEquals(parent.Layout, layout))
            {
                attachDepth++;
                try
                {
                    var (parentPos, parentSize) = GetDisplayRect(parent);
                    screenPoint = parentPos + parentSize * layout.ScreenAnchor.Fraction();
                }
                finally
                {
                    attachDepth--;
                }
            }
        }

        return screenPoint;
    }

    /// <summary>
    /// Where the top-left corner of a box of the given size goes (physical pixels), when the anchors apply to that whole box and not to
    /// the size saved in the layout. Lists (party, alliance, enmity) use it, so "Center" or "Bottom" in the element anchor centers or
    /// ends the whole list and not just its first row.
    /// </summary>
    public static Vector2 GetBoxPos(ElementLayout layout, Vector2 boxSize)
    {
        layout = InheritFromCollapsed(layout);
        var pos = AnchorScreenPoint(layout) + new Vector2(layout.OffsetX, layout.OffsetY) * UiScale.Overlay - boxSize * layout.SelfAnchor.Fraction();
        return new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));
    }

    /// <summary>
    /// Moves the offsets an element is going to get the least needed so the whole box of the element stays inside the screen
    /// (a box bigger than the screen keeps its top-left corner in). Nobody can lose an element out of the screen.
    /// </summary>
    public static void KeepOnScreen(LayoutElement element, ref float offsetX, ref float offsetY, bool layoutBox = false)
    {
        var scale = UiScale.Overlay;
        var viewport = ImGui.GetMainViewport();
        var data = element.Layout;

        // layoutBox: the box of the layout itself, worked out now. The display rect of a group is the one of the last frame (and empty when it shows nothing).
        var (pos, size) = layoutBox ? GetRect(data) : GetDisplayRect(element);
        pos += new Vector2(offsetX - data.OffsetX, offsetY - data.OffsetY) * scale;

        var min = viewport.Pos;
        var max = viewport.Pos + viewport.Size - size;
        max = Vector2.Max(min, max);

        var shiftX = pos.X < min.X ? min.X - pos.X : (pos.X > max.X ? max.X - pos.X : 0f);
        var shiftY = pos.Y < min.Y ? min.Y - pos.Y : (pos.Y > max.Y ? max.Y - pos.Y : 0f);

        // Rounded away from zero, so the box ends inside and not a pixel out.
        if (shiftX != 0f)
            offsetX += shiftX > 0f ? MathF.Ceiling(shiftX / scale) : MathF.Floor(shiftX / scale);

        if (shiftY != 0f)
            offsetY += shiftY > 0f ? MathF.Ceiling(shiftY / scale) : MathF.Floor(shiftY / scale);
    }

    /// <summary>Called when the manager changed a position by itself (so it is saved).</summary>
    public Action? Changed { get; set; }

    private int keepFrame;

    /// <summary>
    /// Every few frames: an element whose box (a tracker group: the whole area of its icons) is partly outside the screen is moved back the least needed.
    /// Nothing can stay out of the screen, whatever way it got there (a position saved with another resolution, a group that was renamed or merged,
    /// something attached to an element that is gone): the edge of the screen is the limit.
    /// </summary>
    public void KeepAllOnScreen()
    {
        if (++keepFrame < 10)
            return;

        keepFrame = 0;

        var viewport = ImGui.GetMainViewport();
        if (viewport.Size.X < 64f || viewport.Size.Y < 64f)
            return;

        var moved = RepairBrokenAttachments();

        // Offsets further away than this (in logical pixels) are never a real place: the correction below never goes there.
        var limit = MathF.Max(viewport.Size.X, viewport.Size.Y) * 2f / MathF.Max(UiScale.Overlay, 0.1f);

        foreach (var element in elements)
        {
            if (element.IsManaged || element.IsHidden)
                continue;

            // An element hung from another one is placed by that one: its offsets are only the distance to it. The limit works on what hangs from the
            // screen; correcting the others (whose parent can be a group that shows nothing, or one that moved in the last frame) shifted whole columns sideways.
            if (!string.IsNullOrEmpty(element.Layout.AttachTo) && elements.Exists(e => e.Id == element.Layout.AttachTo))
            {
                keepCorrected.Remove(element.Id);
                continue;
            }

            var x = element.Layout.OffsetX;
            var y = element.Layout.OffsetY;
            KeepOnScreen(element, ref x, ref y, true);

            if (x == element.Layout.OffsetX && y == element.Layout.OffsetY)
            {
                keepCorrected.Remove(element.Id);
                continue;
            }

            // The box an element draws can be the one of the last frame (a tracker group): if it has not changed since the last correction,
            // the correction did not arrive yet (or the box is not redrawn), and correcting again would add the same shift again and again.
            var shown = GetRect(element.Layout).Pos;
            if (keepCorrected.TryGetValue(element.Id, out var last) && last == shown)
                continue;

            if (!float.IsFinite(x) || !float.IsFinite(y) || MathF.Abs(x) > limit || MathF.Abs(y) > limit)
                continue;

            keepCorrected[element.Id] = shown;
            element.Layout.OffsetX = x;
            element.Layout.OffsetY = y;
            moved = true;
        }

        if (moved)
            Changed?.Invoke();
    }

    // The rect each element had when it was last corrected (see KeepAllOnScreen).
    private readonly Dictionary<string, Vector2> keepCorrected = new();

    /// <summary>
    /// Fixes what would send the screen limit out of control: an offset that is not a number or is absurdly far (put back to 0), and elements attached
    /// in a circle (A hangs from B and B from A, however long the loop): the one that closes the loop goes back to the middle of the screen.
    /// Returns true when something changed.
    /// </summary>
    private bool RepairBrokenAttachments()
    {
        var changed = false;
        foreach (var element in elements)
        {
            var layout = element.Layout;
            if (!float.IsFinite(layout.OffsetX) || MathF.Abs(layout.OffsetX) > 20000f)
            {
                layout.OffsetX = 0f;
                changed = true;
            }

            if (!float.IsFinite(layout.OffsetY) || MathF.Abs(layout.OffsetY) > 20000f)
            {
                layout.OffsetY = 0f;
                changed = true;
            }
        }

        foreach (var start in elements)
        {
            var visited = new HashSet<string> { start.Id };
            var current = start;
            while (!string.IsNullOrEmpty(current.Layout.AttachTo))
            {
                var parent = elements.Find(e => e.Id == current.Layout.AttachTo);
                if (parent is null)
                {
                    // A gauge hung from another gauge that does not exist any more (a bar that was removed in an update): it goes back to its default
                    // place instead of staying attached to nothing, which can leave it out of sight. Other elements (tracker groups, which can be
                    // switched off) are left as they are.
                    if (current.Id.StartsWith("gauge.", StringComparison.Ordinal) && current.Layout.AttachTo!.StartsWith("gauge.", StringComparison.Ordinal))
                    {
                        current.ResetToDefaults();
                        if (!string.IsNullOrEmpty(current.Layout.AttachTo) && elements.Find(e => e.Id == current.Layout.AttachTo) is null)
                            current.Layout.AttachTo = null;

                        changed = true;
                    }

                    break;
                }

                if (!visited.Add(parent.Id))
                {
                    // `current` hangs from an element that is already in the chain: the loop is closed here.
                    current.Layout.AttachTo = null;
                    current.Layout.ScreenAnchor = AnchorPoint.Center;
                    current.Layout.SelfAnchor = AnchorPoint.Center;
                    current.Layout.OffsetX = 0f;
                    current.Layout.OffsetY = 0f;
                    changed = true;
                    break;
                }

                current = parent;
            }
        }

        return changed;
    }

    public static (Vector2 Pos, Vector2 Size) GetRect(ElementLayout layout)
    {
        layout = InheritFromCollapsed(layout);
        var scale = UiScale.Overlay;
        var screenPoint = AnchorScreenPoint(layout);

        var size = new Vector2(
            MathF.Round(Math.Max(1, layout.Width) * scale),
            MathF.Round(Math.Max(1, layout.Height) * scale));

        // A saved offset that is not a number or is absurdly big would make the drawing code of ImGui crash the game: it counts as 0.
        var offsetX = float.IsFinite(layout.OffsetX) && MathF.Abs(layout.OffsetX) < 100000f ? layout.OffsetX : 0f;
        var offsetY = float.IsFinite(layout.OffsetY) && MathF.Abs(layout.OffsetY) < 100000f ? layout.OffsetY : 0f;
        var offset = new Vector2(offsetX, offsetY) * scale;
        var pos = screenPoint + offset - size * layout.SelfAnchor.Fraction();

        return (new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y)), size);
    }
}
