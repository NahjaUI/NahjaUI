using System;
using System.Collections.Generic;

namespace NahjaUI.Game;

/// <summary>
/// Streamer mode: the names of player characters are replaced, in everything NahjaUI draws, by the names of famous characters of the
/// Final Fantasy saga. The same person always gets the same name (every frame, nameplate and tooltip agree), and the same real name gets
/// the same invented name in every session. Only what NahjaUI draws changes: the game's own windows (its own lists) are not touched. The chat is ours, and it can be left out with InChat.
/// </summary>
internal static class StreamerMode
{
    private static readonly string[] Men =
    {
        "Cloud Strife", "Sephiroth", "Squall Leonhart", "Zidane Tribal", "Tidus", "Auron", "Wakka", "Vaan", "Balthier", "Basch",
        "Noctis Caelum", "Prompto Argentum", "Ignis Scientia", "Gladiolus Amicitia", "Locke Cole", "Edgar Figaro", "Sabin Figaro",
        "Cecil Harvey", "Kain Highwind", "Bartz Klauser", "Firion", "Vivi Ornitier", "Steiner", "Barret Wallace", "Vincent Valentine",
        "Zack Fair", "Cid Highwind", "Snow Villiers", "Sazh Katzroy", "Hope Estheim", "Cor Leonis", "Alphinaud Leveilleur",
        "Thancred Waters", "Estinien Wyrmblood", "Haurchefant Greystone", "Emet-Selch", "Urianger Augurelt", "Kefka Palazzo",
        "Seymour Guado", "Gilgamesh"
    };

    private static readonly string[] Women =
    {
        "Tifa Lockhart", "Aerith Gainsborough", "Yuffie Kisaragi", "Rinoa Heartilly", "Yuna", "Lulu", "Rikku", "Garnet Alexandros",
        "Freya Crescent", "Beatrix", "Eiko Carol", "Quina Quen", "Ashe Dalmasca", "Fran", "Penelo", "Lightning Farron", "Serah Farron",
        "Vanille Dia", "Fang", "Terra Branford", "Celes Chere", "Rosa Farrell", "Rydia", "Lenna Tycoon", "Faris Scherwiz",
        "Maria", "Lunafreya Fleuret", "Aranea Highwind", "Cindy Aurum", "Alisaie Leveilleur", "Y'shtola Rhul", "Krile Mayer Baldesion",
        "Minfilia Warde", "Ultimecia", "Edea Kramer", "Quistis Trepe", "Selphie Tilmitt", "Relm Arrowny", "Lilith", "Tellah"
    };

    private static readonly string[] Names = BuildNames();

    // The names of chocobos of the saga (and a few kinds of chocobo), for your chocobo companion: the name you gave it is as personal as your own.
    private static readonly string[] Chocobos =
    {
        "Boco", "Boko", "Choco", "Teioh", "Fat Chocobo", "Chocobo Chick", "Gold Chocobo", "Black Chocobo", "Wild Chocobo", "Chocobo Knight"
    };

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Used = new(StringComparer.Ordinal);

    // Who holds each invented name right now (entity id and the moment it was last asked for). Two people at the same time never share one.
    private static readonly Dictionary<string, (uint EntityId, long Tick)> Holders = new(StringComparer.Ordinal);

    // The name each entity was given while it was asked for (entity id -> real name, invented name).
    private static readonly Dictionary<uint, (string Real, string Alias)> ByEntity = new();

    // A holder that has not been asked for in this time has gone (left the area): its name is free for a namesake again.
    private const long HolderMilliseconds = 10000;
    private static readonly object Gate = new();

    // Men and women one after the other, so any run of names is a mix of both.
    private static string[] BuildNames()
    {
        var all = new List<string>();
        for (var i = 0; i < Math.Max(Men.Length, Women.Length); i++)
        {
            if (i < Men.Length)
                all.Add(Men[i]);

            if (i < Women.Length)
                all.Add(Women[i]);
        }

        return all.ToArray();
    }

    /// <summary>Set every frame from the configuration.</summary>
    public static bool Enabled { get; set; }

    /// <summary>Set every frame from the configuration. Does streamer mode also change the names in the chat?</summary>
    public static bool InChat { get; set; } = true;

