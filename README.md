# Denon AVR-2807 Controller

> **Work in progress, not yet tested**
>
> The app builds and passes its software self-check. It has yet to be tested with a physical AVR-2807 or a live RS-232 connection, so receiver compatibility and command behaviour are unverified. **Try demo** to explore the controls without hardware.

A Windows desktop app for the AVR-2807. The command catalog follows [Denon’s RS-232C control protocol v4.7](https://downloads.denon.com/documentmaster/us/avr-2807serialprotocol.pdf), pages 5–13, with receiver responses described on pages 14–22.

This is an independent project and is not affiliated with, endorsed by, or supported by Denon. The Denon name and AVR-2807 model number are used to identify the receiver this app is designed for.

## Start the app

Open `Denon2807.exe` from the published Windows x64 folder. This build uses the .NET 9 Desktop Runtime. To build and run from source with the .NET 9 SDK, use `dotnet run --project Denon2807.csproj`.

Connect the receiver’s rear RS-232C socket to a PC serial port or USB-to-RS-232 adapter using a straight-through DB-9 connection. Select the adapter’s COM port and click **Connect**. The app uses 9600 baud, 8 data bits, no parity, one stop bit and no flow control. Opening a COM port and receiving a reply are shown separately. Start with **Read receiver status** in Diagnostics if you are checking the cable.

**Try demo** lets you navigate the UI without hardware. It simulates common status and controls. Other commands can be sent to the demo log for inspection.

## Control it from a phone

The app automatically starts a private web controller on port 2807. Connect or start **Try demo**, then use **Copy phone URL** and open that address on a phone connected to the same home network. The page has receiver and main-zone power, input, volume and mute controls, plus Zone 2 controls and live status.

The long key in the URL is generated on first run and prevents devices without the complete URL from sending commands. Treat the URL like a password. It remains the same on that PC so the page can be bookmarked. The controller is plain HTTP for use on a trusted local network; it is not intended to be exposed to the internet or configured with router port forwarding.

Windows may ask whether to allow network access the first time the app starts. Allow access on **Private networks** so a phone on the same Wi-Fi can connect. If the PC changes network or IP address, restart the app to refresh the displayed URL.

## Screens

| Screen | Controls |
| --- | --- |
| Now Playing | Receiver standby, main zone power, source, volume in dB, mute and live status |
| Channel levels | All documented speaker trims, including single and dual surround back layouts and subwoofer off |
| Zone 2 | Power, source, volume and mute |
| Input and routing | Recording source, audio input mode and video source |
| Surround and speakers | Sound modes, user presets, EQ, decoder parameters, audio delay, night mode and speakers A/B |
| Tuner | AM/FM, regional XM, direct tuning, preset selection and storing presets |
| iPod dock | Browse, playback, repeat, shuffle and display-line requests |
| Setup and locks | Setup navigation, surround parameter menu, remote and panel locks |
| Diagnostics | Sent and received frames, raw ASCII command entry and manual status refresh |

The receiver’s own setup screen is needed to see where the setup cursor is. Some controls depend on the active source, audio format, speaker configuration, region or attached dock. Zone 2 volume requires **Power Amp Assign** set to Zone 2. Denon marks Zone 3 and several AVC-2920 commands as unavailable on the AVR-2807. The panels expose functions in the serial specification. Other receiver settings can be reached through setup navigation where the receiver menus allow it.

## Verify or publish

```powershell
dotnet build -c Release
Start-Process .\bin\Release\net9.0-windows\Denon2807.exe -ArgumentList '--check' -Wait -PassThru
dotnet publish -c Release -r win-x64 --self-contained false -o .\bin\publish
```

The self-check exercises command encoding, volume values, tuner formatting, catalog coverage spot checks and a demo exchange.

## Licence

The project code is released under the [MIT License](LICENSE).
