using System.IO.Pipes;
using System.Reflection;
using System.Text;
using Artemis.Plugins.GameLights.OcarinaOfTime;

namespace Artemis.Plugins.GameLights.Tests;

/// <summary>Drives the module through a real named pipe that plays the part of Triforce.</summary>
public sealed class OcarinaModuleTests : IDisposable
{
    private readonly string _pipeName = $"oot-test-{Guid.NewGuid():N}";
    private readonly OcarinaDataModel _data = new();
    private readonly OcarinaModule _module;
    private readonly TriforceBridgeClient _client;

    public OcarinaModuleTests()
    {
        _client = new TriforceBridgeClient(_pipeName, TimeSpan.FromMilliseconds(50));
        _module = new OcarinaModule(() => _client);
        SetDataModel();
        _module.ModuleActivated(false);
    }

    public void Dispose() => _module.ModuleDeactivated(false);

    [Fact]
    public void Samples_UpdateDataModelAndTriggerEvents()
    {
        List<string> events = [];
        _data.Link.Damaged.EventTriggered += (_, _) => events.Add($"damaged {_data.Link.Damaged.LastEventArguments!.Hearts}");
        _data.Link.Healed.EventTriggered += (_, _) => events.Add($"healed {_data.Link.Healed.LastEventArguments!.Hearts}");
        _data.Link.RupeesGained.EventTriggered += (_, _) => events.Add("rupees");
        _data.World.MapChanged.EventTriggered += (_, _) => events.Add("map");

        using NamedPipeServerStream game = StartGame(out string request);
        Assert.Equal("{\"id\":1,\"cmd\":\"subscribe\",\"events\":[\"oot\"],\"every\":6}\n", request);

        // The reply and anything malformed are ignored.
        Write(game, "{\"id\":1,\"ok\":true,\"events\":[\"oot\"]}\nnot json\n");
        SendSample(game, "40", "HyruleField", 10);
        Assert.True(_data.Connected && _data.Playing);
        Assert.Equal(10, _data.Link.Hearts);
        Assert.Equal(12, _data.Link.MaxHearts);
        Assert.Equal(83.3, _data.Link.HealthPercentage, 1);
        Assert.Equal(LinkAge.Adult, _data.Link.Age);
        Assert.Equal(AreaTheme.Field, _data.World.Theme);
        Assert.Empty(events); // loading a save is not damage

        SendSample(game, "37", "HyruleField", 15);
        Assert.Equal(["damaged 0.75", "rupees"], events);

        SendSample(game, "null", "FireTemple", 15);
        Assert.Equal(9.25, _data.Link.Hearts); // an unreadable value keeps the last one
        Assert.Equal("map", events[^1]);

        SendSample(game, "48", "GanonStage", 5);
        Assert.Equal(["damaged 0.75", "rupees", "map", "healed 2.75", "map"], events);
        Assert.True(_data.World.BossFight);
    }

    [Fact]
    public void ClosingTheGame_DisconnectsAndReconnects()
    {
        using (NamedPipeServerStream game = StartGame(out _))
            SendSample(game, "40", "HyruleField", 10);

        Assert.True(SpinWait.SpinUntil(() => !_client.Connected, 5000));
        _module.Update(0);
        Assert.False(_data.Connected || _data.Playing);

        using NamedPipeServerStream restarted = StartGame(out _);
        SendSample(restarted, "12", "KokiriForest", 5);
        Assert.True(_data.Connected);
        Assert.Equal(3, _data.Link.Hearts);
    }

    [Theory]
    [InlineData("KokiriForest", AreaTheme.Forest)]
    [InlineData("IceCavern", AreaTheme.Ice)]
    [InlineData("InsideJabuJabuBelly", AreaTheme.Water)]
    [InlineData("GanonCastle", AreaTheme.Shadow)]
    [InlineData("HyruleCastle", AreaTheme.Castle)]
    [InlineData("GerudoValley", AreaTheme.Desert)]
    [InlineData("SomethingNew", AreaTheme.Unknown)]
    public void ThemeOf_MapsAreas(string map, AreaTheme expected) => Assert.Equal(expected, OcarinaState.ThemeOf(map));

    private NamedPipeServerStream StartGame(out string request)
    {
        NamedPipeServerStream game = new(_pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Assert.True(game.WaitForConnectionAsync().Wait(5000));
        byte[] buffer = new byte[256];
        Task<int> read = game.ReadAsync(buffer, 0, buffer.Length);
        Assert.True(read.Wait(5000));
        request = Encoding.UTF8.GetString(buffer, 0, read.Result);
        return game;
    }

    private void SendSample(NamedPipeServerStream game, string life, string map, int rupees)
    {
        OcarinaState? before = _client.Latest;
        Write(game, $"{{\"event\":\"oot\",\"sub\":1,\"game\":{{\"map\":\"{map}\",\"event\":false,\"loading\":false,\"age\":\"adult\"," +
                    $"\"life\":{life},\"max_life\":48,\"rupees\":{rupees},\"prompt\":null,\"music\":\"x\"}}}}\n");
        Assert.True(SpinWait.SpinUntil(() => _client.Latest is { } latest && !ReferenceEquals(latest, before), 5000));
        _module.Update(0);
    }

    private static void Write(NamedPipeServerStream game, string text)
    {
        game.Write(Encoding.UTF8.GetBytes(text));
        game.Flush();
    }

    /// <summary>Artemis creates the data model itself when it loads a module; there is no public way to do so here.</summary>
    private void SetDataModel()
    {
        for (Type? type = typeof(OcarinaModule); type != null; type = type.BaseType)
        {
            MethodInfo? setter = type.GetProperty("InternalDataModel", BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly)?.GetSetMethod(true);
            if (setter == null)
                continue;
            setter.Invoke(_module, [_data]);
            return;
        }

        throw new InvalidOperationException("Artemis changed how modules hold their data model");
    }
}
