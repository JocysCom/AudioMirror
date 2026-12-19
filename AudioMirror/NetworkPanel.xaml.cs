using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JocysCom.AudioMirror.Network;
using JocysCom.ClassLibrary.Controls;

namespace JocysCom.AudioMirror;

/// <summary>
/// The Devices tab’s controls for listening over the local network: whether browsers may, on which address, how Windows treats
/// its network, over HTTPS or not, and the QR codes and key they join with. The window runs the listening: this shows it, and
/// passes the user’s choices on.
/// </summary>
public partial class NetworkPanel : UserControl
{
	/// <summary>Pixels per QR module: sharp, and large enough for a phone’s camera at arm’s length.</summary>
	private const int ModulePixels = 3;

	/// <summary>The empty margin a scanner needs around a QR code, in modules.</summary>
	private const int QuietModules = 4;

	/// <summary>What the Allow this network button does, as the state text recommends it.</summary>
	private const string AllowOpens = "press ‘Allow this network’: only Audio Mirror’s port opens, to devices on this network.";

	/// <summary>
	/// Between the facts of the state text: the network, its kind, what devices reach and where they join. The no-break space
	/// keeps each dot at the end of a line when the text wraps.
	/// </summary>
	private const string Separator = "\u00a0• ";

	private ListenerSettings? _settings;
	private ListenerHub? _hub;
	private string? _joinLink;
	private bool _loading;
	private bool _showKey;

	/// <summary>The key the boxes last showed: what Escape, or leaving the box without Enter, puts back.</summary>
	private string _shownKey = "";

	public NetworkPanel()
	{
		InitializeComponent();
	}

	/// <summary>The user switched listening or HTTPS, or chose another address: the window applies the settings.</summary>
	internal event EventHandler? SettingsChanged;

	/// <summary>The user asked for another access key: the one they typed, as typed, or null for a new random one.</summary>
	internal event EventHandler<string?>? KeyRequested;

	/// <summary>Why a typed key was not used: what the window tells the user.</summary>
	internal event EventHandler<string>? KeyProblem;

	/// <summary>The user asked to let the devices on the address’s network in.</summary>
	internal event EventHandler? AllowRequested;

	/// <summary>The user asked Audio Mirror to stop listening on the public network they allowed.</summary>
	internal event EventHandler? DisallowRequested;

	/// <summary>The user chose how Windows should treat the address’s network.</summary>
	internal event EventHandler<NetworkCategory>? CategoryRequested;

	/// <summary>Gives each control its hover help.</summary>
	internal void AddHelp(InfoHelpProvider help)
	{
		help.Add("Listen in browsers",
			"Lets phones, tablets and computers on this PC’s local network play the source’s sound in a browser, with no app to "
			+ "install. Off, nothing listens on the network. Listeners that join appear in the list above and are lined up with the "
			+ "devices.", ListenCheckBox);
		help.Add("Address",
			"This PC’s address on the local network, for browsers to connect to. The first reaches the internet; others, such as "
			+ "those of virtual machines, are usually not reachable from other devices.", AddressBox);
		help.Add("Network type",
			"How Windows treats this address’s network. ‘Public’, as in a café, hides this PC from the other devices on it: Audio "
			+ "Mirror listens there only once you press ‘Allow this network’. ‘Private’, for your home, lets your devices find this PC. "
			+ "Changing it asks for Windows’ permission; changed to ‘Private’, it also lets devices reach Audio Mirror.", CategoryBox);
		help.Add("Allow this network",
			"Lets devices on this network reach Audio Mirror, with Windows’ permission when its firewall blocks them: only Audio "
			+ "Mirror, only its port, only from this network, only on this adapter. Windows’ other protections stay on. On a "
			+ "public network, Audio Mirror then listens on this one, and on no other public network.", AllowButton);
		help.Add("Stop allowing this network",
			"Audio Mirror stops listening on this public network, and its devices disconnect. Windows Firewall’s rule for Audio "
			+ "Mirror stays: with nothing listening, it lets nothing in.", DisallowButton);
		help.Add("Use HTTPS",
			"Browsers also check that they reached this PC, which stops even someone who can change the network’s traffic. Each "
			+ "device installs this PC’s certificate once, with the second QR\u00a0code. Without HTTPS the sound is still encrypted: "
			+ "someone recording the Wi-Fi hears nothing, but someone who can change its traffic could change the page and listen.",
			HttpsCheckBox);
		help.Add("Join",
			"Opens the page and makes the device known to this PC, which it needs once. The code works for one device and for ten "
			+ "minutes, and a new one shows as soon as it is used. It holds no password.", JoinCode);
		help.Add("Key",
			"For a device that cannot scan: it opens the address and types this key once. To use a password "
			+ $"of your own, not one you use elsewhere, type {ListenerKeys.ShortestKey} to {ListenerKeys.LongestKey} characters and press "
			+ "Enter or leave the box: every device then has to join again, with it or the QR\u00a0code. Spaces, dashes and capitals do "
			+ "not matter. Escape puts the current key back.", KeyPasswordBox, KeyBox);
		help.Add("Key strength",
			"How hard the key is to guess for someone on the network who tries keys: red is easy, yellow fair, green hard, as "
			+ "the keys Audio Mirror makes are. Length counts most, then mixing letters, digits and signs. Words, names, "
			+ "years, common passwords, repeats (AAA) and steps (1234) count for little.", StrengthBar);
		help.Add("New key",
			"Makes a new key and forgets every device: each needs the QR\u00a0code or the new key to come back. To shut out one device, "
			+ "press ‘Forget’ in its row instead; if its owner knows the key, make a new one.", NewKeyButton);
		help.Add("Install the certificate",
			"For HTTPS: opens this PC’s certificate on the device, which installs it once. Its private key never leaves Windows’ "
			+ "key store. Check that the device shows the fingerprint beside the code, or Windows the thumbprint.", AuthorityCode);
		help.Add("Thumbprint for Windows",
			"Windows shows this SHA-1 thumbprint instead of the fingerprint: on the ‘Details’ tab of the certificate’s window, and "
			+ "in its ‘Security Warning’ before it installs it. It must be the same.", ThumbprintBox);
	}

