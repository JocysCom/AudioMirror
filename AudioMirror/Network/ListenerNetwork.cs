using System.Net;
using System.Runtime.InteropServices;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// The network that browsers connect through: how Windows treats it, and whether Windows Firewall and the user let its devices
/// reach Audio Mirror.
/// </summary>
internal sealed class ListenerNetwork
{
	/// <summary>The PC’s address listening is on.</summary>
	public IPAddress Address { get; set; } = IPAddress.None;

	/// <summary>The port Windows Firewall was asked about.</summary>
	public int Port { get; set; }

	/// <summary>The network the address is on; null when Windows has none for it.</summary>
	public NetworkProfile? Profile { get; set; }

	/// <summary>Windows Firewall lets the devices on the network reach the port.</summary>
	public bool FirewallAllows { get; set; }

	/// <summary>Windows Firewall blocks every incoming connection on networks of this type, which no rule can change.</summary>
	public bool FirewallBlocksAll { get; set; }

	/// <summary>The user allowed listening on this network while it is public.</summary>
	public bool Allowed { get; set; }

	/// <summary>Why Windows did not say what was asked about the network; null when it did.</summary>
	public string? Problem { get; set; }

	/// <summary>
	/// Audio Mirror may listen: Windows knows the network, its firewall lets the devices in, and the network is not public or the
	/// user allowed it.
	/// </summary>
	public bool MayListen => Profile is not null && FirewallAllows && (Profile.Category != NetworkCategory.Public || Allowed);

	/// <summary>Finds the address’s network, and asks Windows Firewall whether the devices on it can reach the port.</summary>
	/// <param name="allowedNetworks">The IDs of the public networks the user allowed.</param>
	public static ListenerNetwork Check(IPAddress address, int port, ICollection<string> allowedNetworks)
	{
		var network = new ListenerNetwork { Address = address, Port = port };
		try
		{
			if (NetworkProfiles.Find(address) is not { } profile)
				return network;
			network.Profile = profile;
			network.Allowed = allowedNetworks.Contains(NetworkProfiles.Text(profile.Id));
			network.FirewallBlocksAll = ListenerFirewall.BlocksAll(profile.FirewallProfile);
			network.FirewallAllows = !network.FirewallBlocksAll
				&& ListenerFirewall.IsAllowed(ListenerFirewall.ProgramPath, profile.InterfaceAlias, port, profile.FirewallProfile);
		}
		catch (COMException ex)
		{
			// Windows’ network list or its firewall did not answer, as when their service is stopped.
			network.Profile = null;
			network.Problem = $"Windows did not say how it treats the network of {address}: {ex.Message}";
		}
		return network;
	}
}
