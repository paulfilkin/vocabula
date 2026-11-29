// Turns the flag-icons SVGs into WPF drawings, one XAML file per flag holding a DrawingGroup (#54).  WPF can't show
// SVG itself, and drawings stay sharp at every zoom and display scale.
//
//   dotnet run --project tools/FlagConvert [-- <svg folder> <output folder>]
//
// The defaults are Docs/Design/Flags/4x3 and vocabula/Ui/Flags.  Run it again whenever the set is updated.  It reads
// the part of SVG the set uses (paths, shapes, groups, use, clip paths, linear and radial gradients, mid markers) and
// stops with the file and the reason on anything else, so nothing is drawn wrong without being noticed.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

var root = FindRoot();
var input = args.Length > 0 ? args[0] : Path.Combine(root, "Docs", "Design", "Flags", "4x3");
var output = args.Length > 1 ? args[1] : Path.Combine(root, "vocabula", "Ui", "Flags");
Directory.CreateDirectory(output);
foreach (var old in Directory.GetFiles(output, "*.xaml")) File.Delete(old);

var failed = 0;
long bytes = 0;
var files = Directory.GetFiles(input, "*.svg").OrderBy(f => f, StringComparer.Ordinal).ToList();
foreach (var file in files)
{
    var code = Path.GetFileNameWithoutExtension(file);
    try
    {
        var xaml = new FlagConverter(XDocument.Load(file)).Convert();
        var target = Path.Combine(output, code + ".xaml");
        File.WriteAllText(target, xaml, new UTF8Encoding(false));
        bytes += new FileInfo(target).Length;
    }
    catch (Exception e)
    {
        failed++;
        Console.Error.WriteLine($"{code}: {e.Message}");
    }
}
Console.WriteLine($"{files.Count - failed} of {files.Count} flags written to {output} ({bytes / 1024} KB).");
return failed == 0 ? 0 : 1;

static string FindRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Vocabula.sln"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Vocabula.sln was not found above the tool.");
}

/// <summary>An SVG transform, x' = a x + c y + e, y' = b x + d y + f.</summary>
internal readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
{
    public static readonly Matrix Identity = new(1, 0, 0, 1, 0, 0);

    public bool IsIdentity => this == Identity;

    /// <summary>This then <paramref name="m"/> applied first, as SVG writes "this m".</summary>
    public Matrix Then(Matrix m) => new(
        A * m.A + C * m.B, B * m.A + D * m.B,
        A * m.C + C * m.D, B * m.C + D * m.D,
        A * m.E + C * m.F + E, B * m.E + D * m.F + F);

    public static Matrix Translate(double x, double y) => new(1, 0, 0, 1, x, y);

    public static Matrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);

    // WPF's Matrix is (M11, M12, M21, M22, OffsetX, OffsetY) for row vectors, the same six numbers in the same order.
    public override string ToString() => string.Join(",", new[] { A, B, C, D, E, F }.Select(v => Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture)));
}

