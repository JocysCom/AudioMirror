using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Windows’ default devices while Audio Mirror starts, runs and closes, played through on a Windows made up for the test: this
/// PC’s own defaults are never touched.
/// </summary>
[TestClass]
public class DefaultDevicesTests
{
	private const string Speakers = "speakers";
	private const string Headset = "headset";
	private const string Cable = "cable";
	private const string Earbuds = "earbuds";
	private const string Microphone = "microphone";
	private const string HeadsetMicrophone = "headset microphone";

	private readonly AppSettings _settings = new();
	private readonly FakeWindows _windows = new();
	private DefaultDevices _defaults = null!;
	private int _saves;

	/// <summary>Sound plays on the speakers, calls on the headset, and the headset’s microphone records. The earbuds are off.</summary>
	[TestInitialize]
	public void Initialize()
	{
		_windows.Connected.UnionWith(new[] { Speakers, Headset, Cable, Microphone, HeadsetMicrophone });
		foreach (var id in new[] { Earbuds, Cable, Headset, Speakers })
			_windows.Choose(DefaultKind.Playback, id);
		foreach (var id in new[] { Earbuds, Cable, Speakers, Headset })
			_windows.Choose(DefaultKind.PlaybackCommunication, id);
		foreach (var kind in new[] { DefaultKind.Recording, DefaultKind.RecordingCommunication })
			foreach (var id in new[] { Microphone, HeadsetMicrophone })
				_windows.Choose(kind, id);
		Start();
	}

