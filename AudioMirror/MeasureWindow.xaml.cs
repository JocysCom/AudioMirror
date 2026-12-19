using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror;

/// <summary>
/// Measures one device’s or listener’s lag in either of two ways: a microphone hears chirps it plays, or the user moves a slider
/// until a dot on the screen flashes as each beep is heard. It alone plays these sounds, and they reach it as any sound does:
/// the lag is the one in use.
/// </summary>
public partial class MeasureWindow : Window
{
	/// <summary>How long the dot stays lit for each beep.</summary>
	private const long FlashTime = 100 * CoreAudio.REFTIMES_PER_MILLISEC;

	private const string NoMicrophone = "No microphone found: connect one, or measure by eye and ear.";

	private readonly Func<Pulse, PulsePlayer> _play;
	private readonly Func<IReadOnlyList<RecordingDevice>> _findMicrophones;
	private readonly DefaultDevices _defaults;

	/// <summary>
	/// Looks for microphones connected, removed, enabled or disabled while the window is open, and for a change of their effects.
	/// </summary>
	private readonly DispatcherTimer _microphoneTimer;

	private readonly AppSettings _settings;
	private PulsePlayer? _beeps;

	/// <summary>The measurement under way, for the window to stop it as it closes; null when there is none.</summary>
	private CancellationTokenSource? _measurement;

	/// <summary>Windows’ default recording device, as last seen or set here.</summary>
	private string? _defaultId;

	/// <summary>The microphone whose effects were turned off as it was selected; null before any is.</summary>
	private string? _effectsOffId;

	/// <summary>The microphone switched on for the measurement under way, to switch off again; null when none is.</summary>
	private RecordingDevice? _switchedOn;

	/// <param name="item">The device or listener to measure.</param>
	/// <param name="play">Plays pulses on the device or listener, and tells when it is due to play each.</param>
	/// <param name="findMicrophones">Finds the microphones to measure with, the best first.</param>
	/// <param name="defaults">
	/// Makes the microphone selected Windows’ default recording device, with its effects off, while the window is open.
	/// </param>
	/// <param name="settings">
	/// The settings, where a microphone switched on for a measurement is kept until it is switched off, and the number of chirps.
	/// </param>
	internal MeasureWindow(DeviceItem item, Func<Pulse, PulsePlayer> play, Func<IReadOnlyList<RecordingDevice>> findMicrophones,
		DefaultDevices defaults, AppSettings settings)
	{
		InitializeComponent();
		AppTheme.Attach(this);
		_play = play;
		_findMicrophones = findMicrophones;
		_defaults = defaults;
		_settings = settings;
		Title = $"Lag of {item.Name}";
		LagSlider.Maximum = LagAlignment.MostLagMilliseconds;
		LagSlider.Value = item.LagMilliseconds ?? 0;
		ChirpCountBox.Text = KeepChirpCount(settings.ChirpCount).ToString();
		ShowMicrophones();
		_microphoneTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
		_microphoneTimer.Tick += (s, e) =>
		{
			ShowMicrophones();
			ShowEffects();
		};
		_microphoneTimer.Start();
	}

	/// <summary>
	/// Lists the microphones as they are now, unless one is measuring. The one selected stays selected while it is listed, until
	/// Windows takes another default, as when a microphone is connected or its own settings are changed: then that one is.
	/// </summary>
	internal void ShowMicrophones()
	{
		if (_measurement is not null)
			return;
		var shown = MicrophoneList.ItemsSource as IReadOnlyList<RecordingDevice> ?? Array.Empty<RecordingDevice>();
		var (microphones, defaultId) = (shown, _defaultId);
		try
		{
			(microphones, defaultId) = (_findMicrophones(), _defaults.RecordingId);
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			// As when one is removed while Windows lists them: the next look finds the others.
		}
		var selectedId = (MicrophoneList.SelectedItem as RecordingDevice)?.Id;
		var anotherDefault = defaultId != _defaultId;
		_defaultId = defaultId;
		if (shown.SequenceEqual(microphones))
			microphones = shown;
		else
			MicrophoneList.ItemsSource = microphones;
		MicrophoneList.SelectedItem = (anotherDefault ? Find(defaultId) : null) ?? Find(selectedId) ?? Find(defaultId) ?? microphones.FirstOrDefault();
		// Windows’ new default may be one not listed, as the measured headset’s own microphone.
		if (anotherDefault)
			MakeDefault();
		MeasureButton.IsEnabled = microphones.Count > 0;
		if (microphones.Count == 0)
			MessageText.Text = NoMicrophone;
		else if (MessageText.Text == NoMicrophone)
			MessageText.Text = "";

		RecordingDevice? Find(string? id) => microphones.FirstOrDefault(m => m.Id == id);
	}

