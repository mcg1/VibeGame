namespace VibeGame.DesignTool;

/// <summary>
/// Lays out water, rock, sand and ground from seeded noise. Each zone takes its amounts and patch sizes from the
/// terrains it allows; without zones every terrain counts.
/// </summary>
internal sealed class TerrainMix
{
    private readonly record struct Mix(double Water, double Rock, double Sand, int WaterSize, int RockSize, int SandSize);
    private sealed record Field(float[] Values, float[] Sorted)
    {
        public double Quantile(double q) => Sorted[Math.Clamp((int)(q * Sorted.Length), 0, Sorted.Length - 1)];
    }
    private sealed record Layer(Field Water, Field Rock, Field Sand, double WaterT, double DeepT, double BeachT,
        double RockT, double DesertT);

    private const int WaterField = 0, RockField = 1, SandField = 2;

    private readonly int w, h;
    private readonly uint seed;
    private readonly CancellationToken token;
    private readonly Dictionary<(int Category, int Size), Field> fields = [];
    private readonly Layer[] layers;
    private readonly bool uniform;

    public TerrainMix(TerrainOptions o, uint seed, CancellationToken token)
    {
        (w, h, this.seed, this.token) = (o.Width, o.Height, seed, token);
        Mix[] mixes = o.Zones is { Count: > 0 } zones ? [.. zones.Select(z => MixFor(o, z))] : [MixFor(o, null)];
        layers = [.. mixes.Select(Build)];
        uniform = mixes.All(m => m == mixes[0]);
    }

    private static Mix MixFor(TerrainOptions o, Zone? zone)
    {
        int featureSize = (int)Math.Max(4, o.FeatureSize);
        (double Share, int Size) Category(int kind, double fallbackShare)
        {
            var all = o.Palette?.Variants[kind];
            // Palettes without authored amounts keep the shares given in the options.
            if (all is null || all.All(v => v.Amount is null)) return (fallbackShare, featureSize);
            var allowed = all.Where(v => !v.IsFallback && DesignDocument.RuleNames(v.OnlyOn).Length == 0 &&
                (zone is null || ZoneMap.Allows(zone, v.Name))).ToArray();
            int total = allowed.Sum(v => v.Amount ?? 0);
            return total <= 0 ? (0, featureSize)
                : (Math.Min(1, total / 100.0), (int)Math.Round(allowed.Sum(v => (double)(v.Amount ?? 0) * v.PatchSize) / total));
        }
        var water = Category(TerrainKind.Shallow, o.Water);
        var rock = Category(TerrainKind.Rock, o.Mountains);
        var sand = Category(TerrainKind.Sand, o.Desert);
        // Always leave some dry, open land.
        double squeeze = Math.Min(1, 0.9 / Math.Max(1e-9, water.Share + rock.Share));
        return new(water.Share * squeeze, rock.Share * squeeze, sand.Share, water.Size, rock.Size, sand.Size);
    }

    private Layer Build(Mix mix)
    {
        var water = Get(WaterField, mix.WaterSize);
        var rock = Get(RockField, mix.RockSize);
        var sand = Get(SandField, mix.SandSize);
        double none = double.NegativeInfinity, never = double.PositiveInfinity;
        return new(water, rock, sand,
            mix.Water > 0 ? water.Quantile(mix.Water) : none,
            mix.Water > 0 ? water.Quantile(mix.Water * 0.45) : none,
            mix.Water > 0 ? water.Quantile(mix.Water + Math.Max(0, 1 - mix.Water - mix.Rock) * 0.05) : none,
            mix.Rock > 0 ? rock.Quantile(1 - mix.Rock) : never,
            mix.Sand > 0 ? sand.Quantile(1 - mix.Sand) : never);
    }

    private Field Get(int category, int size)
    {
        if (fields.TryGetValue((category, size), out var field)) return field;
        var values = new float[w * h];
        var noise = new TerrainWorld.Noise(category switch { WaterField => seed, RockField => seed ^ 0x51ed270b, _ => seed ^ 0xc2b2ae35 });
        var warpX = new TerrainWorld.Noise(seed ^ 0x9e3779b1);
        var warpY = new TerrainWorld.Noise(unchecked(seed + 77) ^ 0x85ebca6b);
        double s = size;
        Parallel.For(0, h, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (int x = 0; x < w; x++)
            {
                if (category == SandField)
                {
                    values[y * w + x] = (float)noise.Fbm(x / (1.7 * s), y / (1.7 * s), 3);
                    continue;
                }
                double wx = x + 0.42 * s * warpX.At(x / (0.92 * s), y / (0.92 * s));
                double wy = y + 0.42 * s * warpY.At(x / (0.92 * s), y / (0.92 * s));
                values[y * w + x] = (float)noise.Fbm(wx / s, wy / s, 5);
            }
        });
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        return fields[(category, size)] = new(values, sorted);
    }

    private Layer At(int[]? zones, int i) => layers[zones is null || uniform ? 0 : zones[i]];

    public byte Dry(int[]? zones, int i)
    {
        var layer = At(zones, i);
        return (byte)(layer.Sand.Values[i] >= layer.DesertT ? TerrainKind.Sand : TerrainKind.Ground);
    }

    // 0 (foothills) to 2 (peaks).
    public int RockLevel(int[]? zones, int i)
    {
        var layer = At(zones, i);
        if (double.IsPositiveInfinity(layer.RockT)) return 0;
        double k = (layer.Rock.Values[i] - layer.RockT) / Math.Max(1e-6, layer.Rock.Sorted[^1] - layer.RockT);
        return k < 0.3 ? 0 : k < 0.7 ? 1 : 2;
    }

    /// <summary>Terrain kinds before hub and placement rules. A null zone map uses the first zone's mix everywhere.</summary>
    public byte[] Tiles(int[]? zones)
    {
        var tiles = new byte[w * h];
        for (int i = 0; i < tiles.Length; i++)
        {
            var layer = At(zones, i);
            double v = layer.Water.Values[i];
            tiles[i] = v < layer.WaterT ? (byte)(v < layer.DeepT ? TerrainKind.Deep : TerrainKind.Shallow)
                : layer.Rock.Values[i] >= layer.RockT ? (byte)TerrainKind.Rock
                : v < layer.BeachT ? (byte)TerrainKind.Sand
                : Dry(zones, i);
        }
        byte Replacement(int i) => Dry(zones, i);
        // Drop features too small to matter, so lakes and mountains stay chunky.
        TerrainWorld.RemoveSmall(tiles, w, h, x => x == TerrainKind.Rock, 36, Replacement);
        TerrainWorld.RemoveSmall(tiles, w, h, x => x <= TerrainKind.Shallow, 16, Replacement);
        TerrainWorld.RemoveSmall(tiles, w, h, x => x == TerrainKind.Sand, 8, _ => TerrainKind.Ground);
        TerrainWorld.RemoveSmall(tiles, w, h, x => x == TerrainKind.Ground, 8, _ => TerrainKind.Sand);
        return tiles;
    }

    public bool Uniform => uniform;
}
