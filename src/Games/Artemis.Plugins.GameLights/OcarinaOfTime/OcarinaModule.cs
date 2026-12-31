using System;
using System.Collections.Generic;
using Artemis.Core;
using Artemis.Core.Modules;

namespace Artemis.Plugins.GameLights.OcarinaOfTime;

[PluginFeature(Name = "Ocarina of Time (Triforce)", Description = "Hearts, rupees, Link's age, area and boss fights from the Triforce PC port")]
public class OcarinaModule : Module<OcarinaDataModel>
{
    private static readonly TimeSpan PlayingTimeout = TimeSpan.FromSeconds(1);
    private readonly Func<TriforceBridgeClient> _createClient;
    private TriforceBridgeClient? _client;
    private OcarinaState? _applied;
    private int? _life;
    private int? _rupees;

    public OcarinaModule() : this(() => new TriforceBridgeClient())
    {
    }

    internal OcarinaModule(Func<TriforceBridgeClient> createClient) => _createClient = createClient;

    public override List<IModuleActivationRequirement> ActivationRequirements { get; } =
        [new ProcessActivationRequirement("Triforce")];

    public override void Enable()
    {
    }

    public override void Disable() => Stop();

    public override void ModuleActivated(bool isOverride)
    {
        if (!isOverride)
            _client ??= _createClient();
    }

    public override void ModuleDeactivated(bool isOverride)
    {
        if (!isOverride)
            Stop();
    }

    public override void Update(double deltaTime)
    {
        DataModel.Connected = _client?.Connected ?? false;
        OcarinaState? state = _client?.Latest;
        DataModel.Playing = state != null && _client!.SampleAge < PlayingTimeout;
        if (state == null || ReferenceEquals(state, _applied))
            return;

        _applied = state;
        Apply(state);
    }

    private void Apply(OcarinaState state)
    {
        LinkDataModel link = DataModel.Link;
        WorldDataModel world = DataModel.World;

        if (state.MaxLife is { } maxLife)
            link.MaxHearts = maxLife / 4.0;
        if (state.Life is { } life)
        {
            link.Hearts = life / 4.0;
            // The first sample only sets the baseline: loading a save is neither damage nor healing.
            if (life < _life)
                link.Damaged.Trigger(new HealthChangedEventArgs { Hearts = (_life.Value - life) / 4.0 });
            else if (life > _life)
                link.Healed.Trigger(new HealthChangedEventArgs { Hearts = (life - _life.Value) / 4.0 });
            _life = life;
        }

        link.HealthPercentage = link.MaxHearts > 0 ? Math.Clamp(link.Hearts / link.MaxHearts * 100, 0, 100) : 0;

        if (state.Rupees is { } rupees)
        {
            link.Rupees = rupees;
            if (rupees > _rupees)
                link.RupeesGained.Trigger();
            _rupees = rupees;
        }

        link.Age = state.Age ?? link.Age;
        link.Action = state.Action ?? string.Empty;
        world.Loading = state.Loading ?? false;
        world.Cutscene = state.Cutscene ?? false;
        world.Music = state.Music ?? string.Empty;

        if (state.Map == null || state.Map == world.Map)
            return;
        bool first = world.Map.Length == 0;
        world.Map = state.Map;
        world.Theme = OcarinaState.ThemeOf(state.Map);
        world.BossFight = state.Map.EndsWith("Stage", StringComparison.Ordinal) || state.Map == "FinalBattleField";
        if (!first)
            world.MapChanged.Trigger();
    }

    private void Stop()
    {
        _client?.Dispose();
        _client = null;
        _applied = null;
        _life = null;
        _rupees = null;
    }
}
