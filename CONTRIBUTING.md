# The code of Audio Mirror

This page is for people, and AI assistants, who read or change the code: how to build and test the program, how it works, and the
rules it keeps. What it does for its users is in the [README](README.md), on its [web page](https://www.jocys.com/AudioMirror) and on
the program’s ‘Help’ tab.

Improvements are welcome as pull requests. Before a larger one, please open an issue, so that no work is in vain.

## Build and test

- Windows 10 version 1903 or later, or Windows 11: they have .NET Framework 4.8, so the program is one small exe with nothing to
  install.
- The .NET SDK 9.0.200 or later, or Visual Studio 2022 version 17.13 or later: both open `.slnx` files.

```
dotnet build AudioMirror.slnx -c Release
dotnet test AudioMirror.slnx -c Release
```

The program is then `AudioMirror\bin\Release\net48\JocysCom-AudioMirror.exe`. Exit it before you build over it. Only one copy runs:
started again, it shows the window of the one that runs. While it runs, its source is Windows’ default device, and once it is closed,
Windows has its own one back.

## Versions and releases

A version is `Major.Minor.Patch.0`: its fourth number is always 0. Each release raises the minor number and starts the patch number at
0 again, and each line about it in `Documents\ChangeLog.txt` raises the patch number by one. Change both places together: `Version` in
`AudioMirror.csproj`, and the heading at the top of the change log. The window’s title shows the version and the build date.

A line of the change log says in a few words what changed for the user. It begins with one of these words, and the lines stand in the
order of the words: Fixed, Removed, Changed, Added, Known.

For a release, `Documents\App_1_Sign_and_Zip.ps1` signs the program and packs `Documents\Files\JocysCom-AudioMirror.zip`. It needs
Jocys.com’s signing certificate. On GitHub the release’s tag has the patch number 0, such as 1.1.0.0, and its title the whole version,
such as “Jocys.com Audio Mirror 1.1.3.0”.

## Words the code uses

| Word | Meaning |
|---|---|
| source | The playback device that Windows plays to by default. Players play on it, and Audio Mirror records what it plays. ‘Source (∅)’, `DeviceStatus.Silent`, is one that nobody hears. |
| copy | Another playback device of the PC that plays the source’s sound too: `TargetConfig`, `TargetStream` and `TargetStatus` in the code, and a `Slot` of the audio thread while it plays. |
| listener | A browser that plays it over the local network: the window calls it a network device, and the tests a phone. |
| lag | How long after Windows plays a sound a device is heard: mostly a Bluetooth headset’s own buffer. It is measured, or typed. |
| delay | What Audio Mirror adds to a copy or listener, so that all are heard at the same moment. |
| player delay | The audio delay set in a video player, below 0: it makes the picture wait for the slowest device. |
| sync | How long after the picture a device is heard, with that player delay. |
| buffer | The sound that waits to play: about 25 ms for a copy and 0.1 s on a listener’s page, each with its delay on top. |
| hiccup | A moment in which a listener’s network holds its packets up. |
| info panel | The panel above the tabs, with the help of the control under the mouse. The ‘Help’ tab is `HelpPanel`. |

## How it works

**The sound.** `MirrorEngine` has one audio thread. It records the source with Windows’ loopback capture, and hands each packet of
about 10 ms to every copy (`TargetStream`) and to the listeners (`ListenerHub`) as it arrives. Two devices never run at quite the same
speed, so `QueueController` keeps each copy’s buffer at one length: it lets the copy play up to 0.2 % faster or slower, by the drift
that `DriftMeter` measures.

**In time with the picture.** `LagMeter` plays chirps on one device and finds them in a microphone’s recording: that gives the
device’s lag. `LagAlignment` then works out every delay from the lags and the player delay. No delay depends on another device, so
nothing moves for the others when one comes or goes, as long as the players wait long enough for each. `PlayerSettings` sets the
player delay in VLC, MPC-HC and mpv.

**Listening in browsers.** `ListenerHub` sends the sound to all who listen, as stereo made by `StereoMix`. `ListenerServer` is a small
web server on one port, for HTTP and HTTPS alike: it serves the page in `Network\Web` and a WebSocket. `ListenerSession` lets a device
in and encrypts its sound, and `ListenerAccess` knows who may listen. On the page, `link.js` does the session’s other half, and
`player.js` plays each packet at its own place in time. Audio Mirror listens only where the user and Windows Firewall allow it
(`ListenerNetwork`).

**The window.** `MainWindow` is one class in eight files, each with its own subject: the device list, the copying and the settings
(`MainWindow.xaml.cs`), hover help (`.Help`), video players (`.Players`), CONFIGURE and Auto configure (`.Configure`), lags, delays
and typing (`.Lag`), listeners (`.Listeners`), the log (`.Log`) and the options (`.Options`). A row of the list is a `DeviceItem`.

**Shared files.** The theme, the info panel, the notification area icon and the start with Windows are files of the Jocys.com class
library, in the folder `AudioMirror\JocysCom`. Other programs use the same ones: do not change them for this one alone. The same goes
for the scripts in `Documents`: what is this program’s own is in the `.json` file there.

**What lasts.** The settings are `AppSettings`, one XML file: `%APPDATA%\Jocys.com\Audio Mirror\Settings.xml`. The log’s files are
beside it, unless the user has chosen another folder, and the private keys for HTTPS are in Windows’ key store.

## Where to change what

| What | Where |
|---|---|
| The longest lag and the longest delay | `LagAlignment.cs` |
| The colours of the audio delays’ boxes | `ShowFit` in `MainWindow.Lag.cs` |
| Another video player | `PlayerSettings.cs`, `PlayerIcons.cs`, `GetPlayers` in `MainWindow.Players.cs`, and its button and box in `MainWindow.xaml` |
| How surround sound becomes a listener’s stereo | `Audio\StereoMix.cs` |
| The port that browsers use | `ListenerSettings.Port` in `AppSettings.cs`: the first one tried |
| How many devices may listen | `MaxConnections` in `Network\ListenerServer.cs`, and “about 60” in both help texts |
| The help of a control | `MainWindow.Help.cs`, and `AddHelp` or `AddPlayerHelp` beside the control’s own code |
| The guides | `HelpPanel.xaml`, and `Documents\JocysCom_AudioMirror_Help.txt` for the web page: both say the same, but for the Credits |

## Rules the code keeps

- **The audio thread never waits.** It opens and closes devices in the background, writes no log and never calls the window. The window
  hands it a new array in place of the old one, and reads its status in the same way.
- **The window’s thread does the rest**, but for each listener’s two threads, the sounds of a measurement, and what may take long.
  The hub’s events come on the listeners’ threads: the window takes them over with `BeginInvoke`.
- **Locks are short.** None is held while the code sends, saves, or opens or closes a connection, except for the two that make writers
  take turns, in `WebSocket` and `LogFiles`. Where one is taken inside another, the order is `ListenerHub`, then `ListenerAccess` or
  `ListenerSession`, then `HiccupMeter`.
- **Windows gets back what it had.** What Audio Mirror changes in Windows, such as the default device or a microphone’s effects, is
  saved before the change, so that even a crash does not lose it.
- **Keys stay secret.** No key, code or link goes into the log, a message or a file in plain text, and no address goes into the log.
- **No limits without need.** The user may set any value the program can carry out: what it leaves wrong turns red, and the help says why.
- **How long something takes** is measured with a `Stopwatch` or `SteadyClock`, not with the PC’s clock, which can be set back.
- **The C# code and the page’s scripts share some numbers**, such as the messages’ types. Each says where its other half is: change
  both together.
- **Every text people read** has typographic punctuation, and names of buttons and settings stand in ‘ ’.
- **Nothing is loaded from the internet**, and the program has no packages. A new library needs a very good reason.
- **Files** have UTF-8 without a byte order mark, and code and markup have tabs. `.gitattributes` sees to the line ends: LF, but CRLF
  in the web page’s help and in the shared files.

## Tests

- `AudioMirror.Tests` checks each part: the buffers in a simulation of two drifting clocks, the copying between made-up devices, the
  server and its encryption on the PC’s own loopback address. `AudioDevicesTests` opens the PC’s real devices, without a sound, and
  changes nothing: `--filter "TestCategory!=Device"` leaves it out.
- `AudioMirror.WindowTests` plays the user’s situations through in the real window, on a Windows desktop that is never shown, with
  made-up devices, players and phones. Its `Stage.cs` reaches some private members of the window by name: run these tests after you
  rename any.

A test that cannot run on a PC, as without a second playback device, says so and is skipped. A fault gets a test that fails without its
fix. A test must never play a sound, change a setting of Windows, or touch the user’s own settings. A run that was stopped in the
middle can leave keys named `JocysCom.AudioMirror.Tests.…` in Windows’ key store: they may be deleted.
