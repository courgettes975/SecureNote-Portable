namespace SecureNote.Vault;

/// <summary>
/// Progressive delay after failed unlock attempts, per vault, in memory only.
/// It slows down automated attempts through the UI; it is NOT a protection against offline brute force
/// (Argon2id is) and it never makes a vault permanently inaccessible.
/// </summary>
public sealed class UnlockThrottle
{
    private readonly Dictionary<string, (int Failures, DateTimeOffset NotBefore)> _state = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<DateTimeOffset> _clock;

    public UnlockThrottle(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Free attempts before delays start.</summary>
    public int FreeAttempts { get; init; } = 3;

    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(60);

    public TimeSpan RemainingDelay(string vaultKey)
    {
        if (!_state.TryGetValue(vaultKey, out var s)) return TimeSpan.Zero;
        var left = s.NotBefore - _clock();
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    public int Failures(string vaultKey) => _state.TryGetValue(vaultKey, out var s) ? s.Failures : 0;

    public void RecordFailure(string vaultKey)
    {
        int failures = Failures(vaultKey) + 1;
        var delay = TimeSpan.Zero;
        if (failures > FreeAttempts)
        {
            var seconds = Math.Pow(2, failures - FreeAttempts); // 2, 4, 8, 16, 32, 60…
            delay = TimeSpan.FromSeconds(Math.Min(seconds, MaxDelay.TotalSeconds));
        }
        _state[vaultKey] = (failures, _clock() + delay);
    }

    public void RecordSuccess(string vaultKey) => _state.Remove(vaultKey);
}
