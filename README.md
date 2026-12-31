# Artemis Devices and Artemis Games

Two separate plugins for [Artemis](https://artemis-rgb.com). Install either one
or both.

| Plugin | What it does | Source |
| --- | --- | --- |
| **Artemis Devices** | Controls Colorful motherboard ARGB headers and the AJAZZ AK820 Pro keyboard directly, without SignalRGB. Shown in Artemis as "Colorful" | [`src/Devices`](src/Devices) |
| **Artemis Games** | Gives Artemis live data from individual games. Each game has its own switch, so turn on only the ones you play | [`src/Games`](src/Games) |

# Artemis Games

| Game | Data | What it needs |
| --- | --- | --- |
| Ocarina of Time ([Triforce](https://triforceproject.com) PC port) | Hearts, rupees, child or adult Link, A-button action, map and its theme, boss fights, cutscenes, music; events for damage, healing, rupees and map changes | A file named `triforce_env.txt` next to `Triforce.exe` containing `HOS_CONTROL=artemis-oot` |

Ocarina of Time has only been tested against a simulated game so far. The
setting turns on Triforce's local control pipe, which only programs running
under your own Windows account can open. The plugin only reads from it. Delete
the file to turn it off again.

# Artemis Devices

## Supported devices

| Device | Type | How it is controlled | Notes |
| --- | --- | --- | --- |
| Colorful COLORFIRE B850M-MEOW WIFI7 | Motherboard | This plugin (USB `2F4C:1018`) | Two 5V ARGB headers |
| AJAZZ AK820 Pro | Keyboard | This plugin (USB `0C45:8009`) | Per-key colour, 82-key ANSI, USB cable only |
| MONTECH SKY 3 | Case lighting | This plugin, through a motherboard ARGB header | Case hub must be in motherboard sync mode |
| Kingston Fury DDR5 | RAM | [OpenRGB](https://openrgb.org) and the Artemis "OpenRGB Devices" plugin | Not handled by this plugin; OpenRGB must be running |

All four were tested together in Artemis. Other ARGB strips and fans on the
motherboard's 5V headers should work the same way as the case lighting.

Not supported: the AK820 Pro over 2.4 GHz or Bluetooth, and fan speed control.
Other Colorful boards are untested; some share the same USB ID but use
different LED offsets.

## Setting everything up from scratch

1. Uninstall or close SignalRGB and iGame Center; they control the same devices.
2. Install [Artemis](https://artemis-rgb.com) and [OpenRGB](https://openrgb.org).
   Keep OpenRGB running with its SDK server on (port 6742) for the RAM.
3. In Artemis, install these from the Workshop: **OpenRGB Devices** (RAM) and
   **Ambilight** (screen colours).
4. Download the plugin zip from
   [Releases](https://github.com/duhbinci/artemis-rgb-plugins/releases) and
   import it under Settings > Plugins.
5. Turn on **both** features of the plugin; they are off by default:
   - Colorful Motherboard Device Provider
   - AJAZZ AK820 Pro Device Provider
6. Copy [`setup/config.json`](setup/config.json) into the plugin's folder,
   `C:\ProgramData\Artemis\Plugins\Artemis.Plugins.Colorful-a0e28f5c`, and reload
   the plugin. It sets ARGB channel 2 to 120 LEDs; the default of 60 lights only
   part of the case strip. Reinstalling the plugin can remove this file.
7. Connect the AK820 Pro with its USB cable, not the 2.4 GHz dongle.
8. Import [`setup/Screen-Ambience.zip`](setup/Screen-Ambience.zip) as a profile
   to make every device follow the screen.

### If something does not light up

| Problem | Fix |
| --- | --- |
| Case lights run their own effect | The case hub is in button mode. Hold the case's LED button until it follows the motherboard |
| Only part of the strip lights | Check `ledCount` in the plugin's `config.json` |
| Keyboard or motherboard missing in Artemis | Turn on both plugin features (step 5) |
| RAM missing | Start OpenRGB, then restart Artemis |
| Keyboard not responding | Use the USB cable, then restart Artemis |

## Development status

The plugin now implements a native device provider for the Colorful controller
using HidSharp over the vendor HID interface (usage page `0xFF01`, usage
`0x0001`). It does not depend on SignalRGB, OpenRGB, or any OEM RGB software at
runtime; the protocol was ported from the community SignalRGB driver
`Colorful_Motherboard_Controller.js` (Nollie).

The COLORFIRE B850M-MEOW WIFI7 is configured with two 60-LED ARGB channels and
a 200-LED RGB data frame, matching the reference driver.

## Build

Requires the .NET 10 SDK and Windows targeting packs.

```powershell
dotnet publish .\src\Devices\Artemis.Plugins.Colorful\Artemis.Plugins.Colorful.csproj -c Release
```

For Artemis Games, use
`.\src\Games\Artemis.Plugins.GameLights\Artemis.Plugins.GameLights.csproj`
instead.

To build and copy the plugin into Artemis's plugin folder
(`C:\ProgramData\Artemis\Plugins`) in one step:

```powershell
dotnet build .\src\Devices\Artemis.Plugins.Colorful\Artemis.Plugins.Colorful.csproj -c Release -p:Platform=x64 -p:EnablePluginCopy=true
```

Restart Artemis afterwards. The device appears under Settings > Devices as
**Colorful B850M-MEOW WIFI7 Motherboard** once the controller is connected.

## Tests

```powershell
dotnet test .\tests\Artemis.Plugins.Colorful.Tests\Artemis.Plugins.Colorful.Tests.csproj -p:Platform=x64 `
  -p:CollectCoverage=true -p:CoverletOutputFormat=cobertura -p:Threshold=80 -p:ThresholdType=line -p:ThresholdStat=total
```

```powershell
dotnet test .\tests\Artemis.Plugins.GameLights.Tests\Artemis.Plugins.GameLights.Tests.csproj -p:Platform=x64
```

The devices test suite covers protocol framing for both HID transports, key-map and
layout generation, configuration parsing/sanitization, color update queues and
live-streaming behavior. CI enforces a minimum of 80% line coverage.

## Configuration

The channel/LED layout can be changed without rebuilding the plugin by placing a
`config.json` in the plugin folder (next to `plugin.json`), for example
`C:\ProgramData\Artemis\Plugins\Artemis.Plugins.Colorful-a0e28f5c\config.json`.
See `config.example.json` in this repository for the format:

- `dataLedCount`: total LEDs in the RGB data frame sent to the controller.
- `channels`: one entry per ARGB header, with `name`, `ledCount` and an optional
  `dataOffset` (defaults to the running total of previous channels).
- `keyboardLiveUpdates` (default `true`): stream AJAZZ AK820 Pro per-key colours
  through the RAM-only live frame path (no repeated flash writes). Set to
  `false` to fall back to the throttled flash-bank path.
- `keyboardLiveIntervalMs` (default `60`): minimum interval between live
  keyboard frames while colours are changing.
- `keyboardLiveHeartbeatMs` (default `1000`): how often the last live frame is
  resent while colours are static, so the keyboard keeps its live state.
- `keyboardMinIntervalSeconds` (default `300`): minimum interval between
  flash-bank writes when `keyboardLiveUpdates` is `false`.
- `keyboardBrightnessFloor` (default `0`): optional minimum brightness
  (0-255) for keyboard live frames. `0` keeps colors accurate; values like
  `12` keep dark screen content faintly visible on the keyboard.
- `keyboardGamma` (default `1`): optional gamma for keyboard live frames.
  Values below `1` (e.g. `0.7`) brighten midtones; `1` is accurate.
- `keyboardRedGain` (default `1`): optional red gain for keyboard live frames.
  The AK820 firmware scales live-frame red to about 170/255, so `1.5`
  approximately compensates it if red looks dim.

The keyboard switches to per-key custom mode once per provider session; the
remaining lighting updates are RAM-only while Artemis is running. Closing
Artemis (or power-cycling the keyboard) returns it to its last flash-persisted
colour bank.

If the keyboard appears dark while the motherboard is lit, check the active
profile's layer **Transform → Scale**: Artemis treats the value as a
percentage, so `2000 × 400` means a 20×/4× zoom that samples only the
top-left corner of the screen. Use `100 × 100` so the layer maps the full
screen, and split the layer per device if each device should reflect the whole
screen independently.

After editing the file, use **Reload** for the plugin in Artemis's Settings >
Plugins, or restart Artemis. The device layout is generated from the same
configuration, so Artemis always matches the configured LED count. Values are
clamped to the 2048 addressable LED IDs RGB.NET provides.
