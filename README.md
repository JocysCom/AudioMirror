# Jocys.com Audio Mirror

Audio Mirror plays the sound of a Windows PC on several devices at once, each in time with the video: on wired and Bluetooth
headphones of the PC, and on phones, tablets and other computers, which need only a browser. It is made for a silent home cinema,
where a few people watch one film together, each with their own headphones.

**[Download](https://github.com/JocysCom/AudioMirror/releases/latest/download/JocysCom-AudioMirror.zip) • [Help](https://www.jocys.com/AudioMirror)**

<p align="center">
	<!-- Without the picture tag GitHub makes the picture a link. -->
	<picture><img src="Documents/Images/JocysCom_AudioMirror_Diagram.svg" width="720" alt="An example: the picture waits 725 ms for the sound. Audio Mirror sends the sound to Bluetooth headphones 600 ms later, to wired headphones 700 ms later and to a phone at once, so that everyone hears it at the same moment."></picture>
</p>

## What it does

- Plays the PC’s sound on several audio devices at once.
- Lets phones, tablets and computers listen in a browser.
- Synchronizes video and audio for all listeners.
- Measures the lag of each device with a microphone.
- Sets the delay in VLC, MPC-HC and MPV (SVP).
- Encrypts network audio with X25519 and XSalsa20-Poly1305, and supports HTTPS with its own certificate.
- Lets devices in with a one-time QR code or a key.
- Needs no drivers, account or internet. No ads, no in-app purchases, no data collection.

It is one small exe with nothing to install, for Windows 10 version 1903 or later and Windows 11.

## Screenshots

<p align="center">
	<img src="Documents/Images/JocysCom_AudioMirror_Devices.png" width="270" alt="The ‘Devices’ tab: audio devices and a phone, each with its status, volume, lag and delay. Below them the QR codes for listening in browsers.">
	<img src="Documents/Images/JocysCom_AudioMirror_Measure.png" width="270" alt="The window that measures the lag of a device, with the three buttons to press numbered: the stopwatch, ‘Measure’ and ‘Save’.">
	<img src="Documents/Images/JocysCom_AudioMirror_Options.png" width="270" alt="The ‘Options’ tab: the start with Windows, the theme, the font, the default devices and the settings folder.">
</p>

## How to start

1. On the ‘Devices’ tab, set one device as ‘Source’ and the others as ‘Enabled’: they all play the same sound.
2. For a phone, tablet or another computer, enable ‘Listen in browsers’, scan the QR code with its camera and tap ‘Listen’.
3. Measure the lag of each device with the stopwatch button in its row, close the media player and press ‘CONFIGURE’. Video and audio
   are then in sync for everyone.

The [web page](https://www.jocys.com/AudioMirror) and the program’s ‘Help’ tab explain the rest, such as how safe it is and what its
limits are.

## Questions, faults and ideas

Please [open an issue](../../issues). Report a security fault by email instead: see [SECURITY.md](SECURITY.md).

## Code

Audio Mirror is written in C# with WPF, for .NET Framework 4.8, and needs no packages. [CONTRIBUTING.md](CONTRIBUTING.md) says how to
build and test it, how it works, and what to keep in mind when you change it.

## Licence

Copyright © 2026 Jocys.com. Audio Mirror is open source, under the [Mozilla Public License 2.0](LICENSE): you may use, change and
share it, also as part of other programs. When you pass it on, its files and your changes to them stay open under the same licence.
It does not cover the names and logos of Jocys.com and Audio Mirror: give a version of your own another name and logo.

### Parts by others

- [`QrCode.cs`](AudioMirror/Network/QrCode.cs) is a C# port of [Project Nayuki’s QR Code generator](https://www.nayuki.io/page/qr-code-generator-library), MIT
  License: its notice has to stay in the file and at the end of the ‘Help’ tab.
- [`Nacl.cs`](AudioMirror/Network/Nacl.cs) follows [TweetNaCl](https://tweetnacl.cr.yp.to/), and
  [`nacl-fast.min.js`](AudioMirror/Network/Web/nacl-fast.min.js) is
  [tweetnacl-js](https://github.com/dchest/tweetnacl-js) 1.0.3, unchanged: both in the public domain.
- The tests read QR codes back with [ZXing.Net](https://github.com/micjahn/ZXing.Net), Apache License 2.0, which the program does not
  contain.
