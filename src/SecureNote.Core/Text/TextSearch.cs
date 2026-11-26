using System.Text.RegularExpressions;

namespace SecureNote.Core.Text;

public sealed record SearchOptions(string Query, bool CaseSensitive = false, bool UseRegex = false, bool WholeWord = false);

public sealed record SearchMatch(int Index, int Length, int Line, int Column, string Preview);

/// <summary>Plain / regular-expression search and replace, shared by "in note", "in notebook" and "in vault" searches.</summary>
public static class TextSearch
{
    /// <summary>A pathological expression must not freeze the application.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>Throws <see cref="ArgumentException"/> when the regular expression is invalid or the query is empty.</summary>
    public static Regex BuildRegex(SearchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrEmpty(options.Query)) throw new ArgumentException("Recherche vide.", nameof(options));
        var pattern = options.UseRegex ? options.Query : Regex.Escape(options.Query);
        if (options.WholeWord) pattern = $@"\b(?:{pattern})\b";
        var flags = RegexOptions.Multiline | RegexOptions.CultureInvariant;
        if (!options.CaseSensitive) flags |= RegexOptions.IgnoreCase;
        return new Regex(pattern, flags, Timeout);
    }

    public static IReadOnlyList<SearchMatch> FindAll(string text, SearchOptions options, int max = 1000)
    {
        ArgumentNullException.ThrowIfNull(text);
        var regex = BuildRegex(options);
        var results = new List<SearchMatch>();
        int line = 1, lineStart = 0, scanned = 0;
        try
        {
            foreach (Match m in regex.Matches(text))
            {
                if (m.Length == 0) continue;
                for (; scanned < m.Index; scanned++)
                {
                    char c = text[scanned];
                    if (c == '\n' || (c == '\r' && (scanned + 1 >= text.Length || text[scanned + 1] != '\n')))
                    {
                        line++;
                        lineStart = scanned + 1;
                    }
                }
                results.Add(new SearchMatch(m.Index, m.Length, line, m.Index - lineStart + 1, Preview(text, lineStart, m.Index)));
                if (results.Count >= max) break;
            }
        }
        catch (RegexMatchTimeoutException ex)
        {
            throw new ArgumentException("Expression trop coûteuse : recherche interrompue.", nameof(options), ex);
        }
        return results;
    }

    /// <summary>Replaces every match. In plain mode the replacement is literal; in regex mode $1, $2… are honoured.</summary>
    public static string ReplaceAll(string text, SearchOptions options, string replacement, out int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(replacement);
        var regex = BuildRegex(options);
        int n = 0;
        try
        {
            var result = options.UseRegex
                ? regex.Replace(text, m => { n++; return m.Result(replacement); })
                : regex.Replace(text, _ => { n++; return replacement; });
            count = n;
            return result;
        }
        catch (RegexMatchTimeoutException ex)
        {
            throw new ArgumentException("Expression trop coûteuse : remplacement interrompu.", nameof(options), ex);
        }
    }

    private static string Preview(string text, int lineStart, int matchIndex)
    {
        int end = text.IndexOfAny(['\r', '\n'], matchIndex);
        if (end < 0) end = text.Length;
        int start = Math.Max(lineStart, matchIndex - 40);
        int length = Math.Min(end - start, 120);
        var s = text.Substring(start, length).Trim();
        return (start > lineStart ? "…" : "") + s + (start + length < end ? "…" : "");
    }
}
