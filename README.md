# Denon AVR-2807 Controller

A Windows desktop app for the AVR-2807. The command catalog follows [Denon’s RS-232C control protocol v4.7](https://downloads.denon.com/documentmaster/us/avr-2807serialprotocol.pdf), pages 5–13, with receiver responses described on pages 14–22.

This is an independent project and is not affiliated with, endorsed by, or supported by Denon. The Denon name and AVR-2807 model number are used to identify the receiver this app is designed for.

## Start the app

Open `Denon2807.exe` from the published Windows x64 folder. This build uses the .NET 9 Desktop Runtime. To build and run from source with the .NET 9 SDK, use `dotnet run --project Denon2807.csproj`.

Connect the receiver’s rear RS-232C socket to a PC serial port or USB-to-RS-232 adapter using a straight-through DB-9 connection. Select the adapter’s COM port and click **Connect**. The app uses 9600 baud, 8 data bits, no parity, one stop bit and no flow control. Opening a COM port and receiving a reply are shown separately. Start with **Read receiver status** in Diagnostics if you are checking the cable.

**Try demo** lets you navigate the UI without hardware. It simulates common status and controls. Other commands can be sent to the demo log for inspection.

## Control it from a phone

The app automatically starts a private web controller on port 2807. Connect or start **Try demo**, then use **Copy phone URL** and open that address on a phone connected to the same home network. The page has receiver and main-zone power, input, volume and mute controls, plus Zone 2 controls and live status.

Choose **Sound mode** under **Main zone** and tap **Apply**. Under **Channel levels**, select a speaker and use **−** or **+** to adjust its trim, or choose an exact level and tap **Apply**. The page shows the last level reported by the receiver. Use **Refresh status** to request the current levels. Available modes and speaker channels depend on the receiver's input and speaker configuration.

The long key in the URL is generated on first run and prevents devices without the complete URL from sending commands. Treat the URL like a password. It remains the same on that PC so the page can be bookmarked. The controller is plain HTTP for use on a trusted local network; it is not intended to be exposed to the internet or configured with router port forwarding.

Windows may ask whether to allow network access the first time the app starts. Allow access on **Private networks** so a phone on the same Wi-Fi can connect. If the PC changes network or IP address, restart the app to refresh the displayed URL.

## Raspberry Pi Zero 2 W

The headless Pi build serves the same phone remote on port 2807 and talks to the receiver over USB serial. Use **Raspberry Pi OS Lite (64-bit)** on the Pi Zero 2 W.

### Prepare the Pi

You need a Pi Zero 2 W, a microSD card (8 GB minimum for Lite, 16 GB recommended), a 5 V / 2.5 A micro-USB power supply, a micro-USB OTG adapter and a USB-to-RS-232 adapter. The GPIO header is optional.

1. In [Raspberry Pi Imager](https://www.raspberrypi.com/documentation/computers/imager.html), write **Raspberry Pi OS Lite (64-bit)** to the microSD card. In Imager's customisation settings, choose a hostname such as `denon-pi`, set a username and password, configure a 2.4 GHz Wi-Fi network and enable SSH.
2. Insert the card. Connect the power supply to **PWR IN** and the OTG adapter to the other micro-USB port labelled **USB**. Plug the USB-to-RS-232 adapter into the OTG adapter and connect it to the Denon's rear RS-232C port using the same straight-through RS-232 connection as on Windows.
3. After the Pi joins the network, connect from a computer with `ssh your-username@denon-pi.local`. Substitute the username from Imager. If the hostname doesn't resolve, use the Pi's IP address from your router.
4. On the Pi, check that the USB adapter appears as a serial device:

   ```bash
   ls /dev/serial/by-id/ /dev/ttyUSB* /dev/ttyACM* 2>/dev/null
   ```

   Use the `/dev/serial/by-id/` path when one is available, as it identifies the adapter across reboots. The AVR-2807 uses 9600 baud, 8 data bits, no parity, one stop bit and no flow control. If the device appears but your account can't open it, check its permissions with `ls -l`. If the device belongs to the `dialout` group, run `sudo usermod -aG dialout "$USER"` and reconnect over SSH before retrying.

### Build and copy it to the Pi

On your PC, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the repository root in PowerShell, publish for Linux ARM64 and copy the whole output folder over SSH:

```powershell
dotnet publish .\Pi\Denon2807.Pi.csproj -c Release -r linux-arm64 --self-contained true -o .\bin\publish-pi
scp -r .\bin\publish-pi your-username@denon-pi.local:~/
```

The publish folder includes the .NET runtime. The Pi still needs the native libraries listed in [Microsoft's Debian dependency guide](https://learn.microsoft.com/dotnet/core/install/linux-debian#dependencies) for its OS version.

### Run the phone remote

In your SSH session on the Pi, make the program executable and start it. Replace `/dev/ttyUSB0` with the device path you found above.

```bash
cd ~/publish-pi
chmod +x ./Denon2807.Pi
./Denon2807.Pi --port /dev/ttyUSB0
```

Open the full **Phone URL** printed in the terminal, including its access key, from a phone on the same network. Keep the SSH session open while the server runs in the foreground. Press **Ctrl+C** to stop it. Keep the Pi powered independently if you want the phone remote to be available while the amp is in standby. Keep port 2807 on your trusted local network.

To try the phone remote without the amp, run `./Denon2807.Pi --demo` instead. Use `--check` for the command self-check or `--web-check` to test the page and authenticated API. Stop any running copy before using `--web-check` because it also listens on port 2807.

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
