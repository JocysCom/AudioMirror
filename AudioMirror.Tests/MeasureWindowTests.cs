using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// The microphones in the lag window, on a Windows made up for the test: the window is never shown, nothing plays or records,
/// and this PC’s own default recording device and effects are never touched.
/// </summary>
[TestClass]
public class MeasureWindowTests
{
	private const string BuiltIn = "built-in";
	private const string Usb = "USB";

	/// <summary>The measured headset’s own microphone, which the window does not list.</summary>
	private const string Own = "headset’s own";

	private readonly FakeWindows _windows = new();
	private readonly List<RecordingDevice> _microphones = new();
	private MeasureWindow _window = null!;
	private Exception? _problem;

	/// <summary>The built-in microphone and a USB one are connected, and the headset’s own is the default. All have their effects on.</summary>
	[TestInitialize]
	public void Initialize()
	{
		Connect(BuiltIn);
		Connect(Usb);
		_windows.Connected.Add(Own);
		_windows.Effects[Own] = true;
		foreach (var kind in new[] { DefaultKind.Recording, DefaultKind.RecordingCommunication })
			_windows.Choose(kind, Own);
	}

	[TestMethod]
	public void SelectsTheDefaultMicrophone() => TestApp.Run(() =>
	{
		_windows.Choose(DefaultKind.Recording, Usb);
		var changes = _windows.Changes;
		Open();
		AssertMicrophones(Usb, Usb);
		_window.ShowMicrophones();
		_window.Close();
		Assert.AreEqual(changes, _windows.Changes, "It was the default already, so there was nothing to change or give back.");
	});

	[TestMethod]
	public void TheMicrophoneSelectedIsTheDefaultUntilTheWindowCloses() => TestApp.Run(() =>
	{
		Open();
		AssertMicrophones(BuiltIn, BuiltIn);
		Select(Usb);
		AssertMicrophones(Usb, Usb);
		_window.ShowMicrophones();
		AssertMicrophones(Usb, Usb);
		Assert.AreEqual(Own, _windows.GetDefaultId(DefaultKind.RecordingCommunication), "Calls keep their microphone.");
		_window.Close();
		Assert.AreEqual(Own, _windows.GetDefaultId(DefaultKind.Recording));
	});

	[TestMethod]
	public void ADisabledMicrophoneIsTheDefaultOnlyOnceItIsEnabled() => TestApp.Run(() =>
	{
		Connect(Usb, enabled: false);
		Open();
		Select(Usb);
		AssertMicrophones(Usb, BuiltIn);
		_window.ShowMicrophones();
		AssertMicrophones(Usb, BuiltIn);
		// Enabled in Windows’ settings meanwhile.
		Connect(Usb);
		_window.ShowMicrophones();
		AssertMicrophones(Usb, Usb);
		_window.Close();
		Assert.AreEqual(Own, _windows.GetDefaultId(DefaultKind.Recording));
	});

	/// <summary>One connected is listed, and selected once Windows makes it the default; unplugged, it leaves the next default.</summary>
	[TestMethod]
	public void FollowsTheMicrophonesAsTheyComeAndGo() => TestApp.Run(() =>
	{
		const string added = "added";
		Open();
		Connect(added);
		_window.ShowMicrophones();
		AssertMicrophones(BuiltIn, BuiltIn);
		CollectionAssert.AreEqual(new[] { BuiltIn, Usb, added }, _window.MicrophoneList.Items.Cast<RecordingDevice>().Select(m => m.Id).ToArray());
		_windows.Choose(DefaultKind.Recording, added);
		_window.ShowMicrophones();
		AssertMicrophones(added, added);
		Disconnect(added);
		_window.ShowMicrophones();
		AssertMicrophones(BuiltIn, BuiltIn);
		Connect(added);
		_window.ShowMicrophones();
		AssertMicrophones(added, added);
		// Windows’ audio service restarts, as after a driver update: the list stays as it is.
		_problem = new COMException("The audio service is not running.", unchecked((int)0x88890010));
		_window.ShowMicrophones();
		AssertMicrophones(added, added);
		_window.Close();
	});

	/// <summary>Each microphone has its effects off only while it is selected, and the window is open.</summary>
	[TestMethod]
	public void OnlyTheMicrophoneSelectedHasItsEffectsOff() => TestApp.Run(() =>
	{
		Open();
		AssertEffects(Usb, Own);
		Assert.AreEqual(false, _window.EffectsCheckBox.IsChecked);
		Select(Usb);
		AssertEffects(BuiltIn, Own);
		Assert.AreEqual(false, _window.EffectsCheckBox.IsChecked);
		// On to compare, and off again: what they were before the window opened still counts.
		TickEffects(true);
		AssertEffects(BuiltIn, Usb, Own);
		TickEffects(false);
		AssertEffects(BuiltIn, Own);
		_window.Close();
		AssertEffects(BuiltIn, Usb, Own);
	});

	[TestMethod]
	public void EffectsOffInWindowsStayOff() => TestApp.Run(() =>
	{
		_windows.Effects[BuiltIn] = false;
		Open();
		_window.Close();
		AssertEffects(Usb, Own);
		Assert.AreEqual(0, _windows.EffectsChanges, "They were off already, so there was nothing to change or give back.");
	});

