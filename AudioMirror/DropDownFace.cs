using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace JocysCom.AudioMirror;

/// <summary>
/// Colours a drop-down’s face, and not its list, as the device list’s status drop-downs show a device’s state. The theme’s
/// drop-down takes its face, the face under the mouse and its triangle from theme colours, which no style can set for one
/// drop-down, so the colour goes into the face’s own resources.
/// </summary>
public static class DropDownFace
{
	/// <summary>
	/// A light colour for the face, with black text and triangle on it, faded alike while the drop-down is disabled; null
	/// keeps the theme’s face.
	/// </summary>
	public static readonly DependencyProperty BackgroundProperty = DependencyProperty.RegisterAttached(
		"Background", typeof(Brush), typeof(DropDownFace), new PropertyMetadata(null, OnBackgroundChanged));

	public static Brush? GetBackground(ComboBox box) => (Brush?)box.GetValue(BackgroundProperty);

	public static void SetBackground(ComboBox box, Brush? value) => box.SetValue(BackgroundProperty, value);

	private static void OnBackgroundChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		var box = (ComboBox)d;
		// Before its template is applied, the drop-down has no face to colour yet: that waits until it loads.
		box.Loaded -= Box_Loaded;
		if (!Paint(box))
			box.Loaded += Box_Loaded;
	}

	private static void Box_Loaded(object sender, RoutedEventArgs e)
	{
		var box = (ComboBox)sender;
		box.Loaded -= Box_Loaded;
		Paint(box);
	}

	/// <returns>False when the drop-down has no face yet.</returns>
	private static bool Paint(ComboBox box)
	{
		// The face’s name in the theme’s drop-down template.
		if (box.Template?.FindName("ToggleButton", box) is not Control face)
			return false;
		var brush = GetBackground(box);
		if (brush is null)
		{
			face.Resources.Remove("BackgroundDark");
			face.Resources.Remove("BackgroundDarkSelected");
			face.Resources.Remove("ForegroundBlack");
			face.Resources.Remove("ForegroundDisabled");
			face.ClearValue(Control.ForegroundProperty);
			return true;
		}
		// The face keeps its colour under the mouse: the theme’s colour there is dark in the dark theme, under black text.
		face.Resources["BackgroundDark"] = brush;
		face.Resources["BackgroundDarkSelected"] = brush;
		face.Resources["ForegroundBlack"] = Brushes.Black;
		// Disabled, the theme fades the face and its triangle, and greys the text in a grey made for its own face, which is
		// light in the dark theme and lost on a light colour: the text fades as the triangle does.
		var faded = new SolidColorBrush(Colors.Black) { Opacity = (double)face.FindResource("DisabledOpacity") };
		face.Resources["ForegroundDisabled"] = faded;
		face.Foreground = Brushes.Black;
		return true;
	}
}
