using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PrimeDesktop.Converters;

/// <summary>
/// Converts a mobile M3E avatar frame key (e.g. "cookie6Sided", "clover8Leaf", "sunny", "puffy", "gem", "pentagon")
/// into a smooth WPF PathGeometry clip sized to the target diameter (ConverterParameter).
/// </summary>
public class M3EShapeToGeometryConverter : IValueConverter, IMultiValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string key = (value as string)?.Trim() ?? "default";
        double size = 124.0;
        if (parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed) && parsed > 0)
        {
            size = parsed;
        }

        return BuildGeometry(key, size, 15.0);
    }

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        string key = values != null && values.Length > 0 ? ((values[0] as string)?.Trim() ?? "default") : "default";
        double radiusPercent = 15.0;
        if (values != null && values.Length > 1 && values[1] != null && values[1] != DependencyProperty.UnsetValue)
        {
            if (double.TryParse(values[1].ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double p))
            {
                radiusPercent = p;
            }
        }

        double size = 124.0;
        if (parameter != null && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed) && parsed > 0)
        {
            size = parsed;
        }

        return BuildGeometry(key, size, radiusPercent);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    public static Geometry BuildGeometry(string key, double size, double radiusPercent = 15.0)
    {
        double half = size / 2.0;

        if (string.IsNullOrEmpty(key) || key.Equals("default", StringComparison.OrdinalIgnoreCase))
        {
            var rect = new Rect(0, 0, size, size);
            double pct = Math.Clamp(radiusPercent, 0.0, 50.0);
            double r = size * (pct / 100.0);
            return new RectangleGeometry(rect, r, r);
        }

        return key switch
        {
            "cookie4Sided" => BuildStarWave(half, 4, 0.84, 1.0, 0.14),
            "cookie6Sided" => BuildStarWave(half, 6, 0.86, 1.0, 0.10),
            "cookie7Sided" => BuildStarWave(half, 7, 0.87, 1.0, 0.09),
            "cookie9Sided" => BuildStarWave(half, 9, 0.88, 1.0, 0.08),
            "cookie12Sided" => BuildStarWave(half, 12, 0.90, 1.0, 0.06),
            "puffy" => BuildStarWave(half, 10, 0.84, 1.0, 0.09),
            "sunny" => BuildStarWave(half, 8, 0.80, 1.0, 0.08),
            "verySunny" => BuildStarWave(half, 12, 0.82, 1.0, 0.06),
            "softBurst" => BuildStarWave(half, 10, 0.78, 1.0, 0.07),
            "clover8Leaf" => BuildStarWave(half, 8, 0.76, 1.0, 0.11),
            "clamshell" => BuildStarWave(half, 14, 0.91, 1.0, 0.05),
            "gem" => BuildRoundedPolygon(half, 8, 0.96, 0.22),
            "pentagon" => BuildRoundedPolygon(half, 5, 0.96, 0.25),
            _ => new EllipseGeometry(new Point(half, half), half, half)
        };
    }

    private static Geometry BuildStarWave(double half, int lobes, double innerRatio, double outerRatio, double smoothness)
    {
        int steps = lobes * 12;
        var figure = new PathFigure { IsClosed = true, IsFilled = true };
        for (int i = 0; i < steps; i++)
        {
            double angle = (2.0 * Math.PI * i) / steps - Math.PI / 2.0;
            double wave = 0.5 + 0.5 * Math.Cos(lobes * angle);
            // Smooth lobe curve
            double shaped = Math.Pow(wave, 1.0 - smoothness);
            double r = half * (innerRatio + (outerRatio - innerRatio) * shaped);
            var pt = new Point(half + r * Math.Cos(angle), half + r * Math.Sin(angle));
            if (i == 0)
                figure.StartPoint = pt;
            else
                figure.Segments.Add(new LineSegment(pt, true));
        }
        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        geo.Freeze();
        return geo;
    }

    private static Geometry BuildRoundedPolygon(double half, int sides, double radiusRatio, double cornerRound)
    {
        var pts = new Point[sides];
        double r = half * radiusRatio;
        for (int i = 0; i < sides; i++)
        {
            double angle = (2.0 * Math.PI * i) / sides - Math.PI / 2.0;
            pts[i] = new Point(half + r * Math.Cos(angle), half + r * Math.Sin(angle));
        }

        var figure = new PathFigure { IsClosed = true, IsFilled = true };
        for (int i = 0; i < sides; i++)
        {
            Point prev = pts[(i - 1 + sides) % sides];
            Point curr = pts[i];
            Point next = pts[(i + 1) % sides];

            Point p1 = Lerp(curr, prev, cornerRound);
            Point p2 = Lerp(curr, next, cornerRound);

            if (i == 0)
                figure.StartPoint = p1;
            else
                figure.Segments.Add(new LineSegment(p1, true));

            figure.Segments.Add(new QuadraticBezierSegment(curr, p2, true));
        }
        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        geo.Freeze();
        return geo;
    }

    private static Point Lerp(Point a, Point b, double t)
        => new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
}