internal sealed partial class FlagConverter(XDocument doc)
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    // Presentation properties children take from their parents.
    private static readonly HashSet<string> Inherited =
    [
        "fill", "fill-opacity", "fill-rule", "stroke", "stroke-width", "stroke-opacity", "stroke-linejoin",
        "stroke-linecap", "stroke-miterlimit", "stroke-dasharray", "stroke-dashoffset", "color", "clip-rule",
        "marker-start", "marker-mid", "marker-end", "visibility",
    ];

    private static readonly HashSet<string> Ignored = ["title", "desc", "metadata", "style"];
    private static readonly HashSet<string> NotDrawn = ["defs", "clipPath", "linearGradient", "radialGradient", "marker"];

    private static readonly Dictionary<string, string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = "000000", ["white"] = "FFFFFF", ["red"] = "FF0000", ["green"] = "008000", ["blue"] = "0000FF",
        ["yellow"] = "FFFF00", ["gold"] = "FFD700", ["gray"] = "808080", ["grey"] = "808080", ["maroon"] = "800000",
        ["olive"] = "808000", ["purple"] = "800080", ["navy"] = "000080", ["silver"] = "C0C0C0", ["orange"] = "FFA500",
        ["lime"] = "00FF00", ["aqua"] = "00FFFF", ["teal"] = "008080", ["fuchsia"] = "FF00FF",
    };

    private readonly Dictionary<string, XElement> _ids = doc.Descendants()
        .Where(e => e.Attribute("id") is not null)
        .GroupBy(e => (string)e.Attribute("id")!)
        .ToDictionary(g => g.Key, g => g.First());

    private readonly StringBuilder _out = new();

    public string Convert()
    {
        var svg = doc.Root ?? throw new FormatException("empty file");
        var box = Numbers((string?)svg.Attribute("viewBox") ?? throw new FormatException("no viewBox"));
        if (box.Count != 4) throw new FormatException("viewBox needs four numbers");
        var frame = $"M{Num(box[0])},{Num(box[1])}H{Num(box[0] + box[2])}V{Num(box[1] + box[3])}H{Num(box[0])}Z";
        _out.Append("<DrawingGroup xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"")
            .Append($" ClipGeometry=\"{frame}\">\n");
        // A transparent frame, so every drawing's bounds are the whole view box even where the flag isn't a rectangle
        // (Nepal), and flags drawn in the same box keep their shape.
        _out.Append($"<GeometryDrawing Geometry=\"{frame}\" Brush=\"#00000000\"/>\n");
        var style = Style(svg, Defaults());
        foreach (var child in svg.Elements()) Draw(child, style);
        _out.Append("</DrawingGroup>\n");
        return _out.ToString();
    }

    private static Dictionary<string, string> Defaults() => new() { ["fill"] = "#000", ["stroke-width"] = "1" };

    // ---- the tree ------------------------------------------------------------------------------------------------

    private void Draw(XElement e, Dictionary<string, string> inherited, Matrix extra = default)
    {
        if (e.Name.Namespace != Svg) return; // editors' own elements (Inkscape, Sodipodi)
        var name = e.Name.LocalName;
        if (Ignored.Contains(name) || NotDrawn.Contains(name)) return;

        var style = Style(e, inherited);
        if (Prop(e, "display") == "none" || style.GetValueOrDefault("visibility") is "hidden" or "collapse") return;

        var m = Transform(Prop(e, "transform"));
        if (name == "use")
            m = m.Then(Matrix.Translate(Length(e, "x"), Length(e, "y")));
        if (extra != default) m = extra.Then(m);

        var opacity = Prop(e, "opacity") is { } o ? Number(o) : 1;
        var clip = Prop(e, "clip-path") is { } c && c != "none" ? ClipGeometry(Ref(c)) : null;

        var groups = 0;
        if (!m.IsIdentity) { Open($"<DrawingGroup Transform=\"{m}\">"); groups++; }
        if (clip is not null || opacity < 1)
        {
            var attrs = opacity < 1 ? $" Opacity=\"{Num(opacity)}\"" : "";
            Open($"<DrawingGroup{attrs}>");
            groups++;
            if (clip is not null) Line($"<DrawingGroup.ClipGeometry>{clip}</DrawingGroup.ClipGeometry>");
        }

        switch (name)
        {
            case "g":
            case "svg":
                foreach (var child in e.Elements()) Draw(child, style);
                break;
            case "use":
                var href = (string?)e.Attribute(XLink + "href") ?? (string?)e.Attribute("href")
                    ?? throw new FormatException("use without href");
                Draw(Ref(href), style);
                break;
            case "path":
            case "rect":
            case "circle":
            case "ellipse":
            case "polygon":
            case "polyline":
            case "line":
                Shape(e, style);
                break;
            default:
                throw new FormatException($"<{name}> is not supported");
        }

        for (; groups > 0; groups--) Close("</DrawingGroup>");
    }

    private void Shape(XElement e, Dictionary<string, string> style)
    {
        var path = PathOf(e);
        var fillRule = style.GetValueOrDefault("fill-rule") == "evenodd" ? "F0 " : "F1 ";
        var fill = Brush(style.GetValueOrDefault("fill"), Opacity(style, "fill-opacity"), style);
        var pen = Pen(style);
        if (fill is not null || pen is not null)
        {
            var simple = pen is null && fill!.StartsWith('#');
            var head = $"<GeometryDrawing Geometry=\"{fillRule}{path.Data}\"";
            if (simple) Line($"{head} Brush=\"{fill}\"/>");
            else
            {
                Open(head + ">");
                if (fill is not null) Line(fill.StartsWith('#') ? $"<GeometryDrawing.Brush><SolidColorBrush Color=\"{fill}\"/></GeometryDrawing.Brush>" : $"<GeometryDrawing.Brush>{fill}</GeometryDrawing.Brush>");
                if (pen is not null) Line($"<GeometryDrawing.Pen>{pen}</GeometryDrawing.Pen>");
                Close("</GeometryDrawing>");
            }
        }

        // Markers: drawn at the vertices, in the shape's user space, scaled by the stroke width (markerUnits'
        // default), with the marker's own styles rather than the shape's.
        var width = Number(style.GetValueOrDefault("stroke-width", "1"));
        void Markers(string prop, IEnumerable<(double X, double Y)> at)
        {
            if (style.GetValueOrDefault(prop) is not { } value || value == "none") return;
            var marker = Ref(value);
            if (marker.Name.LocalName != "marker") throw new FormatException($"{prop} is not a marker");
            if ((string?)marker.Attribute("orient") is { } orient && orient != "0") throw new FormatException("marker orient is not supported");
            if (marker.Attribute("viewBox") is not null) throw new FormatException("marker viewBox is not supported");
            var units = (string?)marker.Attribute("markerUnits") ?? "strokeWidth";
            var scale = units == "strokeWidth" ? width : 1;
            var refX = Length(marker, "refX");
            var refY = Length(marker, "refY");
            var markerStyle = Style(marker, Defaults());
            foreach (var (x, y) in at)
            {
                var place = Matrix.Translate(x, y).Then(Matrix.Scale(scale, scale)).Then(Matrix.Translate(-refX, -refY));
                foreach (var child in marker.Elements()) Draw(child, markerStyle, place);
            }
        }
        var v = path.Vertices;
        if (v.Count > 0) Markers("marker-start", v.Take(1));
        if (v.Count > 2) Markers("marker-mid", v.Skip(1).Take(v.Count - 2));
        if (v.Count > 1) Markers("marker-end", v.Skip(v.Count - 1));
    }

    // ---- geometry ------------------------------------------------------------------------------------------------

    private static PathData PathOf(XElement e)
    {
        switch (e.Name.LocalName)
        {
            case "path":
                return PathData.Parse((string?)e.Attribute("d") ?? "");
            case "rect":
            {
                double x = Length(e, "x"), y = Length(e, "y"), w = Length(e, "width"), h = Length(e, "height");
                var rxSet = e.Attribute("rx") is not null;
                var rySet = e.Attribute("ry") is not null;
                double rx = rxSet ? Length(e, "rx") : rySet ? Length(e, "ry") : 0;
                double ry = rySet ? Length(e, "ry") : rx;
                rx = Math.Min(rx, w / 2);
                ry = Math.Min(ry, h / 2);
                var d = rx <= 0 || ry <= 0
                    ? Invariant($"M{x} {y}H{x + w}V{y + h}H{x}Z")
                    : Invariant($"M{x + rx} {y}H{x + w - rx}A{rx} {ry} 0 0 1 {x + w} {y + ry}V{y + h - ry}A{rx} {ry} 0 0 1 {x + w - rx} {y + h}")
                      + Invariant($"H{x + rx}A{rx} {ry} 0 0 1 {x} {y + h - ry}V{y + ry}A{rx} {ry} 0 0 1 {x + rx} {y}Z");
                return PathData.Parse(d);
            }
            case "circle":
            case "ellipse":
            {
                double cx = Length(e, "cx"), cy = Length(e, "cy");
                double rx = e.Name.LocalName == "circle" ? Length(e, "r") : Length(e, "rx");
                double ry = e.Name.LocalName == "circle" ? rx : Length(e, "ry");
                return PathData.Parse(Invariant($"M{cx - rx} {cy}A{rx} {ry} 0 1 0 {cx + rx} {cy}A{rx} {ry} 0 1 0 {cx - rx} {cy}Z"));
            }
            case "polygon":
            case "polyline":
            {
                var p = Numbers((string?)e.Attribute("points") ?? "");
                var d = new StringBuilder();
                for (var i = 0; i + 1 < p.Count; i += 2) d.Append(i == 0 ? 'M' : 'L').Append(Invariant($"{p[i]} {p[i + 1]} "));
                if (e.Name.LocalName == "polygon") d.Append('Z');
                return PathData.Parse(d.ToString());
            }
            case "line":
                return PathData.Parse(Invariant($"M{Length(e, "x1")} {Length(e, "y1")}L{Length(e, "x2")} {Length(e, "y2")}"));
            default:
                throw new FormatException($"<{e.Name.LocalName}> has no geometry");
        }
    }

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>A clip path as a WPF geometry, in the user space of the element it clips.</summary>
    private string ClipGeometry(XElement clip)
    {
        if (clip.Name.LocalName != "clipPath") throw new FormatException("clip-path is not a clipPath");
        if ((string?)clip.Attribute("clipPathUnits") is { } units && units != "userSpaceOnUse")
            throw new FormatException("clipPathUnits other than userSpaceOnUse are not supported");
        if (clip.Attribute("clip-path") is not null) throw new FormatException("a clip path with its own clip is not supported");
        var parts = new StringBuilder();
        void Add(XElement e, Matrix m, Dictionary<string, string> style)
        {
            if (e.Name.Namespace != Svg || Ignored.Contains(e.Name.LocalName)) return;
            style = Style(e, style);
            m = m.Then(Transform(Prop(e, "transform")));
            if (e.Name.LocalName == "use")
            {
                m = m.Then(Matrix.Translate(Length(e, "x"), Length(e, "y")));
                Add(Ref((string?)e.Attribute(XLink + "href") ?? (string?)e.Attribute("href") ?? ""), m, style);
                return;
            }
            if (e.Name.LocalName == "g")
            {
                foreach (var child in e.Elements()) Add(child, m, style);
                return;
            }
            var rule = style.GetValueOrDefault("clip-rule") == "evenodd" ? "EvenOdd" : "Nonzero";
            var transform = m.IsIdentity ? "" : $" Transform=\"{m}\"";
            parts.Append($"<PathGeometry FillRule=\"{rule}\" Figures=\"{PathOf(e).Data}\"{transform}/>");
        }
        var own = Transform(Prop(clip, "transform"));
        foreach (var child in clip.Elements()) Add(child, own, new Dictionary<string, string>());
        return $"<GeometryGroup FillRule=\"Nonzero\">{parts}</GeometryGroup>";
    }

    // ---- paint ---------------------------------------------------------------------------------------------------

    private static double Opacity(Dictionary<string, string> style, string prop) =>
        style.GetValueOrDefault(prop) is { } v ? Math.Clamp(Number(v), 0, 1) : 1;

    /// <summary>A solid colour as "#AARRGGBB", a gradient brush as XAML, or null for none.</summary>
    private string? Brush(string? value, double opacity, Dictionary<string, string> style)
    {
        if (value is null || value == "none" || opacity <= 0) return null;
        if (value.StartsWith("url(", StringComparison.Ordinal))
        {
            var gradient = Ref(value);
            return Gradient(gradient, opacity);
        }
        return Color(value, opacity, style);
    }

    private static string Color(string value, double opacity, Dictionary<string, string> style)
    {
        value = value.Trim();
        if (value == "currentColor") value = style.GetValueOrDefault("color", "#000");
        string rgb;
        if (value.StartsWith('#'))
        {
            var hex = value[1..];
            rgb = hex.Length switch
            {
                3 => string.Concat(hex.Select(ch => $"{ch}{ch}")),
                6 => hex,
                _ => throw new FormatException($"colour {value} is not supported"),
            };
        }
        else if (RgbFunction().Match(value) is { Success: true } m)
            rgb = string.Concat(Enumerable.Range(1, 3).Select(i => Math.Clamp(int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture), 0, 255).ToString("X2")));
        else if (Named.TryGetValue(value, out var named))
            rgb = named;
        else
            throw new FormatException($"colour {value} is not supported");
        var alpha = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        return $"#{alpha:X2}{rgb.ToUpperInvariant()}";
    }

    private string? Pen(Dictionary<string, string> style)
    {
        var brush = Brush(style.GetValueOrDefault("stroke"), Opacity(style, "stroke-opacity"), style);
        if (brush is null) return null;
        var width = Number(style.GetValueOrDefault("stroke-width", "1"));
        if (width <= 0) return null;
        var join = style.GetValueOrDefault("stroke-linejoin") switch
        {
            "round" => "Round",
            "bevel" => "Bevel",
            _ => "Miter",
        };
        var cap = style.GetValueOrDefault("stroke-linecap") switch
        {
            "round" => "Round",
            "square" => "Square",
            _ => "Flat",
        };
        // WPF's miter limit is to half the thickness, SVG's to the whole width.
        var miter = Number(style.GetValueOrDefault("stroke-miterlimit", "4")) * 2;
        // Only what differs from WPF's defaults (Miter, Flat, a miter limit of 10).
        var sb = new StringBuilder($"<Pen Thickness=\"{Num(width)}\"");
        if (join != "Miter") sb.Append($" LineJoin=\"{join}\"");
        if (cap != "Flat") sb.Append($" StartLineCap=\"{cap}\" EndLineCap=\"{cap}\"");
        if (join == "Miter" && miter != 10) sb.Append($" MiterLimit=\"{Num(miter)}\"");
        var dashed = style.GetValueOrDefault("stroke-dasharray") is { } da && da != "none";
        if (dashed) sb.Append($" DashCap=\"{cap}\"");
        sb.Append(brush.StartsWith('#') ? $" Brush=\"{brush}\"" : $"><Pen.Brush>{brush}</Pen.Brush>");
        var open = !brush.StartsWith('#');
        if (style.GetValueOrDefault("stroke-dasharray") is { } dash && dash != "none")
        {
            var dashes = Numbers(dash);
            if (dashes.Count % 2 == 1) dashes = [.. dashes, .. dashes];
            // WPF's dashes are in thicknesses, SVG's in user units.
            var offset = Number(style.GetValueOrDefault("stroke-dashoffset", "0")) / width;
            if (!open) { sb.Append('>'); open = true; }
            sb.Append($"<Pen.DashStyle><DashStyle Dashes=\"{string.Join(" ", dashes.Select(d => Num(d / width)))}\" Offset=\"{Num(offset)}\"/></Pen.DashStyle>");
        }
        sb.Append(open ? "</Pen>" : "/>");
        return sb.ToString();
    }

    private string Gradient(XElement g, double opacity)
    {
        // Attributes and stops come from the gradients it refers to when it has none of its own.
        var chain = new List<XElement>();
        for (var at = g; at is not null && !chain.Contains(at);)
        {
            chain.Add(at);
            var href = (string?)at.Attribute(XLink + "href") ?? (string?)at.Attribute("href");
            at = href is null ? null : Ref(href);
        }
        string? Attr(string name) => chain.Select(x => (string?)x.Attribute(name)).FirstOrDefault(v => v is not null);
        var stops = chain.Select(x => x.Elements(Svg + "stop").ToList()).FirstOrDefault(s => s.Count > 0) ?? [];
        if ((Attr("spreadMethod") ?? "pad") != "pad") throw new FormatException("spreadMethod other than pad is not supported");

        var user = Attr("gradientUnits") == "userSpaceOnUse";
        double Coord(string name, double fallback) => Attr(name) is { } v
            ? v.EndsWith('%') ? Number(v[..^1]) / 100 * (user ? 640 : 1) : Number(v)
            : fallback;
        var mapping = user ? "Absolute" : "RelativeToBoundingBox";
        var transform = Transform(Attr("gradientTransform"));
        var transformXaml = transform.IsIdentity ? "" : user ? $" Transform=\"{transform}\"" : $" RelativeTransform=\"{transform}\"";
        var opacityXaml = opacity < 1 ? $" Opacity=\"{Num(opacity)}\"" : "";

        var sb = new StringBuilder();
        var kind = g.Name.LocalName;
        if (kind == "linearGradient")
        {
            var full = user ? 640 : 1;
            sb.Append($"<LinearGradientBrush MappingMode=\"{mapping}\" StartPoint=\"{Num(Coord("x1", 0))},{Num(Coord("y1", 0))}\" EndPoint=\"{Num(Coord("x2", full))},{Num(Coord("y2", 0))}\"{transformXaml}{opacityXaml}>");
        }
        else if (kind == "radialGradient")
        {
            var half = user ? 320 : 0.5;
            var cx = Coord("cx", half);
            var cy = Coord("cy", user ? 240 : 0.5);
            var r = Coord("r", half);
            sb.Append($"<RadialGradientBrush MappingMode=\"{mapping}\" Center=\"{Num(cx)},{Num(cy)}\" GradientOrigin=\"{Num(Coord("fx", cx))},{Num(Coord("fy", cy))}\" RadiusX=\"{Num(r)}\" RadiusY=\"{Num(r)}\"{transformXaml}{opacityXaml}>");
        }
        else throw new FormatException($"<{kind}> is not a gradient");

        var last = 0.0;
        foreach (var stop in stops)
        {
            var stopStyle = Style(stop, new Dictionary<string, string>());
            var off = (string?)stop.Attribute("offset") ?? "0";
            var offset = off.EndsWith('%') ? Number(off[..^1]) / 100 : Number(off);
            offset = Math.Max(last, Math.Clamp(offset, 0, 1));
            last = offset;
            var color = Color(stopStyle.GetValueOrDefault("stop-color", "#000"), Opacity(stopStyle, "stop-opacity"), stopStyle);
            sb.Append($"<GradientStop Color=\"{color}\" Offset=\"{Num(offset)}\"/>");
        }
        sb.Append(kind == "linearGradient" ? "</LinearGradientBrush>" : "</RadialGradientBrush>");
        return sb.ToString();
    }

    // ---- styles and values ---------------------------------------------------------------------------------------

    /// <summary>The properties in force on an element: inherited ones, then its attributes, then its style attribute.</summary>
    private static Dictionary<string, string> Style(XElement e, Dictionary<string, string> inherited)
    {
        var style = new Dictionary<string, string>(inherited.Where(p => Inherited.Contains(p.Key)));
        foreach (var a in e.Attributes())
            if (a.Name.Namespace == XNamespace.None) style[a.Name.LocalName] = a.Value.Trim();
        if ((string?)e.Attribute("style") is { } css)
            foreach (var decl in css.Split(';'))
            {
                var colon = decl.IndexOf(':');
                if (colon > 0) style[decl[..colon].Trim()] = decl[(colon + 1)..].Trim();
            }
        foreach (var key in style.Where(p => p.Value == "inherit").Select(p => p.Key).ToList())
            if (inherited.TryGetValue(key, out var v)) style[key] = v; else style.Remove(key);
        return style;
    }

    /// <summary>A property set on the element itself (attribute or style), not inherited.</summary>
    private static string? Prop(XElement e, string name) => Style(e, new Dictionary<string, string>()).GetValueOrDefault(name);

    private XElement Ref(string value)
    {
        var m = UrlRef().Match(value);
        var id = m.Success ? m.Groups[1].Value : value.TrimStart('#');
        return _ids.TryGetValue(id, out var e) ? e : throw new FormatException($"#{id} was not found");
    }

    private static Matrix Transform(string? value)
    {
        var m = Matrix.Identity;
        if (string.IsNullOrWhiteSpace(value)) return m;
        foreach (Match t in TransformPart().Matches(value))
        {
            var n = Numbers(t.Groups[2].Value);
            var part = t.Groups[1].Value switch
            {
                "matrix" when n.Count == 6 => new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]),
                "translate" => Matrix.Translate(n[0], n.Count > 1 ? n[1] : 0),
                "scale" => Matrix.Scale(n[0], n.Count > 1 ? n[1] : n[0]),
                "rotate" => Rotate(n),
                "skewX" => new Matrix(1, 0, Math.Tan(n[0] * Math.PI / 180), 1, 0, 0),
                "skewY" => new Matrix(1, Math.Tan(n[0] * Math.PI / 180), 0, 1, 0, 0),
                var other => throw new FormatException($"transform {other} is not supported"),
            };
            m = m.Then(part);
        }
        return m;
    }

    private static Matrix Rotate(List<double> n)
    {
        var a = n[0] * Math.PI / 180;
        var r = new Matrix(Math.Cos(a), Math.Sin(a), -Math.Sin(a), Math.Cos(a), 0, 0);
        return n.Count == 3 ? Matrix.Translate(n[1], n[2]).Then(r).Then(Matrix.Translate(-n[1], -n[2])) : r;
    }

    private static double Length(XElement e, string name)
    {
        var v = ((string?)e.Attribute(name))?.Trim();
        if (string.IsNullOrEmpty(v)) return 0;
        if (v.EndsWith('%')) throw new FormatException($"{name}=\"{v}\" in percent is not supported");
        return Number(v);
    }

    private static double Number(string v)
    {
        v = v.Trim();
        // Units the set uses (stroke-width="1pt"), in user units at CSS's 96 to the inch.
        var scale = 1.0;
        foreach (var (unit, factor) in new[] { ("px", 1.0), ("pt", 96 / 72.0), ("mm", 96 / 25.4), ("cm", 96 / 2.54), ("in", 96.0) })
            if (v.EndsWith(unit, StringComparison.Ordinal)) { v = v[..^unit.Length]; scale = factor; break; }
        return double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture) * scale;
    }

    private static List<double> Numbers(string v) =>
        NumberToken().Matches(v).Select(m => Number(m.Value)).ToList();

    internal static string Num(double v)
    {
        var s = Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);
        return s == "-0" ? "0" : s;
    }

    private void Open(string s) => Line(s);

    private void Close(string s) => Line(s);

    private void Line(string s) => _out.Append(s).Append('\n');

    [GeneratedRegex(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")]
    internal static partial Regex NumberToken();

    [GeneratedRegex(@"(\w+)\s*\(([^)]*)\)")]
    private static partial Regex TransformPart();

    [GeneratedRegex(@"url\(\s*['""]?#([^)'""]+)['""]?\s*\)")]
    private static partial Regex UrlRef();

    [GeneratedRegex(@"^rgb\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)$")]
    private static partial Regex RgbFunction();
}

/// <summary>SVG path data rewritten for WPF: the segments as written, a letter where the command changes (a move's extra
/// pairs written as lines), plain separators; and the vertices for markers.</summary>
internal sealed class PathData
{
    public string Data { get; private init; } = "";

    public List<(double X, double Y)> Vertices { get; } = [];

    public static PathData Parse(string d)
    {
        var result = new PathData();
        var sb = new StringBuilder();
        var reader = new Reader(d);
        double x = 0, y = 0, startX = 0, startY = 0;
        char command = '\0', written = '\0';
        while (reader.More())
        {
            if (reader.Letter() is { } letter) command = letter;
            else if (command == '\0') throw new FormatException($"path data starts with a number: {Trim(d)}");
            else if (command is 'M') command = 'L';
            else if (command is 'm') command = 'l';
            else if (command is 'Z' or 'z') throw new FormatException("numbers after a closepath");

            var rel = char.IsLower(command);
            double ox = rel ? x : 0, oy = rel ? y : 0;
            reader.Tokens.Clear();
            // The segment as the source wrote it (relative stays relative, numbers keep their digits), with its letter
            // when it differs from the last one written.  The values only track the current point for the vertices.
            void Out(char _, params double[] __)
            {
                if (command != written) sb.Append(command);
                else sb.Append(' ');
                written = command;
                sb.AppendJoin(' ', reader.Tokens);
            }
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    x = ox + reader.Number(); y = oy + reader.Number();
                    startX = x; startY = y;
                    Out('M', x, y);
                    result.Vertices.Add((x, y));
                    break;
                case 'L':
                    x = ox + reader.Number(); y = oy + reader.Number();
                    Out('L', x, y);
                    result.Vertices.Add((x, y));
                    break;
                case 'H':
                    x = ox + reader.Number();
                    Out('H', x);
                    result.Vertices.Add((x, y));
                    break;
                case 'V':
                    y = (rel ? y : 0) + reader.Number();
                    Out('V', y);
                    result.Vertices.Add((x, y));
                    break;
                case 'C':
                {
                    double x1 = ox + reader.Number(), y1 = oy + reader.Number(), x2 = ox + reader.Number(), y2 = oy + reader.Number();
                    x = ox + reader.Number(); y = oy + reader.Number();
                    Out('C', x1, y1, x2, y2, x, y);
                    result.Vertices.Add((x, y));
                    break;
                }
                case 'S':
                case 'Q':
                {
                    double x1 = ox + reader.Number(), y1 = oy + reader.Number();
                    x = ox + reader.Number(); y = oy + reader.Number();
                    Out(char.ToUpperInvariant(command), x1, y1, x, y);
                    result.Vertices.Add((x, y));
                    break;
                }
                case 'T':
                    x = ox + reader.Number(); y = oy + reader.Number();
                    Out('T', x, y);
                    result.Vertices.Add((x, y));
                    break;
                case 'A':
                {
                    double rx = reader.Number(), ry = reader.Number(), rotation = reader.Number();
                    var large = reader.Flag();
                    var sweep = reader.Flag();
                    x = ox + reader.Number(); y = oy + reader.Number();
                    Out('A', Math.Abs(rx), Math.Abs(ry), rotation, large, sweep, x, y);
                    result.Vertices.Add((x, y));
                    break;
                }
                case 'Z':
                    sb.Append('Z');
                    written = 'Z';
                    x = startX; y = startY;
                    result.Vertices.Add((x, y));
                    break;
                default:
                    throw new FormatException($"path command {command} is not supported");
            }
        }
        return new PathData { Data = sb.ToString() }.With(result.Vertices);
    }

    private PathData With(List<(double, double)> vertices)
    {
        Vertices.AddRange(vertices);
        return this;
    }

    private static string Trim(string d) => d.Length > 40 ? d[..40] + "…" : d;

    private sealed class Reader(string s)
    {
        private int _i;

        /// <summary>The numbers and flags read for the current segment, as written.</summary>
        public List<string> Tokens { get; } = [];

        private void Skip()
        {
            while (_i < s.Length && (char.IsWhiteSpace(s[_i]) || s[_i] == ',')) _i++;
        }

        public bool More() { Skip(); return _i < s.Length; }

        public char? Letter()
        {
            Skip();
            if (_i < s.Length && char.IsLetter(s[_i]) && s[_i] is not ('e' or 'E')) return s[_i++];
            return null;
        }

        public double Number()
        {
            Skip();
            var m = FlagConverter.NumberToken().Match(s, _i);
            if (!m.Success || m.Index != _i) throw new FormatException($"a number was expected at {_i} in path data");
            _i += m.Length;
            Tokens.Add(m.Value);
            return double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        /// <summary>An arc flag, which may stand without a separator before the next number ("a1 1 0 011 1").</summary>
        public double Flag()
        {
            Skip();
            if (_i < s.Length && s[_i] is '0' or '1')
            {
                Tokens.Add(s[_i].ToString());
                return s[_i++] - '0';
            }
            throw new FormatException($"an arc flag was expected at {_i} in path data");
        }
    }
}
