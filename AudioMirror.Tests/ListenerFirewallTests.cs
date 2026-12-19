using System.Diagnostics;
using System.Net.NetworkInformation;
using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Audio Mirror’s firewall rule, and the reading of Windows Firewall’s rules. Nothing here changes the firewall: the rule is made
/// but never added, and reading the rules needs no administrator.
/// </summary>
[TestClass]
public class ListenerFirewallTests
{
	/// <summary>A program no rule names: only the firewall’s own settings and the rules for every program apply to it.</summary>
	private const string Program = @"C:\AudioMirrorTests\NoSuchProgram.exe";

	[TestMethod]
	[DataRow(null, true)]
	[DataRow("*", true)]
	[DataRow("8765", true)]
	[DataRow("8766", false)]
	[DataRow("8000-8999", true)]
	[DataRow("80,443,8765", true)]
	[DataRow("80,443", false)]
	[DataRow("RPC", false)]
	[DataRow("1-2-3", false)]
	public void ReadsTheRulesPorts(string? ports, bool included)
		=> Assert.AreEqual(included, ListenerFirewall.IncludesPort(ports, 8765));

	/// <summary>The rule lets in one program, on its port, from the local subnet, on the adapters listed, in one profile.</summary>
	[TestMethod]
	public void TheRuleAllowsOnlyTheProgramItsPortAndTheLocalSubnet()
	{
		// Windows refuses the name of an adapter it does not have.
		var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)?.Name;
		if (adapter is null)
			Assert.Inconclusive("This PC has no network adapter.");
		var rule = ListenerFirewall.CreateRule(Program, new[] { adapter! }, 8765, ListenerFirewall.PublicProfile);
		Assert.AreEqual("Jocys.com Audio Mirror listeners (Public)", rule.Name);
		Assert.AreEqual(ListenerFirewall.Group, rule.Grouping);
		Assert.AreEqual(Program, rule.ApplicationName);
		Assert.AreEqual(6, rule.Protocol, "TCP only.");
		Assert.AreEqual("8765", rule.LocalPorts);
		Assert.AreEqual("LocalSubnet", rule.RemoteAddresses);
		Assert.AreEqual(1, rule.Direction, "Coming in.");
		Assert.AreEqual(1, rule.Action, "Allowed.");
		Assert.AreEqual(ListenerFirewall.PublicProfile, rule.Profiles);
		CollectionAssert.AreEqual(new object[] { adapter! }, (object[])rule.Interfaces!);
		Assert.IsTrue(rule.Enabled);
	}

	/// <summary>Reading every rule needs no administrator, and is quick enough for the window to do when the network changes.</summary>
	[TestMethod]
	public void ReadsTheRulesWithoutAnAdministrator()
	{
		var profiles = new[] { ListenerFirewall.DomainProfile, ListenerFirewall.PrivateProfile, ListenerFirewall.PublicProfile };
		var watch = Stopwatch.StartNew();
		var answers = profiles.Select(p => ListenerFirewall.IsAllowed(Program, "No such adapter", 8765, p)).ToList();
		var each = watch.ElapsedMilliseconds / profiles.Length;
		Console.WriteLine($"Allowed: {string.Join(", ", answers)}; {each} ms a profile.");
		Assert.IsTrue(each < 1000, $"{each} ms a profile.");
	}
}
