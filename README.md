# Redline

A control center for the Acer Nitro 5 (AN515-45): fans, power, keyboard lighting, game profiles and live hardware readings in one app. It replaces NitroSense, including on the Nitro key.

![System Vitals page](docs/system-vitals.png)

## About

Redline is a Windows app written in C# and WPF. It talks to the laptop through Acer's own firmware interface, so it needs no extra drivers. It was built for and tested on one laptop:

- Acer Nitro 5 AN515-45, Ryzen 7 5800H, RTX 3060
- Windows 11

> [!WARNING]
> Other Acer models are untested. Fan and lighting commands can differ between models, so don't assume they are safe on yours.

## Features

### System Vitals

GPU, CPU and RAM use, temperatures, clock speeds, graphics power, fan speeds, every drive, network and battery, with graphs of the last two minutes. The fan and power modes can be changed from here too.

### Performance Control

![Performance Control page with a fan curve](docs/performance-control.png)

**Fan modes**

| Mode | What it does |
|---|---|
| Auto | The laptop decides. The quietest mode. |
| Balanced | Follows a curve from 25% when cool to 90% at 85 °C |
| Cool | Follows a stronger curve, from 40% to 100% at 82 °C |
| Custom | Your own curve for each fan; drag the points |
| Fixed | A constant speed for each fan |
| Max | Both fans at full speed |

In Balanced, Cool, Custom and Fixed, both fans go to 100% if the CPU or GPU reaches 90 °C, until it cools to 84 °C. If the CPU temperature can't be read, the fans return to Auto. Exiting Redline also returns them to Auto.

**Power modes**

| Mode | What it does |
|---|---|
| Optimized (Acer) | The laptop's original power plan, untouched |
| Eco | Turns off CPU boost: the coolest and slowest mode |
| Balanced | Gentler boost, limited to 3.7 GHz |
| Performance | Favors speed and boosts aggressively |

Redline makes its own copies of your power plan and never edits the original.

### Lighting

![Keyboard lighting preview](docs/lighting.png)

Still color, Breathing, Neon, Wave, Shifting and Zoom, with brightness, speed, color and direction where the effect supports them.

### My Games

![My Games page](docs/my-games.png)

Give a game its own power mode, fan mode and lighting. Redline applies them when the game starts and puts your settings back when it closes.

### Special keys and tray

![Settings page](docs/settings.png)

- The Nitro key opens and hides Redline.
- Fn + F9 and Fn + F10 change the keyboard brightness: off, 25, 50, 75 and 100%.
- Redline keeps running in the tray when you close its window, and can start with Windows.

## Install

1. Download the zip from [Releases](../../releases/latest) and extract all of it.
2. Close NitroSense, so the two apps don't fight over the fans.
3. Open `Redline.exe`, choose **INSTALL** and approve the administrator prompt.

Redline is copied to `C:\Program Files\Redline`, and you can then delete the extracted folder. The download includes everything it needs, so .NET doesn't have to be installed.

The app isn't code-signed, so Windows may warn about an unknown publisher.

**Update:** extract the new version, open it and choose **UPDATE INSTALLED COPY** in Settings.

**Uninstall:** choose **UNINSTALL** in Settings. Your preferences stay in `%APPDATA%\Redline`; delete that folder to remove them too.

### Why it needs administrator rights

Windows only lets administrators reach the fan and lighting controls. Installing sets up a small helper that runs as SYSTEM and handles only those, so the window itself runs with normal rights and you aren't asked again.

## Known limits

- The Meteor and Twinkling keyboard effects don't work on this keyboard, so they are left out.
- The GPU temperature reading can jump up and down while the GPU is idle.
- There is no overclocking, undervolting or in-game overlay.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build Redline.csproj -c Release -o Setup
```

Then open `Setup\Redline.exe`. To run the fan control tests:

```powershell
dotnet run --project Tests
```

## Credits

The Acer command formats for this model come from the documentation of [NitroRust](https://github.com/deadnme/NitroRust).

Redline is an independent project and is not affiliated with Acer.

## License

[MIT](LICENSE)
