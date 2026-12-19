using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The font and size of the windows’ text, as chosen on the Options tab. No window is shown, and no font installed.</summary>
[TestClass]
public class AppFontsTests
{
	/// <summary>Resources with the theme’s sizes that go with the text.</summary>
	private static ResourceDictionary GetResources()
		=> new() { MergedDictionaries = { new ResourceDictionary { ["StandardHeight"] = 24.0, ["IconSize"] = 16.0 } } };

	[TestMethod]
	public void WindowsOwnFontIsTheDefault()
	{
		var resources = GetResources();
		AppFonts.Show(new AppSettings(), resources);
		Assert.AreEqual(SystemFonts.MessageFontFamily.Source, $"{resources[SystemFonts.MessageFontFamilyKey]}");
		Assert.AreEqual(SystemFonts.MessageFontSize, resources[SystemFonts.MessageFontSizeKey]);
	}

	/// <summary>
	/// Windows, menus and tooltips all take the font chosen, and the theme’s controls and icons grow with it. Lines are as tall as the
	/// font needs, and their height is even, as the controls’ are, so that a drop-down’s text is level with the label beside it.
	/// </summary>
	[TestMethod]
	[DataRow("Segoe UI", 9, 12, 24, 16)]
	[DataRow("Segoe UI", 6.75, 9, 18, 12)]
	[DataRow("Segoe UI", 13.5, 18, 36, 24)]
	[DataRow("Verdana", 9.75, 13, 26, 18)]
	[DataRow("Consolas", 10.5, 14, 28, 18)]
	public void EverythingTakesTheFontChosen(string font, double points, double size, double control, double icon)
	{
		var resources = GetResources();
		AppFonts.Show(new AppSettings { InterfaceFont = font, InterfaceFontSize = points }, resources);
		foreach (var key in new[] { SystemFonts.MessageFontFamilyKey, SystemFonts.MenuFontFamilyKey, SystemFonts.StatusFontFamilyKey })
			Assert.AreEqual(font, $"{resources[key]}");
		foreach (var key in new[] { SystemFonts.MessageFontSizeKey, SystemFonts.MenuFontSizeKey, SystemFonts.StatusFontSizeKey })
			Assert.AreEqual(size, resources[key]);
		Assert.AreEqual((control, icon), ((double)resources["StandardHeight"], (double)resources["IconSize"]));
		var line = (double)resources["LineHeight"];
		var needed = new FontFamily(font).LineSpacing * size;
		Assert.IsTrue(line % 2 == 0 && line > needed - 1 && line < needed + 3, $"Lines {line} tall for a font that needs {needed}.");
		// The default again: nothing of the choice is left.
		AppFonts.Show(new AppSettings { InterfaceFontSize = 9 }, resources);
		Assert.AreEqual((SystemFonts.MessageFontFamily.Source, 12.0, 24.0, 16.0), ($"{resources[SystemFonts.MessageFontFamilyKey]}",
			(double)resources[SystemFonts.MessageFontSizeKey], (double)resources["StandardHeight"], (double)resources["IconSize"]));
	}

	/// <summary>A font that was uninstalled, or one of symbols in a settings file, would leave the windows unreadable or misnamed.</summary>
	[TestMethod]
	[DataRow("No font has this name")]
	[DataRow("Wingdings")]
	public void AFontThatCannotDrawTheTextGivesWindowsOwn(string font)
	{
		var settings = new AppSettings { InterfaceFont = font };
		var resources = GetResources();
		AppFonts.Show(settings, resources);
		Assert.IsNull(settings.InterfaceFont, "The Options tab names the font in use.");
		Assert.AreEqual(SystemFonts.MessageFontFamily.Source, $"{resources[SystemFonts.MessageFontFamilyKey]}");
	}

	[TestMethod]
	public void ListsTheFontsThatHaveLetters()
	{
		var fonts = AppFonts.GetInstalled();
		CollectionAssert.IsSubsetOf(new[] { "Segoe UI", "Arial", "Verdana", "Consolas" }, fonts);
		foreach (var symbols in new[] { "Wingdings", "Webdings", "Segoe MDL2 Assets" })
			CollectionAssert.DoesNotContain(fonts, symbols);
		CollectionAssert.AllItemsAreUnique(fonts);
	}

	/// <summary>x360ce’s sizes: Windows’ own first, then one for each whole pixel of the screen, as no text is drawn between them.</summary>
	[TestMethod]
	public void OffersASizeForEachWholePixel() => TestApp.RunOnItsOwnThread(() =>
	{
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		if (SystemFonts.MessageFontSize != AppFonts.UsualSize)
			Assert.Inconclusive("Windows’ own text has another size on this PC.");
		Assert.AreEqual("Default (9 pt), 6.75 pt (9 px), 7.5 pt (10 px), 8.25 pt (11 px), 9 pt (12 px), 9.75 pt (13 px), 10.5 pt (14 px), "
			+ "11.25 pt (15 px), 12 pt (16 px), 12.75 pt (17 px), 13.5 pt (18 px)", Show(null, 1));
		Assert.AreEqual("Default (9 pt), 7 pt (14 px), 7.5 pt (15 px), 8 pt (16 px), 8.5 pt (17 px), 9 pt (18 px), 9.5 pt (19 px), "
			+ "10 pt (20 px), 10.5 pt (21 px), 11 pt (22 px), 11.5 pt (23 px), 12 pt (24 px), 12.5 pt (25 px), 13 pt (26 px), 13.5 pt (27 px)",
			Show(null, 1.5), "On a screen at 150 %, more sizes are whole pixels.");
		StringAssert.Contains(Show(9.5, 1), "9 pt (12 px), 9.5 pt (13 px), 9.75 pt (13 px)", "One kept from another screen stays the user’s.");

		static string Show(double? kept, double scale) => string.Join(", ", AppFonts.GetSizes(kept, scale).Select(s => AppFonts.GetSizeText(s, scale)));
	});

	/// <summary>
	/// The widths in the window’s markup are for Windows’ usual text: they stay with it and with smaller text, and grow by what larger or
	/// wider text needs, together with the room beside it.
	/// </summary>
	[TestMethod]
	public void AWidthGrowsWithItsText() => TestApp.RunOnItsOwnThread(() =>
	{
		const string text = "Microphone";
		var window = new Window { FontFamily = new FontFamily("Segoe UI"), FontSize = AppFonts.UsualSize };
		Assert.AreEqual((88.0, (1.0, 1.0)), (AppFonts.Fit(88, text, window), AppFonts.GetScale(window)));
		window.FontSize = 9;
		Assert.AreEqual((88.0, (1.0, 1.0)), (AppFonts.Fit(88, text, window), AppFonts.GetScale(window)), "Smaller text.");
		var usual = GetWidth("Segoe UI", AppFonts.UsualSize);
		foreach (var (font, size) in new[] { ("Segoe UI", 18.0), ("Verdana", 12.0), ("Verdana", 18.0) })
		{
			(window.FontFamily, window.FontSize) = (new FontFamily(font), size);
			var (x, y) = AppFonts.GetScale(window);
			Assert.AreEqual(size / 12, y, $"{font} {size}");
			Assert.IsTrue(font == "Verdana" ? x > y : Math.Abs(x - y) < 0.05, $"{font} {size}: {x} times as wide, {y} times as tall.");
			Assert.AreEqual(GetWidth(font, size) + (88 - usual) * y, AppFonts.Fit(88, text, window), 0.5, $"{font} {size}");
		}

		static double GetWidth(string font, double size) => AppFonts.GetWidth(text, new Typeface(font), size, 1);
	});
}
