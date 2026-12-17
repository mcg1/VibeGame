using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace VibeGame.DesignTool;

public sealed class HexColorRule : ValidationRule
{
    public override ValidationResult Validate(object? value, CultureInfo cultureInfo) =>
        Rgb.TryParse(value as string, out _) ? ValidationResult.ValidResult : new ValidationResult(false, "Use #RRGGBB");
}

public sealed class RangeRule : ValidationRule
{
    public int Min { get; set; }
    public int Max { get; set; }

    public override ValidationResult Validate(object? value, CultureInfo cultureInfo) =>
        int.TryParse(value as string, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= Min && n <= Max
            ? ValidationResult.ValidResult
            : new ValidationResult(false, $"Enter a whole number from {Min} to {Max}");
}

public sealed class HexBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new SolidColorBrush(Rgb.TryParse(value as string, out var c)
            ? Color.FromRgb((byte)c.R, (byte)c.G, (byte)c.B)
            : Colors.Transparent);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
