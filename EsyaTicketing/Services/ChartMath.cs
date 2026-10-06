using System.Globalization;
using System.Text;

namespace EsyaTicketing.Services;

/// <summary>Server-side SVG geometry so charts need no JavaScript and no external libraries.</summary>
public static class ChartMath
{
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public static (double Max, double Step) NiceScale(double max, int ticks = 5)
    {
        if (max <= 0) return (ticks, 1);
        var raw = max / ticks;
        var pow = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var frac = raw / pow;
        var nice = frac <= 1 ? 1 : frac <= 2 ? 2 : frac <= 5 ? 5 : 10;
        var step = nice * pow;
        return (Math.Ceiling(max / step) * step, step);
    }

    /// <summary>Annular sector for a half-donut gauge; angles are degrees, 180 = left, 0 = right.</summary>
    public static string GaugeArc(double cx, double cy, double outer, double inner, double fromDeg, double toDeg)
    {
        (double x, double y) P(double r, double deg)
        {
            var rad = deg * Math.PI / 180;
            return (cx + r * Math.Cos(rad), cy - r * Math.Sin(rad));
        }
        var o1 = P(outer, fromDeg); var o2 = P(outer, toDeg);
        var i2 = P(inner, toDeg); var i1 = P(inner, fromDeg);
        var large = Math.Abs(fromDeg - toDeg) > 180 ? 1 : 0;
        return $"M{F(o1.x)},{F(o1.y)} A{F(outer)},{F(outer)} 0 {large} 1 {F(o2.x)},{F(o2.y)} " +
               $"L{F(i2.x)},{F(i2.y)} A{F(inner)},{F(inner)} 0 {large} 0 {F(i1.x)},{F(i1.y)} Z";
    }

    /// <summary>Catmull-Rom spline converted to cubic Béziers for smooth line charts.</summary>
    public static string SmoothPath(IReadOnlyList<(double X, double Y)> pts, double minY, double maxY)
    {
        if (pts.Count == 0) return "";
        var sb = new StringBuilder();
        sb.Append($"M{F(pts[0].X)},{F(pts[0].Y)}");
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[Math.Max(i - 1, 0)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(i + 2, pts.Count - 1)];
            var c1x = p1.X + (p2.X - p0.X) / 6;
            var c1y = Math.Clamp(p1.Y + (p2.Y - p0.Y) / 6, minY, maxY);
            var c2x = p2.X - (p3.X - p1.X) / 6;
            var c2y = Math.Clamp(p2.Y - (p3.Y - p1.Y) / 6, minY, maxY);
            sb.Append($" C{F(c1x)},{F(c1y)} {F(c2x)},{F(c2y)} {F(p2.X)},{F(p2.Y)}");
        }
        return sb.ToString();
    }

    public static string N(double v) => F(v);

    /// <summary>Raw SVG text element (Razor reserves the literal text tag, so charts build it here).</summary>
    public static string Text(string cssClass, double x, double y, string content, string anchor = "start") =>
        $"<text class=\"{cssClass}\" x=\"{F(x)}\" y=\"{F(y)}\" text-anchor=\"{anchor}\">{System.Net.WebUtility.HtmlEncode(content)}</text>";
}
