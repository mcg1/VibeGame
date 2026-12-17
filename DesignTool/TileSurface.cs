using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static VibeGame.DesignTool.TerrainArt;

namespace VibeGame.DesignTool;

/// <summary>Renders a <see cref="TerrainWorld"/>, or a rectangle of it, and refreshes only the animated tiles.</summary>
public sealed class TileSurface
{
    private sealed class Style
    {
        public required int T, V, Variant;
        public required (int U, int Variant, int Mask)[] Fringes;
        public byte[]?[] Frames = new byte[]?[TerrainArt.Frames];
    }

    private readonly TerrainWorld world;
    private readonly TerrainPalette palette;
    private readonly IReadOnlyList<Rgb> resourceColors;
    private readonly Int32Rect area;
    private readonly Style[] styles;
    private readonly int[] tileStyle;
    private readonly int[] waterTiles, sandTiles;
    private readonly byte[] buffer;
    private readonly int stride;
    private int lastWater = -1, lastSand = -1;

    public WriteableBitmap Bitmap { get; }

    public TileSurface(TerrainWorld world, TerrainPalette? palette = null, IReadOnlyList<Rgb>? resourceColors = null,
        Int32Rect? region = null)
    {
        this.world = world;
        this.palette = palette ?? TerrainPalette.Default;
        this.resourceColors = resourceColors ?? [];
        int w = world.W, h = world.H;
        area = region ?? new Int32Rect(0, 0, w, h);
        var map = new Dictionary<string, int>();
        var list = new List<Style>();
        tileStyle = new int[area.Width * area.Height];
        for (int local = 0; local < tileStyle.Length; local++)
        {
            int i = WorldIndex(local), x = i % w, y = i / w, t = world.T[i];
            int variant = world.Variant[i];
            var masks = new Dictionary<(int Kind, int Variant), int>();
            for (int k = 0; k < 8; k++)
            {
                int nx = x + Dirs[k].X, ny = y + Dirs[k].Y;
                if (nx >= 0 && ny >= 0 && nx < w && ny < h)
                {
                    int ni = ny * w + nx, u = world.T[ni], uv = world.Variant[ni];
                    if (u > t || (u == t && uv > variant))
                    {
                        var neighborKey = (u, uv);
                        masks.TryGetValue(neighborKey, out int mask);
                        masks[neighborKey] = mask | 1 << k;
                    }
                }
            }
            var fr = masks.OrderBy(m => m.Key.Kind).ThenBy(m => m.Key.Variant)
                .Select(m => (m.Key.Kind, m.Key.Variant, m.Value)).ToArray();
            int v = t <= TerrainKind.Shallow ? world.V[i] & 3 : world.V[i];
            string key = t + "," + v + "," + variant + "," + string.Join("|", fr);
            if (!map.TryGetValue(key, out int id))
            {
                id = list.Count;
                map[key] = id;
                list.Add(new Style { T = t, V = v, Variant = variant, Fringes = fr });
            }
            tileStyle[local] = id;
        }
        styles = [.. list];
        waterTiles = [.. Enumerable.Range(0, tileStyle.Length).Where(i => world.T[WorldIndex(i)] <= TerrainKind.Shallow)];
        sandTiles = [.. Enumerable.Range(0, tileStyle.Length).Where(i => world.T[WorldIndex(i)] == TerrainKind.Sand)];
        stride = area.Width * TS * 4;
        buffer = new byte[stride * area.Height * TS];
        Bitmap = new WriteableBitmap(area.Width * TS, area.Height * TS, 96, 96, PixelFormats.Bgra32, null);
        for (int i = 0; i < tileStyle.Length; i++) DrawTile(i, 0);
        if (world.Hub is { } hub) DrawHub(buffer, area, hub, TS);
        Flush();
    }

    private int WorldIndex(int local) => (area.Y + local / area.Width) * world.W + area.X + local % area.Width;

