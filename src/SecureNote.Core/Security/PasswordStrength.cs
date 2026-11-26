namespace SecureNote.Core.Security;

public enum PasswordStrengthLevel
{
    TooWeak = 0,
    Weak = 1,
    Fair = 2,
    Strong = 3,
    VeryStrong = 4,
}

public sealed record PasswordStrengthResult(PasswordStrengthLevel Level, double EstimatedBits, IReadOnlyList<string> Warnings)
{
    /// <summary>Minimum accepted when creating a vault (the UI refuses anything below).</summary>
    public bool IsAcceptable => Level >= PasswordStrengthLevel.Fair;
}

/// <summary>
/// Conservative, offline password strength estimate (no dictionary download, no network).
/// It is an indicator for the user, not a guarantee: the real protection is Argon2id plus the
/// entropy the user actually chose.
/// </summary>
public static class PasswordStrength
{
    private static readonly string[] CommonFragments =
    [
        "password", "motdepasse", "azerty", "qwerty", "123456", "000000", "111111", "abc123",
        "letmein", "admin", "welcome", "bonjour", "soleil", "iloveyou", "dragon", "monkey",
        "football", "secret", "securenote", "passw0rd", "p@ssw0rd",
    ];

    public static PasswordStrengthResult Evaluate(string? password)
    {
        var warnings = new List<string>();
        if (string.IsNullOrEmpty(password))
        {
            return new(PasswordStrengthLevel.TooWeak, 0, ["Mot de passe vide."]);
        }

        int pool = 0;
        bool lower = false, upper = false, digit = false, symbol = false, other = false;
        foreach (var c in password)
        {
            if (char.IsAsciiLetterLower(c)) lower = true;
            else if (char.IsAsciiLetterUpper(c)) upper = true;
            else if (char.IsAsciiDigit(c)) digit = true;
            else if (c < 128) symbol = true;
            else other = true;
        }
        if (lower) pool += 26;
        if (upper) pool += 26;
        if (digit) pool += 10;
        if (symbol) pool += 33;
        if (other) pool += 100;

        // Count only "effective" length: long runs of the same character add little entropy.
        int effective = 0;
        char prev = '\0';
        int run = 0;
        foreach (var c in password)
        {
            run = c == prev ? run + 1 : 0;
            prev = c;
            if (run < 2) effective++;
        }

        double bits = effective * Math.Log2(Math.Max(pool, 2));

        // Passphrases: words separated by spaces/dashes get a floor based on word count.
        int words = password.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries).Length;
        if (words >= 4)
        {
            bits = Math.Max(bits, words * 11.0); // ~2000-word list lower bound per word
        }

        var lowerPwd = password.ToLowerInvariant();
        foreach (var f in CommonFragments)
        {
            if (lowerPwd.Contains(f, StringComparison.Ordinal))
            {
                bits -= 20;
                warnings.Add("Contient une séquence très courante.");
                break;
            }
        }
        if (IsSequential(lowerPwd))
        {
            bits -= 15;
            warnings.Add("Contient une suite de caractères consécutifs.");
        }
        if (password.Length < 10)
        {
            warnings.Add("Moins de 10 caractères.");
        }

        bits = Math.Max(0, bits);
        var level = bits switch
        {
            < 28 => PasswordStrengthLevel.TooWeak,
            < 45 => PasswordStrengthLevel.Weak,
            < 60 => PasswordStrengthLevel.Fair,
            < 80 => PasswordStrengthLevel.Strong,
            _ => PasswordStrengthLevel.VeryStrong,
        };
        if (password.Length < 8)
        {
            level = PasswordStrengthLevel.TooWeak;
        }
        return new(level, Math.Round(bits, 1), warnings);
    }

    private static bool IsSequential(string s)
    {
        int asc = 0;
        for (int i = 1; i < s.Length; i++)
        {
            asc = s[i] == s[i - 1] + 1 ? asc + 1 : 0;
            if (asc >= 3) return true;
        }
        return false;
    }
}
