using System.Net;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// The Devices tab’s key boxes, in a window off the screen, with a listener server on 127.0.0.1 only. A password of the
/// user’s own can be typed as dots or as text after Show, with its strength shown; Enter or leaving the box asks for it once it
/// can be a key, and Escape puts the current key back. When listening stops, the boxes are empty and the code gives way to its grey
/// place, until it starts again. Keys and focus changes are WPF events raised inside the test, never sent to Windows; the test only
/// records what the tab asks the window for, so no key changes. The state text keeps room for two lines, so the groups below it stay
/// in place.
/// </summary>
[TestClass]
public class NetworkPanelTests
{
	[TestMethod]
	public void TakesAKeyTypedInTheBoxOnEnter() => TestApp.RunOnItsOwnThread(CheckTheKeyBoxes);

	[TestMethod]
	public void KeepsTheGroupsInPlaceWhateverTheStateSays() => TestApp.RunOnItsOwnThread(CheckTheStateBox);

	/// <summary>
	/// The place of a QR code is grey, as a disabled button, until there is a code that works: from the start, while only the other one
	/// is there, and once listening has stopped again. Nothing moves as a fingerprint comes, though it takes two lines.
	/// </summary>
	[TestMethod]
	[DataRow("Default.xaml")]
	[DataRow("Default.xaml", "Default_DarkTheme.xaml")]
	public void ShowsAGreyPlaceUntilThereIsACode(params string[] theme) => TestApp.RunOnItsOwnThread(() => CheckThePlacesOfTheCodes(theme));

	/// <summary>
	/// A public network is allowed with one button, and stops being allowed with another in its place: never both, and Allow first
	/// while the firewall still keeps devices out.
	/// </summary>
	[TestMethod]
	public void OffersToStopAllowingAnAllowedPublicNetwork() => TestApp.RunOnItsOwnThread(() =>
	{
		var panel = new NetworkPanel();
		var disallowed = 0;
		panel.DisallowRequested += (s, e) => disallowed++;
		var settings = new ListenerSettings { Enabled = true };
		var cafe = new ListenerNetwork
		{
			Address = IPAddress.Loopback,
			Profile = new NetworkProfile { Id = Guid.NewGuid(), Name = "Café", Category = NetworkCategory.Public },
			FirewallAllows = true,
		};
		(Visibility Allow, Visibility Disallow) Buttons()
		{
			panel.Show(settings, null, cafe, new[] { IPAddress.Loopback }, false);
			return (panel.AllowButton.Visibility, panel.DisallowButton.Visibility);
		}
		Assert.AreEqual((Visibility.Visible, Visibility.Collapsed), Buttons(), "Not yet allowed.");
		cafe.Allowed = true;
		Assert.AreEqual((Visibility.Collapsed, Visibility.Visible), Buttons(), "Allowed.");
		Click(panel.DisallowButton);
		Assert.AreEqual(1, disallowed);
		cafe.FirewallAllows = false;
		Assert.AreEqual((Visibility.Visible, Visibility.Collapsed), Buttons(), "Allowed, while the firewall keeps devices out.");
		cafe.Profile = new NetworkProfile { Id = Guid.NewGuid(), Name = "Home", Category = NetworkCategory.Private };
		cafe.FirewallAllows = true;
		Assert.AreEqual((Visibility.Collapsed, Visibility.Collapsed), Buttons(), "A private network needs neither.");
	});

