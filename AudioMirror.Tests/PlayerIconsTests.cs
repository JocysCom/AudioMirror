using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The video players’ buttons and the icons on them, with a program every Windows has in place of a player.</summary>
[TestClass]
public class PlayerIconsTests
{
	private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
	private static readonly string Program = Path.Combine(Windows, "explorer.exe");

	[TestMethod]
	[DataRow(16)]
	[DataRow(24)]
	[DataRow(32)]
	public void LoadsAProgramsIconInTheSizeAskedFor(int pixels)
	{
		var icon = PlayerIcons.Load(Program, pixels)!;
		Assert.AreEqual((pixels, pixels), (icon.PixelWidth, icon.PixelHeight));
		var colors = new byte[pixels * pixels * 4];
		new FormatConvertedBitmap(icon, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(colors, pixels * 4, 0);
		Assert.IsTrue(colors.Any(c => c != 0), "The icon is empty.");
	}

	[TestMethod]
	public void AFileWithoutAnIconGivesNone()
	{
		Assert.IsNull(PlayerIcons.Load(Path.Combine(Windows, "win.ini"), 16));
		Assert.IsNull(PlayerIcons.Load(Path.Combine(Windows, "no such program.exe"), 16));
	}

	/// <summary>Whatever players this PC has: each is a file that is there, or null.</summary>
	[TestMethod]
	public void FindsOnlyProgramsThatAreThere()
	{
		foreach (var program in new[] { PlayerIcons.FindVlc(), PlayerIcons.FindMpc(), PlayerIcons.FindMpv() })
			Assert.IsTrue(program is null || File.Exists(program), program);
	}

	[TestMethod]
	public void AButtonOfAPlayerNotFoundKeepsItsName() => TestApp.Run(() =>
	{
		var button = new Button { Content = "_VLC" };
		PlayerIcons.Show(button, () => null);
		PlayerIcons.Show(button, () => Path.Combine(Windows, "win.ini"));
		Assert.AreEqual("_VLC", button.Content);
	});

	[TestMethod]
	[DataRow("_VLC", "VLC", "V")]
	[DataRow("MPV (_SVP)", "MPV (SVP)", "S")]
	public void TheIconStandsBeforeTheName(string text, string spoken, string key) => TestApp.Run(() =>
	{
		var button = new Button { Content = text };
		var pressed = 0;
		button.Click += (s, e) => pressed++;
		// A window that is never shown: access keys and sizes need one.
		using var source = new HwndSource(new HwndSourceParameters("test") { WindowStyle = 0 }) { RootVisual = new StackPanel { Children = { button } } };
		PlayerIcons.Show(button, () => Program);
		TestApp.Pump();
		var parts = ((StackPanel)button.Content).Children;
		var (icon, name) = ((Image)parts[0], (Label)parts[1]);
		Assert.AreEqual(new Size(16, 16), icon.RenderSize, "As large as the theme’s icons.");
		Assert.IsTrue(icon.TranslatePoint(new Point(16, 0), button).X <= name.TranslatePoint(new Point(0, 0), button).X, "The name follows the icon.");
		Assert.AreEqual(spoken, new ButtonAutomationPeer(button).GetName(), "What a screen reader says.");
		Assert.IsTrue(AccessKeyManager.IsKeyRegistered(source, key));
		AccessKeyManager.ProcessKey(source, key, false);
		TestApp.Pump();
		Assert.AreEqual(1, pressed, $"Alt+{key} still presses the button.");
		var content = button.Content;
		PlayerIcons.Show(button, () => throw new InvalidOperationException("Shown already: nothing to look for."));
		Assert.AreSame(content, button.Content);
	});

	/// <summary>Each button is as wide as the widest of them needs, whichever of them have an icon.</summary>
	[TestMethod]
	public void TheButtonsShareOneWidth() => TestApp.Run(() =>
	{
		// The row that holds them, as the window has it, but without its handlers, which are the window’s code: each event that the
		// row’s markup handles has to be named below.
		var markup = TestApp.WindowMarkup;
		var start = markup.LastIndexOf("<WrapPanel", markup.IndexOf("x:Name=\"VlcButton\"")) + "<WrapPanel".Length;
		var text = markup.Substring(start, markup.IndexOf("</WrapPanel>", start) - start);
		var row = (Panel)XamlReader.Parse("<WrapPanel xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
			+ "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
			+ "xmlns:local=\"clr-namespace:JocysCom.AudioMirror;assembly=JocysCom-AudioMirror\" "
			+ Regex.Replace(text, "(Click|Checked|Unchecked|SelectionChanged|TextChanged|KeyDown|LostFocus)=\"\\w+\"", "") + "</WrapPanel>");
		using var source = new HwndSource(new HwndSourceParameters("test") { WindowStyle = 0 }) { RootVisual = row };
		var buttons = new[] { "VlcButton", "MpcButton", "MpvButton" }.Select(name => (Button)row.FindName(name)).ToList();
		Check("without icons");
		foreach (var button in buttons)
		{
			PlayerIcons.Show(button, () => Program);
			Check($"once {button.Name} has its icon");
		}

		void Check(string when)
		{
			TestApp.Pump();
			// What each needs for what is on it.
			var widest = buttons.Max(b => b.DesiredSize.Width - b.Margin.Left - b.Margin.Right);
			foreach (var button in buttons)
				Assert.AreEqual(widest, button.ActualWidth, 0.01, $"{button.Name}’s width, {when}.");
		}
	});
}
