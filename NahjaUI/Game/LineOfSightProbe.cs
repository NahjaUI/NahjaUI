using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace NahjaUI.Game;

/// <summary>
/// Debug only: for every object near the camera, a ray from the camera to the object against the game's collision (the walls and floors of the map), written to a text
/// file with how long all the rays took. It changes nothing on screen. It is a test of whether the game's own line-of-sight check can be used to hide the name plates
/// that the game hides behind walls or on another floor, and of what it costs.
/// </summary>
internal static class LineOfSightProbe
{
    private const float Range = 60f;
    private const float EyeHeight = 1.6f;      // The point of the object the ray goes to (about the height of a plate).
    private const float StopShort = 0.3f;      // The ray stops this far before the point, so what is under the object itself does not count.

    private static float PlayerDistance(Vector3 origin) => Plugin.ObjectTable.LocalPlayer is { } player ? (player.Position - origin).Length() : -1f;

    public static unsafe string Save()
    {
        try
        {
            var camera = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance()->GetActiveCamera();
            if (camera == null)
                return "No camera.";

            Vector3 origin = camera->SceneCamera.Object.Position;   // The game's own Vector3 type converts to the System one.
            var lines = new List<string>
            {
                $"{DateTime.Now:HH:mm:ss}  camera {origin.X:0.0},{origin.Y:0.0},{origin.Z:0.0}   range {Range} yalms   ray to a point {EyeHeight} above the object's feet, stopping {StopShort} short",
                $"the player is {PlayerDistance(origin):0.0} yalms from the camera",
                "kind  name  distance | A: ray from the camera | B: the same ray starting 8 yalms along it | where A hit, from the camera (x,y,z)"
            };

            var total = 0;
            var blocked = 0;
            var clock = Stopwatch.StartNew();
            var results = new List<(float Distance, string Line)>();
            foreach (var gameObject in Plugin.ObjectTable)
            {
                if (gameObject == null || gameObject.Address == IntPtr.Zero)
                    continue;

                var target = gameObject.Position + new Vector3(0f, EyeHeight, 0f);
                var toTarget = target - origin;
                var distance = toTarget.Length();
                if (distance > Range || distance < 0.5f)
                    continue;

                var direction = toTarget / distance;
                var hit = BGCollisionModule.RaycastMaterialFilter(origin, direction, out var info, distance - StopShort);
                total++;
                if (hit)
                    blocked++;

                var hitOffset = hit ? (Vector3)info.Point - origin : Vector3.Zero;
                var hitDistance = hitOffset.Length();

                // B: the same line, but starting a few yalms away from the camera, in case what is hit near the camera is not a wall.
                var hitB = false;
                var hitDistanceB = 0f;
                if (distance > 10f)
                {
                    var start = origin + direction * 8f;
                    hitB = BGCollisionModule.RaycastMaterialFilter(start, direction, out var infoB, distance - 8f - StopShort);
                    total++;
                    if (hitB)
                        hitDistanceB = ((Vector3)infoB.Point - origin).Length();
                }

                var a = hit ? $"BLOCKED at {hitDistance:0.0}" : "clear";
                var b = distance <= 10f ? "-" : hitB ? $"BLOCKED at {hitDistanceB:0.0}" : "clear";
                var spot = hit ? $"{hitOffset.X:0.0},{hitOffset.Y:0.0},{hitOffset.Z:0.0}" : "";
                results.Add((distance, $"{gameObject.ObjectKind}  \"{gameObject.Name}\"  {distance:0.0}  | A {a}  | B {b}  | {spot}"));
            }

            clock.Stop();
            results.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            foreach (var (_, line) in results)
                lines.Add(line);

            lines.Insert(1, $"{total} rays, {blocked} blocked, {clock.Elapsed.TotalMilliseconds:0.000} ms in total ({(total > 0 ? clock.Elapsed.TotalMilliseconds / total : 0):0.0000} ms per ray; the first call can be slower)");

            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"line-of-sight_{DateTime.Now:HHmmss}.txt");
            File.WriteAllLines(path, lines);
            return "Saved: " + path;
        }
        catch (Exception exception)
        {
            return "Failed: " + exception.Message;
        }
    }
}
