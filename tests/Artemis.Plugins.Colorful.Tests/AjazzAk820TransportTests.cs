using Artemis.Plugins.Colorful.Ajazz;

namespace Artemis.Plugins.Colorful.Tests;

public sealed class AjazzAk820TransportTests
{
    private static (byte r, byte g, byte b)[] RampColors() =>
        Enumerable.Range(0, AjazzAk820KeyMap.KeyCount)
            .Select(i => ((byte)(i + 1), (byte)(255 - i), (byte)(i * 3 % 256)))
            .ToArray();

    private static (AjazzAk820Transport Transport, FakeFeatureReportChannel Channel) Create()
    {
        FakeFeatureReportChannel channel = new();
        return (new AjazzAk820Transport(channel, commandDelayMs: 0, responseDelayMs: 0), channel);
    }

    private static void AssertHeader(byte[] buffer, byte command, byte subCommand = 0, ushort value = 0)
    {
        Assert.Equal(65, buffer.Length);
        Assert.Equal(0x00, buffer[0]);
        Assert.Equal(0x04, buffer[1]);
        Assert.Equal(command, buffer[2]);
        Assert.Equal(subCommand, buffer[3]);
        Assert.Equal(value & 0xFF, buffer[9]);
        Assert.Equal(value >> 8, buffer[10]);
    }

    [Fact]
    public void ApplyColor_SendsVerifiedStaticTransaction()
    {
        (AjazzAk820Transport transport, FakeFeatureReportChannel channel) = Create();
        using (transport)
        {
            transport.ApplyColor(0x11, 0x22, 0x33);
        }

        Assert.Equal(5, channel.SetFeatureCalls.Count);
        Assert.Equal(5, channel.GetFeatureCalls);
        Assert.True(channel.Disposed);

        AssertHeader(channel.SetFeatureCalls[0], 0x18, value: 1);
        AssertHeader(channel.SetFeatureCalls[1], 0x13, value: 1);

        byte[] mode = channel.SetFeatureCalls[2];
        Assert.Equal(0x07, mode[1]);
        Assert.Equal(0x11, mode[2]);
        Assert.Equal(0x22, mode[3]);
        Assert.Equal(0x33, mode[4]);
        Assert.Equal(0, mode[9]);
        Assert.Equal(5, mode[10]);
        Assert.Equal(0, mode[11]);
        Assert.Equal(0, mode[12]);
        Assert.Equal(0x55, mode[15]);
        Assert.Equal(0xAA, mode[16]);

        AssertHeader(channel.SetFeatureCalls[3], 0x02);
        AssertHeader(channel.SetFeatureCalls[4], 0xF0, value: 1);
    }

    [Fact]
    public void ApplyPerKey_SendsModeSessionAndColourBank()
    {
        (AjazzAk820Transport transport, FakeFeatureReportChannel channel) = Create();
        (byte r, byte g, byte b)[] colors = RampColors();
        using (transport)
        {
            transport.ApplyPerKey(colors);
        }

        Assert.Equal(18, channel.SetFeatureCalls.Count);
        Assert.Equal(18, channel.GetFeatureCalls);

        // Mode session.
        AssertHeader(channel.SetFeatureCalls[0], 0x18);
        AssertHeader(channel.SetFeatureCalls[1], 0x13, value: 1);
        byte[] customMode = channel.SetFeatureCalls[2];
        Assert.Equal(0x80, customMode[1]);
        Assert.Equal(5, customMode[10]);
        Assert.Equal(0xAA, customMode[15]);
        Assert.Equal(0x55, customMode[16]);
        AssertHeader(channel.SetFeatureCalls[3], 0x02);
        AssertHeader(channel.SetFeatureCalls[4], 0xF0);

        // Bank session.
        AssertHeader(channel.SetFeatureCalls[5], 0x18);
        AssertHeader(channel.SetFeatureCalls[6], 0x23, value: 9);

        byte[] expectedBank = AjazzAk820KeyMap.BuildBank(colors);
        byte[] actualBank = new byte[576];
        for (int chunk = 0; chunk < 9; chunk++)
        {
            byte[] payload = channel.SetFeatureCalls[7 + chunk];
            Assert.Equal(65, payload.Length);
            Assert.Equal(0x00, payload[0]);
            Array.Copy(payload, 1, actualBank, chunk * 64, 64);
        }
        Assert.Equal(expectedBank, actualBank);

        AssertHeader(channel.SetFeatureCalls[16], 0x02);
        AssertHeader(channel.SetFeatureCalls[17], 0xF0);
    }

