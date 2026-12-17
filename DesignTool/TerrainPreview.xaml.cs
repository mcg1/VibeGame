using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VibeGame.DesignTool;

public partial class TerrainPreview : UserControl
{
    private static readonly (int W, int H)[] Sizes = [(144, 90), (512, 512), (1024, 1024)];
    private const int GalleryScale = 4;
    private const double ZoomStep = 1.25, MinZoom = 0.25, MaxZoom = 8;
    // Maps bigger than this draw full detail only for the chunks in view, and only once zoomed in this far.
    private const int WholeMapTiles = 144 * 90, ChunkTiles = 32, MaxChunks = 96;
    private const double DetailZoom = 0.375;

    private bool fitMap = true;
    private (Point From, double X, double Y)? drag;

    private readonly List<TileSurface> surfaces = [];
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Dictionary<(int X, int Y), (Image Image, TileSurface Surface)> chunks = [];
    private TerrainWorld? world;
    private TerrainPalette worldPalette = TerrainPalette.Default;
    private Rgb[] resourceColors = [];
    private TerrainPalette palette = TerrainPalette.Default;
    private string? signature;
    private readonly bool ready;
    private CancellationTokenSource? search;

    public TerrainPreview()
    {
        InitializeComponent();
        SeedBox.Text = "ironhold";
        SizeBox.SelectedIndex = 0;
        ready = true;

        timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Refresh();
            else { CancelSearch(); signature = null; }
            UpdateTimer();
        };
        DataContextChanged += (_, _) => { CancelSearch(); signature = null; if (IsVisible) Refresh(); };
    }

    private TileSurface AddSurface(TerrainWorld world, TerrainPalette? tiles = null)
    {
        var surface = new TileSurface(world, tiles);
        surfaces.Add(surface);
        return surface;
    }

    // Rebuilds the examples, transitions and map when the Terrain tab's rows have changed since last shown.
    private void Refresh()
    {
        var document = DataContext as DesignDocument;
        var ruleError = document?.Terrains.Select(t => t.ArtError()).FirstOrDefault(e => e is not null) ??
            document?.ValidateTerrainRules() ?? document?.ValidateZones() ?? document?.ValidateResources() ??
            document?.ValidateWorldGeneration();
        if (ruleError is not null)
        {
            CancelSearch();
            signature = null;
            ClearMap();
            StatsText.Text = "Cannot generate: " + ruleError;
            return;
        }
        var terrains = document?.Terrains.Select(t => (Name: t.Name ?? "", Spec: t.ToSpec(), MinHub: t.MinHubDistance)).ToList() ?? [];
        var current = document is null ? "" : System.Text.Json.JsonSerializer.Serialize(
            new { document.Terrains, document.Zones, document.Resources }, DesignDocument.JsonOptions);
        if (current == signature) return;
        signature = current;

        surfaces.Clear();
        ClearMap();
        palette = document is null ? TerrainPalette.Default : TerrainPalette.FromTerrains(document.Terrains);
        BuildGallery(terrains);
        var rings = AddSurface(TerrainWorld.Rings(21, 13), palette);
        RingImage.Source = rings.Bitmap;
        RingImage.Width = rings.Bitmap.PixelWidth * 2;
        RingImage.Height = rings.Bitmap.PixelHeight * 2;
        Regenerate();
    }

    private void BuildGallery(IEnumerable<(string Name, TerrainSpec Spec, int MinHub)> terrains)
    {
        GalleryPanel.Children.Clear();
        if (!terrains.Any())
            GalleryPanel.Children.Add(new TextBlock { Text = "No terrain types defined on the Terrain tab.", Foreground = Brushes.Gray });
        foreach (var (name, spec, _) in terrains)
        {
            var label = (string.IsNullOrWhiteSpace(name) ? "(unnamed)" : name) + $" - {spec.Generator}";
            int kind = TileGenerators.KindOf(spec.Generator);
            switch (spec.Generator)
            {
                case TileGenerators.Waves:
                    AddRow(label, kind, 0, 4, spec);
                    AddRow(label + ", deep", TerrainKind.Deep, 0, 4, spec.Deepened());
                    break;
                case TileGenerators.Blocks:
                    AddRow(label + ", foothills", kind, 0, 8, spec);
                    AddRow(label, kind, 1, 8, spec);
                    AddRow(label + ", peaks", kind, 2, 8, spec);
                    break;
                default:
                    AddRow(label, kind, 0, 8, spec);
                    break;
            }
        }
    }

    private void AddRow(string label, int kind, int level, int count, TerrainSpec spec)
    {
        var surface = AddSurface(TerrainWorld.Row(kind, level, count), TerrainPalette.Single(kind, spec));
        GalleryPanel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 2) });
        var image = new Image
        {
            Source = surface.Bitmap,
            Width = surface.Bitmap.PixelWidth * GalleryScale,
            Height = surface.Bitmap.PixelHeight * GalleryScale,
            HorizontalAlignment = HorizontalAlignment.Left,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        GalleryPanel.Children.Add(image);
    }

    private async void Regenerate()
    {
        if (!ready || signature is null) return;
        CancelSearch();
        var currentSearch = new CancellationTokenSource();
        search = currentSearch;
        var (w, h) = Sizes[Math.Max(0, SizeBox.SelectedIndex)];
        var zones = (DataContext as DesignDocument)?.Zones.Select(z => new Zone
        {
            Name = z.Name, Terrains = z.Terrains, MinHubDistance = z.MinHubDistance,
            MinPercent = z.MinPercent, MinCount = z.MinCount
        }).ToArray();
        var currentPalette = palette;
        var resources = (DataContext as DesignDocument)?.Resources.Select(r => r.Copy()).ToArray() ?? [];
        // The shares and feature size here only apply to terrain categories nothing is authored for.
        var options = new TerrainOptions(SeedBox.Text, w, h, 0.24, 0.12, 0.22, 22,
            currentPalette.MinHubDistance, currentPalette, zones, (int)ZoneSmoothnessSlider.Value,
            resources, (int)RouteWidthSlider.Value);
        // Hold the map's size while searching, so the zoom and scroll position survive regeneration.
        MapHost.Width = w * TerrainArt.TS;
        MapHost.Height = h * TerrainArt.TS;
        if (fitMap) ApplyFit();
        ClearMap();
        StatsText.Text = "";
        SearchStatus.Text = "Generating map...";
        CancelSearchButton.IsEnabled = true;
        _ = ShowLongSearchNotice(currentSearch);
        TerrainWorld result;
        try
        {
            result = await Task.Run(() => TerrainWorld.Generate(options, currentSearch.Token));
            if (!ReferenceEquals(search, currentSearch) || currentSearch.IsCancellationRequested) return;
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(search, currentSearch)) SearchStatus.Text = "Search cancelled.";
            return;
        }
        catch (InvalidOperationException ex)
        {
            if (ReferenceEquals(search, currentSearch)) StatsText.Text = "Cannot generate: " + ex.Message;
            return;
        }
        finally
        {
            if (ReferenceEquals(search, currentSearch))
            {
                search = null;
                CancelSearchButton.IsEnabled = false;
                if (!currentSearch.IsCancellationRequested) SearchStatus.Text = "";
            }
            currentSearch.Cancel();
            currentSearch.Dispose();
        }
        world = result;
        worldPalette = currentPalette;
        resourceColors = [.. resources.Select(r => Rgb.TryParse(r.Color, out var color) ? color : default)];
        MapImage.Source = TileSurface.Overview(result, currentPalette, resourceColors);
        ZoneImage.Source = result.Zones is { } mapZones
            ? ZoneBoundaries(result.W, result.H, mapZones, result.T.Length <= WholeMapTiles ? TerrainArt.TS : TileSurface.OverviewTile)
            : null;
        RouteImage.Source = result.Routes is { } found ? RouteOverlay(result, currentPalette, found) : null;
        UpdateChunks();

        var counts = result.Counts();
        var lines = TerrainKind.Names.Select((name, i) => $"{name,-18}{100.0 * counts[i] / result.T.Length,5:0.0}%").ToList();
        if (result.Zones is { } zoneMap && zones is not null)
        {
            var regions = ZoneMap.RegionCounts(zoneMap, result.W, result.H, zones.Length);
            lines.Add("");
            lines.Add($"Zone search attempt: {result.ZoneAttempt + 1}");
            for (int z = 0; z < zones.Length; z++)
                lines.Add($"{zones[z].Name}: {100.0 * zoneMap.Count(i => i == z) / zoneMap.Length:0.0}% / {regions[z]} regions");
        }
        for (int kind = TerrainKind.Shallow; kind <= TerrainKind.Rock; kind++)
        {
            if (currentPalette.Variants[kind].Count <= 1) continue;
            lines.Add("");
            for (int variant = 0; variant < currentPalette.Variants[kind].Count; variant++)
            {
                var terrain = currentPalette.Variants[kind][variant];
                int count = 0;
                double nearest = double.PositiveInfinity;
                for (int i = 0; i < result.T.Length; i++)
                {
                    if ((result.T[i] != kind && !(kind == TerrainKind.Shallow && result.T[i] == TerrainKind.Deep)) ||
                        result.Variant[i] != variant) continue;
                    count++;
                    if (result.Hub is { } location)
                    {
                        double dx = i % result.W - location.X, dy = i / result.W - location.Y;
                        nearest = Math.Min(nearest, Math.Sqrt(dx * dx + dy * dy));
                    }
                }
                string distance = terrain.MinHub > 0 ? $", nearest {(double.IsPositiveInfinity(nearest) ? "none" : nearest.ToString("0.0"))} (min {terrain.MinHub})" : "";
                lines.Add($"{terrain.Name}: {100.0 * count / result.T.Length:0.0}%{distance}");
            }
        }
        if (result.Hub is { } hub)
        {
            lines.Add("");
            lines.Add($"Hub at {hub.X}, {hub.Y}");
            for (int kind = 0; kind < 5; kind++)
                if (currentPalette.Variants[kind].Count == 1 && currentPalette.MinHubDistance[kind] > 0 && result.NearestToHub(kind) is { } nearest)
                    lines.Add($"{TerrainKind.Names[kind]}: nearest {nearest:0.0} (min {currentPalette.MinHubDistance[kind]})");
        }
        if (result.Routes is { } routes)
        {
            lines.Add("");
            lines.Add($"Enemy routes ({options.RouteWidth} wide)");
            for (int side = 0; side < 4; side++)
                lines.Add($"  {RouteReport.SideNames[side]} edge: {(routes.Sides[side] ? "open" : "BLOCKED")}");
            if (routes.Carved.Count > 0) lines.Add($"  Cleared {routes.Carved.Count} tiles to open routes");
        }
        if (result.Resources.Count > 0)
        {
            lines.Add("");
            lines.Add("Resources (sites placed/wanted)");
            foreach (var deposit in result.Resources)
                lines.Add($"  {deposit.Material}: {deposit.Placed}/{deposit.Wanted}, {deposit.Tiles} tiles" +
                    (deposit.StartingWanted ? deposit.StartingPlaced ? ", start site" : ", NO START SITE" : ""));
        }
        StatsText.Text = string.Join(Environment.NewLine, lines);
        UpdateTimer();
    }

    // Sets the map zoom, keeping the map point under anchor (viewport coordinates, default centre) in place.
    private void SetZoom(double zoom, Point? anchor = null)
    {
        double old = MapScale.ScaleX;
        zoom = Math.Clamp(zoom, Math.Min(FitZoom() ?? MinZoom, MinZoom), MaxZoom);
        var at = anchor ?? new Point(MapScroll.ViewportWidth / 2, MapScroll.ViewportHeight / 2);
        var content = MapScroll.TranslatePoint(at, MapHost);
        MapScale.ScaleX = MapScale.ScaleY = zoom;
        // Pixel art stays sharp when enlarged and is filtered when shrunk.
        var mode = zoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality;
        RenderOptions.SetBitmapScalingMode(MapImage, mode);
        RenderOptions.SetBitmapScalingMode(ZoneImage, mode);
        RenderOptions.SetBitmapScalingMode(RouteImage, BitmapScalingMode.NearestNeighbor);
        foreach (var chunk in chunks.Values) RenderOptions.SetBitmapScalingMode(chunk.Image, mode);
        ZoomText.Text = $"{zoom * 100:0}%";
        if (zoom == old) return;
        MapScroll.UpdateLayout();
        MapScroll.ScrollToHorizontalOffset(content.X * zoom - at.X);
        MapScroll.ScrollToVerticalOffset(content.Y * zoom - at.Y);
        UpdateChunks();
    }

    private double? FitZoom() =>
        MapScroll.ActualWidth > 0 && MapScroll.ActualHeight > 0 && MapHost.Width > 0 && MapHost.Height > 0
            ? Math.Min(MapScroll.ActualWidth / MapHost.Width, MapScroll.ActualHeight / MapHost.Height)
            : null;

    private void ApplyFit()
    {
        if (FitZoom() is { } zoom) SetZoom(zoom);
    }

    private void ZoomBy(double factor, Point? anchor = null)
    {
        fitMap = false;
        SetZoom(MapScale.ScaleX * factor, anchor);
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomBy(ZoomStep);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomBy(1 / ZoomStep);

    private void ZoomActual_Click(object sender, RoutedEventArgs e) => ZoomBy(1 / MapScale.ScaleX);

    private void ZoomFit_Click(object sender, RoutedEventArgs e)
    {
        fitMap = true;
        ApplyFit();
    }

    private void Map_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (fitMap) ApplyFit();
    }

    private void Map_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        ZoomBy(Math.Pow(ZoomStep, e.Delta / 120.0), e.GetPosition(MapScroll));
        e.Handled = true;
    }

    private void Map_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!MapHost.CaptureMouse()) return;
        drag = (e.GetPosition(MapScroll), MapScroll.HorizontalOffset, MapScroll.VerticalOffset);
        e.Handled = true;
    }

    private void Map_MouseMove(object sender, MouseEventArgs e)
    {
        if (drag is not { } start) return;
        var at = e.GetPosition(MapScroll);
        MapScroll.ScrollToHorizontalOffset(start.X - (at.X - start.From.X));
        MapScroll.ScrollToVerticalOffset(start.Y - (at.Y - start.From.Y));
    }

    private void Map_MouseUp(object sender, MouseButtonEventArgs e) => MapHost.ReleaseMouseCapture();

    private void Map_LostCapture(object sender, MouseEventArgs e) => drag = null;

    private void ClearMap()
    {
        world = null;
        chunks.Clear();
        ChunkLayer.Children.Clear();
        MapImage.Source = null;
        ZoneImage.Source = null;
        RouteImage.Source = null;
    }

    // Creates full-detail chunks for the part of the map in view and drops ones that have scrolled away.
    private void UpdateChunks()
    {
        if (world is not { } shown) return;
        bool whole = shown.T.Length <= WholeMapTiles;
        if (!whole && MapScale.ScaleX < DetailZoom)
        {
            chunks.Clear();
            ChunkLayer.Children.Clear();
            return;
        }
        int size = ChunkTiles * TerrainArt.TS;
        int across = (shown.W + ChunkTiles - 1) / ChunkTiles, down = (shown.H + ChunkTiles - 1) / ChunkTiles;
        int x0 = 0, y0 = 0, x1 = across - 1, y1 = down - 1;
        if (!whole)
        {
            if (MapScroll.ActualWidth <= 0) return;
            var from = MapScroll.TranslatePoint(new Point(0, 0), MapHost);
            var to = MapScroll.TranslatePoint(new Point(MapScroll.ActualWidth, MapScroll.ActualHeight), MapHost);
            x0 = Math.Clamp((int)(from.X / size), 0, across - 1);
            y0 = Math.Clamp((int)(from.Y / size), 0, down - 1);
            x1 = Math.Clamp((int)(to.X / size), 0, across - 1);
            y1 = Math.Clamp((int)(to.Y / size), 0, down - 1);
            if (chunks.Count > MaxChunks)
                foreach (var key in chunks.Keys.Where(k => k.X < x0 || k.X > x1 || k.Y < y0 || k.Y > y1).ToArray())
                {
                    ChunkLayer.Children.Remove(chunks[key].Image);
                    chunks.Remove(key);
                }
        }
        for (int cy = y0; cy <= y1; cy++)
            for (int cx = x0; cx <= x1; cx++)
            {
                if (chunks.ContainsKey((cx, cy))) continue;
                var region = new Int32Rect(cx * ChunkTiles, cy * ChunkTiles,
                    Math.Min(ChunkTiles, shown.W - cx * ChunkTiles), Math.Min(ChunkTiles, shown.H - cy * ChunkTiles));
                var surface = new TileSurface(shown, worldPalette, resourceColors, region);
                var image = new Image
                {
                    Source = surface.Bitmap, Width = surface.Bitmap.PixelWidth, Height = surface.Bitmap.PixelHeight,
                };
                RenderOptions.SetBitmapScalingMode(image, RenderOptions.GetBitmapScalingMode(MapImage));
                Canvas.SetLeft(image, cx * size);
                Canvas.SetTop(image, cy * size);
                ChunkLayer.Children.Add(image);
                chunks[(cx, cy)] = (image, surface);
            }
    }

    private void Map_ScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateChunks();

    private void Tick()
    {
        foreach (var surface in surfaces) surface.Update(clock.ElapsedMilliseconds);
        foreach (var chunk in chunks.Values) chunk.Surface.Update(clock.ElapsedMilliseconds);
    }

    // One pixel per tile: yellow where routes from the hub go, red where walkable land is cut off, magenta where cleared.
    private static BitmapSource RouteOverlay(TerrainWorld world, TerrainPalette palette, RouteReport routes)
    {
        var pixels = new byte[world.T.Length * 4];
        void Tint(int i, byte r, byte g, byte b, byte a)
        {
            pixels[i * 4] = b; pixels[i * 4 + 1] = g; pixels[i * 4 + 2] = r; pixels[i * 4 + 3] = a;
        }
        for (int i = 0; i < world.T.Length; i++)
            if (routes.Reached[i]) Tint(i, 255, 232, 90, 80);
            else if (palette.Variants[world.T[i]][world.Variant[i]].Passable) Tint(i, 230, 30, 30, 150);
        foreach (int i in routes.Carved) Tint(i, 240, 40, 220, 235);
        return BitmapSource.Create(world.W, world.H, 96, 96, PixelFormats.Bgra32, null, pixels, world.W * 4);
    }

    private static BitmapSource ZoneBoundaries(int w, int h, int[] zones, int tile)
    {
        int pixelWidth = w * tile, pixelHeight = h * tile;
        var pixels = new byte[pixelWidth * pixelHeight * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (x + 1 < w && zones[i] != zones[i + 1])
                    for (int py = y * tile; py < (y + 1) * tile; py++)
                        pixels[(py * pixelWidth + (x + 1) * tile - 1) * 4 + 3] = 190;
                if (y + 1 < h && zones[i] != zones[i + w])
                    for (int px = x * tile; px < (x + 1) * tile; px++)
                        pixels[(((y + 1) * tile - 1) * pixelWidth + px) * 4 + 3] = 190;
            }
        return BitmapSource.Create(pixelWidth, pixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, pixelWidth * 4);
    }

    private async Task ShowLongSearchNotice(CancellationTokenSource current)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(5), current.Token); }
        catch (OperationCanceledException) { return; }
        if (ReferenceEquals(search, current)) SearchStatus.Text = "Still searching for a valid map...";
    }

    private void CancelSearch()
    {
        search?.Cancel();
        search = null;
        if (ready) CancelSearchButton.IsEnabled = false;
    }

    private void CancelSearch_Click(object sender, RoutedEventArgs e)
    {
        search?.Cancel();
        SearchStatus.Text = "Cancelling search...";
    }

    private void UpdateTimer()
    {
        if (IsVisible && AnimateBox.IsChecked == true) timer.Start();
        else timer.Stop();
    }

    private void Option_Changed(object sender, EventArgs e) => Regenerate();

    private void Animate_Changed(object sender, RoutedEventArgs e) => UpdateTimer();

    private void RandomSeed_Click(object sender, RoutedEventArgs e) =>
        SeedBox.Text = Random.Shared.Next().ToString("x");
}
