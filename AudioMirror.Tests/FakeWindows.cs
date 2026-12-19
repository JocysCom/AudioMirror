using System.Runtime.InteropServices;
using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Default devices as Windows chooses them: of the connected devices, the one last made the default. Each microphone’s effects
/// are its own.
/// </summary>
internal sealed class FakeWindows : IWindowsDefaults
{
	private readonly List<(DefaultKind Kind, string Id)> _chosen = new();

	public HashSet<string> Connected { get; } = new();

	/// <summary>How many times a default was set.</summary>
	public int Changes => _chosen.Count;

	/// <summary>Whether each microphone’s effects are on.</summary>
	public Dictionary<string, bool> Effects { get; } = new();

	/// <summary>How many times effects were turned on or off.</summary>
	public int EffectsChanges { get; private set; }

	public bool Refuses { get; set; }

	public Action? BeforeChange { get; set; }

	/// <summary>Chooses a default, as in Windows’ settings.</summary>
	public void Choose(DefaultKind kind, string id) => _chosen.Add((kind, id));

	public HashSet<string> GetConnectedIds() => new(Connected);

	public bool IsConnected(string id) => Connected.Contains(id);

	public string? GetDefaultId(DefaultKind kind) => _chosen.LastOrDefault(c => c.Kind == kind && Connected.Contains(c.Id)).Id;

	public void SetDefault(DefaultKind kind, string id)
	{
		BeforeChange?.Invoke();
		if (Refuses || !Connected.Contains(id))
			throw new COMException("Element not found.", unchecked((int)0x80070490));
		Choose(kind, id);
	}

	public bool GetEffects(string id) => Effects[id];

	public void SetEffects(string id, bool on)
	{
		BeforeChange?.Invoke();
		if (Refuses)
			throw new COMException("Element not found.", unchecked((int)0x80070490));
		Effects[id] = on;
		EffectsChanges++;
	}
}