	[TestMethod]
	public void ClosingGivesWindowsItsDefaultsBack()
	{
		_defaults.SetSource(Cable);
		AssertDefaults(Cable, Cable, HeadsetMicrophone);
		Assert.AreEqual(Speakers, _defaults.GetIdAfterClosing(DefaultKind.Playback), "The check box names what Windows gets back.");
		Assert.AreEqual(Headset, _defaults.GetIdAfterClosing(DefaultKind.PlaybackCommunication));
		// Another source, and even another default chosen in Windows, change nothing about that.
		_defaults.SetSource(Headset);
		_windows.Choose(DefaultKind.Playback, Cable);
		_windows.Choose(DefaultKind.Recording, Microphone);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	[TestMethod]
	public void EachStartMakesTheSourceTheDefaultAgain()
	{
		_defaults.SetSource(Cable);
		for (var i = 0; i < 2; i++)
		{
			_defaults.GiveBack();
			AssertDefaults(Speakers, Headset, HeadsetMicrophone);
			Start();
			AssertDefaults(Cable, Cable, HeadsetMicrophone);
		}
		_defaults.GiveBack();
		// Windows’ own default, chosen while Audio Mirror is closed, is the one it gets back from then on.
		_windows.Choose(DefaultKind.Playback, Headset);
		Start();
		AssertDefaults(Cable, Cable, HeadsetMicrophone);
		_defaults.GiveBack();
		AssertDefaults(Headset, Headset, HeadsetMicrophone);
	}

	/// <summary>The source chosen in Windows while Audio Mirror runs, or another device for calls, is there at the next start too.</summary>
	[TestMethod]
	public void EachStartHasWhatWasChosenInWindows()
	{
		_defaults.SetSource(Cable);
		_windows.Choose(DefaultKind.PlaybackCommunication, Headset);
		Restart();
		AssertDefaults(Cable, Headset, HeadsetMicrophone);
		_windows.Choose(DefaultKind.Playback, Headset);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		Start();
		AssertDefaults(Headset, Headset, HeadsetMicrophone);
	}

	/// <summary>Until a source is chosen, Audio Mirror uses the default Windows has, whichever that is.</summary>
	[TestMethod]
	public void WithoutASourceChosenWindowsDecides()
	{
		_defaults.GiveBack();
		_windows.Choose(DefaultKind.Playback, Cable);
		var chosen = _windows.Changes;
		Start();
		Restart();
		AssertDefaults(Cable, Headset, HeadsetMicrophone);
		Assert.IsNull(_settings.GetDefault(DefaultKind.Playback).MirrorId);
		Assert.AreEqual(chosen, _windows.Changes, "Nothing changed, so there was nothing to give back.");
	}

	[TestMethod]
	public void AnUntickedDefaultStays()
	{
		_settings.RestorePlayback = false;
		_defaults.SetSource(Cable);
		_defaults.GiveBack();
		AssertDefaults(Cable, Headset, HeadsetMicrophone);
		// The next start then uses the default Windows has.
		_windows.Choose(DefaultKind.Playback, Speakers);
		Start();
		Assert.AreEqual(Speakers, _windows.GetDefaultId(DefaultKind.Playback));
		_settings.RestorePlayback = true;
		_settings.RestoreCommunication = false;
		_settings.RestoreRecording = false;
		_defaults.SetSource(Cable);
		_windows.Choose(DefaultKind.Recording, Microphone);
		_defaults.GiveBack();
		Assert.AreEqual(Speakers, _windows.GetDefaultId(DefaultKind.Playback));
		Assert.AreEqual(Cable, _windows.GetDefaultId(DefaultKind.PlaybackCommunication));
		Assert.AreEqual(Microphone, _windows.GetDefaultId(DefaultKind.Recording));
	}

	/// <summary>The source stays the default when the device Windows had is gone, which Windows gets back once it can have it.</summary>
	[TestMethod]
	public void ADeviceNoLongerConnectedLeavesTheSource()
	{
		_defaults.SetSource(Cable);
		_windows.Connected.Remove(Speakers);
		Assert.AreEqual(Cable, _defaults.GetIdAfterClosing(DefaultKind.Playback), "The check box names what Windows really gets.");
		_defaults.GiveBack();
		AssertDefaults(Cable, Headset, HeadsetMicrophone);
		Start();
		_windows.Connected.Add(Speakers);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	/// <summary>Windows refuses a device unplugged in that moment: Audio Mirror still closes, and gives it back the next time.</summary>
	[TestMethod]
	public void AnErrorFromWindowsDoesNotStopTheClosing()
	{
		_defaults.SetSource(Cable);
		_windows.Refuses = true;
		_defaults.GiveBack();
		Assert.AreEqual(Cable, _windows.GetDefaultId(DefaultKind.Playback));
		_windows.Refuses = false;
		Restart();
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	[TestMethod]
	public void ACrashDoesNotLoseWhatWindowsGetsBack()
	{
		_defaults.SetSource(Cable);
		Start();
		AssertDefaults(Cable, Cable, HeadsetMicrophone);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		// Unless another device was chosen in Windows since the crash: Windows gets that one back.
		Start();
		_windows.Choose(DefaultKind.Playback, Headset);
		Start();
		AssertDefaults(Cable, Cable, HeadsetMicrophone);
		_defaults.GiveBack();
		AssertDefaults(Headset, Headset, HeadsetMicrophone);
	}

	/// <summary>
	/// Switched off before Audio Mirror closes, the source does not come back as the default when it is next switched on, but
	/// does when Audio Mirror starts.
	/// </summary>
	[TestMethod]
	public void TheSourceSwitchedOffComesBackOnlyWithAudioMirror()
	{
		_windows.Connected.Add(Earbuds);
		_defaults.SetSource(Earbuds);
		_windows.Connected.Remove(Earbuds);
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		_defaults.GiveBack();
		_windows.Connected.Add(Earbuds);
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		Start();
		AssertDefaults(Earbuds, Earbuds, HeadsetMicrophone);
	}

	/// <summary>
	/// The source switched on after Audio Mirror started, as earbuds are when it starts with Windows, becomes the default at the
	/// check after the one that finds it.
	/// </summary>
	[TestMethod]
	public void TheSourceSwitchedOnLaterBecomesTheDefault()
	{
		_windows.Connected.Add(Earbuds);
		_defaults.SetSource(Earbuds);
		_defaults.GiveBack();
		_windows.Connected.Remove(Earbuds);
		Start();
		Assert.IsFalse(Check());
		_windows.Connected.Add(Earbuds);
		Assert.IsTrue(Check());
		Assert.AreEqual(Speakers, _windows.GetDefaultId(DefaultKind.Playback), "Windows has a moment to do it by itself.");
		Assert.IsTrue(Check());
		AssertDefaults(Earbuds, Earbuds, HeadsetMicrophone);
		Assert.IsFalse(Check());
		// Another one chosen since stays, also when the earbuds are switched off and on again.
		_windows.Choose(DefaultKind.Playback, Cable);
		_windows.Connected.Remove(Earbuds);
		Check();
		_windows.Connected.Add(Earbuds);
		Check();
		Check();
		Assert.AreEqual(Cable, _windows.GetDefaultId(DefaultKind.Playback));
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	/// <summary>
	/// Earbuds that are Windows’ own default whenever they are on: it goes back to them by itself, which is no change to undo.
	/// </summary>
	[TestMethod]
	public void LeavesWindowsTheDeviceItWentBackTo()
	{
		foreach (var kind in new[] { DefaultKind.Playback, DefaultKind.PlaybackCommunication })
			_windows.Choose(kind, Earbuds);
		Start();
		var chosen = _windows.Changes;
		_windows.Connected.Add(Earbuds);
		Check();
		Check();
		AssertDefaults(Earbuds, Earbuds, HeadsetMicrophone);
		Assert.AreEqual(Earbuds, _defaults.GetIdAfterClosing(DefaultKind.Playback));
		_defaults.GiveBack();
		AssertDefaults(Earbuds, Earbuds, HeadsetMicrophone);
		Assert.AreEqual(chosen, _windows.Changes, "Nothing changed, so there was nothing to give back.");
		// With a source chosen after that, Windows gets the earbuds back, or the speakers once the earbuds are off again.
		_defaults.SetSource(Cable);
		Assert.AreEqual(Earbuds, _defaults.GetIdAfterClosing(DefaultKind.Playback));
		_windows.Connected.Remove(Earbuds);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	/// <summary>The headset’s microphone, off and on again on the Devices tab, is the default again even when days lie between.</summary>
	[TestMethod]
	public void AMicrophoneSwitchedOnAgainIsTheDefaultAgain()
	{
		_defaults.KeepRecording();
		_windows.Connected.Remove(HeadsetMicrophone);
		Assert.AreEqual(Microphone, _defaults.GetIdAfterClosing(DefaultKind.Recording));
		Restart();
		AssertDefaults(Speakers, Headset, Microphone);
		_defaults.KeepRecording();
		_windows.Connected.Add(HeadsetMicrophone);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	/// <summary>One that Windows makes the default as it is switched on leaves the default to the one there was.</summary>
	[TestMethod]
	public void AMicrophoneSwitchedOnDoesNotStayTheDefault()
	{
		_windows.Connected.Remove(HeadsetMicrophone);
		Start();
		_defaults.KeepRecording();
		_windows.Connected.Add(HeadsetMicrophone);
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, Microphone);
	}

	/// <summary>The microphone selected in the lag window is the default only while the window is open, and calls keep theirs.</summary>
	[TestMethod]
	public void AMicrophoneMeasuredWithGivesTheDefaultBack()
	{
		_windows.Connected.Add(Earbuds);
		_defaults.SetMicrophone(Microphone);
		AssertDefaults(Speakers, Headset, Microphone);
		_defaults.SetMicrophone(Earbuds);
		AssertDefaults(Speakers, Headset, Earbuds);
		Assert.AreEqual(HeadsetMicrophone, _windows.GetDefaultId(DefaultKind.RecordingCommunication));
		// Unplugged before the window closes: Windows has gone back by itself, and stays there once it is plugged in again.
		_windows.Connected.Remove(Earbuds);
		_windows.Connected.Remove(Microphone);
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		_defaults.GiveBackMicrophone();
		_windows.Connected.UnionWith(new[] { Earbuds, Microphone });
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		// Nothing is left to give back, so one chosen in Windows from now on counts as before.
		var recording = _settings.GetDefault(DefaultKind.Recording);
		Assert.IsFalse(recording.Changed);
		Assert.IsNull(recording.MirrorId);
		var changes = _windows.Changes;
		_defaults.GiveBackMicrophone();
		Restart();
		Assert.AreEqual(changes, _windows.Changes);
	}

	/// <summary>What was kept for closing Audio Mirror, as after a microphone was switched off on the Devices tab, stays kept.</summary>
	[TestMethod]
	public void MeasuringKeepsWhatWindowsGetsBackLater()
	{
		_defaults.KeepRecording();
		_windows.Connected.Remove(HeadsetMicrophone);
		_windows.Connected.Add(Earbuds);
		AssertDefaults(Speakers, Headset, Microphone);
		_defaults.SetMicrophone(Earbuds);
		_defaults.GiveBackMicrophone();
		AssertDefaults(Speakers, Headset, Microphone);
		_windows.Connected.Add(HeadsetMicrophone);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	/// <summary>The default is given back as Audio Mirror closes when it could not be as the lag window did, or after a crash.</summary>
	[TestMethod]
	public void AMicrophoneNotGivenBackIsAtClosing()
	{
		_defaults.SetMicrophone(Microphone);
		_windows.Connected.Remove(HeadsetMicrophone);
		_defaults.GiveBackMicrophone();
		AssertDefaults(Speakers, Headset, Microphone);
		_windows.Connected.Add(HeadsetMicrophone);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
		Start();
		_defaults.SetMicrophone(Microphone);
		Start();
		AssertDefaults(Speakers, Headset, Microphone);
		_defaults.GiveBack();
		AssertDefaults(Speakers, Headset, HeadsetMicrophone);
	}

	/// <summary>
	/// A microphone’s effects go back to what they were, at the next start when Audio Mirror ended with the lag window open. What
	/// they were is in the settings file before they change.
	/// </summary>
	[TestMethod]
	public void AMicrophoneMeasuredWithGetsItsEffectsBack()
	{
		_windows.Effects[Microphone] = _windows.Effects[HeadsetMicrophone] = true;
		_windows.BeforeChange = () =>
		{
			Assert.AreEqual(1, _saves);
			Assert.AreEqual((Microphone, true), _settings.MicrophoneEffects.Select(e => (e.DeviceId, e.On)).Single());
		};
		_saves = 0;
		_defaults.SetEffects(Microphone, false);
		Assert.IsFalse(_defaults.GetEffects(Microphone));
		Assert.IsTrue(_defaults.GetEffects(HeadsetMicrophone), "Only the microphone named changes.");
		// Changed again, as with the lag window’s check box: what they were before the first change still counts.
		_defaults.SetEffects(Microphone, true);
		_defaults.SetEffects(Microphone, false);
		Start();
		Assert.IsTrue(_defaults.GetEffects(Microphone));
		Assert.AreEqual(2, _saves);
		Assert.AreEqual(0, _settings.MicrophoneEffects.Count);
	}

	/// <summary>Effects that could not be given back as the lag window closed, as while Windows’ audio restarts, are at closing.</summary>
	[TestMethod]
	public void EffectsNotGivenBackAreAtClosing()
	{
		_windows.Effects[Microphone] = false;
		_defaults.SetEffects(Microphone, true);
		_windows.Refuses = true;
		_defaults.GiveBackEffects();
		Assert.IsTrue(_defaults.GetEffects(Microphone));
		_windows.Refuses = false;
		_defaults.GiveBack();
		Assert.IsFalse(_defaults.GetEffects(Microphone));
	}

	/// <summary>What Windows gets back is in the settings file before anything changes, so not even a power cut loses it.</summary>
	[TestMethod]
	public void SavesBeforeItChangesTheDefault()
	{
		_windows.BeforeChange = () =>
		{
			Assert.AreEqual(1, _saves);
			var device = _settings.GetDefault(DefaultKind.Playback);
			Assert.IsTrue(device.Changed);
			CollectionAssert.AreEqual(new[] { Speakers }, device.WindowsIds);
		};
		_saves = 0;
		_defaults.SetSource(Cable);
		Assert.AreEqual(1, _saves);
	}

	/// <summary>Audio Mirror starts, for the first time or after a crash: with what is in the settings, and without closing first.</summary>
	private void Start() => _defaults = new DefaultDevices(_settings, _windows, () => _saves++);

	private void Restart()
	{
		_defaults.GiveBack();
		Start();
	}

	/// <summary>The check of the playback devices each second.</summary>
	private bool Check() => _defaults.TakeConnectedSource(_windows.Connected.Select(id => new PlaybackDevice(id, id, false, null)));

	private void AssertDefaults(string playback, string communication, string recording)
		=> Assert.AreEqual($"{playback}, {communication}, {recording}", $"{_windows.GetDefaultId(DefaultKind.Playback)}, "
			+ $"{_windows.GetDefaultId(DefaultKind.PlaybackCommunication)}, {_windows.GetDefaultId(DefaultKind.Recording)}");
}
