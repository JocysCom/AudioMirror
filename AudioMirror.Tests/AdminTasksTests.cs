using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// The command line of a copy started for a change that needs an administrator. Nothing here asks Windows for permission or
/// changes anything: every case ends before a change, at most after reading which network an address is on.
/// </summary>
[TestClass]
public class AdminTasksTests
{
	private const string Network = "{0A1B2C3D-4E5F-4061-8273-94A5B6C7D8E9}";

	/// <summary>Started by the user, or by Windows at sign-in, Audio Mirror runs as usual.</summary>
	[TestMethod]
	public void RunsNoTaskWhenTheUserStartsAudioMirror()
	{
		Assert.IsNull(AdminTasks.Run(Array.Empty<string>()));
		Assert.IsNull(AdminTasks.Run(new[] { "-minimized" }));
	}

	[TestMethod]
	[DataRow("--admin-task")]
	[DataRow("--admin-task delete 192.168.1.20 " + Network + " 8765")]
	[DataRow("--admin-task allow 192.168.1.20 " + Network)]
	[DataRow("--admin-task allow 192.168.1.20 " + Network + " 8765 more")]
	[DataRow("--admin-task allow 8.8.8.8 " + Network + " 8765")]
	[DataRow("--admin-task allow fe80::1 " + Network + " 8765")]
	[DataRow("--admin-task allow 192.168.1.20 not-a-network 8765")]
	[DataRow("--admin-task allow 192.168.1.20 " + Network + " 70000")]
	[DataRow("--admin-task allow 192.168.1.20 " + Network + " -1")]
	[DataRow("--admin-task category 192.168.1.20 " + Network + " Domain 8765")]
	[DataRow("--admin-task category 192.168.1.20 " + Network + " 1 8765")]
	[DataRow("--admin-task category 192.168.1.20 " + Network + " private 8765")]
	[DataRow("--admin-task absolute-volume")]
	[DataRow("--admin-task absolute-volume off")]
	[DataRow("--admin-task absolute-volume Off 1")]
	public void RefusesWhatIsNotATask(string commandLine)
		=> Assert.AreEqual(AdminTasks.BadArguments, AdminTasks.Run(commandLine.Split(' ')));

	/// <summary>An address the PC does not have ends the task before anything changes.</summary>
	[TestMethod]
	public void EndsWhenThePcIsNotOnThatAddress()
	{
		Assert.AreEqual(AdminTasks.NotFound, AdminTasks.Run(new[] { AdminTasks.Argument, "allow", "10.255.255.254", Network, "8765" }));
		Assert.AreEqual(AdminTasks.NotFound,
			AdminTasks.Run(new[] { AdminTasks.Argument, "category", "10.255.255.254", Network, "Private", "8765" }));
	}

	/// <summary>
	/// The PC’s own address on another network than the one the user chose, as when the PC moved while Windows asked: nothing
	/// changes. The network ID is made up, so it is never the one the address is on.
	/// </summary>
	[TestMethod]
	public void EndsWhenTheAddressIsOnAnotherNetworkNow()
	{
		var address = LocalNetwork.GetAddresses().FirstOrDefault(a => NetworkProfiles.Find(a) is not null);
		if (address is null)
			Assert.Inconclusive("This PC is on no network.");
		Assert.AreEqual(AdminTasks.NotFound,
			AdminTasks.Run(new[] { AdminTasks.Argument, "category", address!.ToString(), Network, "Private", "8765" }));
	}
}
