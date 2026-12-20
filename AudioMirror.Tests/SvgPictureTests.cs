using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The picture at the top of the Help tab, read from the file that the web page shows.</summary>
[TestClass]
public class SvgPictureTests
{
	/// <summary>What the program reads of a part, and clip-rule, which says something only with a clipping path, a part it refuses.</summary>
	private static readonly string[] Known =
	{
		"id", "opacity", "d", "cx", "cy", "r", "x", "y", "width", "height",
		"fill", "fill-rule", "clip-rule", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin", "stroke-miterlimit",
	};

	/// <summary>
	/// Nothing of the web page’s picture is left out, neither a part nor what one says of itself, such as a transform, and the picture
	/// has the size that its view box names.
	/// </summary>
	[TestMethod]
	public void ReadsTheWholePictureOfTheHelp()
	{
		var path = Path.Combine(TestApp.Folder, "Documents", "Images", "JocysCom_AudioMirror_Diagram.svg");
		using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
		var parts = XElement.Load(reader).Descendants().ToList();
		var shapes = parts.Count(e => e.Name.LocalName != "g");
		var settings = parts.Attributes().Where(a => a.Name.LocalName != "style").Select(a => a.Name.LocalName)
			.Concat(parts.Attributes("style").SelectMany(a => a.Value.Split(';')).Select(s => s.Split(':')[0]).Where(s => s.Length > 0));
		Assert.AreEqual("", string.Join(", ", settings.Distinct().Except(Known)), "The program does not know these settings.");
		using var file = File.OpenRead(path);
		var picture = SvgPicture.Read(file);
		Assert.AreEqual(new Rect(0, 0, 5063, 3375), picture.Bounds);
		Assert.IsTrue(shapes > 100, $"The file has {shapes} shapes.");
		// One more gives the picture its size.
		Assert.AreEqual(shapes + 1, GetShapes(picture).Count());
	}

	/// <summary>A shape takes over the style of the groups around it but for what its own style says, as in a browser.</summary>
	[TestMethod]
	public void AShapeTakesOverItsGroupsStyle()
	{
		var picture = Read("<g style=\"fill:#ff0000;stroke:#00ff00;stroke-width:3px;stroke-linecap:round;stroke-linejoin:round;\">"
			+ "<circle cx=\"10\" cy=\"20\" r=\"5\"/>"
			+ "<path d=\"M0,0L10,0L10,10Z\" style=\"fill:none;stroke-width:2.5px;fill-rule:evenodd;\"/>"
			+ "<rect x=\"20\" y=\"5.5\" width=\"30\" height=\"40\" style=\"stroke:none;\"/></g>"
			+ "<g opacity=\"0.5\"><path d=\"M0,0L10,10\"/></g>");
		Assert.AreEqual(new Rect(0, 0, 100, 50), picture.Bounds, "The view box.");
		var shapes = GetShapes(picture).Skip(1).ToList();
		Assert.AreEqual("#FFFF0000 #FF00FF00 3 Round Round, none #FF00FF00 2.5 Round Round, #FFFF0000 none, #FF000000 none",
			string.Join(", ", shapes.Select(s => $"{s.Brush?.ToString() ?? "none"} {Show(s.Pen)}")));
		Assert.AreEqual(new Rect(5, 15, 10, 10), shapes[0].Geometry.Bounds, "The circle.");
		Assert.AreEqual(new Rect(20, 5.5, 30, 40), shapes[2].Geometry.Bounds, "The rectangle.");
		Assert.AreEqual((FillRule.EvenOdd, FillRule.Nonzero), (GetRule(shapes[1]), GetRule(shapes[3])));
		Assert.AreEqual("1, 0.5", string.Join(", ", picture.Children.OfType<DrawingGroup>().Select(g => g.Opacity)));

		static string Show(Pen? pen) => pen is null ? "none" : $"{pen.Brush} {pen.Thickness} {pen.StartLineCap} {pen.LineJoin}";
		static FillRule GetRule(GeometryDrawing shape) => ((StreamGeometry)shape.Geometry).FillRule;
	}

	/// <summary>A new version of the file with a part of another kind is an error at once, not a picture with something missing.</summary>
	[TestMethod]
	public void NothingIsLeftOutSilently()
		=> StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Read("<g><text x=\"0\" y=\"0\">Lag</text></g>")).Message, "text");

	private static DrawingGroup Read(string content)
		=> SvgPicture.Read(new MemoryStream(Encoding.UTF8.GetBytes($"<svg viewBox=\"0 0 100 50\" xmlns=\"http://www.w3.org/2000/svg\">{content}</svg>")));

	private static IEnumerable<GeometryDrawing> GetShapes(Drawing drawing)
		=> drawing is DrawingGroup group ? group.Children.SelectMany(GetShapes) : new[] { (GeometryDrawing)drawing };
}
