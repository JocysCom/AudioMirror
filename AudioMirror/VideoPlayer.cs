using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace JocysCom.AudioMirror;

/// <summary>
/// A video player whose audio delay Audio Mirror reads and sets: its button, and the box that shows the delay its settings have.
/// </summary>
internal sealed class VideoPlayer
{
	private readonly Func<string?> _findProgram;
	private readonly Func<bool> _isFound, _isOpen;
	private readonly Func<int?> _readDelay;
	private readonly Func<int, (bool Done, string Message)> _setDelay;

	public VideoPlayer(string name, Button button, TextBox box, Func<string?> findProgram, Func<bool> isFound, Func<bool> isOpen,
		Func<int?> readDelay, Func<int, (bool Done, string Message)> setDelay)
	{
		(Name, Button, Box) = (name, button, box);
		(_findProgram, _isFound, _isOpen, _readDelay, _setDelay) = (findProgram, isFound, isOpen, readDelay, setDelay);
	}

	public string Name { get; }

	public Button Button { get; }

	public TextBox Box { get; }

	/// <summary>The audio delay in the player’s settings, as last shown; null while the player is not found.</summary>
	public int? Delay { get; private set; }

	/// <summary>The player runs: its settings can be changed only once it is closed.</summary>
	public bool IsOpen => _isOpen();

	/// <summary>
	/// Shows the audio delay in the player’s settings: empty and faded while the player is not found, as a Sync cell is while it
	/// has nothing to show. The player’s button is off until the player is found, and then has its icon.
	/// </summary>
	public void Show()
	{
		Delay = _readDelay();
		Box.Text = Delay?.ToString() ?? "";
		if (Delay is null)
			Box.SetResourceReference(UIElement.OpacityProperty, "DisabledOpacity");
		else
			Box.ClearValue(UIElement.OpacityProperty);
		// Not by the delay, which is missing too for the moment its player writes it. The button of a player that is open stays
		// on: it says to close the player.
		Button.IsEnabled = _isFound();
		PlayerIcons.Show(Button, _findProgram);
	}

	/// <summary>Sets the audio delay in the player’s settings, 0 resetting it; says what was done, with the icon to show it with.</summary>
	public (MessageBoxImage Image, string Message) Set(int delay)
	{
		try
		{
			var (done, message) = _setDelay(delay);
			return (done ? MessageBoxImage.Information : MessageBoxImage.Warning, message);
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
		{
			return (MessageBoxImage.Error, $"{Name}’s settings were not changed: {ex.Message}");
		}
	}
}
