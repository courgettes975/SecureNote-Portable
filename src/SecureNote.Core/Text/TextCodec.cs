using System.Globalization;
using System.Text;

namespace SecureNote.Core.Text;

public sealed record DetectedEncoding(string EncodingId, bool HasBom, string Reason);

/// <summary>A character that the target encoding cannot represent.</summary>
public sealed record LostCharacter(int Index, int Line, int Column, string Text, int CodePoint)
{
    public string Display => $"Ligne {Line}, col. {Column} : « {Text} » (U+{CodePoint:X4})";
}

public sealed record DecodedText(string Text, string EncodingId, bool HasBom, LineEnding LineEnding, bool HadInvalidBytes);

/// <summary>
/// Encoding detection, decoding, encoding and the two operations the UI must keep distinct:
/// <list type="bullet">
/// <item><b>Reinterpret</b> ("Interpréter comme …"): same bytes, read with another encoding. The text changes, no character is "converted".</item>
/// <item><b>Convert</b> ("Convertir vers …"): same characters, stored with another encoding. Characters may be lost: check <see cref="FindUnrepresentable"/> first.</item>
/// </list>
/// </summary>
public static class TextCodec
{
    /// <summary>Detects BOM, then strict UTF-8, then UTF-16 without BOM (NUL-byte heuristic), else the system ANSI code page.</summary>
    public static DetectedEncoding Detect(ReadOnlySpan<byte> data)
    {
        EncodingCatalog.EnsureRegistered();
        // Order matters: UTF-32 LE BOM starts with the UTF-16 LE BOM.
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00])) return new(EncodingCatalog.Utf32LeId, true, "BOM UTF-32 LE");
        if (data.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF])) return new(EncodingCatalog.Utf32BeId, true, "BOM UTF-32 BE");
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return new(EncodingCatalog.Utf8Id, true, "BOM UTF-8");
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return new(EncodingCatalog.Utf16LeId, true, "BOM UTF-16 LE");
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return new(EncodingCatalog.Utf16BeId, true, "BOM UTF-16 BE");

        if (data.Length == 0) return new(EncodingCatalog.Utf8Id, false, "Fichier vide");

        // UTF-16 without BOM: lots of NUL bytes on one parity.
        if (data.Length >= 4 && data.Length % 2 == 0)
        {
            int evenNul = 0, oddNul = 0, sample = Math.Min(data.Length, 4096);
            for (int i = 0; i < sample; i++)
            {
                if (data[i] == 0) { if (i % 2 == 0) evenNul++; else oddNul++; }
            }
            int pairs = sample / 2;
            if (oddNul > pairs * 0.4 && evenNul < pairs * 0.05) return new(EncodingCatalog.Utf16LeId, false, "Heuristique UTF-16 LE (octets nuls)");
            if (evenNul > pairs * 0.4 && oddNul < pairs * 0.05) return new(EncodingCatalog.Utf16BeId, false, "Heuristique UTF-16 BE (octets nuls)");
        }

        bool ascii = true;
        foreach (var b in data) { if (b >= 0x80) { ascii = false; break; } }
        if (ascii) return new(EncodingCatalog.Utf8Id, false, "ASCII pur (compatible UTF-8)");

        if (System.Text.Unicode.Utf8.IsValid(data)) return new(EncodingCatalog.Utf8Id, false, "UTF-8 valide");

        return new(EncodingCatalog.AnsiId, false, "Octets non UTF-8 : page de codes ANSI du système");
    }

    /// <summary>Decodes bytes with the given encoding, removing its BOM when present. Invalid bytes become U+FFFD.</summary>
    public static DecodedText Decode(ReadOnlySpan<byte> data, string encodingId)
    {
        var bom = EncodingCatalog.Bom(encodingId);
        bool hasBom = bom.Length > 0 && data.StartsWith(bom);
        var payload = hasBom ? data[bom.Length..] : data;

        bool invalid = false;
        string text;
        try
        {
            text = EncodingCatalog.Create(encodingId, strict: true).GetString(payload);
        }
        catch (DecoderFallbackException)
        {
            invalid = true;
            text = EncodingCatalog.Create(encodingId, strict: false).GetString(payload);
        }
        return new(text, encodingId, hasBom, LineEndings.Analyze(text).Dominant, invalid);
    }

    /// <summary>Auto-detects then decodes (used by TXT import).</summary>
    public static DecodedText DecodeAuto(ReadOnlySpan<byte> data) => Decode(data, Detect(data).EncodingId);

    /// <summary>
    /// Encodes text. Throws <see cref="EncoderFallbackException"/> if a character is not representable
    /// unless <paramref name="allowLoss"/> (characters are then replaced by '?').
    /// </summary>
    public static byte[] Encode(string text, string encodingId, bool withBom, bool allowLoss = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        var enc = EncodingCatalog.Create(encodingId, strict: !allowLoss);
        var body = enc.GetBytes(text);
        var bom = withBom ? EncodingCatalog.Bom(encodingId) : [];
        if (bom.Length == 0) return body;
        var result = new byte[bom.Length + body.Length];
        bom.CopyTo(result, 0);
        body.CopyTo(result, bom.Length);
        return result;
    }

    /// <summary>Lists characters that would be lost if <paramref name="text"/> were converted to <paramref name="encodingId"/> (preview before conversion).</summary>
    public static IReadOnlyList<LostCharacter> FindUnrepresentable(string text, string encodingId, int max = 1000)
    {
        ArgumentNullException.ThrowIfNull(text);
        var info = EncodingCatalog.Get(encodingId);
        var lost = new List<LostCharacter>();
        if (info.IsUnicode)
        {
            // Unicode encodings represent every scalar value; only lone surrogates are lost.
            for (int i = 0; i < text.Length && lost.Count < max; i++)
            {
                if (char.IsSurrogate(text[i]) && !(char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])))
                    lost.Add(Make(text, i, text[i].ToString(), text[i]));
                else if (char.IsHighSurrogate(text[i])) i++;
            }
            return lost;
        }

        var enc = EncodingCatalog.Create(encodingId, strict: true);
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext() && lost.Count < max)
        {
            var element = (string)e.Current;
            try
            {
                var bytes = enc.GetBytes(element);
                // Round-trip check: "best fit" mappings (e.g. 'Ā' -> 'A') must count as loss.
                if (!string.Equals(enc.GetString(bytes), element, StringComparison.Ordinal))
                    lost.Add(Make(text, e.ElementIndex, element, char.ConvertToUtf32(element, 0)));
            }
            catch (EncoderFallbackException)
            {
                lost.Add(Make(text, e.ElementIndex, element, char.IsSurrogate(element[0]) && element.Length > 1 && char.IsSurrogatePair(element, 0) ? char.ConvertToUtf32(element, 0) : element[0]));
            }
        }
        return lost;
    }

    /// <summary>
    /// "Interpréter comme": returns the text obtained by re-reading the note's bytes (as stored with
    /// <paramref name="currentEncodingId"/>) with <paramref name="newEncodingId"/>. Does not modify anything.
    /// </summary>
    public static string Reinterpret(string text, string currentEncodingId, string newEncodingId)
    {
        var bytes = Encode(text, currentEncodingId, withBom: false, allowLoss: true);
        return Decode(bytes, newEncodingId).Text;
    }

    private static LostCharacter Make(string text, int index, string element, int codePoint)
    {
        int line = 1, col = 1;
        for (int i = 0; i < index; i++)
        {
            if (text[i] == '\n' || (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))) { line++; col = 1; }
            else if (text[i] != '\r') col++;
        }
        return new(index, line, col, element, codePoint);
    }
}