	/// <summary>The check box turns them on to compare: they stay on while the microphone is selected, and go off again after.</summary>
	[TestMethod]
	public void EffectsTurnedOnToCompareGoOffAgain() => TestApp.Run(() =>
	{
		const string added = "added";
		_windows.Effects[BuiltIn] = false;
		Open();
		TickEffects(true);
		AssertEffects(BuiltIn, Usb, Own);
		// The list is filled afresh, and the same microphone selected again.
		Connect(added);
		_window.ShowMicrophones();
		AssertMicrophones(BuiltIn, BuiltIn);
		AssertEffects(BuiltIn, Usb, Own, added);
		Assert.AreEqual(true, _window.EffectsCheckBox.IsChecked);
		_window.Close();
		AssertEffects(Usb, Own, added);
	});

	[TestMethod]
	public void MeasuresOnlyWithAMicrophone() => TestApp.Run(() =>
	{
		Disconnect(BuiltIn);
		Disconnect(Usb);
		Open();
		AssertMicrophones(null, Own);
		Assert.IsFalse(_window.MeasureButton.IsEnabled);
		Assert.AreEqual("No microphone found: connect one, or measure by eye and ear.", _window.MessageText.Text);
		Connect(Usb);
		_window.ShowMicrophones();
		AssertMicrophones(Usb, Usb);
		Assert.IsTrue(_window.MeasureButton.IsEnabled);
		Assert.AreEqual("", _window.MessageText.Text);
		_window.Close();
		Assert.AreEqual(Own, _windows.GetDefaultId(DefaultKind.Recording));
	});

	/// <summary>The log gets what each measurement gave, with its microphone: here Windows knows none by the made-up ID.</summary>
	[TestMethod]
	public void TellsWhatAMeasurementGave() => TestApp.Run(() =>
	{
		Open();
		var outcomes = new List<string>();
		_window.Measured += (s, outcome) => outcomes.Add(outcome);
		_window.MeasureButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		// It records on another thread.
		for (var i = 0; i < 100 && outcomes.Count == 0; i++)
		{
			Thread.Sleep(20);
			TestApp.Pump();
		}
		StringAssert.StartsWith(outcomes.Single(), $"with ‘{BuiltIn}’: The microphone did not record: ");
		_window.Close();
	});

	/// <summary>As one saved by an older version, or typed in the settings file.</summary>
	[TestMethod]
	[DataRow(1, "3")]
	[DataRow(50, "20")]
	public void OffersOnlyAsManyChirpsAsCanMeasure(int saved, string shown) => TestApp.Run(() =>
	{
		Open(saved);
		Assert.AreEqual(shown, _window.ChirpCountBox.Text);
		_window.Close();
	});

	private void Open(int chirps = LagMeter.DefaultChirps)
	{
		var settings = new AppSettings { ChirpCount = chirps };
		var defaults = new DefaultDevices(settings, _windows, () => { });
		var item = new DeviceItem("headset", "Headset", DeviceStatus.Enabled, 0);
		_window = new MeasureWindow(item, _ => throw new InvalidOperationException("Nothing plays in these tests."), FindMicrophones,
			defaults, settings);
	}

	/// <summary>Each look gives new objects, as Audio Mirror’s own does.</summary>
	private IReadOnlyList<RecordingDevice> FindMicrophones()
		=> _problem is null ? _microphones.Select(m => new RecordingDevice(m.Id, m.Name, null, m.IsEnabled)).ToList() : throw _problem;

	/// <summary>Connects a microphone, or changes the state of one connected.</summary>
	private void Connect(string id, bool enabled = true)
	{
		var microphone = new RecordingDevice(id, id, null, enabled);
		var index = _microphones.FindIndex(m => m.Id == id);
		if (index < 0)
			_microphones.Add(microphone);
		else
			_microphones[index] = microphone;
		if (enabled)
			_windows.Connected.Add(id);
		else
			_windows.Connected.Remove(id);
		if (!_windows.Effects.ContainsKey(id))
			_windows.Effects[id] = true;
	}

	private void Disconnect(string id)
	{
		_microphones.RemoveAll(m => m.Id == id);
		_windows.Connected.Remove(id);
	}

	/// <summary>Selects a microphone, as a click on it does.</summary>
	private void Select(string id)
		=> _window.MicrophoneList.SelectedItem = _window.MicrophoneList.Items.Cast<RecordingDevice>().Single(m => m.Id == id);

	/// <summary>Ticks the check box or clears it, as a click does, and a screen reader without one.</summary>
	private void TickEffects(bool on) => _window.EffectsCheckBox.IsChecked = on;

	private void AssertMicrophones(string? selected, string? windowsDefault)
	{
		Assert.AreEqual(selected, (_window.MicrophoneList.SelectedItem as RecordingDevice)?.Id, "The microphone selected.");
		Assert.AreEqual(windowsDefault, _windows.GetDefaultId(DefaultKind.Recording), "Windows’ default recording device.");
	}

	/// <summary>Checks that these microphones have their effects on, and no other.</summary>
	private void AssertEffects(params string[] on)
		=> CollectionAssert.AreEquivalent(on, _windows.Effects.Where(e => e.Value).Select(e => e.Key).ToArray());
}