    // The hub building's footprint, drawn over the tiles. It sits on the cleared ground pad, so it never overlaps animated tiles.
    private static void DrawHub(byte[] pixels, Int32Rect area, (int X, int Y) hub, int tile)
    {
        int size = TerrainWorld.HubSize * tile;
        int left = (hub.X - TerrainWorld.HubSize / 2 - area.X) * tile, top = (hub.Y - TerrainWorld.HubSize / 2 - area.Y) * tile;
        int width = area.Width * tile, height = area.Height * tile, edge = Math.Max(1, tile * 3 / TS);
        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                int x = left + px, y = top + py;
                if (x < 0 || y < 0 || x >= width || y >= height) continue;
                bool border = px < edge || py < edge || px >= size - edge || py >= size - edge;
                bool core = Math.Abs(px - size / 2) < size / 8 && Math.Abs(py - size / 2) < size / 8;
                var (r, g, b) = border || core ? (239, 189, 100) : (42, 45, 40);
                int p = (y * width + x) * 4;
                pixels[p] = (byte)b; pixels[p + 1] = (byte)g; pixels[p + 2] = (byte)r; pixels[p + 3] = 255;
            }
    }

    private static void Put(byte[] pixels, int p, Rgb c)
    {
        pixels[p] = (byte)Math.Clamp(c.B, 0, 255); pixels[p + 1] = (byte)Math.Clamp(c.G, 0, 255);
        pixels[p + 2] = (byte)Math.Clamp(c.R, 0, 255); pixels[p + 3] = 255;
    }

    // A few lumps of ore in the resource colour, leaving the terrain visible between them.
    private void DrawResource(int i, int left, int top)
    {
        var color = resourceColors[world.Resource[i] - 1];
        var light = new Rgb(color.R + 70, color.G + 70, color.B + 70);
        var shade = color.Scaled(.55, .55, .55);
        int x = i % world.W, y = i / world.W;
        for (int lump = 0; lump < 4; lump++)
        {
            int ox = lump % 2 * 8 + 1 + (int)(Hash2(x, y, 100 + lump) * 3);
            int oy = lump / 2 * 8 + 1 + (int)(Hash2(x, y, 110 + lump) * 3);
            for (int py = 0; py < 4; py++)
                for (int px = 0; px < 4; px++)
                {
                    if ((px == 0 || px == 3) && (py == 0 || py == 3)) continue;
                    var c = py == 3 || px == 3 ? shade : px == 1 && py == 1 ? light : color;
                    Put(buffer, (top + oy + py) * stride + (left + ox + px) * 4, c);
                }
        }
    }

    private void DrawTile(int local, int frame)
    {
        var st = styles[tileStyle[local]];
        var pixels = st.Frames[frame] ??= Compose(palette, st.T, st.V, st.Variant, st.Fringes, frame);
        int left = local % area.Width * TS, top = local / area.Width * TS;
        for (int row = 0; row < TS; row++)
            Buffer.BlockCopy(pixels, row * TS * 4, buffer, (top + row) * stride + left * 4, TS * 4);
        int i = WorldIndex(local);
        if (world.Resource[i] != 0 && world.Resource[i] <= resourceColors.Count) DrawResource(i, left, top);
    }

    private void Flush() => Bitmap.WritePixels(new Int32Rect(0, 0, Bitmap.PixelWidth, Bitmap.PixelHeight), buffer, stride, 0);

    public void Update(double ms)
    {
        int wf = (int)(ms / WaterMs) % Frames, sf = (int)(ms / SandMs) % Frames;
        bool dirty = false;
        if (wf != lastWater) { lastWater = wf; foreach (var i in waterTiles) DrawTile(i, wf); dirty |= waterTiles.Length > 0; }
        if (sf != lastSand) { lastSand = sf; foreach (var i in sandTiles) DrawTile(i, sf); dirty |= sandTiles.Length > 0; }
        if (dirty) Flush();
    }

    public const int OverviewTile = 4;

    /// <summary>A still picture of the whole map at a few pixels per tile, for zoomed-out views of large maps.</summary>
    public static BitmapSource Overview(TerrainWorld world, TerrainPalette palette, IReadOnlyList<Rgb> resourceColors)
    {
        const int P = OverviewTile, block = TS / P;
        int w = world.W, h = world.H, stride = w * P * 4;
        var pixels = new byte[stride * h * P];
        var small = new Dictionary<(int, int, int), byte[]>();
        for (int i = 0; i < w * h; i++)
        {
            var key = ((int)world.T[i], world.Variant[i], (int)world.V[i]);
            if (!small.TryGetValue(key, out var tile))
            {
                var full = PaintBase(palette.Variants[key.Item1][key.Item2].Spec, key.Item3, 0);
                tile = new byte[P * P * 4];
                for (int p = 0; p < P * P; p++)
                    for (int c = 0; c < 4; c++)
                    {
                        int sum = 0;
                        for (int y = 0; y < block; y++)
                            for (int x = 0; x < block; x++)
                                sum += full[((p / P * block + y) * TS + p % P * block + x) * 4 + c];
                        tile[p * 4 + c] = (byte)(sum / (block * block));
                    }
                small[key] = tile;
            }
            int left = i % w * P, top = i / w * P;
            for (int row = 0; row < P; row++)
                Buffer.BlockCopy(tile, row * P * 4, pixels, (top + row) * stride + left * 4, P * 4);
            if (world.Resource[i] != 0 && world.Resource[i] <= resourceColors.Count)
                for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 3; x++)
                        Put(pixels, (top + y) * stride + (left + x) * 4, resourceColors[world.Resource[i] - 1]);
        }
        if (world.Hub is { } hub) DrawHub(pixels, new Int32Rect(0, 0, w, h), hub, P);
        var bitmap = BitmapSource.Create(w * P, h * P, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }
}
