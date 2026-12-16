namespace NahjaUI.Game;

/// <summary>
/// Says if a part of the plugin is working right now. A game window that NahjaUI replaces is hidden only while the part that draws its
/// replacement is healthy: when the part fails (or the game data it needs could not be read), the game's own window is shown again
/// by itself. After a failure the part has to work for <see cref="RecoverFrames"/> frames in a row before it counts as healthy, so the
/// game's window and ours do not flicker back and forth.
/// </summary>
internal sealed class ModuleHealth
{
    private const int RecoverFrames = 30;

    private sealed class State
    {
        public bool Recovering;
        public int Streak;
    }

    // The parts of the plugin (what draws something) and the sections of the game data (what the parts read).
    private readonly System.Collections.Generic.Dictionary<string, State> parts = new();
    private readonly System.Collections.Generic.Dictionary<string, State> data = new();

    /// <summary>Call once per frame with the result of that frame for this part.</summary>
    public void Frame(string name, bool ok) => Update(parts, name, ok);

    /// <summary>Call once per frame with the result of the reading of this section of the game data.</summary>
    public void FrameData(string section, bool ok) => Update(data, section, ok);

    private static void Update(System.Collections.Generic.Dictionary<string, State> states, string name, bool ok)
    {
        if (!states.TryGetValue(name, out var state))
            states[name] = state = new State();

        if (!ok)
        {
            state.Recovering = true;
            state.Streak = 0;
        }
        else if (state.Recovering && ++state.Streak >= RecoverFrames)
        {
            state.Recovering = false;
            state.Streak = 0;
        }
    }

    /// <summary>A part that has never failed is healthy (so the game's window is hidden from the first frame, with no flash).</summary>
    public bool IsHealthy(string name) => !parts.TryGetValue(name, out var state) || !state.Recovering;

    public bool IsDataHealthy(string section) => !data.TryGetValue(section, out var state) || !state.Recovering;
}
