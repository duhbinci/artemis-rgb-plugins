using System;
using System.Text.Json;

namespace Artemis.Plugins.GameLights.OcarinaOfTime;

/// <summary>One sample of the game. Values the game could not read are null.</summary>
public sealed record OcarinaState(int? Life, int? MaxLife, int? Rupees, LinkAge? Age, string? Map, string? Music,
    string? Action, bool? Loading, bool? Cutscene)
{
    /// <summary>Parses a line from the bridge; null when it is not an Ocarina of Time sample.</summary>
    public static OcarinaState? Parse(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "event") != "oot" ||
                !root.TryGetProperty("game", out JsonElement game) || game.ValueKind != JsonValueKind.Object)
                return null;

            LinkAge? age = Text(game, "age") switch
            {
                "child" => LinkAge.Child,
                "adult" => LinkAge.Adult,
                _ => null
            };
            return new OcarinaState(Number(game, "life"), Number(game, "max_life"), Number(game, "rupees"), age,
                Text(game, "map"), Text(game, "music"), Text(game, "prompt"), Flag(game, "loading"), Flag(game, "event"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static AreaTheme ThemeOf(string map)
    {
        bool Has(params string[] parts) => Array.Exists(parts, p => map.Contains(p, StringComparison.OrdinalIgnoreCase));

        // Specific places first: "GanonCastle" is also a castle, "IceCavern" also a cavern.
        if (Has("Ice")) return AreaTheme.Ice;
        if (Has("Kokiri", "LostWood", "Forest", "DekuTree", "Gohma")) return AreaTheme.Forest;
        if (Has("Fire", "Dodongo", "DeathMountain", "Goron", "Volvagia", "FlareDancer")) return AreaTheme.Fire;
        if (Has("Water", "Zora", "Jabu", "LakeHylia", "Barinade", "Morpha", "DarkLink", "BigOcto")) return AreaTheme.Water;
        if (Has("Shadow", "Well", "Graveyard", "BongoBongo", "DeadHand", "Ganon")) return AreaTheme.Shadow;
        if (Has("Gerudo", "Desert", "Wasteland", "Spirit", "Twinrova", "Naboru", "IronKnuckle")) return AreaTheme.Desert;
        if (Has("TempleOfTime", "Sage", "FairyFountain")) return AreaTheme.Light;
        if (Has("Castle")) return AreaTheme.Castle;
        if (Has("Market", "Kakariko", "Ranch")) return AreaTheme.Town;
        if (Has("Field")) return AreaTheme.Field;
        return AreaTheme.Unknown;
    }

    private static JsonElement? Value(JsonElement element, string name, JsonValueKind kind)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind == kind ? value : null;
    }

    private static string? Text(JsonElement element, string name) => Value(element, name, JsonValueKind.String)?.GetString();

    private static int? Number(JsonElement element, string name)
    {
        return Value(element, name, JsonValueKind.Number) is { } value && value.TryGetInt32(out int number) ? number : null;
    }

    private static bool? Flag(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;
    }
}
