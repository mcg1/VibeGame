using System.Text.RegularExpressions;

namespace VibeGame.DesignTool;

public readonly record struct Rgb(int R, int G, int B)
{
    public static implicit operator Rgb((int R, int G, int B) t) => new(t.R, t.G, t.B);

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public static bool TryParse(string? text, out Rgb color)
    {
        color = default;
        if (text is null || !Regex.IsMatch(text.Trim(), "^#[0-9A-Fa-f]{6}$")) return false;
        var s = text.Trim();
        color = new Rgb(Convert.ToInt32(s[1..3], 16), Convert.ToInt32(s[3..5], 16), Convert.ToInt32(s[5..7], 16));
        return true;
    }

    public Rgb Scaled(double r, double g, double b) => new((int)(R * r), (int)(G * g), (int)(B * b));

    public Rgb ShiftHue(double degrees)
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? ((g - b) / d + 6) % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        double l = (max + min) / 2, s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        h = (h + degrees / 60 + 6) % 6;
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h % 2 - 1)), m = l - c / 2;
        var (rr, gg, bb) = (int)h switch
        {
            0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return new Rgb((int)Math.Round((rr + m) * 255), (int)Math.Round((gg + m) * 255), (int)Math.Round((bb + m) * 255));
    }
}

public static class TileGenerators
{
    public const string Waves = "Waves", Ripples = "Ripples", Speckle = "Speckle", Blocks = "Blocks";
    public static readonly string[] Names = [Waves, Ripples, Speckle, Blocks];

    public static bool DefaultIsFlat(string generator) => generator is Ripples or Speckle;

    public static int DefaultAmount(string generator) => generator switch { Waves => 24, Ripples => 22, Blocks => 12, _ => 100 };

    public static string Describe(string generator) => generator switch
    {
        Waves => "Animated water: Dark/Base/Light are the wave tones, Accent the glints. Detail = glints (0-100).",
        Ripples => "Animated sand: Accent is the wind-ripple highlight. Detail = how many tile variants have ripples.",
        Speckle => "Noisy fill (grass, dirt, snow): Accent is the tuft colour. Detail = how many variants get decorations.",
        Blocks => "Chunky blocks (rock): Light/Dark are the lit and shaded edges, Accent the snow caps. Detail = cracks.",
        _ => "",
    };

    // The terrain kind a generator fills when the world generator lays out terrain.
    public static int KindOf(string generator) => generator switch
    {
        Waves => TerrainKind.Shallow,
        Ripples => TerrainKind.Sand,
        Blocks => TerrainKind.Rock,
        _ => TerrainKind.Ground,
    };
}

/// <summary>Everything needed to draw one terrain's tiles.</summary>
public sealed record TerrainSpec(string Generator, Rgb Base, Rgb Dark, Rgb Light, Rgb Accent, int Detail)
{
    public bool IsAnimated => Generator is TileGenerators.Waves or TileGenerators.Ripples;

    public TerrainSpec Deepened() => this with
    {
        Base = Base.Scaled(.5, .5, .65), Dark = Dark.Scaled(.5, .5, .65),
        Light = Light.Scaled(.5, .5, .65), Accent = Accent.Scaled(.5, .5, .65),
    };
}

/// <summary>The specs used for each terrain kind (deep water, water, sand, ground, rock) when laying out a world.</summary>
public sealed class TerrainPalette
{
    // Amount is null when the generator options decide how much of the map this terrain covers.
    public sealed record Variant(string Name, TerrainSpec Spec, int MinHub, string OnlyOn = "", string NotNextTo = "", bool Buildable = true, bool IsFallback = false, bool IsFlat = true,
        bool Passable = true, int? Amount = null, int PatchSize = 22);
    public TerrainSpec[] Kinds { get; }
    public IReadOnlyList<Variant>[] Variants { get; }

    // Tiles of each kind must stay at least this many tiles from the hub (0 = no limit).
    public int[] MinHubDistance { get; }

    private TerrainPalette(TerrainSpec[] kinds, int[] minHub, IReadOnlyList<Variant>[] variants)
    { Kinds = kinds; MinHubDistance = minHub; Variants = variants; }

    public static TerrainPalette Default { get; } = From([]);

    public static TerrainPalette From(IEnumerable<(string Name, TerrainSpec Spec, int MinHub)> terrains)
        => FromVariants(terrains.Select(t => new Variant(t.Name, t.Spec, t.MinHub, IsFlat: TileGenerators.DefaultIsFlat(t.Spec.Generator),
            Passable: t.Spec.Generator is TileGenerators.Speckle or TileGenerators.Ripples)));