	/// <summary>
	/// With HTTPS, the certificate’s address and fingerprint show beside its QR code, and the thumbprint that Windows shows
	/// instead. The keys are made under a name of the test’s own in Windows’ key store and deleted after.
	/// </summary>
	[TestMethod]
	public void ShowsTheCertificatesFingerprintAndItsThumbprintForWindows() => TestApp.RunOnItsOwnThread(() =>
	{
		var keyName = "JocysCom.AudioMirror.Tests." + Guid.NewGuid().ToString("N");
		var settings = new ListenerSettings { Enabled = true, Https = true, Port = 28765 + new Random().Next(1000) };
		try
		{
			using var hub = new ListenerHub(settings, keyName);
			hub.Start(IPAddress.Loopback);
			Assert.IsNull(hub.Problem, hub.Problem);
			var home = new ListenerNetwork
			{
				Address = IPAddress.Loopback,
				Port = hub.Port,
				Profile = new NetworkProfile { Id = Guid.NewGuid(), Name = "Home", Category = NetworkCategory.Private },
				FirewallAllows = true,
			};
			var panel = new NetworkPanel();
			ShowsAll("at first");
			Assert.AreEqual(40, panel.ThumbprintBox.Text.Length, "SHA-1, 20 bytes.");
			hub.Stop();
			ShowsNone("while not listening");
			hub.Start(IPAddress.Loopback);
			ShowsAll("once it listens again");
			settings.Https = false;
			hub.Start(IPAddress.Loopback);
			ShowsNone("without HTTPS");
			Assert.AreEqual(hub.Link, panel.LinkBox.Text, "The page’s address stays.");

			void ShowsAll(string when)
			{
				panel.Show(settings, hub, home, new[] { IPAddress.Loopback }, false);
				Assert.AreEqual($"{hub.AuthorityLink} {hub.AuthorityFingerprint} {hub.AuthorityThumbprint}", Boxes(), when);
				Assert.IsNotNull(panel.AuthorityImage.Source, when);
			}

			void ShowsNone(string when)
			{
				panel.Show(settings, hub, home, new[] { IPAddress.Loopback }, false);
				Assert.AreEqual("  ", Boxes(), when);
				Assert.IsNull(panel.AuthorityImage.Source, when);
			}

			string Boxes() => $"{panel.AuthorityLinkBox.Text} {panel.FingerprintBox.Text} {panel.ThumbprintBox.Text}";
		}
		finally
		{
			ListenerCertificates.DeleteKeys(keyName);
		}
	});

	/// <summary>
	/// With the theme, as the app shows the tab: the groups stand as low under a one-line state as under a two-line one, and a
	/// single line sits in the middle of the room kept for two.
	/// </summary>
	private static void CheckTheStateBox()
	{
		var panel = new NetworkPanel();
		var window = new Window
		{
			Content = panel, Width = 900, Height = 400, Left = -20000, Top = -20000,
			WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
		};
		window.Resources.MergedDictionaries.Add(new ResourceDictionary
		{
			Source = new Uri("pack://application:,,,/JocysCom-AudioMirror;component/JocysCom/Controls/Themes/Default.xaml"),
		});
		window.Show();
		try
		{
			var addresses = new[] { IPAddress.Loopback };
			(double Groups, double Text, double Middle) Measure()
			{
				window.UpdateLayout();
				var room = (FrameworkElement)panel.StateText.Parent;
				return (panel.ListenCheckBox.TranslatePoint(new Point(), panel).Y, panel.StateText.ActualHeight,
					panel.StateText.TranslatePoint(new Point(), room).Y * 2 + panel.StateText.ActualHeight - room.ActualHeight);
			}
			panel.Show(new ListenerSettings { Enabled = false }, null, null, addresses, false);
			var off = Measure();
			var cafe = new ListenerNetwork
			{
				Address = IPAddress.Loopback,
				Profile = new NetworkProfile { Id = Guid.NewGuid(), Name = "Café", Category = NetworkCategory.Public },
				FirewallAllows = true,
			};
			panel.Show(new ListenerSettings { Enabled = true }, null, cafe, addresses, false);
			var hidden = Measure();
			Assert.IsTrue(hidden.Text > off.Text, $"Two lines ({hidden.Text}) stand taller than one ({off.Text}).");
			Assert.AreEqual(off.Groups, hidden.Groups, 0.01, "The groups stay where they were.");
			Assert.AreEqual(0, off.Middle, 0.01, "One line sits in the middle.");
		}
		finally
		{
			window.Close();
		}
	}

