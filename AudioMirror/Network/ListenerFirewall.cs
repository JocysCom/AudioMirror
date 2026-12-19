using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// Windows Firewall’s part in listening: whether it lets the devices on a network reach Audio Mirror’s port, and the narrow
/// rule that lets them, which allows only Audio Mirror, only its port, only from the local subnet, only on the adapters
/// listed. Reading the rules needs no administrator; changing them does.
/// </summary>
internal static class ListenerFirewall
{
	/// <summary>The firewall profiles, as Windows numbers them: a network’s category picks one.</summary>
	public const int DomainProfile = 1, PrivateProfile = 2, PublicProfile = 4;

	/// <summary>The group Audio Mirror’s own rules are in, as the firewall’s settings list them.</summary>
	public const string Group = "Jocys.com Audio Mirror";

	private const int Inbound = 1;
	private const int Block = 0;
	private const int Allow = 1;
	private const int Tcp = 6;
	private const int AnyProtocol = 256;

	/// <summary>Audio Mirror’s own program file: the rules name it, so they let in no other program.</summary>
	public static string ProgramPath { get; } = typeof(ListenerFirewall).Assembly.Location;

	/// <summary>The name of Audio Mirror’s rule for the profile.</summary>
	public static string RuleName(int profile)
		=> $"Jocys.com Audio Mirror listeners ({(profile == DomainProfile ? "Domain" : profile == PrivateProfile ? "Private" : "Public")})";

	/// <summary>
	/// Whether Windows Firewall lets devices connect to the program’s port on the adapter, in the profile: the firewall is off
	/// for the profile, or lets in by default, or a rule allows the connection; and no rule blocks it, as a blocking rule wins.
	/// </summary>
	public static bool IsAllowed(string program, string interfaceAlias, int port, int profile)
	{
		var policy = CreatePolicy();
		if (!policy.get_FirewallEnabled(profile))
			return true;
		var allowed = policy.get_DefaultInboundAction(profile) == Allow;
		foreach (var rule in GetRules(policy))
		{
			if (!Applies(rule, program, interfaceAlias, port, profile))
				continue;
			if (rule.Action == Block)
				return false;
			allowed = true;
		}
		return allowed;
	}

	/// <summary>
	/// Whether Windows Firewall blocks every incoming connection in the profile, allowed or not: its “Block all incoming
	/// connections” setting, which no rule overrides.
	/// </summary>
	public static bool BlocksAll(int profile)
	{
		var policy = CreatePolicy();
		return policy.get_FirewallEnabled(profile) && policy.get_BlockAllInboundTraffic(profile);
	}

