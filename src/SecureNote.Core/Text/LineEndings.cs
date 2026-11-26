using System.Text;

namespace SecureNote.Core.Text;

public enum LineEnding
{
    CrLf = 0,
    Lf = 1,
    Cr = 2,
}

public sealed record LineEndingStats(int CrLf, int Lf, int Cr)
{
    public bool IsMixed => (CrLf > 0 ? 1 : 0) + (Lf > 0 ? 1 : 0) + (Cr > 0 ? 1 : 0) > 1;
    public bool HasAny => CrLf + Lf + Cr > 0;

    /// <summary>Dominant style; CRLF when the text has no line break (Windows default).</summary>
    public LineEnding Dominant =>
        !HasAny ? LineEnding.CrLf
        : CrLf >= Lf && CrLf >= Cr ? LineEnding.CrLf
        : Lf >= Cr ? LineEnding.Lf
        : LineEnding.Cr;
}

public static class LineEndings
{
    public static string ToLabel(this LineEnding e) => e switch
    {
        LineEnding.CrLf => "CRLF",
        LineEnding.Lf => "LF",
        LineEnding.Cr => "CR",
        _ => "?",
    };

    public static string ToSequence(this LineEnding e) => e switch
    {
        LineEnding.CrLf => "\r\n",
        LineEnding.Lf => "\n",
        LineEnding.Cr => "\r",
        _ => "\r\n",
    };

    public static LineEndingStats Analyze(ReadOnlySpan<char> text)
    {
        int crlf = 0, lf = 0, cr = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; }
                else cr++;
            }
            else if (text[i] == '\n')
            {
                lf++;
            }
        }
        return new(crlf, lf, cr);
    }

    /// <summary>Rewrites every line break (CRLF, LF or lone CR) to <paramref name="target"/>.</summary>
    public static string Convert(string text, LineEnding target)
    {
        ArgumentNullException.ThrowIfNull(text);
        var seq = target.ToSequence();
        var sb = new StringBuilder(text.Length + 16);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                sb.Append(seq);
            }
            else if (c == '\n')
            {
                sb.Append(seq);
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }
}
