using HidSharp;
using HidSharp.Reports;

namespace Artemis.Plugins.Colorful.Ajazz;

/// <summary>
/// HID transport for the AJAZZ/SONiX AK820 Pro keyboard control interface
/// (usage page 0xFF13, usage 0x0001, report ID 0).
/// The feature-report transaction follows the family-B documentation of the
/// community AK820 projects: payloads begin with 0x04, a command and a
/// subcommand, a little-endian value at payload bytes 8-9, and every lighting
/// change ends with SAVE (0x02) and END (0xF0).
/// Lighting writes are stored by the keyboard, so callers must throttle them.
/// </summary>
public sealed class AjazzAk820Transport : IDisposable, IAjazzAk820Sink
{
    public const int VendorId = 0x0C45;
    public const int ProductId = 0x8009;
    public const uint UsagePage = 0xFF13;
    public const uint Usage = 0x0001;

    private const int FeatureReportLength = 65; // report ID + 64 payload bytes
    private const int DefaultCommandDelayMs = 35;
    private const int DefaultResponseDelayMs = 50;

    private const byte CommandSave = 0x02;
    private const byte CommandMode = 0x13;
    private const byte CommandStart = 0x18;
    private const byte CommandLive = 0x20;
    private const byte CommandBank = 0x23;
    private const byte CommandFinish = 0xF0;

    private const byte ModeBreath = 0x07;
    private const byte ModeCustom = 0x80;

    /// <summary>Minimum time between attempts to reopen a lost keyboard.</summary>
    private const int DefaultReconnectIntervalMs = 5000;

    /// <summary>Status byte of a reply when the keyboard refuses a command.</summary>
    private const byte StatusRefused = 0xFF;

    /// <summary>Mode switches write to flash, so stop after this many in a row do not help.</summary>
    private const int MaxModeRecoveries = 3;

    private int _modeRecoveries;
    private readonly Func<IFeatureReportChannel?>? _reopen;
    private readonly int _reconnectIntervalMs;
    private IFeatureReportChannel _stream;
    private bool _connectionLost;
    private long _lastReconnectTick;
    private readonly int _commandDelayMs;
    private readonly int _responseDelayMs;
    private readonly object _writeLock = new();
    private bool _disposed;
    private bool _liveModeSelected;

    internal AjazzAk820Transport(IFeatureReportChannel stream, int commandDelayMs = DefaultCommandDelayMs, int responseDelayMs = DefaultResponseDelayMs,
        Func<IFeatureReportChannel?>? reopen = null, int reconnectIntervalMs = DefaultReconnectIntervalMs)
    {
        _reopen = reopen;
        _reconnectIntervalMs = reconnectIntervalMs;
        _stream = stream;
        _commandDelayMs = Math.Max(0, commandDelayMs);
        _responseDelayMs = Math.Max(0, responseDelayMs);
    }

    public static AjazzAk820Transport? TryOpen()
    {
        IFeatureReportChannel? channel = TryOpenChannel();
        return channel == null ? null : new AjazzAk820Transport(channel, reopen: TryOpenChannel);
    }

    private static IFeatureReportChannel? TryOpenChannel()
    {
        foreach (HidDevice device in DeviceList.Local.GetHidDevices(VendorId, ProductId))
        {
            if (!HasControlInterface(device))
                continue;
            if (!device.TryOpen(out HidStream stream))
                continue;

            return new HidStreamFeatureChannel(stream);
        }

        return null;
    }

    private sealed class HidStreamFeatureChannel : IFeatureReportChannel
    {
        private readonly HidStream _stream;

        public HidStreamFeatureChannel(HidStream stream)
        {
            _stream = stream;
            _stream.WriteTimeout = 1000;
            _stream.ReadTimeout = 500;
        }

        public void SetFeature(byte[] buffer) => _stream.SetFeature(buffer);

        public void GetFeature(byte[] buffer) => _stream.GetFeature(buffer);

