using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using SecureNote.App.ViewModels;
using SecureNote.Core.Diagnostics;
using SecureNote.Core.Portable;
using SecureNote.Core.Settings;
using SecureNote.Crypto;
using SecureNote.Hardware;
using SecureNote.Hardware.Simulated;
using SecureNote.Vault;
using SecureNote.Vault.Format;
using SecureNote.Vault.Storage;

namespace SecureNote.App.Tests;

/// <summary>Security menu and hardware unlock, driven with the simulated key provider (no real key needed).</summary>
public sealed class SecurityUiTests : IDisposable
{
    private const string Pwd = "cheval correct pile agrafe";
    private const int Add = 0, ChangePassword = 1, NewCode = 2, Remove = 3, Close = 4;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "sn-sec-" + Guid.NewGuid().ToString("N"));
    private readonly PortablePaths _paths;
    private readonly AppSettings _settings = new();
    private readonly SafeLog _log;
    private readonly FakeDialogs _dialogs = new();
    private readonly SimulatedHardwareKeyProvider _sim = new();
    private readonly VaultCryptoServices _crypto;
    private readonly UnlockThrottle _throttle = new();

    public SecurityUiTests()
    {
        _crypto = new VaultCryptoServices
        {
            Kdf = new Argon2idKdf { AllowWeakParameters = true },
            Aead = new AesGcmCipher(),
            Hardware = new HardwareKeyRegistry([_sim]),
            PasswordParameters = new Argon2idParameters(1024, 1, 1),
            RecoveryParameters = new Argon2idParameters(1024, 1, 1),
        };
        _paths = new PortablePaths(_root);
        _paths.EnsureCreated();
        _log = new SafeLog(_paths.Logs);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); }
        catch (IOException) { }
    }

    private string VaultPath => Path.Combine(_paths.Vaults, "sec.snvault");

    private VaultViewModel NewVaultPage(bool withRecovery = false)
    {
        var session = VaultSession.Create(VaultPath, Pwd, _crypto, withRecovery).Session;
        return new VaultViewModel(session, _paths, _settings, _log, new BackupManager(_paths.Backups), _dialogs, _crypto, _ => { });
    }

    private async Task<VaultSession?> UnlockFromWelcomeAsync(Func<WelcomeViewModel, Task> action)
    {
        VaultSession? opened = null;
        var welcome = new WelcomeViewModel(_paths, _settings, _log, _crypto, _throttle, _dialogs, s => opened = s, VaultPath, null);
        await action(welcome);
        LastWelcome = welcome;
        return opened;
    }

    private WelcomeViewModel? LastWelcome { get; set; }

    [AvaloniaFact]
    public async Task Hardware_key_is_enrolled_tested_saved_and_then_unlocks_the_vault()
    {
        var vm = NewVaultPage();
        Assert.NotEqual("", vm.RecoveryWarningText); // single method: warned
        _sim.AddKey("FEITIAN simulée");

        _dialogs.Picks.Enqueue((0, Add));
        _dialogs.Choices.Enqueue(0);                 // clé seule
        _dialogs.Prompts.Enqueue("Clé principale");
        _dialogs.Picks.Enqueue((-1, Close));
        await vm.ManageUnlockMethodsCommand.ExecuteAsync(null);

        var slot = Assert.Single(vm.Session.KeySlots, s => s.Type == KeySlotTypes.Fido2HmacSecret);
        Assert.Equal("Clé principale", slot.Label);
        Assert.False(vm.Session.IsDirty);            // written to disk immediately
        Assert.Equal("", vm.RecoveryWarningText);    // two independent methods now
        Assert.Contains(_dialogs.Log, l => l.Contains("TROIS fois", StringComparison.Ordinal));
        vm.SaveAndClose();

        using var opened = await UnlockFromWelcomeAsync(w => w.OpenWithHardwareKeyCommand.ExecuteAsync(null));
        Assert.NotNull(opened);
        Assert.True(LastWelcome!.CanUseHardwareKey);
    }

    [AvaloniaFact]
    public async Task Incompatible_or_cancelled_key_changes_nothing()
    {
        var vm = NewVaultPage();
        _sim.AddKey("U2F seulement", supportsHmacSecret: false);

        _dialogs.Picks.Enqueue((0, Add));
        _dialogs.Choices.Enqueue(0);
        _dialogs.Prompts.Enqueue("Vieille clé");
        _dialogs.Picks.Enqueue((0, Add));            // second attempt: user cancels the Windows prompt
        _dialogs.Choices.Enqueue(0);
        _dialogs.Prompts.Enqueue("Autre");
        _dialogs.Picks.Enqueue((-1, Close));
        // The cancellation is switched on after the first attempt, when the second label is requested.
        _dialogs.PromptHandler = _ =>
        {
            var label = _dialogs.Prompts.Dequeue();
            if (label == "Autre") _sim.SimulateUserCancel = true;
            return label;
        };
        await vm.ManageUnlockMethodsCommand.ExecuteAsync(null);

        Assert.Single(vm.Session.KeySlots);
        Assert.False(vm.Session.IsDirty);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Clé non ajoutée", StringComparison.Ordinal) && l.Contains("hmac-secret", StringComparison.Ordinal));
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Clé non ajoutée", StringComparison.Ordinal) && l.Contains("annulée", StringComparison.Ordinal));
        vm.SaveAndClose();
    }

    [AvaloniaFact]
    public async Task Cancelled_or_missing_key_at_unlock_is_reported_and_cancel_is_not_a_failed_attempt()
    {
        var session = VaultSession.Create(VaultPath, Pwd, _crypto, false).Session;
        var key = _sim.AddKey();
        await session.AddHardwareSlotAsync(_sim, "Clé");
        session.Save();
        session.Dispose();

        _sim.SimulateUserCancel = true;
        Assert.Null(await UnlockFromWelcomeAsync(w => w.OpenWithHardwareKeyCommand.ExecuteAsync(null)));
        Assert.Contains("annulée", LastWelcome!.OpenError, StringComparison.Ordinal);
        Assert.Equal(0, _throttle.Failures(VaultPath));

        _sim.SimulateUserCancel = false;
        key.IsConnected = false;
        Assert.Null(await UnlockFromWelcomeAsync(w => w.OpenWithHardwareKeyCommand.ExecuteAsync(null)));
        Assert.Contains("absente ou non reconnue", LastWelcome!.OpenError, StringComparison.Ordinal);
        Assert.Equal(1, _throttle.Failures(VaultPath));

        // The password still opens the vault: losing the key is survivable.
        using var opened = await UnlockFromWelcomeAsync(w => { w.OpenPassword = Pwd; return w.OpenCommand.ExecuteAsync(null); });
        Assert.NotNull(opened);
    }

    [AvaloniaFact]
    public async Task Password_AND_key_method_needs_both_from_the_welcome_page()
    {
        var vm = NewVaultPage(withRecovery: true);
        var key = _sim.AddKey();
        _dialogs.Picks.Enqueue((0, Add));
        _dialogs.Choices.Enqueue(1);                 // mot de passe ET clé
        _dialogs.Passwords.Enqueue("second secret tres long 42");
        _dialogs.Prompts.Enqueue("Double facteur");
        _dialogs.Picks.Enqueue((-1, Close));
        await vm.ManageUnlockMethodsCommand.ExecuteAsync(null);
        Assert.Single(vm.Session.KeySlots, s => s.Type == KeySlotTypes.PasswordAndFido2);
        vm.SaveAndClose();

        // The combined password alone (box unchecked) is refused.
        Assert.Null(await UnlockFromWelcomeAsync(w => { w.OpenPassword = "second secret tres long 42"; return w.OpenCommand.ExecuteAsync(null); }));
        // Password + key: accepted.
        var ok = await UnlockFromWelcomeAsync(w => { w.OpenPassword = "second secret tres long 42"; w.PasswordWithKey = true; return w.OpenCommand.ExecuteAsync(null); });
        Assert.NotNull(ok);
        ok!.Dispose();
        // Password + key absent: refused.
        key.IsConnected = false;
        Assert.Null(await UnlockFromWelcomeAsync(w => { w.OpenPassword = "second secret tres long 42"; w.PasswordWithKey = true; return w.OpenCommand.ExecuteAsync(null); }));
    }

    [AvaloniaFact]
    public async Task Password_change_and_weak_password_refusal()
    {
        var vm = NewVaultPage();
        _dialogs.Picks.Enqueue((0, ChangePassword));
        _dialogs.Passwords.Enqueue("azerty");        // refused
        _dialogs.Picks.Enqueue((0, ChangePassword));
        _dialogs.Passwords.Enqueue("nouvelle phrase de passe longue");
        _dialogs.Picks.Enqueue((-1, Close));
        await vm.ManageUnlockMethodsCommand.ExecuteAsync(null);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Mot de passe trop faible", StringComparison.Ordinal));
        Assert.False(vm.Session.IsDirty);
        vm.SaveAndClose();

        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = Pwd }, _crypto));
        using var o = await VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = "nouvelle phrase de passe longue" }, _crypto);
        Assert.False(o.IsLocked);
    }

    [AvaloniaFact]
    public async Task Change_password_from_the_security_menu()
    {
        var vm = NewVaultPage();
        _dialogs.Passwords.Enqueue("azerty");                                  // refused
        await vm.ChangeMainPasswordCommand.ExecuteAsync(null);
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Mot de passe trop faible", StringComparison.Ordinal));
        Assert.False(vm.Session.IsDirty);

        _dialogs.Passwords.Enqueue("mot de passe direct tres long 77");
        await vm.ChangeMainPasswordCommand.ExecuteAsync(null);
        vm.SaveAndClose();

        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = Pwd }, _crypto));
        using var o = await VaultSession.OpenAsync(VaultPath, new UnlockRequest { Password = "mot de passe direct tres long 77" }, _crypto);
        Assert.False(o.IsLocked);
    }

    [AvaloniaFact]
    public async Task New_recovery_code_must_be_typed_back_correctly_and_last_method_cannot_be_removed()
    {
        var vm = NewVaultPage();
        int attempts = 0;
        _dialogs.PromptHandler = _ =>
        {
            // First answer is wrong (the code is shown again), second one is the code read from the dialog.
            if (attempts++ == 0) return RecoveryCode.Generate();
            var shown = _dialogs.Log.Last(l => l.StartsWith("info:Nouveau code", StringComparison.Ordinal));
            return Regex.Match(shown, "([0-9A-Z]{4}-){7}[0-9A-Z]{4}").Value;
        };
        _dialogs.Picks.Enqueue((0, NewCode));
        _dialogs.Picks.Enqueue((0, Remove));         // remove the password: allowed (the code remains), with a warning
        _dialogs.Confirms.Enqueue(true);
        _dialogs.Picks.Enqueue((0, Remove));         // remove the last method: refused
        _dialogs.Picks.Enqueue((-1, Close));
        await vm.ManageUnlockMethodsCommand.ExecuteAsync(null);

        Assert.Equal(2, _dialogs.Log.Count(l => l.StartsWith("info:Nouveau code", StringComparison.Ordinal)));
        Assert.Contains(_dialogs.Log, l => l.StartsWith("confirm:Supprimer une méthode", StringComparison.Ordinal) && l.Contains("UNE méthode", StringComparison.Ordinal));
        Assert.Contains(_dialogs.Log, l => l.StartsWith("info:Suppression impossible", StringComparison.Ordinal));
        var remaining = Assert.Single(vm.Session.KeySlots);
        Assert.Equal(KeySlotTypes.Recovery, remaining.Type);
        Assert.NotEqual("", vm.RecoveryWarningText);

        var code = Regex.Match(_dialogs.Log.Last(l => l.StartsWith("info:Nouveau code", StringComparison.Ordinal)), "([0-9A-Z]{4}-){7}[0-9A-Z]{4}").Value;
        vm.SaveAndClose();
        using var o = await VaultSession.OpenAsync(VaultPath, new UnlockRequest { RecoveryCode = code }, _crypto);
        Assert.False(o.IsLocked);
    }

    [AvaloniaFact]
    public async Task Abandoning_the_recovery_code_test_keeps_nothing()
    {
        var vm = NewVaultPage();
        _dialogs.Picks.Enqueue((0, NewCode));
        _dialogs.Prompts.Enqueue(null);              // user cancels the retyping
        _dialogs.Picks.Enqueue((-1, Close));
        await vm.ManageUnlockMethodsCommand.ExecuteAsync(null);
        Assert.Single(vm.Session.KeySlots);
        vm.SaveAndClose();
    }
}
