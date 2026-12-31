using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Artemis.Plugins.GameLights.OcarinaOfTime;

/// <summary>
/// Listens to Triforce's control bridge: a local named pipe with newline-delimited JSON that the game opens when
/// HOS_CONTROL is set. Only subscribes to samples; it never sends input or asks for guest memory.
/// </summary>
public sealed class TriforceBridgeClient : IDisposable
{
    public const string PipeName = "artemis-oot";

    /// <summary>Frames between samples: 10 a second at 60 fps.</summary>
    private const string Subscribe = "{\"id\":1,\"cmd\":\"subscribe\",\"events\":[\"oot\"],\"every\":6}\n";

    private readonly CancellationTokenSource _stop = new();
    private readonly string _pipeName;
    private readonly TimeSpan _retryDelay;
    private long _lastSampleTicks;
    private volatile OcarinaState? _latest;
    private volatile bool _connected;

    public TriforceBridgeClient(string pipeName = PipeName, TimeSpan? retryDelay = null)
    {
        _pipeName = pipeName;
        _retryDelay = retryDelay ?? TimeSpan.FromSeconds(2);
        _ = Task.Run(() => RunAsync(_stop.Token));
    }

    public bool Connected => _connected;
    public OcarinaState? Latest => _latest;
    public TimeSpan SampleAge => TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastSampleTicks));

    public void Dispose() => _stop.Cancel();

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await ListenAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
            {
                // The game is not running, was closed, or runs without the bridge: try again later.
            }
            finally
            {
                _connected = false;
                _latest = null;
            }

            try
            {
                await Task.Delay(_retryDelay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ListenAsync(CancellationToken token)
    {
        await using NamedPipeClientStream pipe = new(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(500, token).ConfigureAwait(false);
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(Subscribe), token).ConfigureAwait(false);
        _connected = true;

        using StreamReader reader = new(pipe, Encoding.UTF8);
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            if (OcarinaState.Parse(line) is not { } state)
                continue;
            Interlocked.Exchange(ref _lastSampleTicks, Environment.TickCount64);
            _latest = state;
        }
    }
}
