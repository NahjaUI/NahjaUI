using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NahjaUI.Core.Layout;

namespace NahjaUI.Core.Profiles;

/// <summary>
/// Keeps a plain copy of the saved settings file before the plugin changes version (or before the format has to be converted),
/// so an update can never leave someone without a way back.
/// </summary>
internal static class ConfigSafety
{
    private const int CopiesToKeep = 5;

    public static string CopiesDirectory => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "backups", "before-update");

    /// <summary>Call once at startup, before anything changes the settings.</summary>
    public static void BeforeUpdate(Configuration config)
    {
        try
        {
            var current = typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0";
            var versionChanged = config.LastPluginVersion != current;
            var needsConversion = config.Version < Configuration.CurrentVersion;
            var fromNewer = config.Version > Configuration.CurrentVersion;

            var file = Plugin.PluginInterface.ConfigFile;
            if ((versionChanged || needsConversion || fromNewer) && file.Exists)
            {
                Directory.CreateDirectory(CopiesDirectory);

                var from = string.IsNullOrEmpty(config.LastPluginVersion) ? "unknown" : config.LastPluginVersion;
                var name = $"NahjaUI-v{from}-to-v{current}-{DateTime.Now:yyyyMMdd-HHmmss}.json";
                file.CopyTo(Path.Combine(CopiesDirectory, name), false);
                Trim();
            }

            config.LastPluginVersion = current;
        }
        catch (Exception ex)
        {
            // A failed copy must never stop the plugin from starting.
            Plugin.Log.Warning(ex, "Could not copy the NahjaUI settings before the update.");
        }
    }

    private const int UnlockCopiesToKeep = 5;

    public static string UnlockCopiesDirectory => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "backups", "before-unlock");

    /// <summary>A plain copy of the saved settings each time unlock mode starts (the last few are kept), in case a change is regretted after saving it.</summary>
    public static void BeforeUnlock(Plugin plugin)
    {
        try
        {
            plugin.SaveNow();

            var file = Plugin.PluginInterface.ConfigFile;
            if (!file.Exists)
                return;

            Directory.CreateDirectory(UnlockCopiesDirectory);
            file.CopyTo(Path.Combine(UnlockCopiesDirectory, $"NahjaUI-before-unlock-{DateTime.Now:yyyyMMdd-HHmmss}.json"), false);

            foreach (var old in new DirectoryInfo(UnlockCopiesDirectory).GetFiles("NahjaUI-before-unlock-*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(UnlockCopiesToKeep))
                old.Delete();
        }
        catch (Exception ex)
        {
            // A failed copy must never stop unlock mode.
            Plugin.Log.Warning(ex, "Could not copy the NahjaUI settings before unlock mode.");
        }
    }

    /// <summary>The copies made before updates, newest first.</summary>
    public static FileInfo[] List()
    {
        try
        {
            if (!Directory.Exists(CopiesDirectory))
                return Array.Empty<FileInfo>();

            return new DirectoryInfo(CopiesDirectory).GetFiles("NahjaUI-*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
        }
        catch (Exception)
        {
            return Array.Empty<FileInfo>();
        }
    }

    private static void Trim()
    {
        foreach (var old in List().Skip(CopiesToKeep))
            old.Delete();
    }
}

/// <summary>
/// Converts settings saved by an older version of the plugin, one step per version number. There are no steps yet: the plugin has not
/// been published. When a public version changes the saved format, raise Configuration.CurrentVersion and add one case here.
/// </summary>
internal static class ConfigMigrations
{
    public static void Run(Configuration config)
    {
        while (config.Version < Configuration.CurrentVersion)
        {
            // One case per version number goes here, converting the settings of that version to the next one.
            if (config.Version == 3)
                SwapBardSongsAboveSoulVoice(config);

            config.Version++;
        }

        RemoveBardDotRows(config);
        ForgetRetiredElements(config);
        FixSummonerEnergyDrain(config);
    }

    // The tracker of the Summoner's Energy Drain was made with the Scholar's action (167), which the Summoner cannot use, so it never showed. The Summoner's is the one of the
    // Arcanist (16508). It does nothing once there is none left, so it can run every time.
    private static void FixSummonerEnergyDrain(Configuration config)
    {
        const uint scholar = 167;
        const uint arcanist = 16508;

        foreach (var tracker in config.Trackers)
        {
            if (tracker.Name != "Energy Drain" || !tracker.Load.JobIds.Contains(27) || tracker.Load.JobIds.Contains(28))
                continue;

            foreach (var rule in tracker.Rules)
            {
                if (rule.ActionId == scholar)
                    rule.ActionId = arcanist;

                if (rule.IconActionId == scholar)
                    rule.IconActionId = arcanist;

                foreach (var text in rule.Texts)
                {
                    foreach (var source in text.Sources)
                    {
                        if (source.ActionId == scholar)
                            source.ActionId = arcanist;
                    }
                }
            }
        }
    }

    // Version 3 to 4: the songs of the Bard go on top and the Soul Voice below (it was the other way round: the Soul Voice was the root and the songs hung from it).
    // It is done once, only where the songs hang from the Soul Voice, and the two rows trade places (anchors and offsets too), so nothing moves on the screen but the
    // order. Whatever hung from the songs (the progress bar and, through it, the trackers) now hangs from the Soul Voice, the new bottom of the column.
    private static void SwapBardSongsAboveSoulVoice(Configuration config)
    {
        const string songs = "gauge.brd.song";
        const string soul = "gauge.brd.soulvoice";
        const string repertoire = "gauge.brd.repertoire";

        // The three places a layout is saved: for everybody, for a job and shared (the last two have the Bard under its job id, 23).
        var scopes = new List<Dictionary<string, ElementLayout>> { config.Layouts };
        foreach (var source in new[] { config.JobLayouts, config.CommonLayouts })
        {
            var scope = new Dictionary<string, ElementLayout>();
            foreach (var pair in source)
            {
                if (pair.Value.TryGetValue(23u, out var layout))
                    scope[pair.Key] = layout;
            }

            scopes.Add(scope);
        }

        foreach (var scope in scopes)
        {
            if (!scope.TryGetValue(songs, out var song) || !scope.TryGetValue(soul, out var voice) || song.AttachTo != soul)
                continue;

            (song.AttachTo, voice.AttachTo) = (voice.AttachTo, songs);
            (song.ScreenAnchor, voice.ScreenAnchor) = (voice.ScreenAnchor, song.ScreenAnchor);
            (song.SelfAnchor, voice.SelfAnchor) = (voice.SelfAnchor, song.SelfAnchor);
            (song.OffsetX, voice.OffsetX) = (voice.OffsetX, song.OffsetX);
            (song.OffsetY, voice.OffsetY) = (voice.OffsetY, song.OffsetY);

            foreach (var other in scope)
            {
                if (other.Key != soul && other.Key != repertoire && other.Value.AttachTo == songs)
                    other.Value.AttachTo = soul;
            }
        }
    }

    // Elements that no longer exist (the global cooldown bar): their saved positions go, and so does the attachment of any element to them.
    // It does nothing once there is none left, so it can run every time.
    private static readonly string[] RetiredElements = { "progressbar.gcd", "gauge.brd.pitchperfect", "gauge.brd.hawkseye", "gauge.brd.blastarrow", "gauge.brd.radiantencore", "gauge.blm.firestarter", "gauge.blm.paradox" };

    private static void ForgetRetiredElements(Configuration config)
    {
        foreach (var id in RetiredElements)
        {
            config.Layouts.Remove(id);
            config.CommonLayouts.Remove(id);
            config.JobLayouts.Remove(id);
        }

        foreach (var layout in config.Layouts.Values.Concat(config.JobLayouts.Values.SelectMany(jobs => jobs.Values)).Concat(config.CommonLayouts.Values.SelectMany(jobs => jobs.Values)))
        {
            if (layout.AttachTo is not null && RetiredElements.Contains(layout.AttachTo))
                layout.AttachTo = null;
        }
    }

    // The DoT rows of the Bard (the two old bars "stormbite" and "causticbite", then the one row "dots") are gone: the DoTs are the usual trackers. Their saved positions
    // go, and whatever was attached to one of those rows (the progress bar and, through it, the trackers) is attached to what the DoT row hung from (the songs), with its
    // own offset, so the column closes. Without this it would hang from a row that no longer exists and disappear.
    // It does nothing once there is no old row left, so it can run every time.
    private static void RemoveBardDotRows(Configuration config)
    {
        string[] rows = { "gauge.brd.stormbite", "gauge.brd.causticbite", "gauge.brd.dots" };
        const string songs = "gauge.brd.song";

        // What the rows hung from: the first one that is not another DoT row (the songs when it is not saved).
        var parent = songs;
        foreach (var row in rows)
        {
            if (config.Layouts.TryGetValue(row, out var saved) && !string.IsNullOrEmpty(saved.AttachTo) && !rows.Contains(saved.AttachTo))
            {
                parent = saved.AttachTo;
                break;
            }
        }

        foreach (var layout in config.Layouts.Values.Concat(config.JobLayouts.Values.SelectMany(jobs => jobs.Values)).Concat(config.CommonLayouts.Values.SelectMany(jobs => jobs.Values)))
        {
            if (layout.AttachTo is not null && rows.Contains(layout.AttachTo))
                layout.AttachTo = parent;
        }

        foreach (var row in rows)
        {
            config.Layouts.Remove(row);
            config.JobLayouts.Remove(row);
            config.CommonLayouts.Remove(row);
        }
    }
}
