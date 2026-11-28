using SecureNote.Hardware;
using SecureNote.Hardware.SmartCard;

namespace SecureNote.Tests;

/// <summary>Phase 6 probe: detects PIV / OTP applets with SELECT only and never offers an unlock method.</summary>
public class SmartCardProbeTests
{
    private sealed class FakeBus(params (string Reader, Func<byte[], byte[]>? Card)[] readers) : ISmartCardBus
    {
        public List<byte[]> Sent { get; } = [];
        public bool Stopped { get; init; }
        public bool IsAvailable => true;

        public IReadOnlyList<string> ListReaders() =>
            Stopped ? throw new HardwareKeyException("Le service « Carte à puce » de Windows n'est pas démarré.") : readers.Select(r => r.Reader).ToList();

        public ISmartCardSession? Connect(string reader)
        {
            var card = readers.First(r => r.Reader == reader).Card;
            return card is null ? null : new Session(this, card);
        }

        private sealed class Session(FakeBus bus, Func<byte[], byte[]> card) : ISmartCardSession
        {
            public byte[] Transmit(byte[] commandApdu)
            {
                bus.Sent.Add(commandApdu);
                return card(commandApdu);
            }

            public void Dispose() { }
        }
    }

    private static byte[] Sw(byte sw1, byte sw2) => [sw1, sw2];

    /// <summary>A card that answers 90 00 for the AIDs in <paramref name="known"/> and 6A 82 otherwise.</summary>
    private static Func<byte[], byte[]> CardWith(params byte[][] known) => apdu =>
    {
        var aid = apdu[5..(5 + apdu[4])];
        return known.Any(k => aid.AsSpan().SequenceEqual(k)) ? Sw(0x90, 0x00) : Sw(0x6A, 0x82);
    };

    [Fact]
    public async Task Piv_card_is_reported_but_unlock_is_not_offered()
    {
        var provider = new SmartCardProbeProvider(new FakeBus(("Lecteur A", CardWith(SmartCardProbeProvider.PivAid))));
        var info = Assert.Single(await provider.DetectAsync());

        Assert.Equal(CapabilityState.Supported, info.StateOf(HardwareCapability.Piv));
        Assert.Equal(CapabilityState.NotSupported, info.StateOf(HardwareCapability.ChallengeResponse));
        Assert.False(info.CanWrapVaultKey);
        Assert.False(provider.SupportsHmacSecretOperations);
    }

    [Fact]
    public async Task Otp_applet_alone_is_never_called_supported()
    {
        var provider = new SmartCardProbeProvider(new FakeBus(("Lecteur A", CardWith(SmartCardProbeProvider.YubicoOtpAid))));
        var info = Assert.Single(await provider.DetectAsync());

        Assert.Equal(CapabilityState.NotSupported, info.StateOf(HardwareCapability.Piv));
        // The applet exists, but the HMAC-SHA1 slot configuration is not checked: stays Unknown.
        Assert.Equal(CapabilityState.Unknown, info.StateOf(HardwareCapability.ChallengeResponse));
    }

    [Fact]
    public async Task Only_select_commands_are_sent()
    {
        var bus = new FakeBus(("Lecteur A", CardWith()));
        await new SmartCardProbeProvider(bus).DetectAsync();

        Assert.NotEmpty(bus.Sent);
        Assert.All(bus.Sent, apdu => Assert.Equal(new byte[] { 0x00, 0xA4, 0x04, 0x00 }, apdu[..4]));
    }

    [Fact]
    public async Task Empty_reader_and_no_reader_and_stopped_service_are_reported_without_conclusion()
    {
        var empty = Assert.Single(await new SmartCardProbeProvider(new FakeBus(("Lecteur vide", null))).DetectAsync());
        Assert.Equal(HardwareKeyStatus.NotPresent, empty.Status);

        var none = Assert.Single(await new SmartCardProbeProvider(new FakeBus()).DetectAsync());
        Assert.Equal(HardwareKeyStatus.NotPresent, none.Status);

        var stopped = Assert.Single(await new SmartCardProbeProvider(new FakeBus { Stopped = true }).DetectAsync());
        Assert.Equal(HardwareKeyStatus.Incompatible, stopped.Status);
        Assert.Equal(CapabilityState.Unknown, stopped.StateOf(HardwareCapability.Piv));
    }

    [Fact]
    public async Task Unexpected_answer_is_unknown_not_absent()
    {
        var provider = new SmartCardProbeProvider(new FakeBus(("Lecteur A", _ => Sw(0x69, 0x85))));
        var info = Assert.Single(await provider.DetectAsync());

        Assert.Equal(CapabilityState.Unknown, info.StateOf(HardwareCapability.Piv));
    }

    [Fact]
    public async Task Probe_cannot_enroll_or_read_a_secret()
    {
        var provider = new SmartCardProbeProvider(new FakeBus());

        await Assert.ThrowsAsync<HardwareKeyIncompatibleException>(() => provider.EnrollHmacSecretAsync("rp", "x"));
        await Assert.ThrowsAsync<HardwareKeyIncompatibleException>(() => provider.GetHmacSecretAsync(new HmacSecretRequest("rp", [1], new byte[32])));
    }
}