    [Fact]
    public void ApplyLivePerKey_SelectsModeOnceThenStreamsRamFrames()
    {
        (AjazzAk820Transport transport, FakeFeatureReportChannel channel) = Create();
        (byte r, byte g, byte b)[] colors = RampColors();
        IAjazzAk820Sink sink = transport;

        using (transport)
        {
            sink.ApplyLivePerKey(colors);

            // One-time custom mode session (5 reports), then header + 8 chunks + SAVE.
            // Replies are read for the session plus the frame's header and SAVE.
            Assert.Equal(15, channel.SetFeatureCalls.Count);
            Assert.Equal(7, channel.GetFeatureCalls);

            AssertHeader(channel.SetFeatureCalls[0], 0x18);
            AssertHeader(channel.SetFeatureCalls[1], 0x13, value: 1);
            Assert.Equal(0x80, channel.SetFeatureCalls[2][1]);
            AssertHeader(channel.SetFeatureCalls[3], 0x02);
            AssertHeader(channel.SetFeatureCalls[4], 0xF0);

            AssertHeader(channel.SetFeatureCalls[5], 0x20, value: 8);
            byte[] expectedFrame = AjazzAk820KeyMap.BuildLiveFrame(colors);
            byte[] actualFrame = new byte[512];
            for (int chunk = 0; chunk < 8; chunk++)
            {
                byte[] payload = channel.SetFeatureCalls[6 + chunk];
                Assert.Equal(0x00, payload[0]);
                Array.Copy(payload, 1, actualFrame, chunk * 64, 64);
            }
            Assert.Equal(expectedFrame, actualFrame);
            AssertHeader(channel.SetFeatureCalls[14], 0x02);

            // Second frame should not re-select custom mode.
            sink.ApplyLivePerKey(colors);
            Assert.Equal(25, channel.SetFeatureCalls.Count);
            Assert.Equal(9, channel.GetFeatureCalls);
            AssertHeader(channel.SetFeatureCalls[15], 0x20, value: 8);
            AssertHeader(channel.SetFeatureCalls[24], 0x02);
        }
    }

    [Fact]
    public void Send_IgnoresFeatureReadFailures()
    {
        (AjazzAk820Transport transport, FakeFeatureReportChannel channel) = Create();
        channel.GetFeatureFailures = 1;
        using (transport)
        {
            transport.ApplyColor(1, 2, 3);
        }

        Assert.Equal(5, channel.SetFeatureCalls.Count);
        Assert.Equal(5, channel.GetFeatureCalls);
    }

    private sealed class DeadChannel : IFeatureReportChannel
    {
        public bool Disposed { get; private set; }
        public void SetFeature(byte[] buffer) => throw new IOException("SetFeature failed.");
        public void GetFeature(byte[] buffer) => throw new IOException("GetFeature failed.");
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void ApplyLivePerKey_AfterFailure_ReopensAndReselectsCustomMode()
    {
        DeadChannel dead = new();
        FakeFeatureReportChannel replacement = new();
        using AjazzAk820Transport transport = new(dead, 0, 0, () => replacement, reconnectIntervalMs: 0);
        (byte r, byte g, byte b)[] colors = RampColors();

        Assert.Throws<IOException>(() => transport.ApplyLivePerKey(colors));
        transport.ApplyLivePerKey(colors);

        Assert.True(dead.Disposed);
        Assert.Equal(15, replacement.SetFeatureCalls.Count);
        AssertHeader(replacement.SetFeatureCalls[0], 0x18);
        AssertHeader(replacement.SetFeatureCalls[5], 0x20, value: 8);
    }

