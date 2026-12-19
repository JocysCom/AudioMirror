using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace JocysCom.AudioMirror.Network;

/// <summary>How Windows treats a network, as its network settings and its firewall name the kinds.</summary>
internal enum NetworkCategory
{
	/// <summary>A network Windows does not trust, as in a café: it hides the PC from the other devices on it.</summary>
	Public = 0,

	/// <summary>A network the user trusts, as at home: the devices on it may find the PC.</summary>
	Private = 1,

	/// <summary>A workplace’s network, which its administrators manage.</summary>
	Domain = 2,
}

/// <summary>The network an adapter is connected to, as Windows knows it.</summary>
internal sealed class NetworkProfile
{
	/// <summary>The ID Windows gives the network itself: the same every time the PC joins it, and another for each network.</summary>
	public Guid Id { get; set; }

	/// <summary>The network’s name, as Windows shows it: the Wi-Fi’s name, or “Network” for a cable.</summary>
	public string Name { get; set; } = "";

	/// <summary>The adapter’s name, as Windows’ network settings and its firewall show it: “Wi-Fi”, “Ethernet 4”.</summary>
	public string InterfaceAlias { get; set; } = "";

	public NetworkCategory Category { get; set; }

	/// <summary>The firewall profile Windows uses on the network: 1 Domain, 2 Private, 4 Public.</summary>
	public int FirewallProfile => Category switch
	{
		NetworkCategory.Domain => ListenerFirewall.DomainProfile,
		NetworkCategory.Private => ListenerFirewall.PrivateProfile,
		_ => ListenerFirewall.PublicProfile,
	};
}

/// <summary>
/// Windows’ networks, from its Network List Manager: which network each adapter is connected to, and how Windows treats it.
/// Reading needs no administrator; changing does.
/// </summary>
internal static class NetworkProfiles
{
	/// <summary>The network’s ID as the settings keep it.</summary>
	public static string Text(Guid networkId) => networkId.ToString("B");

	/// <summary>The network the PC’s address is on; null when no adapter has the address, or Windows has no network on it.</summary>
	/// <exception cref="COMException">Windows’ network list did not answer.</exception>
	public static NetworkProfile? Find(IPAddress address)
	{
		var adapter = LocalNetwork.GetAdapters()
			.FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(u => u.Address.Equals(address)));
		if (adapter is null || !Guid.TryParse(adapter.Id, out var adapterId))
			return null;
		foreach (var connection in GetConnections())
		{
			if (connection.GetAdapterId() != adapterId)
				continue;
			var network = connection.GetNetwork();
			return new NetworkProfile
			{
				Id = network.GetNetworkId(),
				Name = network.GetName(),
				InterfaceAlias = adapter.Name,
				Category = (NetworkCategory)network.GetCategory(),
			};
		}
		return null;
	}

	/// <summary>Makes the network Private or Public, as Windows’ network settings do. Needs an administrator.</summary>
	/// <exception cref="UnauthorizedAccessException">Not an administrator.</exception>
	/// <exception cref="COMException">Windows refused, as for a domain’s network.</exception>
	public static void SetCategory(Guid networkId, NetworkCategory category)
		=> CreateManager().GetNetwork(networkId).SetCategory((int)category);

	private static INetworkListManager CreateManager()
		=> (INetworkListManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), true))!;

	private static IEnumerable<INetworkConnection> GetConnections()
	{
		var items = (IEnumVARIANT)CreateManager().GetNetworkConnections().NewEnum;
		var item = new object[1];
		while (items.Next(1, item, IntPtr.Zero) == 0)
			yield return (INetworkConnection)item[0];
	}

	#region The Network List Manager's COM interfaces (netlistmgr.idl), in their order: each member is a place in the interface's table

	[ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface INetworkListManager
	{
		[return: MarshalAs(UnmanagedType.IUnknown)]
		object GetNetworks(int flags);
		INetwork GetNetwork(Guid networkId);
		IEnumNetworkConnections GetNetworkConnections();
	}

	[ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface IEnumNetworkConnections
	{
		object NewEnum { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
	}

	[ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface INetworkConnection
	{
		INetwork GetNetwork();
		bool IsConnectedToInternet { get; }
		bool IsConnected { get; }
		int GetConnectivity();
		Guid GetConnectionId();
		Guid GetAdapterId();
	}

	[ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface INetwork
	{
		string GetName();
		void SetName(string name);
		string GetDescription();
		void SetDescription(string description);
		Guid GetNetworkId();
		int GetDomainType();
		[return: MarshalAs(UnmanagedType.IUnknown)]
		object GetNetworkConnections();
		void GetTimeCreatedAndConnected(out int createdLow, out int createdHigh, out int connectedLow, out int connectedHigh);
		bool IsConnectedToInternet { get; }
		bool IsConnected { get; }
		int GetConnectivity();
		int GetCategory();
		void SetCategory(int category);
	}

	#endregion
}