    public static TerrainPalette FromTerrains(IEnumerable<Terrain> terrains)
        => FromVariants(terrains.Select(t => new Variant(t.Name.Trim(), t.ToSpec(), t.MinHubDistance, t.OnlyOn, t.NotNextTo, t.Buildable, IsFlat: t.IsFlat,
            Passable: t.GroundPassable, Amount: t.Amount, PatchSize: t.PatchSize)));

    private static TerrainPalette FromVariants(IEnumerable<Variant> terrains)
    {
        var list = terrains.ToList();
        IReadOnlyList<Variant> Pick(string generator)
        {
            var matches = list.Where(t => t.Spec.Generator == generator)
                .ToArray();
            return matches.Length > 0 ? matches : [new Variant(TerrainPresets.Get(generator).Name, TerrainPresets.Get(generator).ToSpec(), 0, IsFallback: true, IsFlat: TileGenerators.DefaultIsFlat(generator),
                Passable: generator is TileGenerators.Speckle or TileGenerators.Ripples)];
        }
        var (water, ripples, speckle, blocks) = (Pick(TileGenerators.Waves), Pick(TileGenerators.Ripples), Pick(TileGenerators.Speckle), Pick(TileGenerators.Blocks));
        var deep = water.Select(v => v with { Spec = v.Spec.Deepened() }).ToArray();
        return new([deep[0].Spec, water[0].Spec, ripples[0].Spec, speckle[0].Spec, blocks[0].Spec],
                   [water.Min(v => v.MinHub), water.Min(v => v.MinHub), ripples.Min(v => v.MinHub),
                    speckle.Min(v => v.MinHub), blocks.Min(v => v.MinHub)],
                   [deep, water, ripples, speckle, blocks]);
    }

    // A palette where only the given kind is customised; used to preview a single terrain.
    public static TerrainPalette Single(int kind, TerrainSpec spec)
    {
        var kinds = (TerrainSpec[])Default.Kinds.Clone();
        kinds[kind] = spec;
        var variants = Default.Variants.Select(v => (IReadOnlyList<Variant>)v.ToArray()).ToArray();
        variants[kind] = [new Variant("", spec, 0, IsFlat: TileGenerators.DefaultIsFlat(spec.Generator))];
        return new(kinds, new int[5], variants);
    }
}

public sealed record TerrainPreset(string Name, string Generator, string Base, string Dark, string Light, string Accent, int Detail)
{
    public TerrainSpec ToSpec() => new(Generator, Parse(Base), Parse(Dark), Parse(Light), Parse(Accent), Detail);

    private static Rgb Parse(string hex) => Rgb.TryParse(hex, out var c) ? c : default;
}

public static class TerrainPresets
{
    public static readonly TerrainPreset[] All =
    [
        new("Grassland", TileGenerators.Speckle, "#588A3C", "#4A7832", "#689C46", "#386228", 100),
        new("Dirt", TileGenerators.Speckle, "#866442", "#705234", "#9C7850", "#5C4028", 40),
        new("Snow", TileGenerators.Speckle, "#ECF0F6", "#D6DEEA", "#FAFCFF", "#BECADC", 20),
        new("Mud", TileGenerators.Speckle, "#604E38", "#50402C", "#705C42", "#3E3224", 30),
        new("Water", TileGenerators.Waves, "#3298C0", "#247CA6", "#58C0DC", "#BAEAF6", 50),
        new("Swamp water", TileGenerators.Waves, "#38664A", "#264A38", "#58865A", "#AAC48C", 40),
        new("Lava", TileGenerators.Waves, "#C83C10", "#78180A", "#F68020", "#FFDE6E", 100),
        new("Sand", TileGenerators.Ripples, "#DEC88C", "#C8B072", "#EEDCA0", "#F4E4AA", 50),
        new("Red sand", TileGenerators.Ripples, "#CC8054", "#B46842", "#E09864", "#E8AA78", 50),
        new("Rock", TileGenerators.Blocks, "#706C68", "#605C58", "#7C7874", "#F6F8FC", 50),
        new("Basalt", TileGenerators.Blocks, "#3E3E46", "#2E2E36", "#4E4E58", "#D2D8E6", 70),
        new("Sandstone", TileGenerators.Blocks, "#AA825C", "#946E4C", "#BC966C", "#F0E8D6", 30),
    ];

    public static TerrainPreset Get(string nameOrGenerator) =>
        All.FirstOrDefault(p => p.Name == nameOrGenerator) ??
        All.First(p => p.Generator == nameOrGenerator);
}
