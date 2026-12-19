using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace JocysCom.AudioMirror;

/// <summary>
/// The font and size of Audio Mirror’s text, as chosen on the Options tab, and by default Windows’ own. WPF draws windows, menus and
/// tooltips in the fonts that its resources for Windows’ own name, so the program’s resources give those names the font in use, and a
/// choice shows at once, in every window. The theme’s sizes that go with the text, such as the height of a line, stand there too.
/// </summary>
internal static class AppFonts
{
	/// <summary>Letters and digits that a font for the windows must have: one of symbols draws its own in their place, or none.</summary>
	private const string Letters = "AZaz09";

	/// <summary>The font that the sizes in the theme and in the windows’ markup are for: Windows’ usual one, at 9 points.</summary>
	private static readonly Typeface UsualFont = new("Segoe UI");
	internal const double UsualSize = 12;

	/// <summary>The Font drop-down’s first choice: Windows’ own font, by its name.</summary>
	public static string DefaultFont => $"Default ({SystemFonts.MessageFontFamily.Source})";

	/// <summary>
	/// Draws every window in the font and at the size that the settings keep. A font that is no longer installed is not kept, so that
	/// the Options tab names the one in use.
	/// </summary>
	/// <param name="resources">The program’s resources, with the theme among them.</param>
	public static void Show(AppSettings settings, ResourceDictionary resources)
	{
		if (settings.InterfaceFont is { } name && !DrawsText(new FontFamily(name)))
			settings.InterfaceFont = null;
		var font = settings.InterfaceFont ?? SystemFonts.MessageFontFamily.Source;
		var size = settings.InterfaceFontSize * 96 / 72 ?? SystemFonts.MessageFontSize;
		foreach (var key in new[] { SystemFonts.MessageFontFamilyKey, SystemFonts.MenuFontFamilyKey, SystemFonts.StatusFontFamilyKey })
			resources[key] = new FontFamily(font);
		foreach (var key in new[] { SystemFonts.MessageFontSizeKey, SystemFonts.MenuFontSizeKey, SystemFonts.StatusFontSizeKey })
			resources[key] = size;
		// Every height an even number of pixels: text in the middle of a control is then level with the text beside it.
		resources["LineHeight"] = Math.Ceiling(Measure(Letters, new Typeface(font), size, 1).Height / 2) * 2;
		foreach (var key in new[] { "StandardHeight", "IconSize" })
			resources[key] = Math.Round(resources.MergedDictionaries.Select(theme => theme[key]).OfType<double>().Last() * size / UsualSize / 2) * 2;
	}

	/// <summary>The installed fonts the windows can be drawn in, by name. Reads them all, which takes a moment.</summary>
	public static List<string> GetInstalled()
		=> Fonts.SystemFontFamilies.Where(DrawsText).Select(f => f.Source).Distinct().ToList();

	private static bool DrawsText(FontFamily family)
		=> new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var glyphs)
			&& !glyphs.Symbol && Letters.All(letter => glyphs.CharacterToGlyphMap.ContainsKey(letter));

	/// <summary>
	/// The Size drop-down’s choices, in points: null for Windows’ own, then one for each whole pixel, as text is drawn at whole pixels,
	/// from 75 % to 150 % of it. One kept from a screen of another scale stands among them.
	/// </summary>
	/// <param name="kept">The size in the settings.</param>
	/// <param name="scale">The screen’s scale: how many pixels stand for one at 100 %.</param>
	public static List<double?> GetSizes(double? kept, double scale)
	{
		var usual = Math.Round(SystemFonts.MessageFontSize * scale);
		var sizes = new List<double?>();
		for (var pixels = Math.Ceiling(usual * 0.75); pixels <= usual * 1.5; pixels++)
			sizes.Add(pixels * 72 / 96 / scale);
		if (kept is not null && !sizes.Contains(kept))
			sizes.Add(kept);
		sizes.Sort();
		sizes.Insert(0, null);
		return sizes;
	}

	/// <summary>A size as the drop-down shows it: the default in points, any other in pixels too.</summary>
	public static string GetSizeText(double? points, double scale)
		=> points is { } size ? $"{size:0.##} pt ({size * 96 / 72 * scale:0} px)" : $"Default ({SystemFonts.MessageFontSize * 72 / 96:0.##} pt)";

	/// <summary>How wide a text is drawn.</summary>
	public static double GetWidth(string text, Typeface typeface, double size, double pixelsPerDip)
		=> Measure(text, typeface, size, pixelsPerDip).WidthIncludingTrailingWhitespace;

	private static FormattedText Measure(string text, Typeface typeface, double size, double pixelsPerDip)
		=> new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, Brushes.Black, null, TextFormattingMode.Display, pixelsPerDip);

	/// <summary>How wide a text is in Windows’ usual font, and how wide in a window’s own.</summary>
	private static (double Usual, double Shown) GetWidths(string text, Window window)
	{
		var pixelsPerDip = VisualTreeHelper.GetDpi(window).PixelsPerDip;
		return (GetWidth(text, UsualFont, UsualSize, pixelsPerDip), GetWidth(text, new Typeface(window.FontFamily.Source), window.FontSize, pixelsPerDip));
	}

	/// <summary>How much wider and taller a window’s text is than Windows’ usual one. Smaller text counts as the usual.</summary>
	public static (double X, double Y) GetScale(Window window)
	{
		var (usual, shown) = GetWidths("The quick brown fox jumps over the lazy dog", window);
		return (Math.Max(1, shown / usual), Math.Max(1, window.FontSize / UsualSize));
	}

	/// <summary>
	/// A width from a window’s markup, made wider where the window’s text needs it: by as much as the text it has room for is wider, and
	/// what is beside that text, such as a button, is larger.
	/// </summary>
	/// <param name="text">The widest text that the width has room for.</param>
	public static double Fit(double width, string text, Window window)
	{
		var (usual, shown) = GetWidths(text, window);
		return Math.Max(width, Math.Round((width - usual) * Math.Max(1, window.FontSize / UsualSize) + shown));
	}
}
