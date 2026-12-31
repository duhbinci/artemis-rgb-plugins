using Artemis.Core;
using Artemis.Core.Modules;

namespace Artemis.Plugins.GameLights.OcarinaOfTime;

public class OcarinaDataModel : DataModel
{
    [DataModelProperty(Description = "Whether Artemis is connected to Triforce")]
    public bool Connected { get; set; }

    [DataModelProperty(Description = "Whether Link is being updated; false on the title screen, while paused and while loading")]
    public bool Playing { get; set; }

    public LinkDataModel Link { get; } = new();
    public WorldDataModel World { get; } = new();
}

public class LinkDataModel
{
    [DataModelProperty(Description = "Hearts left, in steps of a quarter")]
    public double Hearts { get; set; }

    public double MaxHearts { get; set; }

    [DataModelProperty(Affix = "%", MinValue = 0, MaxValue = 100)]
    public double HealthPercentage { get; set; }

    public int Rupees { get; set; }
    public LinkAge Age { get; set; }

    [DataModelProperty(Name = "A button action", Description = "What the A button does right now")]
    public string Action { get; set; } = string.Empty;

    public DataModelEvent<HealthChangedEventArgs> Damaged { get; } = new();
    public DataModelEvent<HealthChangedEventArgs> Healed { get; } = new();
    public DataModelEvent RupeesGained { get; } = new();
}

public class WorldDataModel
{
    [DataModelProperty(Description = "The game's internal name of the current map")]
    public string Map { get; set; } = string.Empty;

    [DataModelProperty(Description = "A broad theme for the current map, meant for picking colors")]
    public AreaTheme Theme { get; set; }

    [DataModelProperty(Description = "Whether the current map is a boss arena")]
    public bool BossFight { get; set; }

    public bool Loading { get; set; }

    [DataModelProperty(Description = "Whether a cutscene or conversation is running")]
    public bool Cutscene { get; set; }

    public string Music { get; set; } = string.Empty;
    public DataModelEvent MapChanged { get; } = new();
}

public class HealthChangedEventArgs : DataModelEventArgs
{
    public double Hearts { get; init; }
}

public enum LinkAge
{
    Unknown,
    Child,
    Adult
}

public enum AreaTheme
{
    Unknown,
    Field,
    Forest,
    Fire,
    Water,
    Ice,
    Shadow,
    Desert,
    Town,
    Castle,
    Light
}
