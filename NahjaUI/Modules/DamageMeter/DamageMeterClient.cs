using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;

namespace NahjaUI.Modules.DamageMeter;

internal enum MeterConnection
{
    NotConnected,
    IinactNotFound,
    Connected
}

/// <summary>One bar of the meter: a player and what the parser has calculated for them in this fight.</summary>
internal sealed record MeterRow(string Name, string Job, double Dps, double Damage, double Percent, bool IsYou);

/// <summary>One fight as the parser reports it (the numbers are the parser's own).</summary>
internal sealed record MeterFight(string Title, string Duration, double Dps, double Damage, bool Active, DateTime ReceivedUtc, IReadOnlyList<MeterRow> Rows);

/// <summary>
/// Subscribes to the "CombatData" event of IINACT through Dalamud's IPC and keeps the fight that is going on and the last ones that finished.
/// Nothing is calculated here. Every call that crosses to IINACT is inside a try: an IINACT that is missing, closed or changed only changes <see cref="State"/>.
/// It runs on the thread of IINACT when a message arrives, so the data is only handed over under a lock, as copies.
/// </summary>
internal sealed class DamageMeterClient : IDisposable
{
    // Endpoints of IINACT (IPC version 2.1).
    private const string ListeningEndpoint = "IINACT.Server.Listening";
    private const string SubscribeEndpoint = "IINACT.CreateSubscriber";
    private const string UnsubscribeEndpoint = "IINACT.Unsubscribe";

    // The endpoint that we offer to receive the events: IINACT calls "IINACT.IpcProvider.<this name>" to send us data.
    private const string ReceiverName = "NahjaUI.DamageMeter";
    private const string IinactProviderEndpoint = "IINACT.IpcProvider." + ReceiverName;
    private const string SubscriptionMessage = "{\"call\":\"subscribe\",\"events\":[\"CombatData\"]}";

    private const int RetrySeconds = 5;

    private readonly object gate = new();
    private ICallGateProvider<JObject, bool>? receiver;
    private bool subscribed;
    private long lastTry;

    private MeterFight? latest;
    private readonly List<MeterFight> history = new();
    private int generation;
    private int maxHistory = 10;

    /// <summary>How many finished fights are kept. Lowering it drops the oldest ones.</summary>
    public int MaxHistory
    {
        get { lock (gate) return maxHistory; }
        set
        {
            lock (gate)
            {
                maxHistory = Math.Clamp(value, 1, 50);
                if (history.Count > maxHistory)
                    history.RemoveRange(maxHistory, history.Count - maxHistory);
            }
        }
    }

    public MeterConnection State { get; private set; } = MeterConnection.NotConnected;

    /// <summary>The name of the last error, for the settings page (empty when there is none).</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>Goes up every time a new fight starts: whoever shows an old fight can go back to the current one.</summary>
    public int Generation
    {
        get { lock (gate) return generation; }
    }

    /// <summary>The fight that is going on or the last one (null until the first message).</summary>
    public MeterFight? Latest
    {
        get { lock (gate) return latest; }
    }

    /// <summary>The fights that finished before the latest one, the newest first.</summary>
    public IReadOnlyList<MeterFight> History()
    {
        lock (gate)
            return history.ToArray();
    }

    /// <summary>Call it every frame: it tries to connect (and checks the connection) every few seconds, never more.</summary>
    public void Tick()
    {
        if (lastTry != 0 && Stopwatch.GetElapsedTime(lastTry).TotalSeconds < RetrySeconds)
            return;

        lastTry = Stopwatch.GetTimestamp();

        try
        {
            var listening = Plugin.PluginInterface.GetIpcSubscriber<bool>(ListeningEndpoint).InvokeFunc();
            if (!listening)
            {
                // IINACT is closed or reloading: the next time it is there the subscription is made again.
                subscribed = false;
                State = MeterConnection.IinactNotFound;
                return;
            }

            if (subscribed)
            {
                State = MeterConnection.Connected;
                return;
            }

            receiver ??= Plugin.PluginInterface.GetIpcProvider<JObject, bool>(ReceiverName);
            receiver.UnregisterFunc();
            receiver.RegisterFunc(OnMessage);

            var ok = Plugin.PluginInterface.GetIpcSubscriber<string, bool>(SubscribeEndpoint).InvokeFunc(ReceiverName);
            if (!ok)
            {
                State = MeterConnection.IinactNotFound;
                return;
            }

            Plugin.PluginInterface.GetIpcSubscriber<JObject, bool>(IinactProviderEndpoint).InvokeAction(JObject.Parse(SubscriptionMessage));

            subscribed = true;
            State = MeterConnection.Connected;
            LastError = string.Empty;
            Plugin.Log.Information("Damage meter: subscribed to IINACT.");
        }
        catch (Exception ex)
        {
            // Dalamud throws when nobody provides the endpoint: that is how an IINACT that is not installed looks like.
            subscribed = false;
            State = MeterConnection.IinactNotFound;
            LastError = ex.GetType().Name;
        }
    }

    private bool OnMessage(JObject json)
    {
        try
        {
            if (json["type"]?.ToString() != "CombatData")
                return true;

            var rows = new List<MeterRow>();
            if (json["Combatant"] is JObject combatants)
            {
                foreach (var property in combatants.Properties())
                {
                    if (property.Value is not JObject c)
                        continue;

                    var name = c["name"]?.ToString() ?? property.Name;

                    // The Limit Break is a combatant for the parser, but it is not a player.
                    if (name == "Limit Break")
                        continue;

                    rows.Add(new MeterRow(
                        name,
                        c["Job"]?.ToString() ?? string.Empty,
                        Number(c["encdps"]),
                        Number(c["damage"]),
                        Number(c["damage%"]),
                        name == "YOU"));
                }
            }

            rows.Sort((a, b) => b.Dps.CompareTo(a.Dps));

            var encounter = json["Encounter"] as JObject;
            var fight = new MeterFight(
                encounter?["title"]?.ToString() ?? string.Empty,
                encounter?["duration"]?.ToString() ?? string.Empty,
                Number(encounter?["encdps"]),
                Number(encounter?["damage"]),
                string.Equals(json["isActive"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase),
                DateTime.UtcNow,
                rows);

            lock (gate)
            {
                // A new fight begins when an active one arrives after one that had ended: the one that ended is kept in the history.
                if (fight.Active && latest is { Active: false } previous && previous.Rows.Count > 0)
                {
                    history.Insert(0, previous);
                    if (history.Count > maxHistory)
                        history.RemoveRange(maxHistory, history.Count - maxHistory);

                    generation++;
                }

                latest = fight;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Damage meter: could not read a message of IINACT.");
        }

        return true;
    }

    // The parser writes the numbers as text, and "---" when there is no value.
    private static double Number(JToken? token)
    {
        var text = token?.ToString();
        if (string.IsNullOrWhiteSpace(text) || text == "---")
            return 0;

        text = text.TrimEnd('%');
        // The parser writes an infinity ("∞") for a DPS when the fight has no duration yet: that is no number (it would turn every bar into NaN).
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            return double.IsFinite(value) ? value : 0;

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
            return double.IsFinite(value) ? value : 0;

        return 0;
    }

    public void Dispose()
    {
        try
        {
            if (subscribed)
                Plugin.PluginInterface.GetIpcSubscriber<string, bool>(UnsubscribeEndpoint).InvokeFunc(ReceiverName);
        }
        catch
        {
            // Closing: nothing to do if IINACT is already gone.
        }

        try
        {
            receiver?.UnregisterFunc();
        }
        catch
        {
            // Same.
        }

        subscribed = false;
    }
}
