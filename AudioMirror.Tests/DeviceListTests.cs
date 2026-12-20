using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using JocysCom.AudioMirror.Audio;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// The list of devices and listeners, loaded from MainWindow.xaml with made-up rows, in a window off the screen: every change
/// must reach its row at once. In a grid cell, a binding without an UpdateSourceTrigger waits for a row edit to be committed,
/// which never happens in the read-only list, so the user’s choices were lost. No device is touched.
/// </summary>
[TestClass]
public class DeviceListTests
{
	[TestMethod]
	public void EveryChangeInTheListReachesItsRow() => TestApp.Run(CheckTheCells);

	private static void CheckTheCells()
	{
		var app = Application.Current;
		var row = new DeviceItem("b", "Other device", DeviceStatus.Disabled, 0);
		ShowList(new() { row }, grid =>
		{
			// Under headers of different widths.
			var widths = new[] { "LagTextBox", "DelayTextBox", "SyncTextBox" }
				.Select(name => Descendants<TextBox>(grid).Single(t => t.Name == name).ActualWidth).ToList();
			Assert.IsTrue(widths.All(w => w == widths[0]), $"The Lag, Delay and Sync boxes differ in width: {string.Join(", ", widths)}.");
			var status = Descendants<ComboBox>(grid).Single(c => c.Visibility == Visibility.Visible);
			// As a click does: the list opens, the item’s own container is selected, and the list closes.
			status.IsDropDownOpen = true;
			TestApp.Pump();
			((ComboBoxItem)status.ItemContainerGenerator.ContainerFromItem(DeviceStatus.Enabled)).IsSelected = true;
			status.IsDropDownOpen = false;
			TestApp.Pump();
			Assert.AreEqual(DeviceStatus.Enabled, row.Status, "The status chosen did not reach the row.");
			Assert.AreEqual(GetColor(app, "ColorOver"), GetFaceColor(status), "An enabled device's drop-down is yellow.");
			Descendants<Slider>(grid).Single().Value = 40;
			var boxes = Descendants<CheckBox>(grid).ToList();
			boxes[0].IsChecked = true;
			boxes[1].IsChecked = true;
			TestApp.Pump();
			Assert.AreEqual(40, row.Volume, "The volume did not reach the row.");
			Assert.IsTrue(row.EffectsOn, "The Effects box did not reach the row.");
			Assert.IsTrue(row.MicrophoneOn, "The Microphone box did not reach the row.");
			var delay = Descendants<TextBox>(grid).Single(t => t.Name == "DelayTextBox");
			Assert.IsFalse(delay.IsReadOnly, "The delay of a device whose lag is not measured is the user's to set.");
			Type(delay, "75");
			Assert.AreEqual(75, row.DelayMilliseconds, "The delay typed did not reach the row.");
			var lag = Descendants<TextBox>(grid).Single(t => t.Name == "LagTextBox");
			Type(lag, "200");
			Assert.AreEqual(200, row.LagMilliseconds, "The lag typed did not reach the row.");
			Assert.IsTrue(delay.IsReadOnly, "Once the device has a lag, Audio Mirror sets its delay.");
			Type(lag, "5000");
			Assert.AreEqual(2000, row.LagMilliseconds, "A lag beyond the stopwatch’s two seconds was kept.");
			Assert.AreEqual("2000", lag.Text, "The box does not show the lag the row kept.");
			Type(lag, "");
			Assert.IsNull(row.LagMilliseconds, "A cleared lag did not reach the row.");
			Assert.IsFalse(delay.IsReadOnly, "With its lag cleared, the device's delay is the user's to set again.");
			var sync = Descendants<TextBox>(grid).Single(t => t.Name == "SyncTextBox");
			Assert.AreEqual(Visibility.Visible, sync.Visibility, "Not known, it is still in its place.");
			Assert.AreEqual("", sync.Text);
			var faded = (double)app.FindResource("DisabledOpacity");
			Assert.AreEqual(faded, sync.Opacity, "Not known, it is faded as a disabled control is.");
			row.ShowSync(-170);
			TestApp.Pump();
			Assert.AreEqual("-170", sync.Text);
			Assert.AreEqual(1, sync.Opacity);
			Assert.AreEqual(GetColor(app, "ColorRecord"), ((SolidColorBrush)sync.Background).Color, "Sound 170 ms before the picture is on red.");
			Assert.AreEqual(Colors.Black, ((SolidColorBrush)sync.Foreground).Color, "Black text on the light colour.");
			row.ShowSync(0);
			TestApp.Pump();
			Assert.AreEqual(GetColor(app, "ColorActive"), ((SolidColorBrush)sync.Background).Color, "Sound in time with the picture is on green.");
			row.ShowSync(null);
			TestApp.Pump();
			Assert.AreEqual("", sync.Text, "No longer known, it is empty.");
			Assert.AreEqual(faded, sync.Opacity, "No longer known, it is faded again.");
			Assert.AreEqual(Visibility.Visible, sync.Visibility);
			row.ShowSync(null, needsLag: true);
			TestApp.Pump();
			Assert.AreEqual("", sync.Text);
			Assert.AreEqual(1, sync.Opacity);
			Assert.AreEqual(GetColor(app, "ColorRecord"), ((SolidColorBrush)sync.Background).Color, "A device to measure is on red.");
		});
	}