	/// <summary>Shows the settings, the network, and what listening is doing.</summary>
	/// <param name="network">The network that browsers connect through; null while listening is off, or the PC is on no local network.</param>
	/// <param name="waiting">A change that needs Windows’ permission is being made.</param>
	internal void Show(ListenerSettings settings, ListenerHub? hub, ListenerNetwork? network, IReadOnlyList<IPAddress> addresses,
		bool waiting)
	{
		_settings = settings;
		_hub = hub;
		_loading = true;
		ListenCheckBox.IsChecked = settings.Enabled;
		HttpsCheckBox.IsChecked = settings.Https;
		var names = addresses.Select(a => a.ToString()).ToList();
		AddressBox.ItemsSource = names;
		AddressBox.SelectedItem = network?.Address.ToString()
			?? (names.Contains(settings.Address) ? settings.Address : names.FirstOrDefault());
		var profile = settings.Enabled ? network?.Profile : null;
		var known = profile is null ? Visibility.Collapsed : Visibility.Visible;
		CategoryLabel.Visibility = known;
		CategoryBox.Visibility = known;
		// A domain’s network is its administrators’ to change.
		CategoryBox.ItemsSource = profile?.Category == NetworkCategory.Domain
			? new[] { NetworkCategory.Domain }
			: new[] { NetworkCategory.Public, NetworkCategory.Private };
		CategoryBox.SelectedItem = profile?.Category;
		CategoryBox.IsEnabled = !waiting && profile?.Category != NetworkCategory.Domain;
		// Allowing helps a public network not yet allowed, and a firewall rule; not “Block all incoming connections”.
		var canAllow = profile is not null && (profile.Category == NetworkCategory.Public && !network!.Allowed
			|| !network!.FirewallAllows && !network.FirewallBlocksAll);
		AllowButton.Visibility = canAllow ? Visibility.Visible : Visibility.Collapsed;
		AllowButton.IsEnabled = !waiting;
		// While the firewall still keeps devices out, Allow comes first.
		var canDisallow = profile is { Category: NetworkCategory.Public } && network!.Allowed && !canAllow;
		DisallowButton.Visibility = canDisallow ? Visibility.Visible : Visibility.Collapsed;
		DisallowButton.IsEnabled = !waiting;
		_loading = false;
		StateText.Text = waiting ? "Waiting for Windows: answer its question to make the change." : Describe(settings, hub, network);
		// Only what works shows: until Audio Mirror listens, and over HTTPS for the second group, the codes’ places are grey and the
		// boxes empty.
		var running = hub is { IsRunning: true } ? hub : null;
		JoinPanel.IsEnabled = running is not null;
		AuthorityPanel.IsEnabled = running is not null;
		ShowJoinCode();
		LinkBox.Text = running?.Link;
		ShowKey(running?.AccessKey ?? "");
		AuthorityImage.Source = ToImage(running?.AuthorityLink);
		AuthorityLinkBox.Text = running?.AuthorityLink;
		FingerprintBox.Text = running?.AuthorityFingerprint;
		ThumbprintBox.Text = running?.AuthorityThumbprint;
	}

