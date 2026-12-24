using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NahjaUI.Game;

/// <summary>
/// Writes to a text file which characters each of the game's fonts has (the "common/font/*.fdt" files of the game: one per family and size; each lists the characters it
/// can draw, the symbols of the game among them). Only a tool for the author (the "Debug" page), to know which characters NahjaUI's own fonts lack. Reads only.
/// </summary>
internal static class GameFontDump
{
    private static readonly string[] Files =
    {
        "AXIS_96", "AXIS_12", "AXIS_14", "AXIS_18", "AXIS_36",
        "Jupiter_16", "Jupiter_20", "Jupiter_23", "Jupiter_45", "Jupiter_46", "Jupiter_90",
        "Meidinger_16", "Meidinger_20", "Meidinger_40",
        "MiedingerMid_10", "MiedingerMid_12", "MiedingerMid_14", "MiedingerMid_18", "MiedingerMid_36",
        "TrumpGothic_184", "TrumpGothic_23", "TrumpGothic_34", "TrumpGothic_68"
    };

    /// <summary>Returns the path of the file written, or a message that starts with "Could not".</summary>
    public static string Save()
    {
        try
        {
            var lines = new List<string>
            {
                "Characters of the game's fonts (file common/font/<name>.fdt of the game).",
                $"Taken: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                "Each section lists the ranges of characters the font has, then the characters themselves (open this file as UTF-8).",
                "Characters of the private-use area (U+E000 to U+F8FF) are the game's own symbols: they are listed by number only.",
                string.Empty
            };

            foreach (var name in Files)
            {
                try
                {
                    var file = Plugin.DataManager.GetFile($"common/font/{name}.fdt");
                    if (file == null || file.Data.Length == 0)
                    {
                        lines.Add($"=== {name}: not found in the game");
                        lines.Add(string.Empty);
                        continue;
                    }

                    Describe(name, file.Data, lines);
                }
                catch (Exception exception)
                {
                    lines.Add($"=== {name}: could not be read ({exception.Message})");
                    lines.Add(string.Empty);
                }
            }

            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"game-fonts_{DateTime.Now:HHmmss}.txt");
            File.WriteAllLines(path, lines, new UTF8Encoding(true));
            return $"Saved: {path}";
        }
        catch (Exception exception)
        {
            return $"Could not save: {exception.Message}";
        }
    }

    private static void Describe(string name, byte[] data, List<string> lines)
    {
        // Layout of an FDT file: a header of 0x20 bytes ("fcsv0100", the offset of the table of characters, the offset of the kerning table), and at that offset a table header
        // of 0x20 bytes ("fthd", the number of characters, the number of kerning pairs, ... the size of the font) followed by 0x10 bytes per character, the first four being the
        // character in UTF-8, packed into a number.
        var signature = Encoding.ASCII.GetString(data, 0, Math.Min(8, data.Length));
        if (data.Length < 0x40 || !signature.StartsWith("fcsv", StringComparison.Ordinal))
        {
            lines.Add($"=== {name}: not the layout expected (starts with \"{signature}\")");
            lines.Add(string.Empty);
            return;
        }

        var tableOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8, 4));
        if (tableOffset < 0 || tableOffset + 0x20 > data.Length || Encoding.ASCII.GetString(data, tableOffset, 4) != "fthd")
        {
            lines.Add($"=== {name}: table of characters not found at offset {tableOffset}");
            lines.Add(string.Empty);
            return;
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(tableOffset + 4, 4));
        var size = BitConverter.ToSingle(data, tableOffset + 0x14);
        var first = tableOffset + 0x20;
        if (count <= 0 || first + (long)count * 0x10 > data.Length)
        {
            lines.Add($"=== {name}: the number of characters ({count}) does not fit the file");
            lines.Add(string.Empty);
            return;
        }

        var bigEndian = Decode(data, first, count, true);
        var littleEndian = Decode(data, first, count, false);
        // The right reading decodes (almost) every entry; the wrong one only the plain letters (those read the same both ways).
        var points = littleEndian.Count >= bigEndian.Count ? littleEndian : bigEndian;
        points.RemoveAll(p => p == 0);
        points.Sort();

        lines.Add($"=== {name}: {count} entries, {points.Count} read as characters ({(littleEndian.Count >= bigEndian.Count ? "little" : "big")}-endian), size {size:F1}");
        lines.Add("Ranges: " + Ranges(points));

        var shown = new StringBuilder();
        var privateUse = new List<int>();
        var column = 0;
        foreach (var point in points)
        {
            if (point >= 0xE000 && point <= 0xF8FF)
            {
                privateUse.Add(point);
                continue;
            }

            // The thousands of Japanese characters (kana, kanji, full-width forms) are left out of the list of characters: they are in the ranges.
            if (point >= 0x2E80)
                continue;

            if (point < 0x20 || (point >= 0x7F && point < 0xA0) || point > 0x10FFFF || (point >= 0xD800 && point <= 0xDFFF))
                continue;

            if (column == 0)
                shown.Append($"U+{point:X4}  ");

            shown.Append(char.ConvertFromUtf32(point));
            if (++column == 32)
            {
                lines.Add(shown.ToString());
                shown.Clear();
                column = 0;
            }
        }

        if (shown.Length > 0)
            lines.Add(shown.ToString());

        if (privateUse.Count > 0)
            lines.Add($"Private use ({privateUse.Count}): " + Ranges(privateUse));

        lines.Add(string.Empty);
    }

    private static List<int> Decode(byte[] data, int first, int count, bool bigEndian)
    {
        var result = new List<int>(count);
        for (var i = 0; i < count; i++)
        {
            var raw = data.AsSpan(first + i * 0x10, 4);
            var value = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(raw) : BinaryPrimitives.ReadUInt32LittleEndian(raw);

            var bytes = new List<byte>(4);
            for (var shift = 24; shift >= 0; shift -= 8)
            {
                var b = (byte)(value >> shift);
                if (b != 0 || bytes.Count > 0)
                    bytes.Add(b);
            }

            if (bytes.Count == 0)
                continue;

            try
            {
                var text = new UTF8Encoding(false, true).GetString(bytes.ToArray());
                if (text.Length > 0)
                    result.Add(char.ConvertToUtf32(text, 0));
            }
            catch
            {
                // Not a valid character in this reading of the numbers.
            }
        }

        return result;
    }

    private static string Ranges(List<int> sorted)
    {
        var text = new StringBuilder();
        var i = 0;
        while (i < sorted.Count)
        {
            var start = sorted[i];
            var end = start;
            while (i + 1 < sorted.Count && sorted[i + 1] <= end + 1)
            {
                i++;
                end = sorted[i];
            }

            if (text.Length > 0)
                text.Append(", ");

            text.Append(start == end ? $"U+{start:X4}" : $"U+{start:X4}-{end:X4}");
            i++;
        }

        return text.ToString();
    }
}
