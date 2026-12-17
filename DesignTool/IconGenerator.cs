using System.IO;
using System.Text.Json;

namespace VibeGame.DesignTool;

/// <summary>Asks Claude Code to draw a material icon in the game's shared style.</summary>
public static class IconGenerator
{
    public const string StylePrompt = ArtStyle.Shared + "\n\n" + """
        You draw item icons in that style.
        - A single object or small pile, centred, filling most of a 64 x 64 grid with about 4 units of margin.
        - It must still read at 24 x 24 pixels: 4 to 25 shapes, with only one or two touches of wear.

        Return shapes in back-to-front drawing order. Each shape is one SVG path:
        - d: path data using M L H V C S Q T A Z commands, with every number separated by a space or comma.
        - fill and stroke: #RRGGBB or "none". strokeWidth: a number, 0 when there is no stroke.
        """;

    private const string Schema = """
        {
          "type": "object",
          "properties": {
            "shapes": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "d": { "type": "string" },
                  "fill": { "type": "string" },
                  "stroke": { "type": "string" },
                  "strokeWidth": { "type": "number" }
                },
                "required": ["d", "fill", "stroke", "strokeWidth"],
                "additionalProperties": false
              }
            }
          },
          "required": ["shapes"],
          "additionalProperties": false
        }
        """;

    private sealed record Reply(List<IconShape> Shapes);

    public static string Describe(string name, string notes, Resource? deposit)
    {
        var text = $"Draw the icon for the material \"{name.Trim()}\".";
        if (!string.IsNullOrWhiteSpace(notes)) text += $" Designer notes: {notes.Trim()}";
        if (deposit is not null)
            text += $" It is a raw resource mined from the ground and drawn on the map in {deposit.Color}; keep the icon recognisably that colour.";
        return text;
    }

    /// <summary>Reads the model's structured reply into a checked SVG document.</summary>
    public static string ToSvg(string json)
    {
        Reply? reply;
        try { reply = JsonSerializer.Deserialize<Reply>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { throw new InvalidDataException("Claude's reply was not the expected JSON."); }
        if (reply?.Shapes is null || reply.Shapes.Any(s => s is null || s.D is null || s.Fill is null || s.Stroke is null))
            throw new InvalidDataException("Claude's reply did not contain any shapes.");
        var svg = MaterialIcon.ToSvg(reply.Shapes);
        return MaterialIcon.TryParse(svg, out _, out var error) ? svg : throw new InvalidDataException(error);
    }

    /// <summary>Reads the icon out of Claude Code's printed result.</summary>
    public static string FromClaudeCode(string output) => ToSvg(ClaudeCode.StructuredOutput(output));

    public static async Task<string> GenerateAsync(string description, CancellationToken cancel = default) =>
        ToSvg(await ClaudeCode.RunAsync(description, StylePrompt, Schema, cancel));
}