	private static void CheckThePlacesOfTheCodes(string[] theme)
	{
		var settings = new ListenerSettings { Enabled = false, Port = 28765 + new Random().Next(1000) };
		using var hub = new ListenerHub(settings, "JocysCom.AudioMirror.Tests.NoHttps");
		var panel = new NetworkPanel();
		var window = new Window
		{
			Content = panel, Width = 1200, Height = 400, Left = -20000, Top = -20000, UseLayoutRounding = true,
			WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
		};
		foreach (var file in theme)
			window.Resources.MergedDictionaries.Add(new ResourceDictionary
			{
				Source = new Uri("pack://application:,,,/JocysCom-AudioMirror;component/JocysCom/Controls/Themes/" + file),
			});
		window.Show();
		try
		{
			Show();
			var grey = Colours(panel.NewKeyButton, 4).Single();
			Assert.AreEqual(grey, Colours(panel.JoinCode).Single(), "Off: as a disabled button.");
			Assert.AreEqual(grey, Colours(panel.AuthorityCode).Single(), "Off.");

			settings.Enabled = true;
			hub.Start(IPAddress.Loopback);
			Assert.IsNull(hub.Problem, hub.Problem);
			Show();
			CollectionAssert.AreEquivalent(new[] { Colors.Black, Colors.White }, Colours(panel.JoinCode), "A code, black on white, over all of its place.");
			Assert.AreEqual(grey, Colours(panel.AuthorityCode).Single(), "Without HTTPS.");

			settings.Enabled = false;
			hub.Stop();
			Show();
			Assert.AreEqual(grey, Colours(panel.JoinCode).Single(), "Off again.");

			// In a window so narrow that the group’s texts are taller than its code.
			window.Width = 1080;
			window.UpdateLayout();
			var height = panel.AuthorityPanel.ActualHeight;
			Assert.IsTrue(height > panel.AuthorityCode.ActualHeight + 8, "The texts are taller.");
			panel.FingerprintBox.Text = string.Join(":", Enumerable.Repeat("A0", 32));
			window.UpdateLayout();
			Assert.AreEqual(2, panel.FingerprintBox.LineCount);
			Assert.AreEqual(height, panel.AuthorityPanel.ActualHeight, "Nothing moves.");
		}
		finally
		{
			window.Close();
		}

		void Show()
		{
			panel.Show(settings, hub, !settings.Enabled ? null : new ListenerNetwork
			{
				Address = IPAddress.Loopback,
				Port = hub.Port,
				Profile = new NetworkProfile { Id = Guid.NewGuid(), Name = "Home", Category = NetworkCategory.Private },
				FirewallAllows = true,
			}, new[] { IPAddress.Loopback }, false);
			window.UpdateLayout();
		}

		// The colours in the part, or in a column of it that far from its left edge, its corners left out.
		List<Color> Colours(FrameworkElement part, int? column = null)
		{
			var picture = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
			picture.Render(window);
			var place = part.TransformToAncestor(window).TransformBounds(new Rect(part.RenderSize));
			var area = column is { } x ? new Int32Rect((int)place.X + x, (int)place.Y + 4, 1, (int)place.Height - 8)
				: new Int32Rect((int)place.X, (int)place.Y, (int)place.Width, (int)place.Height);
			var pixels = new byte[area.Width * area.Height * 4];
			picture.CopyPixels(area, pixels, area.Width * 4, 0);
			return Enumerable.Range(0, area.Width * area.Height).Select(i => Color.FromRgb(pixels[i * 4 + 2], pixels[i * 4 + 1], pixels[i * 4]))
				.Distinct().ToList();
		}
	}