	/// <summary>
	/// Lets devices on the adapter’s network connect to the program’s port, in the profile: the program’s own blocking rules
	/// stop blocking in the profile (Windows makes them when the user declines its question), and Audio Mirror’s rule for the
	/// profile gets the adapter and the port, made the first time. Needs an administrator.
	/// </summary>
	/// <exception cref="UnauthorizedAccessException">Not an administrator.</exception>
	public static void AllowListening(string program, string interfaceAlias, int port, int profile)
	{
		var policy = CreatePolicy();
		INetFwRule3? own = null;
		foreach (var rule in GetRules(policy))
		{
			if (rule.Grouping == Group && rule.Name == RuleName(profile))
			{
				own = rule;
			}
			else if (rule.Action == Block && rule.ApplicationName is not null && Applies(rule, program, interfaceAlias, port, profile))
			{
				// A rule for more profiles than this one keeps blocking in the others.
				if ((rule.Profiles & ~profile) == 0)
					rule.Enabled = false;
				else
					rule.Profiles &= ~profile;
			}
		}
		if (own is null)
		{
			policy.Rules.Add(CreateRule(program, new[] { interfaceAlias }, port, profile));
			return;
		}
		// Windows refuses the name of an adapter it no longer has.
		var adapters = LocalNetwork.GetAdapters().Select(n => n.Name).ToList();
		var interfaces = ToNames(own.Interfaces).Where(n => adapters.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
		if (!interfaces.Contains(interfaceAlias, StringComparer.OrdinalIgnoreCase))
			interfaces.Add(interfaceAlias);
		// Every setting again, so that a rule changed by hand, as to block, lets the devices in again.
		Configure(own, program, interfaces, port, profile);
	}

	/// <summary>Audio Mirror’s rule for the profile, not yet added: only the program, only its port, only from the local subnet.</summary>
	/// <param name="interfaces">The adapters’ names: Windows refuses a name it has no adapter for.</param>
	internal static INetFwRule3 CreateRule(string program, IEnumerable<string> interfaces, int port, int profile)
	{
		var rule = (INetFwRule3)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true))!;
		Configure(rule, program, interfaces, port, profile);
		return rule;
	}

	private static void Configure(INetFwRule3 rule, string program, IEnumerable<string> interfaces, int port, int profile)
	{
		rule.Name = RuleName(profile);
		rule.Description = "Lets devices on the local network listen to Audio Mirror’s sound in a browser: only Audio Mirror, "
			+ "only its port, only from the local subnet, only on the adapters listed.";
		rule.Grouping = Group;
		rule.ApplicationName = program;
		// The protocol first: a rule for every protocol takes no ports.
		rule.Protocol = Tcp;
		rule.LocalPorts = port.ToString(CultureInfo.InvariantCulture);
		rule.RemoteAddresses = "LocalSubnet";
		rule.Direction = Inbound;
		rule.Action = Allow;
		rule.Profiles = profile;
		rule.Interfaces = interfaces.Cast<object>().ToArray();
		rule.Enabled = true;
	}

	/// <summary>Whether the ports, as a rule lists them ("*", "8765", "8000-8999", "80,443"), include the port.</summary>
	internal static bool IncludesPort(string? ports, int port)
	{
		if (string.IsNullOrEmpty(ports) || ports == "*")
			return true;
		foreach (var part in ports!.Split(','))
		{
			var range = part.Split('-');
			if (range.Length <= 2 && int.TryParse(range[0], out var low) && int.TryParse(range[range.Length - 1], out var high)
				&& low <= port && port <= high)
				return true;
		}
		return false;
	}

	private static INetFwPolicy2 CreatePolicy()
		=> (INetFwPolicy2)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true))!;

	/// <summary>The rules, read once: a rule’s settings can change while the list is read.</summary>
	private static List<INetFwRule3> GetRules(INetFwPolicy2 policy)
	{
		var rules = new List<INetFwRule3>();
		var items = (IEnumVARIANT)policy.Rules.NewEnum;
		var item = new object[1];
		while (items.Next(1, item, IntPtr.Zero) == 0)
			rules.Add((INetFwRule3)item[0]);
		return rules;
	}

	/// <summary>
	/// Whether the rule is about a connection from the local network to the program’s port on the adapter, in the profile. A rule
	/// for a service or a Store app is not: Audio Mirror is neither. Windows gives only Store apps’ rules an owner.
	/// </summary>
	private static bool Applies(INetFwRule3 rule, string program, string interfaceAlias, int port, int profile)
	{
		if (rule.Direction != Inbound || !rule.Enabled || (rule.Profiles & profile) == 0)
			return false;
		var application = rule.ApplicationName;
		if (application is not null && !string.Equals(Environment.ExpandEnvironmentVariables(application), program,
			StringComparison.OrdinalIgnoreCase))
			return false;
		if (!string.IsNullOrEmpty(rule.ServiceName) || !string.IsNullOrEmpty(rule.LocalAppPackageId)
			|| !string.IsNullOrEmpty(rule.LocalUserOwner))
			return false;
		if (rule.Protocol != Tcp && rule.Protocol != AnyProtocol || !IncludesPort(rule.LocalPorts, port))
			return false;
		var interfaces = ToNames(rule.Interfaces);
		return interfaces.Count == 0 || interfaces.Contains(interfaceAlias, StringComparer.OrdinalIgnoreCase);
	}

	private static List<string> ToNames(object? interfaces)
		=> (interfaces as object[])?.OfType<string>().ToList() ?? new List<string>();

	#region Windows Firewall's COM interfaces (netfw.idl), in their order: each member is a place in the interface's table

	[ComImport, Guid("98325047-C671-4174-8D81-DEFCD3F03186"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface INetFwPolicy2
	{
		int CurrentProfileTypes { get; }
		bool get_FirewallEnabled(int profile);
		void set_FirewallEnabled(int profile, bool enabled);
		object get_ExcludedInterfaces(int profile);
		void set_ExcludedInterfaces(int profile, object interfaces);
		bool get_BlockAllInboundTraffic(int profile);
		void set_BlockAllInboundTraffic(int profile, bool block);
		bool get_NotificationsDisabled(int profile);
		void set_NotificationsDisabled(int profile, bool disabled);
		bool get_UnicastResponsesToMulticastBroadcastDisabled(int profile);
		void set_UnicastResponsesToMulticastBroadcastDisabled(int profile, bool disabled);
		INetFwRules Rules { get; }
		object ServiceRestriction { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
		void EnableRuleGroup(int profiles, string group, bool enable);
		bool IsRuleGroupEnabled(int profiles, string group);
		void RestoreLocalFirewallDefaults();
		int get_DefaultInboundAction(int profile);
	}

	[ComImport, Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	private interface INetFwRules
	{
		int Count { get; }
		void Add(INetFwRule3 rule);
		void Remove(string name);
		INetFwRule3 Item(string name);
		object NewEnum { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
	}

	/// <summary>A firewall rule: INetFwRule’s members, then INetFwRule2’s and INetFwRule3’s, up to the one read here.</summary>
	[ComImport, Guid("B21563FF-D696-4222-AB46-4E89B73AB34A"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
	internal interface INetFwRule3
	{
		string Name { get; set; }
		string? Description { get; set; }
		string? ApplicationName { get; set; }
		string? ServiceName { get; set; }
		int Protocol { get; set; }
		string? LocalPorts { get; set; }
		string? RemotePorts { get; set; }
		string? LocalAddresses { get; set; }
		string? RemoteAddresses { get; set; }
		string? IcmpTypesAndCodes { get; set; }
		int Direction { get; set; }
		object? Interfaces { get; set; }
		string? InterfaceTypes { get; set; }
		bool Enabled { get; set; }
		string? Grouping { get; set; }
		int Profiles { get; set; }
		bool EdgeTraversal { get; set; }
		int Action { get; set; }
		int EdgeTraversalOptions { get; set; }
		string? LocalAppPackageId { get; set; }
		string? LocalUserOwner { get; set; }
	}

	#endregion
}
