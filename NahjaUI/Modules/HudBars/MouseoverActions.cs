using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using ActionSheet = Lumina.Excel.Sheets.Action;

namespace NahjaUI.Modules.HudBars;

/// <summary>
/// Mouseover actions (the "Mouseover actions" switch of the Mouse tab of the Frames page, on by default). The game runs every action through
/// <c>ActionManager.UseAction</c> (the hotbars, the keys, the macros). When the switch is on and the mouse is over one of our frames, the
/// target given to that call is replaced by the unit of the frame, as long as the game says the action can be used on it
/// (<c>CanUseActionOnTarget</c>: a heal can go to a party member, an attack to an enemy). An action that can be aimed at others always goes to the unit
/// under the mouse, even when the game will refuse it (so the game says why, and the action does not land on you); if that unit is not in the object table at all
/// (another area, or very far) the action is dropped; one that only works on yourself is left alone. Actions that are placed on the ground (Asylum, Sacred Soil, Leylines) go to the position
/// of the unit of the frame, as a macro with the mouseover placeholder does, instead of opening the ground cursor and landing under the frame.
/// This is the only place of the plugin that changes how the game plays.
/// </summary>
internal sealed unsafe class MouseoverActions : IDisposable
{
    private readonly Plugin plugin;
    private Hook<ActionManager.Delegates.UseAction>? hook;
    private bool failureLogged;

    // True while our own call to place an action on the ground is running (the game calls UseAction again inside it).
    private bool placing;

    private static readonly Dictionary<uint, bool> GroundActions = new();

    // Debug only (Debug page): every call to UseAction is written down with what the game's action manager says before and after it, to find out why an
    // action is not carried out (a queued action that never fires, another addon's call...). Nothing here is saved or changes how actions are played.
    private static readonly List<string> RecordedCalls = new();
    private static long recordStart;
    public static bool Recording { get; private set; }
    public static int RecordedCount => RecordedCalls.Count;

    public static void StartRecording()
    {
        RecordedCalls.Clear();
        recordStart = Environment.TickCount64;
        Recording = true;
    }