	/// <summary>The full name shows on a tooltip only while the list cuts it short.</summary>
	private void NameText_ToolTipOpening(object sender, ToolTipEventArgs e)
		=> e.Handled = sender is TextBlock block && !MainWindow.IsCutShort(block);

	private void MicrophoneList_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (MicrophoneList.SelectedItem is { } selected)
			MicrophoneList.ScrollIntoView(selected);
		MakeDefault();
		TurnEffectsOff();
		ShowEffects();
	}

	/// <summary>Makes the microphone selected Windows’ default recording device, unless it is disabled: a default has to be on.</summary>
	private void MakeDefault()
	{
		if (MicrophoneList.SelectedItem is not RecordingDevice { IsEnabled: true } microphone || microphone.Id == _defaultId)
			return;
		try
		{
			_defaults.SetMicrophone(microphone.Id);
			_defaultId = microphone.Id;
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			MessageText.Text = $"Windows did not make ‘{microphone.Name}’ its default recording device: {AudioDevices.Explain(ex)}";
		}
	}

	/// <summary>
	/// Shows whether the selected microphone’s effects are on, as Windows has them: its own sound settings can change them too.
	/// </summary>
	private void ShowEffects()
	{
		try
		{
			EffectsCheckBox.IsChecked = MicrophoneList.SelectedItem is RecordingDevice microphone && _defaults.GetEffects(microphone.Id);
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			// Unplugged since it was listed: the next look takes it off the list.
		}
	}

	/// <summary>
	/// Turns off the effects of a microphone just selected, as they can remove or delay the chirps, and gives the one selected
	/// before it its own back. Not again while it stays selected: the check box can turn them on.
	/// </summary>
	private void TurnEffectsOff()
	{
		if (MicrophoneList.SelectedItem is not RecordingDevice microphone || microphone.Id == _effectsOffId)
			return;
		_effectsOffId = microphone.Id;
		_defaults.GiveBackEffects();
		SetEffects(microphone, false);
	}

	/// <summary>Sets the effects as the user ticks the box. As it shows a change made in Windows, nothing is left to set.</summary>
	private void EffectsCheckBox_Changed(object sender, RoutedEventArgs e)
	{
		if (MicrophoneList.SelectedItem is not RecordingDevice microphone)
			return;
		SetEffects(microphone, EffectsCheckBox.IsChecked == true);
		ShowEffects();
	}

	/// <summary>Turns a microphone’s effects on or off in Windows, until another one is selected or the window closes.</summary>
	private void SetEffects(RecordingDevice microphone, bool on)
	{
		try
		{
			_defaults.SetEffects(microphone.Id, on);
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			MessageText.Text = $"Windows did not change the effects of ‘{microphone.Name}’: {AudioDevices.Explain(ex)}";
		}
	}

	/// <summary>The lag chosen, in milliseconds.</summary>
	public int Lag => (int)Math.Round(LagSlider.Value);

	/// <summary>A measurement ended: the microphone, and what it gave or why it gave nothing, for the log.</summary>
	internal event EventHandler<string>? Measured;

	private async void MeasureButton_Click(object sender, RoutedEventArgs e)
	{
		if (MicrophoneList.SelectedItem is not RecordingDevice microphone)
			return;
		var count = ReadChirpCount();
		BeepCheckBox.IsChecked = false;
		SetMeasuring(true);
		MessageText.Text = "Measuring…";
		var outcome = "";
		using var measuring = new CancellationTokenSource();
		_measurement = measuring;
		try
		{
			if (!microphone.IsEnabled)
			{
				SwitchOn(microphone);
				await WaitUntilEnabled(microphone.Id, measuring.Token);
			}
			var lags = await Task.Run(() => LagMeter.Measure(_play, microphone.Id, count, measuring.Token));
			var lag = LagMeter.Median(lags);
			// Not for a longer one: the slider would stop at its end, and Save would keep a lag the device does not have.
			var tooLong = lag > LagSlider.Maximum;
			if (!tooLong)
				LagSlider.Value = lag;
			// Each chirp’s lag in the order played, and a dash for one missed: a device starting up misses the first ones.
			var each = string.Join(", ", lags.Select(l => l is { } ms ? ms.ToString("0") : "\u2013"));
			outcome = $"Measured: {lag:0}\u00a0ms, from {lags.Count(l => l is not null)} of {count} chirps heard ({each}\u00a0ms).";
			MessageText.Text = outcome + (tooLong ? $" That is longer than the {LagSlider.Maximum:0}\u00a0ms that Audio Mirror lines up."
				: " Check it by eye and ear if you like, then save it.");
		}
		catch (OperationCanceledException)
		{
			// The window was closed.
		}
		catch (LagException ex)
		{
			MessageText.Text = outcome = ex.Message;
		}
		catch (UnauthorizedAccessException)
		{
			// Windows’ privacy settings refused the recording: the panel says so, with the button to change them.
			outcome = "Windows does not let desktop apps use the microphone.";
			MessageText.Text = "";
			PrivacyPanel.Visibility = Visibility.Visible;
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			MessageText.Text = outcome = $"The microphone did not record: {AudioDevices.Explain(ex)}";
		}
		finally
		{
			SwitchOff();
			_measurement = null;
			SetMeasuring(false);
		}
		if (outcome.Length > 0)
			Measured?.Invoke(this, $"with ‘{microphone.Name}’: {outcome}");
	}

	/// <summary>Enter in the box measures with the number typed: elsewhere in the window it presses ‘Save’.</summary>
	private void ChirpCountBox_KeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Enter)
			return;
		e.Handled = true;
		if (MeasureButton.IsEnabled)
			MeasureButton_Click(sender, e);
	}

	/// <summary>
	/// The number of chirps to play: the one in the box, kept within what a measurement plays, which the box then shows and the
	/// settings keep.
	/// </summary>
	private int ReadChirpCount()
	{
		var count = KeepChirpCount(int.TryParse(ChirpCountBox.Text, out var typed) ? typed : _settings.ChirpCount);
		ChirpCountBox.Text = count.ToString();
		if (count != _settings.ChirpCount)
		{
			_settings.ChirpCount = count;
			// Left unsaved, the next window only starts with the number before.
			_settings.TrySave();
		}
		return count;
	}

	/// <summary>A number of chirps from <see cref="LagMeter.LeastChirps"/> to <see cref="LagMeter.MostChirps"/>.</summary>
	private static int KeepChirpCount(int count) => Math.Max(LagMeter.LeastChirps, Math.Min(LagMeter.MostChirps, count));

	/// <summary>Waits for Windows to switch the microphone on, which takes a moment.</summary>
	private static async Task WaitUntilEnabled(string id, CancellationToken cancel)
	{
		for (var i = 0; i < 50; i++)
		{
			await Task.Delay(100, cancel);
			if (AudioDevices.GetRecordingDevices().Any(r => r.Id == id && r.IsEnabled))
				return;
		}
		throw new LagException("Windows did not switch the microphone on.");
	}

	/// <summary>
	/// Switches a disabled microphone on for the measurement. It is saved in the settings first, so that if Audio Mirror ends
	/// before switching it off again, as in a crash, its next start does: see <see cref="SwitchOffLeftOn"/>.
	/// </summary>
	private void SwitchOn(RecordingDevice microphone)
	{
		// The settings keep one: another that Windows refused to switch off before gets its next chance now.
		SwitchOffLeftOn(_settings);
		_settings.MicrophoneSwitchedOn = microphone.Id;
		if (_settings.TrySave() is { } problem)
		{
			_settings.MicrophoneSwitchedOn = null;
			throw new LagException($"The microphone was not switched on, as the settings could not be saved: {problem}");
		}
		_switchedOn = microphone;
		AudioDevices.SetEnabled(microphone.Id, true);
	}

	/// <summary>
	/// Switches the microphone switched on for the measurement off again, and forgets it once Windows has. If Windows refuses,
	/// the settings keep it, for the next start to try again.
	/// </summary>
	private void SwitchOff()
	{
		if (_switchedOn is not { } microphone)
			return;
		_switchedOn = null;
		try
		{
			AudioDevices.SetEnabled(microphone.Id, false);
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			MessageText.Text += $" Windows did not switch ‘{microphone.Name}’ off again: {AudioDevices.Explain(ex)}";
			return;
		}
		_settings.MicrophoneSwitchedOn = null;
		if (_settings.TrySave() is { } problem)
			MessageText.Text += $" Settings not saved: {problem}";
	}

	/// <summary>
	/// Switches off a microphone that a measurement switched on and Audio Mirror never switched off again, as when it crashed
	/// mid-measurement; called when Audio Mirror starts. One not connected now, or while Windows’ audio is not ready, as just
	/// after signing in, is left for a later start.
	/// </summary>
	/// <returns>What was switched off, for the window to show; null when nothing was.</returns>
	internal static string? SwitchOffLeftOn(AppSettings settings)
	{
		if (settings.MicrophoneSwitchedOn is not { } id)
			return null;
		try
		{
			if (AudioDevices.GetRecordingDevices().FirstOrDefault(r => r.Id == id) is not { } microphone)
				return null;
			if (microphone.IsEnabled)
				AudioDevices.SetEnabled(id, false);
			settings.MicrophoneSwitchedOn = null;
			// Left unsaved, it only makes the next start find the microphone already off.
			settings.TrySave();
			return microphone.IsEnabled
				? $"‘{microphone.Name}’ switched off again: a lag measurement switched it on, and Audio Mirror ended before switching it off."
				: null;
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			return null;
		}
	}

	private void SetMeasuring(bool measuring)
	{
		MeasureButton.IsEnabled = !measuring && MicrophoneList.Items.Count > 0;
		MicrophoneList.IsEnabled = !measuring;
		ChirpCountBox.IsEnabled = !measuring;
		BeepCheckBox.IsEnabled = !measuring;
		LagSlider.IsEnabled = !measuring;
		SaveButton.IsEnabled = !measuring;
	}

	private void BeepCheckBox_Checked(object sender, RoutedEventArgs e)
	{
		_beeps = _play(Pulse.Beep);
		// Called before each frame the screen shows.
		CompositionTarget.Rendering += Flash;
	}

	private void BeepCheckBox_Unchecked(object sender, RoutedEventArgs e) => StopBeeps();

	private void StopBeeps()
	{
		CompositionTarget.Rendering -= Flash;
		_beeps?.Dispose();
		_beeps = null;
		FlashDot.Visibility = Visibility.Hidden;
	}

	/// <summary>Lights the dot for each beep, the slider’s lag after the device or listener is due to play it.</summary>
	private void Flash(object? sender, EventArgs e)
	{
		if (_beeps is null)
			return;
		if (_beeps.Problem is { } problem)
		{
			MessageText.Text = problem;
			BeepCheckBox.IsChecked = false;
			return;
		}
		var lit = false;
		if (_beeps.TimeOf(0) is { } first)
		{
			// The time whose beep the dot shows now.
			var shown = PulsePlayer.Now() - Lag * CoreAudio.REFTIMES_PER_MILLISEC;
			var index = (int)Math.Floor((shown - first) / (double)Pulse.Beep.IntervalTime);
			lit = index >= 0 && _beeps.TimeOf(index) is { } start && shown >= start && shown - start < FlashTime;
		}
		FlashDot.Visibility = lit ? Visibility.Visible : Visibility.Hidden;
	}

	/// <summary>Opens the page of Windows’ settings where desktop apps are let use the microphone.</summary>
	private void PrivacyButton_Click(object sender, RoutedEventArgs e)
		=> Process.Start("ms-settings:privacy-microphone")?.Dispose();

	private void SaveButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;

	/// <summary>
	/// Shows whether Windows lets desktop apps use the microphone: when the window opens, and on returning from Windows’ settings.
	/// </summary>
	protected override void OnActivated(EventArgs e)
	{
		base.OnActivated(e);
		PrivacyPanel.Visibility = AudioDevices.DesktopAppsMayRecord() ? Visibility.Collapsed : Visibility.Visible;
	}

	/// <summary>A letter presses no button without Alt, as in the main window: here one would save the lag, or start to measure.</summary>
	protected override void OnTextInput(TextCompositionEventArgs e)
	{
		base.OnTextInput(e);
		e.Handled |= e.Text.Length > 0;
	}

	protected override void OnClosed(EventArgs e)
	{
		_microphoneTimer.Stop();
		StopBeeps();
		_measurement?.Cancel();
		// At once: when Audio Mirror is exiting, the measurement’s own clean-up never runs.
		SwitchOff();
		_defaults.GiveBackEffects();
		_defaults.GiveBackMicrophone();
		base.OnClosed(e);
	}
}
