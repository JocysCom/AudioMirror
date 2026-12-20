using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// The changes to Windows that need an administrator. Audio Mirror starts a copy of itself with Windows’ permission (UAC) for
/// each one: the copy makes that change and ends, with no window. There are only three, and each checks what it is given:
/// <code>
/// JocysCom-AudioMirror.exe --admin-task allow {address} {network ID} {port}
/// JocysCom-AudioMirror.exe --admin-task category {address} {network ID} {Private|Public} {port}
/// JocysCom-AudioMirror.exe --admin-task absolute-volume {Off|On}
/// </code>
/// The address is the PC’s own that browsers connect to, and the network ID the network it was on when the user asked: if the PC
/// is on another network by the time Windows has asked the user, nothing changes.
/// </summary>
internal static class AdminTasks
{
	/// <summary>The first argument of a copy started for a task.</summary>
	public const string Argument = "--admin-task";

	/// <summary>What a copy ends with: the change is made.</summary>
	public const int Done = 0;

	/// <summary>What a copy ends with: the arguments are not a task.</summary>
	public const int BadArguments = 2;

	/// <summary>What a copy ends with: the address is not on that network any more, as when the PC moved meanwhile.</summary>
	public const int NotFound = 3;

	/// <summary>What a copy ends with: Windows refused the change, as when the network’s settings are managed.</summary>
	public const int Refused = 4;

	/// <summary>Windows did not start the copy, for a reason other than the user declining its question.</summary>
	public const int NotStarted = 5;

	/// <summary>Windows’ error when the user declines its question.</summary>
	private const int Cancelled = 1223;

	/// <summary>What to tell the user when a task did not make its change; null when it did.</summary>
	public static string? Problem(int? result) => result switch
	{
		Done => null,
		null => "Nothing changed: Windows’ question was declined.",
		NotFound => "Nothing changed: this PC is on another network now.",
		Refused => "Windows refused the change: it needs an administrator, or the setting is managed by an organization.",
		NotStarted => "Windows did not start the change: this account may not be allowed to approve it.",
		_ => $"Nothing changed: the change ended with code {result}.",
	};

	/// <summary>
	/// Makes the change the command line asks for: lets devices on the address’s network reach the port, or changes how Windows
	/// treats the network, as made Private its devices can reach the port too; or turns Bluetooth absolute volume off or on.
	/// </summary>
	/// <returns>Null when the command line asks for no task, as when the user starts Audio Mirror; otherwise how it ended.</returns>
	public static int? Run(string[] args)
	{
		if (args.Length == 0 || args[0] != Argument)
			return null;
		var task = args.Length > 1 ? args[1] : "";
		if (task == "absolute-volume")
			return args.Length == 3 && (args[2] == "Off" || args[2] == "On") ? SetAbsoluteVolume(args[2] == "Off") : BadArguments;
		var allow = task == "allow" && args.Length == 5;
		var change = task == "category" && args.Length == 6;
		if (!allow && !change || !IPAddress.TryParse(args[2], out var address) || !LocalNetwork.IsLocal(address)
			|| !Guid.TryParse(args[3], out var networkId)
			|| !int.TryParse(args[args.Length - 1], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
			|| port < 1 || port > ushort.MaxValue)
			return BadArguments;
		// Only Private or Public, by name: a domain’s network is its administrators’ to change.
		var category = change && args[4] == nameof(NetworkCategory.Public) ? NetworkCategory.Public : NetworkCategory.Private;
		if (change && args[4] != nameof(NetworkCategory.Private) && args[4] != nameof(NetworkCategory.Public))
			return BadArguments;
		try
		{
			var profile = NetworkProfiles.Find(address);
			if (profile is null || profile.Id != networkId)
				return NotFound;
			if (change)
			{
				NetworkProfiles.SetCategory(networkId, category);
				if (category == NetworkCategory.Public)
					return Done;
				profile.Category = category;
			}
			ListenerFirewall.AllowListening(ListenerFirewall.ProgramPath, profile.InterfaceAlias, port, profile.FirewallProfile);
			return Done;
		}
		// Windows’ “invalid argument” comes as an ArgumentException, as when an adapter went away meanwhile.
		catch (Exception ex) when (ex is UnauthorizedAccessException || ex is COMException || ex is ArgumentException
			|| ex is NetworkInformationException)
		{
			return Refused;
		}
	}

	private static int SetAbsoluteVolume(bool off)
	{
		try
		{
			Audio.AudioDevices.SetAbsoluteVolumeOff(off);
			return Done;
		}
		catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
		{
			return Refused;
		}
	}

	/// <summary>
	/// Starts a copy of Audio Mirror for the task, which Windows asks the user to permit, and waits for it, all on another
	/// thread: the window goes on while Windows asks.
	/// </summary>
	/// <param name="task">The task and its values, as <see cref="Run"/> takes them after <see cref="Argument"/>.</param>
	/// <returns>How the copy ended; null when the user declined Windows’ question.</returns>
	public static Task<int?> StartAsync(params string[] task)
		=> Task.Run(() =>
		{
			var info = new ProcessStartInfo(ListenerFirewall.ProgramPath, Argument + " " + string.Join(" ", task))
			{
				UseShellExecute = true,
				Verb = "runas",
			};
			try
			{
				using var process = Process.Start(info)!;
				process.WaitForExit();
				return (int?)process.ExitCode;
			}
			catch (Win32Exception ex)
			{
				// Declined, or refused by Windows, as when policy lets no one raise a program’s rights.
				return ex.NativeErrorCode == Cancelled ? null : NotStarted;
			}
		});
}