	/// <summary>
	/// Shows the QR code with the one-time code that works now, or none while not listening: called every few seconds, and once a
	/// device has used it.
	/// </summary>
	internal void ShowJoinCode()
	{
		var link = _hub?.JoinLink;
		if (link == _joinLink)
			return;
		_joinLink = link;
		JoinImage.Source = ToImage(link);
	}

	/// <summary>Whether Audio Mirror listens, and when it does not, why and what the user can do about it.</summary>
	internal static string Describe(ListenerSettings settings, ListenerHub? hub, ListenerNetwork? network)
	{
		if (!settings.Enabled)
			return "Off: nothing listens on the network.";
		if (network is null)
			return "Not listening: this PC is not on a local network. Connect it to the Wi-Fi or a network cable.";
		if (network.Problem is { } windows)
			return "Not listening: " + windows;
		if (network.Profile is not { } profile)
			return $"Not listening: Windows does not say which network {network.Address} is on. Choose another address.";
		if (profile.Category == NetworkCategory.Public && !network.Allowed)
			return Lead(profile) + "Not listening: Windows hides this PC from the other devices here. If it is your home’s "
				+ "network, set ‘Network type’ to ‘Private’. If you trust it but cannot make it private, " + AllowOpens;
		var kind = profile.Category.ToString().ToLowerInvariant();
		if (network.FirewallBlocksAll)
			return Lead(profile) + $"Not listening: Windows Firewall blocks every incoming connection on {kind} networks, allowed "
				+ "or not. To let devices in: ‘Windows Security’ → ‘Firewall & network protection’ → "
				+ $"‘{profile.Category} network’ → turn off ‘Blocks all incoming connections…’.";
		if (!network.FirewallAllows)
			return Lead(profile) + "Not listening: Windows Firewall keeps the devices on this network from reaching Audio Mirror. "
				+ "To let them, " + AllowOpens;
		if (hub?.Problem is { } problem)
			return Lead(profile) + problem;
		if (hub is not { IsRunning: true })
			return "";
		return Joining(profile, hub.Link, hub.Port, settings.Https);
	}

	/// <summary>
	/// The state text while devices can join: the network and its kind, where to join, and on an allowed public network what
	/// allowing it opened and, without HTTPS, why HTTPS helps.
	/// </summary>
	internal static string Joining(NetworkProfile profile, string? link, int port, bool https)
	{
		var join = "Devices can join at " + link;
		if (profile.Category != NetworkCategory.Public)
			return Lead(profile) + join;
		return Lead(profile) + $"Allowed (devices reach only Audio Mirror’s port {port})" + Separator + join
			+ (https ? "" : Separator + "You can use HTTPS (encrypted traffic)\u00a0– without it, someone who can change this "
				+ "network’s traffic can change the page, and listen too.");
	}

	/// <summary>The start of the state text on a known network: its name, and its kind as Windows treats it.</summary>
	private static string Lead(NetworkProfile profile) => profile.Name + Separator + profile.Category + " network" + Separator;

