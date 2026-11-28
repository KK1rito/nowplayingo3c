# Now Playing O3C

Now Playing O3C is an independent Windows utility that shows the current track from the Spotify desktop app on a SayoDevice O3C. It runs in the background and shows an icon in the Windows notification area.

```text
Now playing
Track title
Artist
```

## Requirements

- **Windows 10 version 1809 or later, or Windows 11.** The app uses the media controls and .NET Framework built into Windows. Tested on Windows 11. [Windows media controls documentation](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager)
- **Spotify desktop app for Windows.** Start playback in the desktop app.
- **SayoDevice O3C connected over USB.** Set **USB Speed** to **8000 Hz** in the SayoDevice configurator. Firmware **1.4.62** is the tested version. [SayoDevice configurator](https://app.sayodevice.com/home) · [O3C firmware streaming issue](https://github.com/SayoGroup/SayoDeviceStreamingAssistant/issues/5)

## Run the app

`NowPlayingO3C.exe` is unsigned. Windows SmartScreen may show an unrecognized app warning the first time you run a downloaded copy. [Microsoft SmartScreen documentation](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)

1. Connect your O3C and launch `NowPlayingO3C.exe`.
2. Play a track in the Spotify desktop app. The O3C updates when the track changes.
3. To check the app's status or quit, right-click the **Now Playing O3C** icon near the Windows clock. If the icon is hidden, click the arrow next to the clock to show hidden icons. Choose **Exit Now Playing O3C** to quit.

## How it works

1. The Spotify desktop app tells Windows which track is playing. Now Playing O3C reads the title, artist, and playback state from Windows media controls.
2. The app draws the three text fields on the PC. A long title wraps onto two lines. If it needs more space, the app shows the rest in successive pages. Long artist names scroll sideways.
3. The app sends the image to the O3C over USB about 25 times per second. That keeps the live display active between tracks. When playback pauses or stops, the app stops sending frames and the O3C returns to its usual screen.

Track information stays on your PC and the O3C.

## AI authorship

OpenAI GPT-6.2 Sol, an AI assistant, wrote all the source code and documentation for this project.

## License

Now Playing O3C is open source. Its original source code, documentation, and compiled app are released into the public domain to the extent permitted by law. You can use, modify, and redistribute the project for any purpose. [The Unlicense](LICENSE)
