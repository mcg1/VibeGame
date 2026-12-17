using System.Windows;
using System.Windows.Media;

namespace VibeGame.DesignTool;

/// <summary>Layered vector art for a building, on a grid of 64 units per tile. Layers are drawn first to last.</summary>
public sealed class BuildingArt
{
    public const int UnitsPerTile = 64;
    public int Width { get; set; }
    public int Height { get; set; }
    public List<ArtLayer> Layers { get; set; } = [];
}

public sealed class ArtLayer
{
    public string Name { get; set; } = "";
    public List<IconShape> Shapes { get; set; } = [];
    public List<ArtMotion> Motions { get; set; } = [];
}

/// <summary>
/// One repeating change to a layer. <c>X</c> and <c>Y</c> are the pivot of spin and pulse, or the distance of
/// slide and rise. <c>Amount</c> depends on the type; see the JSON reference in README.md.
/// </summary>
public sealed record ArtMotion(string Type, string When = "working", double Period = 1, double X = 0, double Y = 0,
    double Amount = 0, IReadOnlyList<string>? Colors = null)
{
    public static readonly string[] Types = ["spin", "slide", "rise", "pulse", "fade", "blink", "colour"];
    public static readonly string[] Conditions = ["always", "working", "idle"];
}

/// <summary>How a layer looks at one moment. <c>Color</c> replaces the fills when it is not null.</summary>
public readonly record struct LayerPose(Matrix Transform, double Opacity, string? Color)
{
    public static LayerPose At(IEnumerable<ArtMotion> motions, double seconds, bool working)
    {
        var matrix = Matrix.Identity;
        double opacity = 1;
        string? color = null;
        foreach (var motion in motions)
        {
            if (motion.When != "always" && motion.When == "working" != working) continue;
            // How far through the current cycle, 0 to 1, and a smooth 0 -> 1 -> 0 over the same cycle.
            var phase = seconds / motion.Period % 1;
            var wave = (1 - Math.Cos(phase * 2 * Math.PI)) / 2;
            switch (motion.Type)
            {
                case "spin": matrix.RotateAt(phase * motion.Amount, motion.X, motion.Y); break;
                case "slide": matrix.Translate(motion.X * wave, motion.Y * wave); break;
                case "rise":
                    matrix.Translate(motion.X * phase, motion.Y * phase);
                    opacity *= 1 - phase;
                    break;
                case "pulse":
                    var scale = 1 + motion.Amount * wave;
                    matrix.ScaleAt(scale, scale, motion.X, motion.Y);
                    break;
                case "fade": opacity *= 1 - (1 - motion.Amount) * wave; break;
                case "blink": opacity *= phase < motion.Amount ? 1 : 0; break;
                case "colour" when motion.Colors is { Count: > 0 } colors: color = colors[(int)(phase * colors.Count) % colors.Count]; break;
            }
        }
        return new(matrix, opacity, color);
    }
}

/// <summary>A drawable, animatable copy of a building's art.</summary>
public sealed class BuildingArtView
{
    private const int MaxLayers = 12, MaxShapes = 300, MaxMotions = 4;

    private sealed record Part(ArtLayer Layer, DrawingGroup Group, MatrixTransform Transform, List<(SolidColorBrush Brush, Color Original)> Fills);

    private readonly List<Part> parts = [];
    public DrawingImage Image { get; }

    private BuildingArtView(DrawingGroup drawing) => Image = new DrawingImage(drawing);

    public void Update(double seconds, bool working)
    {
        foreach (var part in parts)
        {
            var pose = LayerPose.At(part.Layer.Motions, seconds, working);
            part.Transform.Matrix = pose.Transform;
            part.Group.Opacity = pose.Opacity;
            foreach (var (brush, original) in part.Fills)
                brush.Color = pose.Color is not null && Rgb.TryParse(pose.Color, out var c)
                    ? Color.FromRgb((byte)c.R, (byte)c.G, (byte)c.B) : original;
        }
    }

    /// <summary>Builds the art, or explains why it cannot be used.</summary>
    public static bool TryCreate(BuildingArt? art, out BuildingArtView? view, out string error)
    {
        view = null;
        error = Problem(art) ?? "";
        if (error.Length > 0) return false;

        var bounds = new RectangleGeometry(new Rect(0, 0, art!.Width, art.Height));
        var drawing = new DrawingGroup { ClipGeometry = bounds };
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, bounds));
        var result = new BuildingArtView(drawing);
        foreach (var layer in art.Layers)
        {
            var transform = new MatrixTransform();
            var part = new Part(layer, new DrawingGroup { Transform = transform }, transform, []);
            foreach (var shape in layer.Shapes)
            {
                if (!MaterialIcon.TryShape(shape, out var geometry, out var shapeError))
                {
                    error = $"Layer '{layer.Name}': {shapeError}";
                    return false;
                }
                // Each view animates its own copy of the fill.
                if (geometry!.Brush is SolidColorBrush fill)
                {
                    var copy = fill.Clone();
                    geometry.Brush = copy;
                    part.Fills.Add((copy, fill.Color));
                }
                part.Group.Children.Add(geometry);
            }
            drawing.Children.Add(part.Group);
            result.parts.Add(part);
        }
        result.Update(0, false);
        view = result;
        return true;
    }

    private static string? Problem(BuildingArt? art)
    {
        if (art?.Layers is null) return "There is no art.";
        if (art.Width is < 1 or > 4096 || art.Height is < 1 or > 4096) return "The art size must be 1-4096 units.";
        if (art.Layers.Count is 0 or > MaxLayers) return $"The art needs 1 to {MaxLayers} layers.";
        if (art.Layers.Any(l => l?.Shapes is null || l.Motions is null || l.Shapes.Count == 0 || l.Shapes.Any(s => s is null) ||
                l.Motions.Count > MaxMotions || l.Motions.Any(m => m is null)))
            return $"Every layer needs shapes and no more than {MaxMotions} motions.";
        if (art.Layers.Sum(l => l.Shapes.Count) > MaxShapes) return $"The art has more than {MaxShapes} shapes.";
        foreach (var motion in art.Layers.SelectMany(l => l.Motions))
        {
            if (!ArtMotion.Types.Contains(motion.Type)) return $"Unknown motion type '{motion.Type}'.";
            if (!ArtMotion.Conditions.Contains(motion.When)) return $"Unknown motion condition '{motion.When}'.";
            if (!(motion.Period is >= 0.05 and <= 60)) return "Motion periods must be 0.05-60 seconds.";
            if (!double.IsFinite(motion.X) || !double.IsFinite(motion.Y) || !double.IsFinite(motion.Amount))
                return "Motion numbers must be finite.";
            if (motion.Type is "fade" or "blink" && motion.Amount is < 0 or > 1) return $"A {motion.Type} amount must be 0-1.";
            if (motion.Type == "pulse" && motion.Amount is < -0.9 or > 2) return "A pulse amount must be -0.9 to 2.";
            if (motion.Type == "colour" && (motion.Colors is null || motion.Colors.Count is 0 or > 8 ||
                    motion.Colors.Any(c => !Rgb.TryParse(c, out _))))
                return "A colour motion needs 1 to 8 #RRGGBB colours.";
        }
        return null;
    }
}