	/// <summary>The link’s QR code as a picture: black modules on white, with the margin scanners need. Null without a link.</summary>
	internal static BitmapSource? ToImage(string? link)
	{
		if (link is null)
			return null;
		var modules = QrCode.Encode(link);
		var size = modules.GetLength(0);
		var side = (size + 2 * QuietModules) * ModulePixels;
		var pixels = Enumerable.Repeat((byte)255, side * side).ToArray();
		for (var y = 0; y < size; y++)
		{
			for (var x = 0; x < size; x++)
			{
				if (!modules[y, x])
					continue;
				for (var dy = 0; dy < ModulePixels; dy++)
				{
					var row = ((QuietModules + y) * ModulePixels + dy) * side;
					for (var dx = 0; dx < ModulePixels; dx++)
						pixels[row + (QuietModules + x) * ModulePixels + dx] = 0;
				}
			}
		}
		var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Gray8, null, pixels, side);
		bitmap.Freeze();
		return bitmap;
	}

	private void CheckBox_Changed(object sender, RoutedEventArgs e)
	{
		if (_loading || _settings is null)
			return;
		(_settings.Enabled, _settings.Https) = (ListenCheckBox.IsChecked == true, HttpsCheckBox.IsChecked == true);
		SettingsChanged?.Invoke(this, EventArgs.Empty);
	}

	private void AddressBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_loading || _settings is null || AddressBox.SelectedItem is not string address || address == _settings.Address)
			return;
		_settings.Address = address;
		SettingsChanged?.Invoke(this, EventArgs.Empty);
	}

	private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_loading || CategoryBox.SelectedItem is not NetworkCategory category)
			return;
		CategoryRequested?.Invoke(this, category);
	}

	private void AllowButton_Click(object sender, RoutedEventArgs e) => AllowRequested?.Invoke(this, EventArgs.Empty);

	private void DisallowButton_Click(object sender, RoutedEventArgs e) => DisallowRequested?.Invoke(this, EventArgs.Empty);

	/// <summary>What the key’s box holds: the password box’s dots, or the text box’s text after Show.</summary>
	private string TypedKey => _showKey ? KeyBox.Text : KeyPasswordBox.Password;

	/// <summary>
	/// Puts the key in both boxes. A key the user is typing in the box that has the focus stays while the key is still the
	/// same, as when the window shows the tab again for another reason.
	/// </summary>
	private void ShowKey(string key)
	{
		// Not only with the keyboard: it stays while the user looks something up in another program too.
		if (key == _shownKey && TypedKey != key && (KeyBox.IsFocused || KeyPasswordBox.IsFocused))
			return;
		_shownKey = key;
		PutKeyBack();
	}

	private void PutKeyBack()
	{
		KeyPasswordBox.Password = _shownKey;
		KeyBox.Text = _shownKey;
	}

	/// <summary>Shows the key as text, or as dots again. Typing in the box goes on in the other one, after what is there.</summary>
	private void ShowKeyButton_Click(object sender, RoutedEventArgs e)
	{
		var typed = TypedKey;
		var typing = KeyBox.IsKeyboardFocused || KeyPasswordBox.IsKeyboardFocused;
		_showKey = !_showKey;
		KeyPasswordBox.Password = typed;
		KeyBox.Text = typed;
		KeyBox.Visibility = _showKey ? Visibility.Visible : Visibility.Collapsed;
		KeyPasswordBox.Visibility = _showKey ? Visibility.Collapsed : Visibility.Visible;
		ShowKeyButton.Content = _showKey ? "H_ide" : "Sh_ow";
		if (!typing)
			return;
		if (_showKey)
		{
			KeyBox.Focus();
			KeyBox.CaretIndex = typed.Length;
		}
		else
		{
			KeyPasswordBox.Focus();
			EditingCommands.MoveToLineEnd.Execute(null, KeyPasswordBox);
		}
	}

	/// <summary>Enter uses the typed key, or says why it cannot be one and keeps it to be finished; Escape puts the current key back.</summary>
	private void KeyBox_KeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Enter && e.Key != Key.Escape)
			return;
		e.Handled = true;
		if (e.Key == Key.Escape)
			PutKeyBack();
		else
			UseTypedKey(leaving: false);
	}

	/// <summary>
	/// Leaving the box uses the typed key, as Enter does. Not when the focus goes to the other box, as Show swaps them (Show
	/// itself never takes the focus), or to another program: the typing goes on there, or waits.
	/// </summary>
	private void KeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
	{
		if (e.NewFocus is null || e.NewFocus == KeyBox || e.NewFocus == KeyPasswordBox)
			return;
		UseTypedKey(leaving: true);
	}

	/// <summary>
	/// Asks the window to use the typed key, once it is one and not the current key. Otherwise says why; a key that cannot be
	/// used stays to be finished while the box has the focus, and the current key comes back when the user leaves it.
	/// </summary>
	private void UseTypedKey(bool leaving)
	{
		var typed = TypedKey;
		if (ListenerKeys.Normalize(typed) == ListenerKeys.Normalize(_shownKey))
		{
			PutKeyBack();
			return;
		}
		var key = ListenerKeys.ParseTyped(typed, out var problem);
		if (key is not null)
		{
			KeyRequested?.Invoke(this, key);
			return;
		}
		if (leaving)
			PutKeyBack();
		KeyProblem?.Invoke(this, leaving ? problem + " The key in use is unchanged." : problem!);
	}

	private void KeyBox_Changed(object sender, RoutedEventArgs e) => ShowStrength(TypedKey);

	/// <summary>Shows how hard the key in the box is to guess: a bar that fills from red to green, and a word for it.</summary>
	private void ShowStrength(string key)
	{
		var bits = ListenerKeys.Strength(key);
		var tooShort = ListenerKeys.Normalize(key).Length < ListenerKeys.ShortestKey;
		var (word, colour) = key.Length == 0 ? ("", "ColorRecord")
			: tooShort ? ("Too short", "ColorRecord")
			: bits < ListenerKeys.FairBits ? ("Weak", "ColorRecord")
			: bits < ListenerKeys.StrongBits ? ("Fair", "ColorOver")
			: ("Strong", "ColorActive");
		// A sliver of red even for the weakest, so the bar never looks empty while there is a key.
		StrengthBar.Value = key.Length == 0 ? 0 : Math.Max(0.05, Math.Min(1, bits / 100));
		StrengthBar.SetResourceReference(ForegroundProperty, colour);
		StrengthText.Text = word;
	}

	private void NewKeyButton_Click(object sender, RoutedEventArgs e) => KeyRequested?.Invoke(this, null);
}
