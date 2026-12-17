using System.Globalization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace VibeGame.DesignTool;

/// <summary>One filled and/or outlined shape of an icon. <c>D</c> is SVG path data on the 64 x 64 grid.</summary>
public sealed record IconShape(string D, string Fill, string Stroke = "none", double StrokeWidth = 0);

/// <summary>
/// Material icons are SVG documents restricted to what both the game and this tool can read easily:
/// a 64 x 64 view box holding only path elements with #RRGGBB or "none" colours.
/// </summary>
public static partial class MaterialIcon
{
    public const int Size = 64;
    private const int MaxShapes = 100, MaxLength = 30_000;
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    public static string ToSvg(IEnumerable<IconShape> shapes)
    {
        var text = new StringBuilder($"<svg xmlns=\"{Svg}\" viewBox=\"0 0 {Size} {Size}\">");
        foreach (var shape in shapes)
        {
            text.Append($"<path d=\"{SecurityElement.Escape(shape.D.Trim())}\" fill=\"{SecurityElement.Escape(shape.Fill)}\"");
            if (shape.Stroke != "none" && shape.StrokeWidth > 0)
                text.Append($" stroke=\"{SecurityElement.Escape(shape.Stroke)}\" stroke-width=\"{shape.StrokeWidth.ToString(CultureInfo.InvariantCulture)}\"" +
                    " stroke-linejoin=\"round\" stroke-linecap=\"round\"");
            text.Append("/>");
        }
        return text.Append("</svg>").ToString();
    }

    /// <summary>Builds a drawable image, or explains why the SVG cannot be used.</summary>
    public static bool TryParse(string? svg, out ImageSource? image, out string error)
    {
        image = null;
        error = "";
        if (string.IsNullOrWhiteSpace(svg)) return Fail("The icon is empty.", out error);
        if (svg.Length > MaxLength) return Fail($"The icon is longer than {MaxLength} characters.", out error);
        XElement root;
        try { root = XElement.Parse(svg); }
        catch (XmlException ex) { return Fail($"The icon is not valid SVG: {ex.Message}", out error); }
        if (root.Name != Svg + "svg" || (string?)root.Attribute("viewBox") != $"0 0 {Size} {Size}")
            return Fail($"The icon must be an SVG with viewBox \"0 0 {Size} {Size}\".", out error);
        var shapes = root.Elements().ToList();
        if (shapes.Count is 0 or > MaxShapes) return Fail($"The icon needs 1 to {MaxShapes} shapes.", out error);

        var bounds = new RectangleGeometry(new Rect(0, 0, Size, Size));
        var drawing = new DrawingGroup { ClipGeometry = bounds };
        // Keeps every icon the same size on screen, however much of the grid it covers.
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, bounds));
        foreach (var shape in shapes)
        {
            if (shape.Name != Svg + "path" || shape.HasElements) return Fail("The icon may only contain path elements.", out error);
            if (!double.TryParse((string?)shape.Attribute("stroke-width") ?? "1", NumberStyles.Float, CultureInfo.InvariantCulture, out var width))
                return Fail("Stroke widths must be between 0 and 64.", out error);
            var read = new IconShape((string?)shape.Attribute("d") ?? "", (string?)shape.Attribute("fill") ?? "",
                (string?)shape.Attribute("stroke") ?? "none", width);
            if (!TryShape(read, out var geometry, out error)) return false;
            drawing.Children.Add(geometry!);
        }
        drawing.Freeze();
        var result = new DrawingImage(drawing);
        result.Freeze();
        image = result;
        return true;
    }

    /// <summary>Turns one shape into a drawing, or explains why it cannot be used.</summary>
    public static bool TryShape(IconShape shape, out GeometryDrawing? drawing, out string error)
    {
        drawing = null;
        error = "";
        // Only path commands and numbers; F1 selects SVG's nonzero fill rule.
        if (shape.D is null || !PathData().IsMatch(shape.D)) return Fail("A shape has path data with unsupported characters.", out error);
        Geometry geometry;
        try { geometry = Geometry.Parse("F1 " + shape.D); }
        catch (FormatException) { return Fail("A shape has path data that cannot be read.", out error); }
        if (!TryBrush(shape.Fill, out var fill) || !TryBrush(shape.Stroke, out var stroke))
            return Fail("Colours must be #RRGGBB or none.", out error);
        Pen? pen = null;
        if (stroke is not null)
        {
            if (!(shape.StrokeWidth is >= 0 and <= Size)) return Fail("Stroke widths must be between 0 and 64.", out error);
            pen = new Pen(stroke, shape.StrokeWidth) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        }
        drawing = new GeometryDrawing(fill, pen, geometry);
        return true;
    }

    private static bool Fail(string message, out string error)
    {
        error = message;
        return false;
    }

    private static bool TryBrush(string? value, out Brush? brush)
    {
        brush = null;
        if (value == "none") return true;
        if (value is null || !Rgb.TryParse(value, out var color)) return false;
        brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)color.R, (byte)color.G, (byte)color.B));
        brush.Freeze();
        return true;
    }

    [GeneratedRegex(@"^\s*[Mm][MmLlHhVvCcSsQqTtAaZz0-9eE+\-.,\s]*$")]
    private static partial Regex PathData();
}