        public void Dispose() => _stream.Dispose();
    }

    private static bool HasControlInterface(HidDevice device)
    {
        try
        {
            ReportDescriptor descriptor = device.GetReportDescriptor();
            return descriptor.DeviceItems.Any(item => item.Usages.GetAllValues().Any(usage =>
                (usage >> 16) == UsagePage && (usage & 0xFFFF) == Usage));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Applies a solid color to the whole keyboard. The keyboard persists this,
    /// so throttle calls.
    /// </summary>
    public void ApplyColor(byte r, byte g, byte b)
    {
        if (_disposed)
            return;

        lock (_writeLock)
        {
            Send(Control(CommandStart, 0x00, 1));
            Send(Control(CommandMode, 0x00, 1));
            Send(ModeData(r, g, b));
            Send(Control(CommandSave, 0x00, 0));
            Send(Control(CommandFinish, 0x00, 1));
        }
    }

    /// <summary>
    /// Applies per-key colors through the custom-mode colour bank.
    /// The keyboard persists the bank in flash, so throttle calls.
    /// </summary>
    public void ApplyPerKey(ReadOnlySpan<(byte r, byte g, byte b)> keyColors)
    {
        if (_disposed)
            return;

        byte[] bank = AjazzAk820KeyMap.BuildBank(keyColors);
        lock (_writeLock)
        {
            // Select custom mode.
            Send(Control(CommandStart, 0x00, 0));
            Send(Control(CommandMode, 0x00, 1));
            Send(CustomModeData());
            Send(Control(CommandSave, 0x00, 0));
            Send(Control(CommandFinish, 0x00, 0));

            // Upload the colour bank.
            Send(Control(CommandStart, 0x00, 0));
            Send(Control(CommandBank, 0x00, 9));
            for (int chunk = 0; chunk < bank.Length / 64; chunk++)
            {
                byte[] payload = new byte[FeatureReportLength];
                Array.Copy(bank, chunk * 64, payload, 1, 64);
                Send(payload);
            }
            Send(Control(CommandSave, 0x00, 0));
            Send(Control(CommandFinish, 0x00, 0));
        }
    }

    /// <summary>
    /// Streams a per-key frame through the vendor live path (command 0x20).
    /// This writes the frame to the keyboard's volatile staging buffer and does
    /// not touch flash, unlike <see cref="ApplyPerKey"/>. The frame is sent as
    /// a 512-byte payload of packed [light index, R, G, B] entries followed by
    /// SAVE (0x02). Callers must resend periodically (a heartbeat) because the
    /// keyboard reverts to its stored bank after a few seconds without a frame.
    /// </summary>
    public void ApplyLivePerKey(ReadOnlySpan<(byte r, byte g, byte b)> keyColors)
    {
        if (_disposed)
            return;

        byte[] frame = AjazzAk820KeyMap.BuildLiveFrame(keyColors);
        lock (_writeLock)
        {
            if (_disposed)
                return;

            if (_connectionLost && !TryReconnect())
                return;

            try
            {
                SendLiveFrame(frame);
            }
            catch when (_reopen != null)
            {
                // The handle is dead after an unplug or mode switch; reopen it.
                _connectionLost = true;
                _lastReconnectTick = Environment.TickCount64;
                throw;
            }
        }
    }

    /// <summary>
    /// Reopens the keyboard at most once per reconnect interval. Custom mode is
    /// selected again afterwards, which writes to flash, hence the throttle.
    /// </summary>
    private bool TryReconnect()
    {
        long now = Environment.TickCount64;
        if (now - _lastReconnectTick < _reconnectIntervalMs)
            return false;
        _lastReconnectTick = now;

        _stream.Dispose();
        IFeatureReportChannel? channel = _reopen?.Invoke();
        if (channel == null)
            return false;

        _stream = channel;
        _connectionLost = false;
        _liveModeSelected = false;
        return true;
    }

    private void SendLiveFrame(byte[] frame)
    {
        if (!_liveModeSelected)
        {
            SelectCustomMode();
            _liveModeSelected = true;
        }

        // The replies to the header and SAVE must be read: without that the
        // keyboard gets out of step and refuses frames while SetFeature still
        // succeeds, so it keeps showing old colours. Chunks need no readback.
        if (!SendAccepted(Control(CommandLive, 0x00, AjazzAk820KeyMap.LiveFrameChunkCount)))
        {
            if (_modeRecoveries < MaxModeRecoveries)
            {
                _modeRecoveries++;
                _liveModeSelected = false; // select custom mode again on the next frame
            }
            return;
        }

        _modeRecoveries = 0;
        for (int chunk = 0; chunk < AjazzAk820KeyMap.LiveFrameChunkCount; chunk++)
        {
            byte[] payload = new byte[FeatureReportLength];
            Array.Copy(frame, chunk * 64, payload, 1, 64);
            _stream.SetFeature(payload);
        }
        SendAccepted(Control(CommandSave, 0x00, 0));
    }

    /// <summary>
    /// Sends a command without pacing delays and reads its reply. Returns false
    /// only when the keyboard explicitly refuses the command.
    /// </summary>
    private bool SendAccepted(byte[] command)
    {
        _stream.SetFeature(command);
        byte[] reply = new byte[FeatureReportLength];
        try
        {
            _stream.GetFeature(reply);
        }
        catch (IOException)
        {
            return true; // no reply; a lost device fails on the next write
        }

        return !(reply[1] == 0x04 && reply[2] == command[2] && reply[4] == StatusRefused);
    }

    private void SelectCustomMode()
    {
        Send(Control(CommandStart, 0x00, 0));
        Send(Control(CommandMode, 0x00, 1));
        Send(CustomModeData());
        Send(Control(CommandSave, 0x00, 0));
        Send(Control(CommandFinish, 0x00, 0));
    }

    private static byte[] Control(byte command, byte subCommand, ushort value)
    {
        byte[] buffer = new byte[FeatureReportLength];
        buffer[0] = 0x00; // report ID
        buffer[1] = 0x04;
        buffer[2] = command;
        buffer[3] = subCommand;
        buffer[9] = (byte)(value & 0xFF);
        buffer[10] = (byte)(value >> 8);
        return buffer;
    }

    private static byte[] ModeData(byte r, byte g, byte b)
    {
        byte[] buffer = new byte[FeatureReportLength];
        buffer[0] = 0x00;  // report ID
        buffer[1] = ModeBreath; // static look: breath at speed 0
        buffer[2] = r;
        buffer[3] = g;
        buffer[4] = b;
        buffer[9] = 0;  // rainbow
        buffer[10] = 5; // brightness (0-5)
        buffer[11] = 0; // speed
        buffer[12] = 0; // direction
        buffer[15] = 0x55;
        buffer[16] = 0xAA;
        return buffer;
    }

    private static byte[] CustomModeData()
    {
        byte[] buffer = new byte[FeatureReportLength];
        buffer[0] = 0x00;  // report ID
        buffer[1] = ModeCustom;
        buffer[10] = 5;   // brightness (0-5)
        buffer[15] = 0xAA;
        buffer[16] = 0x55;
        return buffer;
    }

    private void Send(byte[] buffer)
    {
        if (_commandDelayMs > 0)
            Thread.Sleep(_commandDelayMs);
        _stream.SetFeature(buffer);
        if (_responseDelayMs > 0)
            Thread.Sleep(_responseDelayMs);

        // The vendor driver reads back the feature response after every command.
        try
        {
            byte[] response = new byte[FeatureReportLength];
            _stream.GetFeature(response);
        }
        catch
        {
            // Some commands do not answer; not fatal.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _stream.Dispose();
    }
}
