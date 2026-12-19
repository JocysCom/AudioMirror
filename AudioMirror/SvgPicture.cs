using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace JocysCom.AudioMirror;

/// <summary>
/// Reads an SVG picture as WPF’s own drawing, sharp at every size, so that the program shows the file that the web page shows. It
/// knows what the program’s pictures are made of: paths, circles and rectangles, in groups, with their colours and lines in style
/// attributes.
/// </summary>
internal static class SvgPicture
{
	/// <summary>Reads a picture. Its size is that of its view box.</summary>
	/// <exception cref="NotSupportedException">The picture is made of something else too.</exception>
	public static DrawingGroup Read(Stream file)
	{
		// The file names the web address of its format’s description, which is not to be fetched.
		using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
		var picture = XElement.Load(reader);
		var drawing = (DrawingGroup)Draw(picture, new Dictionary<string, string>());
		var box = new RectangleGeometry(Rect.Parse((string)picture.Attribute("viewBox")));
		// Filled with nothing, the box gives the drawing its size where its parts do not reach the edges; they may reach beyond.
		drawing.Children.Insert(0, new GeometryDrawing(Brushes.Transparent, null, box));
		drawing.ClipGeometry = box;
		drawing.Freeze();
		return drawing;
	}

	/// <param name="outer">The style of the group around it, which it takes over but for what its own says.</param>
	private static Drawing Draw(XElement element, Dictionary<string, string> outer)
	{
		var style = new Dictionary<string, string>(outer);
		foreach (var setting in ((string?)element.Attribute("style") ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
			style[setting.Substring(0, setting.IndexOf(':'))] = setting.Substring(setting.IndexOf(':') + 1);
		switch (element.Name.LocalName)
		{
			case "svg" or "g":
				var group = new DrawingGroup { Opacity = (double?)element.Attribute("opacity") ?? 1 };
				foreach (var child in element.Elements())
					group.Children.Add(Draw(child, style));
				return group;
			case "path":
				return Paint(Geometry.Parse((Get("fill-rule", "nonzero") == "nonzero" ? "F1 " : "F0 ") + (string)element.Attribute("d")));
			case "circle":
				var radius = (double)element.Attribute("r");
				return Paint(new EllipseGeometry(new Point((double)element.Attribute("cx"), (double)element.Attribute("cy")), radius, radius));
			case "rect":
				return Paint(new RectangleGeometry(new Rect((double)element.Attribute("x"), (double)element.Attribute("y"),
					(double)element.Attribute("width"), (double)element.Attribute("height"))));
			default:
				throw new NotSupportedException($"The picture has a part of another kind: {element.Name.LocalName}.");
		}

		string Get(string setting, string usual) => style.TryGetValue(setting, out var value) ? value : usual;

		GeometryDrawing Paint(Geometry shape)
		{
			var line = GetBrush(Get("stroke", "none"));
			var cap = Get("stroke-linecap", "butt") switch { "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => PenLineCap.Flat };
			return new GeometryDrawing(GetBrush(Get("fill", "#000")), line is null ? null : new Pen(line, Number(Get("stroke-width", "1")))
			{
				StartLineCap = cap,
				EndLineCap = cap,
				LineJoin = Get("stroke-linejoin", "miter") == "round" ? PenLineJoin.Round : PenLineJoin.Miter,
				MiterLimit = Number(Get("stroke-miterlimit", "4")),
			}, shape);
		}

		static Brush? GetBrush(string colour)
			=> colour == "none" ? null : new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));

		static double Number(string text) => double.Parse(text.Replace("px", ""), CultureInfo.InvariantCulture);
	}
}
