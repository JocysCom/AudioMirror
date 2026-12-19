using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace JocysCom.AudioMirror.Network;

/// <summary>The PC’s addresses on the local network, and which addresses count as local.</summary>
internal static class LocalNetwork
{
	/// <summary>
	/// The IPv4 ranges only local networks use, each an address and its mask: the private ones (10.x, 172.16–31.x, 192.168.x)
	/// and the link-local one (169.254.x). The HTTPS authority vouches for these addresses and the PC’s own (127.x) alone.
	/// </summary>
	internal static readonly byte[][] Ipv4Ranges =
	{
		new byte[] { 10, 0, 0, 0, 255, 0, 0, 0 },
		new byte[] { 172, 16, 0, 0, 255, 240, 0, 0 },
		new byte[] { 192, 168, 0, 0, 255, 255, 0, 0 },
		new byte[] { 169, 254, 0, 0, 255, 255, 0, 0 },
	};

	/// <summary>
	/// The PC’s network adapters. .NET lists them, then asks Windows about each one, and throws when one went away in between, as
	/// when it is unplugged: they are listed again then.
	/// </summary>
	public static NetworkInterface[] GetAdapters()
	{
		for (var left = 4; ; left--)
		{
			try
			{
				return NetworkInterface.GetAllNetworkInterfaces();
			}
			catch (NetworkInformationException) when (left > 0)
			{
				// Listed again.
			}
		}
	}

	/// <summary>
	/// The PC’s IPv4 addresses that devices on the local network can reach, the best first: those of adapters with a gateway,
	/// such as the Wi-Fi or Ethernet adapter that reaches the internet, before those of virtual adapters, such as WSL’s or
	/// Hyper-V’s, which have none. Only addresses ready for use: one Windows still checks, as just after waking, cannot be
	/// listened on yet, and comes in once it is ready.
	/// </summary>
	public static List<IPAddress> GetAddresses()
	{
		var found = new List<(IPAddress Address, bool HasGateway)>();
		foreach (var adapter in GetAdapters())
		{
			if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
				continue;
			var properties = adapter.GetIPProperties();
			var hasGateway = properties.GatewayAddresses
				.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
			foreach (var unicast in properties.UnicastAddresses)
			{
				var address = unicast.Address;
				if (IsLocal(address) && !IPAddress.IsLoopback(address)
					&& unicast.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
					found.Add((address, hasGateway));
			}
		}
		return found.OrderByDescending(a => a.HasGateway).Select(a => a.Address).Distinct().ToList();
	}

	/// <summary>
	/// True for the IPv4 addresses that only a local network uses (<see cref="Ipv4Ranges"/>), and the PC’s own (127.x). A connection
	/// from any other comes from beyond the local network, and is refused; none comes from an IPv6 one, as Audio Mirror listens on
	/// an IPv4 address.
	/// </summary>
	public static bool IsLocal(IPAddress address)
	{
		if (address.AddressFamily != AddressFamily.InterNetwork)
			return false;
		var bytes = address.GetAddressBytes();
		return IPAddress.IsLoopback(address)
			|| Ipv4Ranges.Any(range => Enumerable.Range(0, 4).All(i => (bytes[i] & range[4 + i]) == range[i]));
	}
}