    public static string StopRecording()
    {
        Recording = false;
        try
        {
            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"mouseover-actions_{DateTime.Now:HHmmss}.txt");
            var header = new[]
            {
                $"{DateTime.Now:HH:mm:ss}  {RecordedCalls.Count} calls of UseAction (stops at 4000)  [format 2: the column after the frame is 'on frame' when the mouse is over a frame of ours]",
                "ms  action  type  mode  target asked -> target used  hovered frame  canUse  | state before  | returned  | state after  | status of the game for the target used",
                "state: lock = animation lock, queued = the game's queue (action/target), cast = the spell being cast (elapsed/total)"
            };

            File.WriteAllLines(path, header.Concat(RecordedCalls));
            return "Saved: " + path;
        }
        catch (Exception exception)
        {
            return "Failed: " + exception.Message;
        }
    }

    private static string State(ActionManager* manager) =>
        $"lock {manager->AnimationLock:0.00} queued {(manager->ActionQueued ? $"{manager->QueuedActionType}/{manager->QueuedActionId}->{manager->QueuedTargetId.Id:X}" : "no")} " +
        $"cast {(manager->CastActionId != 0 ? $"{manager->CastActionId} {manager->CastTimeElapsed:0.0}/{manager->CastTimeTotal:0.0}" : "no")}";

    private static readonly Dictionary<uint, bool> OthersActions = new();

    // Can the action be aimed at someone else (a party member, an ally, an enemy, a pet)? An action that only works on yourself is not redirected when it cannot be used on the unit.
    private static bool CanTargetOthers(uint actionId)
    {
        if (OthersActions.TryGetValue(actionId, out var known))
            return known;

        var others = Plugin.DataManager.GetExcelSheet<ActionSheet>().TryGetRow(actionId, out var row)
            && (row.CanTargetParty || row.CanTargetAlliance || row.CanTargetHostile || row.CanTargetAlly || row.CanTargetOwnPet || row.CanTargetPartyPet);
        OthersActions[actionId] = others;
        return others;
    }

    private static bool IsGroundAction(uint actionId)
    {
        if (GroundActions.TryGetValue(actionId, out var known))
            return known;

        // Placed on the ground: the circle that is put where you click (cast type 7), not the ones that rush to a unit or hit around it.
        var ground = Plugin.DataManager.GetExcelSheet<ActionSheet>().TryGetRow(actionId, out var row) && row.TargetArea && row.CastType == 7;
        GroundActions[actionId] = ground;
        return ground;
    }

    public MouseoverActions(Plugin plugin)
    {
        this.plugin = plugin;

        try
        {
            hook = Plugin.GameInteropProvider.HookFromAddress<ActionManager.Delegates.UseAction>(ActionManager.Addresses.UseAction.Value, Detour);
            hook.Enable();
        }
        catch (Exception ex)
        {
            // Without the hook the rest of the plugin works the same; only this feature is missing.
            Plugin.Log.Warning(ex, "NahjaUI: mouseover actions are not available.");
            hook?.Dispose();
            hook = null;
        }
    }

    private bool Detour(ActionManager* manager, ActionType actionType, uint actionId, ulong targetId, uint extraParam, ActionManager.UseActionMode mode, uint comboRouteId, bool* outOptAreaTargeted)
    {
        var askedTarget = targetId;
        var onFrame = plugin.HudBarSystem.HoveredFrameAny ? "on frame" : "no frame";
        var hoveredEntity = 0u;
        var canUseText = "-";
        try
        {
            if (plugin.Configuration.MouseoverActions && actionType == ActionType.Action && !placing)
            {
                var entityId = plugin.HudBarSystem.HoveredFrameEntityId;
                hoveredEntity = entityId;

                // The mouse is over a frame whose unit has no entity id (seen as a member of the party in another area): there is nobody to send the action to.
                if (entityId == 0 && plugin.HudBarSystem.HoveredFrameAny && CanTargetOthers(actionId))
                {
                    if (Recording && RecordedCalls.Count < 4000)
                        RecordedCalls.Add($"{Environment.TickCount64 - recordStart}  {actionId}  {actionType}  {mode}  {askedTarget:X} -> not sent  0  frame without entity id (not sent)");

                    return false;
                }

                if (entityId != 0)
                {
                    var unit = Plugin.ObjectTable.SearchByEntityId(entityId);
                    if (unit is not null && IsGroundAction(actionId))
                    {
                        // On the ground: at the unit, not under the mouse (the frame is on top of the ground).
                        var position = unit.Position;
                        placing = true;
                        try
                        {
                            return manager->UseActionLocation(actionType, actionId, 0xE0000000, &position, extraParam);
                        }
                        finally
                        {
                            placing = false;
                        }
                    }

                    if (CanTargetOthers(actionId))
                    {
                        // An action that can go to other units goes to the one under the mouse, whatever the game thinks of it: if the unit is dead, an enemy for a heal, or so far
                        // away that it is not even in the object table, the game answers with its own message (invalid target, not in range...) and the action is NOT sent to
                        // you or to your target instead.
                        if (unit is not null)
                        {
                            var gameObject = (GameObject*)unit.Address;
                            canUseText = ActionManager.CanUseActionOnTarget(actionId, gameObject) ? "yes" : "no (sent anyway)";
                            targetId = gameObject->GetGameObjectId().Id;
                        }
                        else
                        {
                            // Not in the object table (another area, or far away): the game cannot find such a target and sends a heal to you instead (seen with a member of the
                            // party in another area), so the action is not sent at all.
                            if (Recording && RecordedCalls.Count < 4000)
                                RecordedCalls.Add($"{Environment.TickCount64 - recordStart}  {actionId}  {actionType}  {mode}  {askedTarget:X} -> not sent  {entityId:X}  absent (not sent)");

                            return false;
                        }
                    }
                    else if (unit is not null)
                    {
                        // An action that only works on yourself (or on nothing) keeps going where the game was sending it.
                        var gameObject = (GameObject*)unit.Address;
                        var canUse = ActionManager.CanUseActionOnTarget(actionId, gameObject);
                        canUseText = canUse ? "yes" : "no";

                        if (canUse)
                            targetId = gameObject->GetGameObjectId().Id;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // Never let this stop an action: the original call below goes on with the target it was given.
            if (!failureLogged)
            {
                failureLogged = true;
                Plugin.Log.Warning(ex, "NahjaUI: a mouseover action could not be redirected.");
            }
        }

        if (!Recording || RecordedCalls.Count >= 4000)
            return hook!.Original(manager, actionType, actionId, targetId, extraParam, mode, comboRouteId, outOptAreaTargeted);

        var before = State(manager);
        var status = "?";
        try
        {
            status = manager->GetActionStatus(actionType, actionId, targetId).ToString();
        }
        catch
        {
            // Only a note for the record.
        }

        var returned = hook!.Original(manager, actionType, actionId, targetId, extraParam, mode, comboRouteId, outOptAreaTargeted);
        var name = actionType == ActionType.Action && Plugin.DataManager.GetExcelSheet<ActionSheet>().TryGetRow(actionId, out var row) ? row.Name.ToString() : "";
        RecordedCalls.Add($"{Environment.TickCount64 - recordStart}  {actionId} {name}  {actionType}  {mode}  {askedTarget:X} -> {targetId:X}  {hoveredEntity:X} {onFrame}  {canUseText}  | {before}  | {returned}  | {State(manager)}  | {status}");
        return returned;
    }

    public void Dispose()
    {
        hook?.Dispose();
        hook = null;
    }
}
