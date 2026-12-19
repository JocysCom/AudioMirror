using System.Net;
using System.Net.NetworkInformation;
using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>Windows’ networks, only read, and what the Devices tab says about them: nothing here changes how Windows treats a network.</summary>
[TestClass]
public class NetworkProfilesTests
{
	/// <summary>
	/// Each of the PC’s local addresses Windows knows a network for comes with the network’s own ID, name, adapter and type. The
	/// ID is the network’s, not the adapter’s: allowing one public network must not allow every network the adapter later joins.
	/// </summary>
	[TestMethod]
	public void FindsTheNetworkOfEachAddress()
	{
		foreach (var address in LocalNetwork.GetAddresses())
		{
			// A virtual adapter may have no network.
			if (NetworkProfiles.Find(address) is not { } profile)
				continue;
			Console.WriteLine($"{address}: {profile.Name}, {profile.InterfaceAlias}, {profile.Category}");
			var adapter = NetworkInterface.GetAllNetworkInterfaces()
				.First(n => n.GetIPProperties().UnicastAddresses.Any(u => u.Address.Equals(address)));
			Assert.AreEqual(adapter.Name, profile.InterfaceAlias);
			Assert.AreNotEqual(Guid.Empty, profile.Id);
			Assert.AreNotEqual(new Guid(adapter.Id), profile.Id, "The network's ID, not the adapter's.");
			var expected = profile.Category switch { NetworkCategory.Public => 4, NetworkCategory.Private => 2, _ => 1 };
			Assert.AreEqual(expected, profile.FirewallProfile);
		}
	}

	/// <summary>An address the PC does not have is on no network, so nothing listens on it.</summary>
	[TestMethod]
	public void FindsNoNetworkForAnAddressThePcDoesNotHave()
	{
		var address = IPAddress.Parse("192.0.2.1");
		Assert.IsNull(NetworkProfiles.Find(address));
		var network = ListenerNetwork.Check(address, 8765, new List<string>());
		Assert.IsNull(network.Problem);
		Assert.IsFalse(network.MayListen);
	}

	/// <summary>On a public network Audio Mirror listens only once the user allowed it; on a private one, when the firewall lets it.</summary>
	[TestMethod]
	public void ListensOnAPublicNetworkOnlyOnceAllowed()
	{
		ListenerNetwork Network(NetworkCategory? category, bool firewallAllows, bool allowed) => new()
		{
			Address = IPAddress.Parse("192.168.1.20"),
			Profile = category is { } c ? new NetworkProfile { Id = Guid.NewGuid(), Name = "Home", Category = c } : null,
			FirewallAllows = firewallAllows,
			Allowed = allowed,
		};
		Assert.IsFalse(Network(NetworkCategory.Public, true, false).MayListen);
		Assert.IsTrue(Network(NetworkCategory.Public, true, true).MayListen);
		Assert.IsFalse(Network(NetworkCategory.Public, false, true).MayListen, "Devices could not reach it.");
		Assert.IsTrue(Network(NetworkCategory.Private, true, false).MayListen);
		Assert.IsFalse(Network(NetworkCategory.Private, false, false).MayListen);
		Assert.IsTrue(Network(NetworkCategory.Domain, true, false).MayListen);
		Assert.IsFalse(Network(null, true, true).MayListen, "Windows does not know the network.");
	}

	/// <summary>The Devices tab says why Audio Mirror does not listen, and what to press, choose or turn off to let it.</summary>
	[TestMethod]
	public void SaysWhatToDoWhenNotListening()
	{
		var settings = new ListenerSettings { Enabled = true };
		var address = IPAddress.Parse("192.168.1.20");
		ListenerNetwork Network(NetworkCategory category) => new()
		{
			Address = address,
			Profile = new NetworkProfile { Id = Guid.NewGuid(), Name = "Café", Category = category },
		};
		var text = NetworkPanel.Describe(settings, null, Network(NetworkCategory.Public));
		StringAssert.StartsWith(text, "Café\u00a0• Public network\u00a0• Not listening: Windows hides this PC");
		StringAssert.Contains(text, "set ‘Network type’ to ‘Private’");
		StringAssert.Contains(text, "press ‘Allow this network’");
		StringAssert.Contains(NetworkPanel.Describe(settings, null, Network(NetworkCategory.Private)),
			"Windows Firewall keeps the devices on this network from reaching Audio Mirror");
		var blocked = Network(NetworkCategory.Private);
		blocked.FirewallBlocksAll = true;
		StringAssert.Contains(NetworkPanel.Describe(settings, null, blocked), "‘Private network’ → turn off ‘Blocks all incoming connections…’");
		var silent = new ListenerNetwork { Address = address, Problem = "Windows did not say how it treats the network of 192.168.1.20: no." };
		StringAssert.StartsWith(NetworkPanel.Describe(settings, null, silent), "Not listening: Windows did not say");
		StringAssert.StartsWith(NetworkPanel.Describe(settings, null, null), "Not listening: this PC is not on a local network.");
		settings.Enabled = false;
		Assert.AreEqual("Off: nothing listens on the network.", NetworkPanel.Describe(settings, null, null));
	}

	/// <summary>
	/// While devices can join, the Devices tab lists the network, its kind and the address; on an allowed public network also
	/// what allowing it opened and, without HTTPS, why HTTPS helps.
	/// </summary>
	[TestMethod]
	public void ListsTheNetworkWhileDevicesCanJoin()
	{
		var cafe = new NetworkProfile { Id = Guid.NewGuid(), Name = "Café", Category = NetworkCategory.Public };
		Assert.AreEqual("Café\u00a0• Public network\u00a0• Allowed (devices reach only Audio Mirror’s port 8765)\u00a0• Devices can join at "
			+ "http://192.168.1.20:8765/\u00a0• You can use HTTPS (encrypted traffic)\u00a0– without it, someone who can change this "
			+ "network’s traffic can change the page, and listen too.", NetworkPanel.Joining(cafe, "http://192.168.1.20:8765/", 8765, false));
		Assert.AreEqual("Café\u00a0• Public network\u00a0• Allowed (devices reach only Audio Mirror’s port 8765)\u00a0• Devices can join at "
			+ "https://192.168.1.20:8765/", NetworkPanel.Joining(cafe, "https://192.168.1.20:8765/", 8765, true));
		var home = new NetworkProfile { Id = Guid.NewGuid(), Name = "Home", Category = NetworkCategory.Private };
		Assert.AreEqual("Home\u00a0• Private network\u00a0• Devices can join at http://192.168.1.20:8765/",
			NetworkPanel.Joining(home, "http://192.168.1.20:8765/", 8765, false));
	}
}
