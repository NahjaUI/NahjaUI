using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace NahjaUI.Game;

/// <summary>
/// Whether the walls and floors of the game hide an object from the camera. The game hides its own plates with the depth of the picture; ours are drawn over everything,
/// so this stands in for it: a few rays from the camera to the object against the game's collision. The plate counts as hidden only when every ray is blocked, so a
/// plate that the game shows partly (the end of the name sticking out from behind a wall) is shown whole here. Each object is checked a few times a second at most and
/// only a few objects per frame, so the cost stays small (about 0.02 ms per ray, measured with the debug button). If the game's check cannot be called, nothing is hidden.
/// </summary>
internal static class PlateSight
{
    private const float Range = 80f;              // Beyond this the plate is left as it is.
    private const float PlateHeight = 2.0f;       // Where the plate hangs above the feet of the object.
    private const float SideReach = 1.2f;         // How far to each side of the middle the other two rays go (the name is wide).
    private const float StopShort = 0.3f;
    private const float MinDistance = 3f;
    private const int RecheckMs = 200;
    private const int MaxChecksPerFrame = 8;

    private static readonly Dictionary<ulong, (bool Hidden, long At)> cache = new();
    private static int checksThisFrame;
    private static long frameMark;
    private static bool broken;

    public static void NewFrame()
    {
        checksThisFrame = 0;
        frameMark = Stopwatch.GetTimestamp();
        if (cache.Count > 400)
            cache.Clear();
    }

    /// <summary>True when every ray to the object is blocked. Unknown (not checked yet) counts as visible.</summary>
    public static bool IsHidden(ulong objectId)
    {
        if (broken)
            return false;

        var now = Environment.TickCount64;
        if (cache.TryGetValue(objectId, out var known) && now - known.At < RecheckMs)
            return known.Hidden;

        if (checksThisFrame >= MaxChecksPerFrame)
            return known.Hidden;   // The old answer (visible when there is none) until its turn comes.

        checksThisFrame++;
        var hidden = Check(objectId);
        cache[objectId] = (hidden, now);
        return hidden;
    }

    private static unsafe bool Check(ulong objectId)
    {
        try
        {
            if (Plugin.ObjectTable.SearchById(objectId) is not { } gameObject)
                return false;

            var camera = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance()->GetActiveCamera();
            if (camera == null)
                return false;

            Vector3 origin = camera->SceneCamera.Object.Position;
            var middle = gameObject.Position + new Vector3(0f, PlateHeight, 0f);
            var toMiddle = middle - origin;
            var distance = toMiddle.Length();
            if (distance > Range || distance < MinDistance)
                return false;

            // The line across the view, level with the ground: the other two rays go to either side of the middle along it.
            var across = new Vector3(-toMiddle.Z, 0f, toMiddle.X);
            if (across.LengthSquared() < 0.0001f)
                return false;

            across = Vector3.Normalize(across) * SideReach;
            foreach (var point in new[] { middle, middle + across, middle - across })
            {
                var toPoint = point - origin;
                var length = toPoint.Length();
                if (length < MinDistance)
                    return false;

                if (!BGCollisionModule.RaycastMaterialFilter(origin, toPoint / length, out _, length - StopShort))
                    return false;   // One clear ray is enough to show the plate.
            }

            return true;
        }
        catch (Exception exception)
        {
            broken = true;
            Plugin.Log.Warning(exception, "NahjaUI: the game's line-of-sight check could not be used; plates are no longer hidden behind walls.");
            return false;
        }
    }
}
