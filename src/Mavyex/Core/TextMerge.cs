using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Mavyex.Core;

/// <summary>Which side of a difference goes into the merged file.</summary>
public enum Pick { None, Existing, New, Both }

/// <summary>A merged file for a copy / move job: what to write, and hashes of the two versions it was made from (so a
/// file changed in the meantime is not overwritten or deleted).</summary>
public sealed record MergedFile(byte[] Data, byte[] ExistingHash, byte[] NewHash);

/// <summary>A text file split into lines that can be written back byte for byte (encoding, BOM, line endings).</summary>
public sealed class TextDoc
{
    public required List<string> Lines { get; init; }
    /// <summary>Terminator of each line ("\r\n", "\n", or "" for a last line without one).</summary>
    public required List<string> Eols { get; init; }
    public required Encoding Enc { get; init; }
    public required byte[] Bom { get; init; }
    public required byte[] Hash { get; init; }
    public bool Ascii { get; init; }

    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>The Windows ANSI code page (1250 on a Slovak system), strict when encoding.</summary>
    private static readonly Lazy<Encoding> Ansi = new(() =>
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        int cp = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
        if (cp is 0 or 65001) cp = 1252;
        return Encoding.GetEncoding(cp, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    });

    public bool IsUnicode => Enc is UTF8Encoding or UnicodeEncoding;

    /// <summary>Unlike <see cref="TextDiff.Decode"/> nothing may get lost: the text must encode back to the same bytes.
    /// Not valid UTF-8 → the ANSI code page. Null and an error for binary, too large or undecodable input.</summary>
    public static TextDoc? Parse(byte[] b, out string? error)
    {
        error = null;
        if (b.Length > TextDiff.Max)
        {
            error = $"File is larger than {TextDiff.Max / 1024 / 1024} MB";
            return null;
        }
        Encoding[] tries;
        int bom = 0;
        if (b is [0xFF, 0xFE, ..]) (tries, bom) = ([new UnicodeEncoding(false, false, true)], 2);
        else if (b is [0xFE, 0xFF, ..]) (tries, bom) = ([new UnicodeEncoding(true, false, true)], 2);
        else if (Array.IndexOf(b, (byte)0) >= 0)
        {
            error = "Binary file – only text files can be merged";
            return null;
        }
        else if (b is [0xEF, 0xBB, 0xBF, ..]) (tries, bom) = ([Utf8], 3);
        else tries = [Utf8, Ansi.Value];
        foreach (var enc in tries)
        {
            try
            {
                var s = enc.GetString(b, bom, b.Length - bom);
                if (!enc.GetBytes(s).AsSpan().SequenceEqual(b.AsSpan(bom))) continue;
                var (lines, eols) = Split(s);
                return new TextDoc
                {
                    Lines = lines, Eols = eols, Enc = enc, Bom = b[..bom], Hash = SHA256.HashData(b),
                    Ascii = bom == 0 && !b.Any(x => x >= 0x80),
                };
            }
            catch (ArgumentException) { } // Decoder- / EncoderFallbackException
        }
        error = "Unknown text encoding";
        return null;
    }

    /// <summary>Same lines as <see cref="TextDiff.Lines"/>, plus their terminators.</summary>
    private static (List<string>, List<string>) Split(string s)
    {
        List<string> lines = [], eols = [];
        for (int pos = 0; pos < s.Length;)
        {
            int nl = s.IndexOf('\n', pos);
            if (nl < 0)
            {
                lines.Add(s[pos..]);
                eols.Add("");
                break;
            }
            bool cr = nl > pos && s[nl - 1] == '\r';
            lines.Add(s[pos..(cr ? nl - 1 : nl)]);
            eols.Add(cr ? "\r\n" : "\n");
            pos = nl + 1;
        }
        return (lines, eols);
    }

    /// <summary>The prevailing line ending, null when there is none.</summary>
    public string? MainEol()
    {
        int crlf = Eols.Count(e => e == "\r\n"), lf = Eols.Count(e => e == "\n");
        return crlf + lf == 0 ? null : crlf >= lf ? "\r\n" : "\n";
    }
}

/// <summary>Two-way merge of an existing file with the one being copied over it (no UI).</summary>
public static class TextMerge
{
    /// <summary>One past the last row of the block of differences starting at row <paramref name="start"/>.</summary>
    public static int HunkEnd(IReadOnlyList<DiffRow> rows, int start)
    {
        int i = start;
        while (i < rows.Count && rows[i].Kind != DiffKind.Same) i++;
        return i;
    }

    /// <summary>Builds the merged file: common lines and the picked side(s) of every hunk (rows: existing = left, new =
    /// right; no pick = existing). Keeps the encoding, BOM and line endings of the existing file; lines taken from the
    /// new one get its prevailing line ending.</summary>
    public static byte[] Compose(TextDoc existing, TextDoc fresh, IReadOnlyList<DiffRow> rows, IReadOnlyList<int> hunks, IReadOnlyList<Pick> picks)
    {
        var take = new List<(TextDoc Doc, int Line)>();
        for (int r = 0, h = 0; r < rows.Count;)
        {
            if (rows[r].Kind == DiffKind.Same)
            {
                take.Add((existing, rows[r++].L));
                continue;
            }
            int end = HunkEnd(rows, hunks[h]);
            var pick = picks[h++];
            if (pick != Pick.New)
                for (int i = r; i < end; i++) if (rows[i].L >= 0) take.Add((existing, rows[i].L));
            if (pick is Pick.New or Pick.Both)
                for (int i = r; i < end; i++) if (rows[i].R >= 0) take.Add((fresh, rows[i].R));
            r = end;
        }
        var main = existing.MainEol() ?? fresh.MainEol() ?? "\r\n";
        var sb = new StringBuilder();
        for (int i = 0; i < take.Count; i++)
        {
            var (doc, line) = take[i];
            var eol = doc.Eols[line];
            sb.Append(doc.Lines[line]);
            if (eol.Length == 0) sb.Append(i == take.Count - 1 ? "" : main); // was the last line of its file
            else sb.Append(doc == existing ? eol : main);
        }
        var text = sb.ToString();
        // a plain ASCII file has no encoding of its own: take over the new file's code page
        var enc = existing.Ascii && !fresh.IsUnicode ? fresh.Enc : existing.Enc;
        try
        {
            return [.. existing.Bom, .. enc.GetBytes(text)];
        }
        catch (EncoderFallbackException)
        {
            return new UTF8Encoding(false).GetBytes(text); // characters the existing file's code page doesn't have
        }
    }
}