    [Fact]
    public void ApplyLivePerKey_AfterFailure_ThrottlesReopenAttempts()
    {
        int attempts = 0;
        using AjazzAk820Transport transport = new(new DeadChannel(), 0, 0,
            () => { attempts++; return null; }, reconnectIntervalMs: 60_000);
        (byte r, byte g, byte b)[] colors = RampColors();

        Assert.Throws<IOException>(() => transport.ApplyLivePerKey(colors));
        transport.ApplyLivePerKey(colors);
        transport.ApplyLivePerKey(colors);

        Assert.Equal(0, attempts);
    }

    /// <summary>Refuses live headers until custom mode was selected often enough.</summary>
    private sealed class RefusingChannel(int refusedModeSwitches) : IFeatureReportChannel
    {
        private byte[] _last = new byte[65];
        public int ModeSwitches { get; private set; }
        public int SavedFrames { get; private set; }

        public void SetFeature(byte[] buffer)
        {
            if (buffer[1] == 0x80) ModeSwitches++;
            if (buffer[1] == 0x04 && buffer[2] == 0x02 && _last[1] != 0x80) SavedFrames++;
            _last = (byte[])buffer.Clone();
        }

        public void GetFeature(byte[] buffer)
        {
            Array.Copy(_last, buffer, 65);
            bool refused = _last[1] == 0x04 && _last[2] == 0x20 && ModeSwitches <= refusedModeSwitches;
            buffer[4] = refused ? (byte)0xFF : (byte)0x01;
        }

        public void Dispose() { }
    }

    [Theory]
    [InlineData(0, 1, 8)]  // healthy: one mode switch, every frame sent
    [InlineData(1, 2, 7)]  // first switch lost: recovered on the next frame
    [InlineData(99, 4, 0)] // never accepted: stop after three extra flash writes
    public void ApplyLivePerKey_RefusedFrame_ReselectsModeWithinLimit(int refused, int expectedSwitches, int expectedFrames)
    {
        RefusingChannel channel = new(refused);
        using AjazzAk820Transport transport = new(channel, 0, 0);
        for (int i = 0; i < 8; i++)
            transport.ApplyLivePerKey(RampColors());

        Assert.Equal(expectedSwitches, channel.ModeSwitches);
        Assert.Equal(expectedFrames, channel.SavedFrames);
    }

    [Fact]
    public void DisposedTransport_IgnoresAllMethods()
    {
        (AjazzAk820Transport transport, FakeFeatureReportChannel channel) = Create();
        transport.Dispose();
        transport.Dispose();

        transport.ApplyColor(1, 2, 3);
        transport.ApplyPerKey(new (byte, byte, byte)[AjazzAk820KeyMap.KeyCount]);
        transport.ApplyLivePerKey(new (byte, byte, byte)[AjazzAk820KeyMap.KeyCount]);

        Assert.Empty(channel.SetFeatureCalls);
        Assert.Equal(0, channel.GetFeatureCalls);
        Assert.True(channel.Disposed);
    }

    [Fact]
    public void NegativeDelays_AreClampedToZero()
    {
        FakeFeatureReportChannel channel = new();
        AjazzAk820Transport transport = new(channel, commandDelayMs: -10, responseDelayMs: -20);
        using (transport)
        {
            transport.ApplyColor(9, 8, 7);
        }
        Assert.Equal(5, channel.SetFeatureCalls.Count);
    }

    [Fact]
    public void Constants_MatchVerifiedDevice()
    {
        Assert.Equal(0x0C45, AjazzAk820Transport.VendorId);
        Assert.Equal(0x8009, AjazzAk820Transport.ProductId);
        Assert.Equal(0xFF13u, AjazzAk820Transport.UsagePage);
        Assert.Equal(0x0001u, AjazzAk820Transport.Usage);
    }
}
