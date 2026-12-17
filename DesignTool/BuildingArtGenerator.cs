using System.IO;
using System.Text.Json;

namespace VibeGame.DesignTool;

/// <summary>Asks Claude Code to draw layered, animated building art.</summary>
public static class BuildingArtGenerator
{
    public const string StylePrompt = ArtStyle.Shared + "\n\n" + """
        You draw animated buildings in that style.
        - Readable when each tile is only 32 pixels.
        - The building fills its footprint with about 4 units of margin.

        Structure:
        - The grid is 64 units per tile; the size is given in the request. y grows downwards.
        - Return 2 to 8 layers, drawn first to last. Put everything that stays still in the first layer, and each
          independently moving or lit part in a layer of its own.
        - Each shape is an SVG path: d uses M L H V C S Q T A Z with every number separated by a space or comma;
          fill and stroke are #RRGGBB or "none"; strokeWidth is 0 when there is no stroke.
        - Draw circles as two arcs.

        Motions (at most 4 per layer, each repeating every "period" seconds, "when" = always, working or idle):
        - spin: rotates about the point x,y; amount = degrees per period (360 clockwise, -360 anticlockwise).
          Draw the part centred on that point. A part with three-fold symmetry can use amount 120.
        - slide: moves out by x,y and back again.
        - rise: drifts by x,y while fading out, then restarts (smoke, dust, sparks).
        - pulse: grows about the point x,y by the fraction amount and shrinks back.
        - fade: opacity dips to amount (0-1) and returns (glows).
        - blink: visible for the fraction amount (0-1) of each period.
        - colour: the layer's fills step through "colors" (warning and status lights). One colour just recolours it.
        Set unused numbers to 0 and unused colors to [].

        The building must look complete and at rest when idle, and clearly busy when working.
        """;

    private const string Schema = """
        {"type":"object","additionalProperties":false,"required":["layers"],"properties":{"layers":{"type":"array","items":{
          "type":"object","additionalProperties":false,"required":["name","shapes","motions"],"properties":{
            "name":{"type":"string"},
            "shapes":{"type":"array","items":{"type":"object","additionalProperties":false,
              "required":["d","fill","stroke","strokeWidth"],
              "properties":{"d":{"type":"string"},"fill":{"type":"string"},"stroke":{"type":"string"},"strokeWidth":{"type":"number"}}}},
            "motions":{"type":"array","items":{"type":"object","additionalProperties":false,
              "required":["type","when","period","x","y","amount","colors"],
              "properties":{"type":{"type":"string","enum":["spin","slide","rise","pulse","fade","blink","colour"]},
                "when":{"type":"string","enum":["always","working","idle"]},
                "period":{"type":"number"},"x":{"type":"number"},"y":{"type":"number"},"amount":{"type":"number"},
                "colors":{"type":"array","items":{"type":"string"}}}}}
          }}}}}
        """;

    public static string Describe(Building building, string feedback)
    {
        var text = $"Draw the building \"{building.Name.Trim()}\". It covers {building.Width} x {building.Height} tiles, " +
            $"so the grid is {building.Width * BuildingArt.UnitsPerTile} wide and {building.Height * BuildingArt.UnitsPerTile} high.";
        if (!string.IsNullOrWhiteSpace(building.Notes)) text += $" Designer notes: {building.Notes.Trim()}";
        if (building.Art is not null)
            text += $"\nThis is the current art; keep what the designer has not asked to change:\n{JsonSerializer.Serialize(building.Art, DesignDocument.JsonOptions)}";
        if (!string.IsNullOrWhiteSpace(feedback)) text += $"\nThe designer asks: {feedback.Trim()}";
        return text;
    }

    /// <summary>Reads the model's structured reply into checked art for a footprint in tiles.</summary>
    public static BuildingArt ToArt(string json, int tilesWide, int tilesHigh)
    {
        BuildingArt? art;
        try { art = JsonSerializer.Deserialize<BuildingArt>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { throw new InvalidDataException("Claude's reply was not the expected JSON."); }
        if (art is null) throw new InvalidDataException("Claude's reply did not contain any art.");
        art.Width = tilesWide * BuildingArt.UnitsPerTile;
        art.Height = tilesHigh * BuildingArt.UnitsPerTile;
        // The reply always carries a colour list; only colour motions need it saved.
        foreach (var layer in art.Layers ?? [])
            if (layer?.Motions is not null)
                layer.Motions = layer.Motions.Select(m => m is { Type: not "colour" } ? m with { Colors = null } : m).ToList();
        return BuildingArtView.TryCreate(art, out _, out var error) ? art : throw new InvalidDataException(error);
    }

    public static async Task<BuildingArt> GenerateAsync(Building building, string feedback, CancellationToken cancel = default)
    {
        int width = building.Width, height = building.Height;
        return ToArt(await ClaudeCode.RunAsync(Describe(building, feedback), StylePrompt, Schema, cancel), width, height);
    }
}
