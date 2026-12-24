# OpenMesser

OpenMesser reads the control units (ECUs) of Peugeot, Citroën, DS and PSA-platform Opel cars: fault codes, live
values and settings, with names instead of raw hex. With an Arduino cable it can also change settings.

> **OpenMesser is an independent fork of
> [Stellantis Config Messer](https://github.com/plagu-fin/stellantis-config-messer) by
> [plagu-fin](https://github.com/plagu-fin).** It is not the official version. The application it is built on is
> plagu-fin's work, and the credit for that belongs there.

![A full scan in Demo mode, with an invented Peugeot 207](docs/full-scan.png)

## What it does

- **Recognises the car.** On connecting it reads the VIN and the body computer's part number and loads the right
  list of control units. 84 models are known, 58 of them by their VIN.
- **Full scan.** One button asks every unit for its fault codes and writes a report in plain language, with the
  important things first and the raw answers below.
- **Live values and graphs.** Up to 8 values of different units at once: battery voltage, temperatures, switches.
  Save them for Excel or as a picture.
- **Sessions.** Every connection is saved with each question, answer and time. Replay one without the car, see what
  changed after a repair, or make a copy without the VIN to share.
- **Car packs.** What the program knows about a car is in data files. You can add a car without changing the program:
  see [PACKS.md](PACKS.md).
- **Languages.** English, Dutch and partly Finnish. A new language is one file, without programming: see
  [LANGUAGES.md](LANGUAGES.md). Fault-code texts and most names of values and settings are English.
- **Special windows** for the 2004 body computer's central locking (for a car that locks itself again) and the
  Peugeot 1007's sliding doors.
- **Settings.** Read all settings of a unit, search them, back them up and compare backups. With an Arduino cable:
  write them, with a backup before and a check after each write.

![Live graphs in Demo mode](docs/graphs.png)

## How far to trust it

**Only one car was used for testing: a 2009 Peugeot 1007.** Version 14 read it on Windows with a CHIPSOFT J2534 Pro.
Version 14.1 fixes what went wrong there and 14.2 adds languages. Both were tested with invented cars, not yet on a
car.

- The names and scales come from [PSA-RE](https://github.com/prototux/PSA-RE) and
  [PyPSADiag](https://github.com/Barracuda09/PyPSADiag). They are made by volunteers and can be wrong for your car.
- When a part number isn't in the data, the program says so and uses the most general description.
- Not covered: cars before about 2004 that don't use CAN for diagnostics, cars on Fiat's platforms, and most units of the newest cars.
- Cars built with Toyota or Mitsubishi (107, C1, Aygo, 4007, 4008, iOn) need pins 6/14 of the plug.

## What you need

- **To look around:** nothing but a computer. *Demo* invents a car of the model you pick.
- **Windows:** a J2534 adapter that can reach pins 3/8 (tested: CHIPSOFT J2534 Pro), or the Arduino cable below.
  **J2534 is read-only**: writing, unlocking, resets and clearing codes are refused before they reach the car.
- **Windows or Linux:** an Arduino Uno with an MCP2515 CAN shield and
  [arduino-psa-diag](https://github.com/ludwig-v/arduino-psa-diag) (115200 baud).
- PSA's own diagnostic wires are on pins 3/8 of the plug, the engine's standard OBD values on 6/14.

## Build

Linux:

```bash
sudo apt install mono-devel libgdiplus
git clone https://github.com/RicardoCst/OpenMesser.git
cd OpenMesser
./build-linux.sh
mono build/OpenMesser.exe
```

Windows version, built on Linux. The reference assemblies are in the NuGet package
`Microsoft.NETFramework.ReferenceAssemblies.net40`:

```bash
./build-windows.sh <package>/build/.NETFramework/v4.0 OpenMesser.exe
```

Put the `.json` files and the folders `packs` and `lang` next to the exe. It needs .NET Framework 4, which Windows 10 and 11 have.

Checks that need no car: `xvfb-run ./run-tests.sh`

### If the Arduino isn't found on Linux

- Allow your user to open serial ports, then log out and back in: `sudo usermod -aG dialout $USER`
- On Ubuntu and Mint, `brltty` can take over CH340 clones: `sudo apt remove brltty`
- `ModemManager` can hold a newly plugged-in port for a few seconds. Wait, then connect.

## Where your files are

| | Windows | Linux |
|---|---|---|
| Backups, sessions, reports, graphs, own languages | `Documents\OpenMesser` | `~/.local/share/openmesser` |

Backups made with Stellantis Config Messer are copied over at the first start; the originals stay.

**Sessions, backups and logs hold your VIN.** Before you put a session online, use *Tools > Sessions > Copy without
VIN*, and look through the copy: it still shows the model, part numbers, fault codes and dates.

## For developers

The reading, recognising, comparing and drawing is in classes without windows (`CarPack.cs`, `Cars.cs`,
`CarReader.cs`, `CarReport.cs`, `Sessions.cs`, `Graphs.cs`, `Texts.cs`), the windows are in `UI/`, the cables in `Transports/`.
Two maps of settings, `zones.json` and `dtc.json`, can be made again with `build-zones.ps1` (PowerShell 7). That
replaces the included ones, so keep a copy.

## ⚠️ Disclaimer

Changing settings can misconfigure a control unit or, in rare cases, make it unusable. **Use this entirely at your
own risk**, on a vehicle you own, with a stable power supply, and keep the automatic backups. The authors take no
responsibility for any damage. This project is not affiliated with or endorsed by Stellantis or PSA.

## Credits

- **[plagu-fin/stellantis-config-messer](https://github.com/plagu-fin/stellantis-config-messer)**: the original
  application. You can [support its author](https://www.buymeacoffee.com/plagufin).
- **[prototux/PSA-RE](https://github.com/prototux/PSA-RE)**: the car packs, the 2004 body computer's layouts, the
  seed/key algorithm source and constants (Apache-2.0).
- **[Barracuda09/PyPSADiag](https://github.com/Barracuda09/PyPSADiag)**: setting maps, fault-code descriptions (GPL).
- **[ludwig-v/arduino-psa-diag](https://github.com/ludwig-v/arduino-psa-diag)**: the Arduino firmware, and zone and
  key documentation.
- **[ludwig-v/psa-seedkey-algorithm](https://github.com/ludwig-v/psa-seedkey-algorithm)**: the seed/key algorithm and
  key list.

## License

GPL-3.0, the same as the original. See [LICENSE](LICENSE). Data from other projects: [NOTICE.md](NOTICE.md).
