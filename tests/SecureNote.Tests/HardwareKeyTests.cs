using SecureNote.Hardware;
using SecureNote.Hardware.Simulated;
using SecureNote.Vault;
using SecureNote.Vault.Format;

namespace SecureNote.Tests;

/// <summary>Hardware scenarios with the simulated provider — no real FEITIAN / YubiKey needed.</summary>
public class HardwareKeyTests
{
    private const string Pwd = "correct horse battery staple";

    [Fact]
    public async Task Hardware_key_can_be_added_and_opens_the_vault_alone()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var sim = new SimulatedHardwareKeyProvider();
        sim.AddKey("FEITIAN simulée");
        var svc = TestSupport.Services(sim);

        var s = VaultSession.Create(path, Pwd, svc, withRecoveryCode: true).Session;
        var slot = await s.AddHardwareSlotAsync(sim, "Clé principale");
        s.Save();
        s.Dispose();

        Assert.Equal(KeySlotTypes.Fido2HmacSecret, slot.Type);
        using var o = await VaultSession.OpenAsync(path, new UnlockRequest { UseHardware = true }, svc);
        Assert.False(o.IsLocked);
    }

    [Fact]
    public async Task Missing_key_fails_but_backup_key_and_password_still_work()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var sim = new SimulatedHardwareKeyProvider();
        var svc = TestSupport.Services(sim);
        var s = VaultSession.Create(path, Pwd, svc, withRecoveryCode: false).Session;

        var main = sim.AddKey("Principale");
        await s.AddHardwareSlotAsync(sim, "Principale");
        main.IsConnected = false;
        var backup = sim.AddKey("Secours");
        await s.AddHardwareSlotAsync(sim, "Secours");
        s.Save();
        s.Dispose();

        // Main key lost, backup plugged in.
        using (var o = await VaultSession.OpenAsync(path, new UnlockRequest { UseHardware = true }, svc))
            Assert.False(o.IsLocked);

        // No key at all: hardware unlock fails, password still works.
        backup.IsConnected = false;
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { UseHardware = true }, svc));
        using (var o = await VaultSession.OpenAsync(path, new UnlockRequest { Password = Pwd }, svc))
            Assert.False(o.IsLocked);
    }

    [Fact]
    public async Task A_different_key_cannot_open_the_vault()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var sim = new SimulatedHardwareKeyProvider();
        var svc = TestSupport.Services(sim);
        var s = VaultSession.Create(path, Pwd, svc, false).Session;
        var enrolled = sim.AddKey("Enregistrée");
        await s.AddHardwareSlotAsync(sim, "Clé");
        s.Save();
        s.Dispose();

        enrolled.IsConnected = false;
        sim.AddKey("Clé d'un tiers");
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { UseHardware = true }, svc));
    }

    [Fact]
    public async Task Incompatible_key_without_hmac_secret_is_detected_and_refused()
    {
        using var dir = new TempDir();
        var sim = new SimulatedHardwareKeyProvider();
        sim.AddKey("U2F seulement", supportsHmacSecret: false);
        var svc = TestSupport.Services(sim);

        var info = Assert.Single(await sim.DetectAsync());
        Assert.Equal(CapabilityState.NotSupported, info.StateOf(HardwareCapability.HmacSecret));
        Assert.False(info.CanWrapVaultKey);
        Assert.NotEmpty(info.Limitations);

        var s = VaultSession.Create(dir.File("a.snvault"), Pwd, svc, false).Session;
        await Assert.ThrowsAsync<HardwareKeyIncompatibleException>(() => s.AddHardwareSlotAsync(sim, "x"));
        Assert.Single(s.KeySlots); // nothing was added
        s.Dispose();
    }

    [Fact]
    public async Task Password_AND_key_slot_requires_both_factors()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var sim = new SimulatedHardwareKeyProvider();
        var key = sim.AddKey();
        var svc = TestSupport.Services(sim);
        var s = VaultSession.Create(path, Pwd, svc, withRecoveryCode: true).Session;
        var combined = await s.AddHardwareSlotAsync(sim, "Mot de passe + clé", combinedPassword: "second secret long");
        s.Save();
        s.Dispose();

        var both = new UnlockRequest { Password = "second secret long", UseHardware = true, SlotId = combined.Id };
        using (var o = await VaultSession.OpenAsync(path, both, svc)) Assert.False(o.IsLocked);

        // Right key, wrong password.
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { Password = "faux", UseHardware = true, SlotId = combined.Id }, svc));
        // Right password, key absent.
        key.IsConnected = false;
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, both, svc));
    }

    [Fact]
    public async Task Removing_a_key_slot_revokes_that_key()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var sim = new SimulatedHardwareKeyProvider();
        sim.AddKey();
        var svc = TestSupport.Services(sim);
        var s = VaultSession.Create(path, Pwd, svc, false).Session;
        var slot = await s.AddHardwareSlotAsync(sim, "Ancienne clé");
        s.Save();
        s.RemoveSlot(slot.Id);
        s.Save();
        s.Dispose();
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { UseHardware = true }, svc));
    }

    [Fact]
    public async Task Credential_id_is_stored_but_is_not_the_key()
    {
        using var dir = new TempDir();
        var path = dir.File("a.snvault");
        var sim = new SimulatedHardwareKeyProvider();
        sim.AddKey();
        var svc = TestSupport.Services(sim);
        var s = VaultSession.Create(path, Pwd, svc, false).Session;
        var slot = await s.AddHardwareSlotAsync(sim, "Clé");
        s.Save();
        s.Dispose();

        // An attacker knowing every public value of the slot (credential id, salt) but owning another key fails.
        var attacker = new SimulatedHardwareKeyProvider();
        attacker.AddKey();
        var attackerSvc = TestSupport.Services(attacker);
        Assert.NotEmpty(slot.Hardware!.CredentialId);
        await Assert.ThrowsAsync<VaultUnlockException>(() => VaultSession.OpenAsync(path, new UnlockRequest { UseHardware = true }, attackerSvc));
    }
}