	private static void CheckTheKeyBoxes()
	{
		var settings = new ListenerSettings { Enabled = true, Port = 28765 + new Random().Next(1000) };
		using var hub = new ListenerHub(settings, "JocysCom.AudioMirror.Tests.NoHttps");
		hub.Start(IPAddress.Loopback);
		Assert.IsNull(hub.Problem, hub.Problem);
		var panel = new NetworkPanel();
		var window = new Window
		{
			Content = panel, Width = 900, Height = 400, Left = -20000, Top = -20000,
			WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
		};
		window.Show();
		try
		{
			var requested = new List<string?>();
			var problems = new List<string>();
			panel.KeyRequested += (s, key) => requested.Add(key);
			panel.KeyProblem += (s, problem) => problems.Add(problem);
			var home = new ListenerNetwork
			{
				Address = IPAddress.Loopback,
				Port = hub.Port,
				Profile = new NetworkProfile { Id = Guid.NewGuid(), Name = "Home", Category = NetworkCategory.Private },
				FirewallAllows = true,
			};
			panel.Show(settings, hub, home, new[] { IPAddress.Loopback }, false);
			Assert.IsFalse(panel.ShowKeyButton.Focusable, "Show never takes the focus from the key box.");
			Assert.AreEqual(hub.AccessKey, panel.KeyPasswordBox.Password, "The key, as dots.");
			Assert.AreEqual(Visibility.Collapsed, panel.KeyBox.Visibility);
			Assert.AreEqual("Strong", panel.StrengthText.Text, "A key Audio Mirror made.");

			panel.KeyPasswordBox.Password = "short";
			Assert.AreEqual("Too short", panel.StrengthText.Text, "The strength shows while the key is typed.");
			Press(panel.KeyPasswordBox, Key.Enter);
			StringAssert.Contains(problems.Single(), "too short");
			Assert.AreEqual("short", panel.KeyPasswordBox.Password, "Kept, to be finished.");
			Assert.AreEqual(0, requested.Count);

			// Show moves what is typed to the text box, where the typing goes on.
			Click(panel.ShowKeyButton);
			Assert.AreEqual(Visibility.Visible, panel.KeyBox.Visibility);
			Assert.AreEqual(Visibility.Collapsed, panel.KeyPasswordBox.Visibility);
			Assert.AreEqual("short", panel.KeyBox.Text);
			panel.KeyBox.Text += " and sweet 42!";
			Press(panel.KeyBox, Key.Enter);
			Assert.AreEqual("short and sweet 42!", requested.Single());

			// Leaving the box uses the typed key as Enter does; going to another program does not.
			panel.KeyBox.Text = "another key, 7";
			Leave(panel.KeyBox, null);
			Assert.AreEqual(1, requested.Count);
			Leave(panel.KeyBox, panel.LinkBox);
			Assert.AreEqual("another key, 7", requested[1]);

			// A key that cannot be one: the current key comes back when the user leaves the box, and the reason shows.
			panel.KeyBox.Text = "tiny";
			Leave(panel.KeyBox, panel.LinkBox);
			Assert.AreEqual(hub.AccessKey, panel.KeyBox.Text);
			StringAssert.Contains(problems.Last(), "The key in use is unchanged.");
			Assert.AreEqual(2, requested.Count);

			panel.KeyBox.Text = "something else";
			Press(panel.KeyBox, Key.Escape);
			Assert.AreEqual(hub.AccessKey, panel.KeyBox.Text, "Escape puts the current key back.");
			Press(panel.KeyBox, Key.Enter);
			Assert.AreEqual(2, requested.Count, "Enter on the current key changes nothing.");

			Click(panel.NewKeyButton);
			Assert.AreEqual(3, requested.Count);
			Assert.IsNull(requested[2], "New key asks for a random key.");

			// Listening stops, even while a key is being typed: the code goes, and the boxes are empty but in view. All comes back with it,
			// the code too, though it is the same one.
			var all = (hub.Link, hub.AccessKey, hub.AccessKey, "Strong");
			Assert.AreEqual(all, Values());
			Assert.IsTrue(panel.JoinPanel.IsEnabled && panel.StrengthBar.Value > 0, "Usable while listening.");
			Assert.IsNotNull(panel.JoinImage.Source);
			var link = hub.JoinLink;
			panel.KeyBox.Text = "half a key of my own";
			hub.Stop();
			panel.Show(settings, hub, home, new[] { IPAddress.Loopback }, false);
			Leave(panel.KeyBox, panel.LinkBox);
			Assert.AreEqual(("", "", "", ""), Values());
			Assert.AreEqual(0, panel.StrengthBar.Value);
			Assert.AreEqual((3, 2), (requested.Count, problems.Count), "Nothing is asked for, or said.");
			Assert.IsFalse(panel.JoinPanel.IsEnabled);
			Assert.IsFalse(panel.AuthorityPanel.IsEnabled);
			Assert.IsTrue(panel.JoinCode.IsVisible && panel.LinkBox.IsVisible && panel.KeyBox.IsVisible, "Their places stay.");
			Assert.IsNull(panel.JoinImage.Source);
			hub.Start(IPAddress.Loopback);
			panel.Show(settings, hub, home, new[] { IPAddress.Loopback }, false);
			Assert.AreEqual(all, Values());
			Assert.AreEqual(link, hub.JoinLink);
			Assert.IsNotNull(panel.JoinImage.Source);

			(string? Link, string Dots, string Text, string Strength) Values()
				=> (panel.LinkBox.Text, panel.KeyPasswordBox.Password, panel.KeyBox.Text, panel.StrengthText.Text);
		}
		finally
		{
			window.Close();
		}
	}

	private static void Press(UIElement target, Key key)
		=> target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
		{
			RoutedEvent = Keyboard.KeyDownEvent,
		});

	private static void Leave(UIElement box, IInputElement? to)
		=> box.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, box, to)
		{
			RoutedEvent = Keyboard.LostKeyboardFocusEvent,
		});

	private static void Click(UIElement button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
}