    /// <summary>Are the names in the chat changed right now?</summary>
    public static bool ChatEnabled => Enabled && InChat;

    private static int seed;

    /// <summary>Set every frame from the configuration. A different number gives every real name a different invented one.</summary>
    public static int Seed
    {
        get => seed;
        set
        {
            if (value == seed)
                return;

            lock (Gate)
            {
                seed = value;
                Aliases.Clear();
                Used.Clear();
                Holders.Clear();
                ByEntity.Clear();
            }
        }
    }

    /// <summary>
    /// The name to show: the real one, or its alias when streamer mode is on and the unit is a player character. With the entity id, two different
    /// people who are on the screen at the same time (two members of a party, for example) never get the same invented name, even if they had the
    /// same real name (the same name on two worlds).
    /// </summary>
    public static string Name(string name, bool isPlayer, uint entityId = 0)
    {
        if (!Enabled || !isPlayer || string.IsNullOrWhiteSpace(name))
            return name;

        // In a Frontline the game does not give the name of an enemy player, only its job: that is not a name to hide.
        if (IsJobName(name))
            return name;

        lock (Gate)
        {
            var now = Environment.TickCount64;

            if (entityId != 0 && ByEntity.TryGetValue(entityId, out var known) && known.Real == name)
            {
                Holders[known.Alias] = (entityId, now);
                return known.Alias;
            }

            if (!Aliases.TryGetValue(name, out var alias))
            {
                alias = MakeAlias(name);
                Aliases[name] = alias;
                Used.Add(alias);
            }

            if (entityId != 0)
            {
                // Somebody else is wearing this name right now: this one gets a name of its own.
                if (Holders.TryGetValue(alias, out var holder) && holder.EntityId != entityId && now - holder.Tick < HolderMilliseconds)
                {
                    alias = MakeAlias($"{name}#{entityId}");
                    Used.Add(alias);
                }

                Holders[alias] = (entityId, now);
                ByEntity[entityId] = (name, alias);
            }

            return alias;
        }
    }

    // The names of the jobs (in the language of the game and in English). A real character name always has a first and a last name, so none of them can be one.
    private static HashSet<string>? jobNames;

    private static bool IsJobName(string name)
    {
        lock (Gate)
        {
            if (jobNames is null)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>())
                {
                    var local = row.Name.ToString();
                    if (local.Length > 0)
                        names.Add(local);

                    var english = row.NameEnglish.ToString();
                    if (english.Length > 0)
                        names.Add(english);
                }

                jobNames = names;
            }

            return jobNames.Contains(name.Trim());
        }
    }

    /// <summary>
    /// The name of your chocobo companion: the real one, or the name of a chocobo of the saga when streamer mode is on. The same real name always gets
    /// the same chocobo name (there is only one companion on the screen, so no two share it).
    /// </summary>
    public static string CompanionName(string name)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(name))
            return name;

        lock (Gate)
        {
            var alias = Chocobos[(int)(Hash("chocobo:" + name) % (uint)Chocobos.Length)];
            Used.Add(alias);
            return alias;
        }
    }

    /// <summary>Is this text one of the names given by streamer mode?</summary>
    public static bool IsAlias(string name)
    {
        if (!Enabled)
            return false;

        lock (Gate)
            return Used.Contains(name);
    }

    // The name for a real one: always the same for the same text. A name already given to someone else is skipped while there are free ones;
    // once they run out the names repeat (there are never many on the screen).
    private static string MakeAlias(string real)
    {
        var seed = Hash(real);
        var start = (int)(seed % (uint)Names.Length);

        for (var i = 0; i < Names.Length; i++)
        {
            var candidate = Names[(start + i) % Names.Length];
            if (!Used.Contains(candidate))
                return candidate;
        }

        return Names[start];
    }

    // FNV-1a: the same text gives the same number in every session (string.GetHashCode does not).
    private static uint Hash(string text)
    {
        var hash = 2166136261u ^ ((uint)seed * 2654435761u);
        foreach (var c in text)
            hash = (hash ^ c) * 16777619u;

        return hash;
    }
}
