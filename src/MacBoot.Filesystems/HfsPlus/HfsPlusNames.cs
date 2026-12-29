using System.Text;

namespace MacBoot.Filesystems.HfsPlus;

/// <summary>
/// How HFS+ stores and compares names. Apple's technical note TN1150 describes the algorithm but leaves the folding
/// table out, so the table here was measured: a file was created for every 16-bit character on an HFS+ volume with
/// macOS 27.2.1, and the raw catalog order read back. docs/FILESYSTEMS.md has the method; the measurement itself is
/// the fixture tests/MacBoot.Filesystems.Tests/Data/hfs-name-order.txt.
/// </summary>
public static class HfsPlusNames
{
    public const int MaxLength = 255;

    /// <summary>Runs of characters that fold to another one: first, last, step, distance to the folded character.</summary>
    private static readonly (int First, int Last, int Step, int Distance)[] Folds =
    [
        (0x0041, 0x005A, 1, 32), (0x00C6, 0x00C6, 1, 32), (0x00D0, 0x00D0, 1, 32), (0x00D8, 0x00D8, 1, 32), (0x00DE, 0x00DE, 1, 32),
        (0x0110, 0x0110, 1, 1), (0x0126, 0x0126, 1, 1), (0x0132, 0x0132, 1, 1), (0x013F, 0x0141, 2, 1), (0x014A, 0x014A, 1, 1),
        (0x0152, 0x0152, 1, 1), (0x0166, 0x0166, 1, 1), (0x0181, 0x0181, 1, 210), (0x0182, 0x0184, 2, 1), (0x0186, 0x0186, 1, 206),
        (0x0187, 0x0187, 1, 1), (0x0189, 0x018A, 1, 205), (0x018B, 0x018B, 1, 1), (0x018E, 0x018E, 1, 79), (0x018F, 0x018F, 1, 202),
        (0x0190, 0x0190, 1, 203), (0x0191, 0x0191, 1, 1), (0x0193, 0x0193, 1, 205), (0x0194, 0x0194, 1, 207), (0x0196, 0x0196, 1, 211),
        (0x0197, 0x0197, 1, 209), (0x0198, 0x0198, 1, 1), (0x019C, 0x019C, 1, 211), (0x019D, 0x019D, 1, 213), (0x019F, 0x019F, 1, 214),
        (0x01A2, 0x01A4, 2, 1), (0x01A7, 0x01A7, 1, 1), (0x01A9, 0x01A9, 1, 218), (0x01AC, 0x01AC, 1, 1), (0x01AE, 0x01AE, 1, 218),
        (0x01B1, 0x01B2, 1, 217), (0x01B3, 0x01B5, 2, 1), (0x01B7, 0x01B7, 1, 219), (0x01B8, 0x01B8, 1, 1), (0x01BC, 0x01BC, 1, 1),
        (0x01C4, 0x01C4, 1, 2), (0x01C5, 0x01C5, 1, 1), (0x01C7, 0x01C7, 1, 2), (0x01C8, 0x01C8, 1, 1), (0x01CA, 0x01CA, 1, 2),
        (0x01CB, 0x01CB, 1, 1), (0x01E4, 0x01E4, 1, 1), (0x01F1, 0x01F1, 1, 2), (0x01F2, 0x01F2, 1, 1), (0x0391, 0x03A1, 1, 32),
        (0x03A3, 0x03A9, 1, 32), (0x03E2, 0x03EE, 2, 1), (0x0402, 0x0404, 2, 80), (0x0405, 0x0406, 1, 80), (0x0408, 0x040B, 1, 80),
        (0x040F, 0x040F, 1, 80), (0x0410, 0x0418, 1, 32), (0x041A, 0x042F, 1, 32), (0x0460, 0x0474, 2, 1), (0x0478, 0x0480, 2, 1),
        (0x0490, 0x04BE, 2, 1), (0x04C3, 0x04C3, 1, 1), (0x04C7, 0x04C7, 1, 1), (0x04CB, 0x04CB, 1, 1), (0x0531, 0x0556, 1, 48),
        (0x10A0, 0x10C5, 1, 48), (0x2160, 0x216F, 1, 16), (0xFF21, 0xFF3A, 1, 32),
    ];

    private static readonly char[] FoldTable = BuildFoldTable();

    /// <summary>
    /// The form a name is stored in: canonical decomposition, with '/' and ':' swapped because HFS+ allows '/' in
    /// names and uses ':' as its separator, the opposite of macOS paths.
    /// </summary>
    public static string ToStored(string name)
    {
        var stored = name.Replace(':', '/');
        if (!Ascii.IsValid(stored))
        {
            stored = Decompose(stored);
        }

        if (stored.Length is 0 or > MaxLength || stored.Contains('\0') || stored is "." or ".." || name.Contains('/'))
        {
            throw new InvalidDataException($"\"{name}\" can't be used as a file name on a Mac disk.");
        }

        return stored;
    }

    public static string FromStored(string stored) => stored.Replace('/', ':');

    /// <summary>Orders two stored names the way the catalog needs: ignoring case, and skipping invisible characters.</summary>
    public static int Compare(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        int l = 0, r = 0;
        while (true)
        {
            var a = NextFolded(left, ref l);
            var b = NextFolded(right, ref r);
            if (a != b)
            {
                return a < b ? -1 : 1;
            }

            if (a == 0)
            {
                return 0;
            }
        }
    }

    private static char NextFolded(ReadOnlySpan<char> name, ref int index)
    {
        while (index < name.Length)
        {
            var folded = FoldTable[name[index++]];
            if (folded != 0)
            {
                return folded;
            }
        }

        return '\0';
    }

    /// <summary>
    /// macOS keeps characters in U+2000-2FFF and U+F900-FAFF as they are, and uses a Unicode version from before
    /// Balinese (U+1B00-1B7F) was added. Everything else follows normal canonical decomposition.
    /// </summary>
    private static string Decompose(string name)
    {
        var result = new StringBuilder(name.Length * 2);
        var start = 0;
        for (var i = 0; i <= name.Length; i++)
        {
            if (i < name.Length && !(name[i] is (>= '\u2000' and <= '\u2FFF') or (>= '\uF900' and <= '\uFAFF') or (>= '\u1B00' and <= '\u1B7F')
                || char.IsSurrogate(name[i])))
            {
                continue;
            }

            if (i > start)
            {
                result.Append(name[start..i].Normalize(NormalizationForm.FormD));
            }

            if (i < name.Length)
            {
                result.Append(name[i]);
            }

            start = i + 1;
        }

        return result.ToString();
    }

    private static char[] BuildFoldTable()
    {
        var table = new char[0x10000];
        for (var c = 0; c < table.Length; c++)
        {
            table[c] = (char)c;
        }

        foreach (var (first, last, step, distance) in Folds)
        {
            for (var c = first; c <= last; c += step)
            {
                table[c] = (char)(c + distance);
            }
        }

        foreach (var ignored in "\u200C\u200D\u200E\u200F\u202A\u202B\u202C\u202D\u202E\u206A\u206B\u206C\u206D\u206E\u206F\uFEFF")
        {
            table[ignored] = '\0';
        }

        table[0] = '\uFFFF';
        return table;
    }
}