	/// <summary>
	/// Devices and listeners share the columns: what a row does not have leaves its cell empty, as a listener’s volume, which is
	/// set on its own device, or Forget in a device’s row.
	/// </summary>
	[TestMethod]
	public void ARowLeavesEmptyWhatItDoesNotHave() => TestApp.Run(() =>
	{
		var source = new DeviceItem("source", "Speakers", DeviceStatus.Source, 0) { LagMilliseconds = 20 };
		var headset = new DeviceItem("headset", "Headset Earphone (BT Dongle)", DeviceStatus.Enabled, 0);
		headset.ShowMicrophones(new[] { new RecordingDevice("microphone", "Headset Microphone (BT Dongle)", null, true) });
		headset.ShowStatus(new TargetStatus { Playing = true, BufferMilliseconds = 25, SpeedPartsPerMillion = 12 }, null);
		var listener = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true);
		listener.ShowStatus(new TargetStatus { Playing = true, BufferMilliseconds = 200, Dropouts = 3 }, null);
		var away = new DeviceItem("listener:2", "iPhone (Safari)", DeviceStatus.Enabled, 0, isListener: true, isAway: true);
		ShowList(new() { source, headset, listener, away }, grid =>
		{
			Check(source, "Microphone", "Buffer (ms)", "Speed (ppm)", "Dropouts", "Delay (ms)", "Forget");
			Check(headset, "Forget");
			Check(listener, "Volume", "Effects", "Microphone", "Speed (ppm)");
			Check(away, "Volume", "Effects", "Microphone", "Buffer (ms)", "Speed (ppm)", "Dropouts");

			void Check(DeviceItem row, params string[] expected)
			{
				var empty = Descendants<DataGridCell>(grid).Where(c => c.DataContext == row && !Descendants<FrameworkElement>(c)
					.Any(e => e.IsVisible && e is Control or TextBlock { Text.Length: > 0 })).Select(c => c.Column.Header);
				Assert.AreEqual(string.Join(", ", expected), string.Join(", ", empty), $"The empty cells of {row.Name}.");
			}
		});
	});

	/// <summary>
	/// A listener that is away shows greyed, with its settings: its name greyed, and its status, lag and delay faded, as they
	/// cannot be used while it plays nothing; the status keeps its colour, with its black text faded as its triangle. Only
	/// Forget works. Its cells still show their help, as the cells take the mouse.
	/// </summary>
	[TestMethod]
	public void AnAwayListenerCanOnlyBeForgotten() => TestApp.Run(() =>
	{
		var app = Application.Current;
		var connected = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true);
		var away = new DeviceItem("listener:2", "iPhone (Safari)", DeviceStatus.Enabled, 120, isListener: true, isAway: true)
		{
			LagMilliseconds = 400,
		};
		ShowList(new() { connected, away }, grid =>
		{
			var grey = GetColor(app, "ForegroundDisabled");
			Assert.AreEqual(grey, ((SolidColorBrush)NameOf(away).Foreground).Color, "Its name is greyed.");
			Assert.AreNotEqual(grey, ((SolidColorBrush)NameOf(connected).Foreground).Color);
			foreach (var column in new[] { "Status", "Lag (ms)", "Delay (ms)" })
			{
				Assert.IsTrue(Controls(away, column).All(c => !c.IsEnabled), $"Its {column} cannot be used.");
				Assert.IsTrue(Controls(connected, column).Any(c => c.IsEnabled), $"A connected one’s {column} can.");
				Assert.IsTrue(CellOf(away, column).IsEnabled, "The cell itself still takes the mouse, for its help.");
			}
			var status = Controls(away, "Status").OfType<ComboBox>().Single();
			Assert.AreEqual(GetColor(app, "ColorOver"), GetFaceColor(status), "Its status waits for it.");
			var text = (SolidColorBrush)GetFaceText(status).Foreground;
			var faded = (double)app.FindResource("DisabledOpacity");
			Assert.AreEqual($"{Colors.Black} at {faded}", $"{text.Color} at {text.Opacity}", "Black text, faded as its triangle.");
			Assert.AreEqual("400", Controls(away, "Lag (ms)").OfType<TextBox>().Single().Text, "Its lag waits for it.");
			Assert.IsTrue(Controls(away, "Forget").OfType<Button>().Single().IsEnabled, "Forget works.");

			DataGridCell CellOf(DeviceItem row, string column)
				=> Descendants<DataGridCell>(grid).Single(c => c.DataContext == row && (string)c.Column.Header == column);

			List<Control> Controls(DeviceItem row, string column) => Descendants<Control>(CellOf(row, column)).Where(c => c.IsVisible).ToList();

			TextBlock NameOf(DeviceItem row) => Descendants<TextBlock>(CellOf(row, "Device")).Single();
		});
	});

	/// <summary>A silent source’s drop-down is green and says “Source (∅)”, and just “Source” once it is heard again.</summary>
	[TestMethod]
	public void ASilentSourceIsAGreenSource() => TestApp.Run(CheckTheSilentSource);

	private static void CheckTheSilentSource()
	{
		var app = Application.Current;
		var row = new DeviceItem("a", "CABLE Input (VB-Audio Virtual Cable)", DeviceStatus.Silent, 0);
		ShowList(new() { row }, grid =>
		{
			var status = Descendants<ComboBox>(grid).Single(c => c.Visibility == Visibility.Visible);
			Assert.AreEqual(DeviceStatus.Silent, status.SelectedItem);
			Assert.AreEqual(GetColor(app, "ColorActive"), GetFaceColor(status), "A silent source’s drop-down is green.");
			Assert.AreEqual("Source (∅)", GetFaceText(status).Text);
			row.Status = DeviceStatus.Source;
			TestApp.Pump();
			Assert.AreEqual(GetColor(app, "ColorActive"), GetFaceColor(status), "A source someone hears is green.");
			Assert.AreEqual("Source", GetFaceText(status).Text);
		});
	}

	/// <summary>
	/// A list shown before anything is in it, as while no device is connected: whatever joins later, only the name’s column
	/// takes the room the others leave, and nothing in the others is cut, however long the numbers get or narrow the list is.
	/// </summary>
	[TestMethod]
	public void ARowThatJoinsLaterIsNotCut() => TestApp.Run(() =>
	{
		var rows = new ObservableCollection<DeviceItem>();
		ShowList(rows, grid =>
		{
			foreach (DeviceStatus status in Enum.GetValues(typeof(DeviceStatus)))
			{
				foreach (var isListener in new[] { false, true })
				{
					var row = new DeviceItem($"{status} {isListener}", "Headphones", status, LagAlignment.MostDelayMilliseconds, isListener)
					{
						LagMilliseconds = LagAlignment.MostLagMilliseconds, Volume = 100,
					};
					row.ShowStatus(new TargetStatus
					{
						Playing = true, BufferMilliseconds = 2000, SpeedPartsPerMillion = -2000, Dropouts = 99999,
					}, null);
					row.ShowSync(-2000);
					rows.Add(row);
				}
			}
			TestApp.Pump();
			var others = grid.Columns.Where(c => (string)c.Header != "Device").ToList();
			foreach (var column in others)
			{
				var parts = Descendants<DataGridCell>(grid).Where(c => c.Column == column).Cast<Control>()
					.Concat(Descendants<DataGridColumnHeader>(grid).Where(h => h.Column == column)).ToList();
				Assert.AreEqual(rows.Count + 1, parts.Count, $"{column.Header}: its cells and its header.");
				foreach (var part in parts)
				{
					part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
					Assert.IsTrue(part.DesiredSize.Width <= column.ActualWidth,
						$"{column.Header}: a {part.GetType().Name} needs {part.DesiredSize.Width} and has {column.ActualWidth}.");
				}
			}
			Assert.AreEqual("", string.Join(", ", others.Where(c => !c.Width.IsAbsolute).Select(c => c.Header)), "These are not of a fixed width.");
			foreach (var box in Descendants<TextBox>(grid))
			{
				var width = box.ActualWidth;
				box.Text = new string('8', 20);
				TestApp.Pump();
				Assert.AreEqual(width, box.ActualWidth, $"A long number widens {box.Name}.");
			}
			grid.Width = 400;
			TestApp.Pump();
			foreach (var column in others)
				Assert.AreEqual(column.Width.Value, column.ActualWidth, 0.01, $"{column.Header} in a list too narrow for every column.");
		});
	});

	/// <summary>
	/// A name too long for its column ends in dots, with the whole name on a tooltip that opens only while the name is cut short.
	/// </summary>
	[TestMethod]
	public void ANameTooLongEndsInDotsWithTheWholeNameOnATooltip() => TestApp.Run(CheckTheNames);

	private static void CheckTheNames()
	{
		const string longName = "Headphones (Little Bluetooth audio transmitter, USB-C, with the name Windows gives it)";
		var rows = new ObservableCollection<DeviceItem>
		{
			new("a", longName, DeviceStatus.Enabled, 0),
			new("b", "Speakers", DeviceStatus.Source, 0),
		};
		ShowList(rows, grid =>
		{
			grid.Columns.Single(c => (string)c.Header == "Device").Width = 160;
			TestApp.Pump();
			var names = Descendants<TextBlock>(grid).Where(t => t.ToolTip is string).ToList();
			var cut = names.Single(t => t.Text == longName);
			var whole = names.Single(t => t.Text == "Speakers");
			Assert.AreEqual(TextTrimming.CharacterEllipsis, cut.TextTrimming, "A name too long for its column ends in dots.");
			Assert.AreEqual(longName, cut.ToolTip, "The tooltip shows the whole name.");
			Assert.IsTrue(MainWindow.IsCutShort(cut), "The name is cut short, so its tooltip opens.");
			Assert.IsFalse(MainWindow.IsCutShort(whole), "The name fits, so its tooltip stays shut.");
		});
	}

	/// <summary>
	/// What keeps a device from playing is an icon right after its name, the one the info panel shows with the words: an error, or
	/// a warning while it only waits. A name too long for the column leaves room for it. Several rows can have one at once.
	/// </summary>
	[TestMethod]
	public void AProblemIsAnIconAfterTheName() => TestApp.Run(() =>
	{
		const string problem = "Windows cannot use it now.";
		const string longName = "Headphones (Little Bluetooth audio transmitter, USB-C, with the name Windows gives it)";
		var fine = new DeviceItem("fine", "Speakers", DeviceStatus.Source, 0);
		var refused = new DeviceItem("refused", "Headset (BT Dongle)", DeviceStatus.Enabled, 0);
		var cut = new DeviceItem("cut", longName, DeviceStatus.Enabled, 0);
		var waiting = new DeviceItem("waiting", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true);
		refused.ShowStatus(new TargetStatus(), problem);
		cut.ShowStatus(new TargetStatus(), problem);
		waiting.ShowStatus(new TargetStatus { IsWaiting = true }, problem);
		ShowList(new() { fine, refused, cut, waiting }, grid =>
		{
			grid.Columns.Single(c => (string)c.Header == "Device").Width = 160;
			TestApp.Pump();
			Assert.IsNull(IconOf(fine));
			AssertIcon(refused, Icons.Icon_Error);
			AssertIcon(cut, Icons.Icon_Error);
			AssertIcon(waiting, Icons.Icon_Warning);
			refused.ShowStatus(new TargetStatus { Playing = true }, null);
			waiting.ShowStatus(new TargetStatus(), problem);
			TestApp.Pump();
			Assert.IsNull(IconOf(refused), "It plays again.");
			AssertIcon(waiting, Icons.Icon_Error);

			DataGridCell CellOf(DeviceItem row, string column)
				=> Descendants<DataGridCell>(grid).Single(c => c.DataContext == row && (string)c.Column.Header == column);

			ContentControl? IconOf(DeviceItem row)
				=> Descendants<ContentControl>(CellOf(row, "Device")).SingleOrDefault(c => c.Content is Viewbox && c.IsVisible);

			void AssertIcon(DeviceItem row, string expected)
			{
				var cell = CellOf(row, "Device");
				var icon = IconOf(row);
				Assert.IsNotNull(icon, $"{row.Name} has no icon.");
				Assert.AreEqual(((Viewbox)Icons.Current[expected]).Tag, ((Viewbox)icon.Content).Tag, $"{row.Name}: another icon than {expected}.");
				Assert.IsFalse(icon.Focusable, "The Tab key passes it.");
				var name = Descendants<TextBlock>(cell).Single();
				Assert.AreEqual(row.Name, name.Text, "The cell says nothing but the name.");
				var nameEnd = name.TranslatePoint(new Point(name.ActualWidth, 0), cell).X;
				var left = icon.TranslatePoint(new Point(0, 0), cell).X;
				Assert.IsTrue(left >= nameEnd && left < nameEnd + 8, $"{row.Name}: the icon starts at {left}, and the name ends at {nameEnd}.");
				Assert.IsTrue(left + icon.ActualWidth <= cell.ActualWidth, $"{row.Name}: the icon is cut off.");
				Assert.AreEqual(problem, AutomationProperties.GetHelpText(Descendants<ComboBox>(CellOf(row, "Status")).Single()),
					"A screen reader says why with the status, which is red.");
			}
		});
	});

	/// <summary>
	/// Shows the window’s list, as the window’s markup has it, in a window off the screen while the check runs. The handlers are
	/// the window’s code, which the list cannot have here: each event that the list’s markup handles has to be named below.
	/// </summary>
	private static void ShowList(ObservableCollection<DeviceItem> rows, Action<DataGrid> check)
	{
		var markup = TestApp.WindowMarkup;
		var start = markup.LastIndexOf("<DataGrid", markup.IndexOf("x:Name=\"DevicesGrid\""));
		var list = markup.Substring(start, markup.IndexOf("</DataGrid>", start) - start) + "</DataGrid>";
		// The list’s templates and styles.
		var resources = Regex.Match(markup, "<Window.Resources>(.*)</Window.Resources>", RegexOptions.Singleline).Groups[1].Value;
		var page = (Grid)XamlReader.Parse("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
			+ "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
			+ "xmlns:local=\"clr-namespace:JocysCom.AudioMirror;assembly=JocysCom-AudioMirror\">"
			+ Regex.Replace($"<Grid.Resources>{resources}</Grid.Resources>{list}", "<EventSetter[^>]*>|(Click|ToolTipOpening|TextChanged|KeyDown|LostFocus)=\"\\w+\"", "")
			+ "</Grid>");
		var grid = (DataGrid)page.Children[0];
		grid.ItemsSource = rows;
		var window = new Window
		{
			Content = page, Width = 1280, Height = 400, Left = -20000, Top = -20000,
			WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
		};
		// As the window itself draws its text, whose widths depend on it.
		window.SetResourceReference(FrameworkElement.StyleProperty, "Window_Default");
		window.Show();
		try
		{
			TestApp.Pump();
			check(grid);
		}
		finally
		{
			window.Close();
		}
	}

	/// <summary>The colour the drop-down’s face is drawn in.</summary>
	private static Color GetFaceColor(ComboBox comboBox)
	{
		var face = (ToggleButton)comboBox.Template.FindName("ToggleButton", comboBox);
		return ((SolidColorBrush)Descendants<Border>(face).First(b => b.Name == "DropDownControlFace").Background).Color;
	}

	/// <summary>The text the drop-down’s face shows.</summary>
	private static TextBlock GetFaceText(ComboBox comboBox)
	{
		var face = (ToggleButton)comboBox.Template.FindName("ToggleButton", comboBox);
		return Descendants<TextBlock>(face).Single(t => t.IsVisible);
	}

	private static Color GetColor(Application app, string key) => ((SolidColorBrush)app.FindResource(key)).Color;

	/// <summary>Types into the box and gives the row what is typed, as the window does a second later; then lets the triggers run.</summary>
	private static void Type(TextBox box, string text)
	{
		box.Text = text;
		box.GetBindingExpression(TextBox.TextProperty).UpdateSource();
		TestApp.Pump();
	}

	private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T match)
				yield return match;
			foreach (var descendant in Descendants<T>(child))
				yield return descendant;
		}
	}
}
