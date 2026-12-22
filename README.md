# OpenMesser

OpenMesser reads and writes the configuration of the control units (ECUs) in Peugeot,
Citroën, DS and PSA-platform Opel cars. It shows settings as named switches and lists instead
of raw hex, and it also reads and clears fault codes.

> **OpenMesser is an independent fork of
> [Stellantis Config Messer](https://github.com/plagu-fin/stellantis-config-messer) by
> [plagu-fin](https://github.com/plagu-fin).** It is not the official version. The application
> is plagu-fin's work, and the credit for it belongs there.

**Status:** forked in December 2026 from upstream commit `578417c` (after v2.0.1). The code here
is still the original app, and only this README has changed. OpenMesser's own work is listed under
[In development](#in-development). The app still calls itself "Stellantis Config Messer" in its
window, file names and folders.

![The app in Demo mode, showing settings of a BSI body computer](screenshot.png)

## In development

These changes exist in OpenMesser's development builds. **Their code is not in this repository
yet**, so building from here gives you the original app without them.

- **J2534 adapters on Windows**, such as the CHIPSOFT J2534 Pro. Read-only: writes, unlocking,
  resets and fault clearing are refused before they reach the car.
- **Peugeot 1007 (full CAN, 2006–2009)**: its BSI, sliding doors, engines, gearbox, brakes, airbags,
  displays and more, read-only.
- **Central locking window**: live values and a guided test for a car that locks itself again
  after being unlocked.
- **Sliding door window**: live values and a guided door test.
- **Better 2004-era BSI support**: setting names from PSA-RE at their correct positions, and
  mapped settings decoded with the BSI's own table.
- **2004-era modules read correctly**: the right session command, and fault codes in modules that
  send two bytes per code instead of three.
- **Faster and safer**: quicker Arduino detection and reading, unwritten changes kept while you
  search, and a rollback that no longer skips zones that failed their check.
- **Code split up**: the single 5,900-line source file is now one file per area.

## What you need

- **To look around:** nothing but a computer. *Demo* mode shows the modules and settings
  without a car.
- **To talk to a car:** an Arduino Uno with an MCP2515 CAN shield, flashed with
  [arduino-psa-diag](https://github.com/ludwig-v/arduino-psa-diag) (115200 baud), and an OBD
  connection to the car's diagnostic CAN pins (3/8 on older PSA cars, 6/14 on newer ones).

The Arduino cable is the only car interface in this code. Diagbox VCI, J2534 and ELM327
adapters are **not** supported here yet.

## What it does

**Read**
- Lists only the ECUs that answer when you connect, and shows the VIN.
- Reads every known setting of an ECU in one go, and can scan for ones that aren't in the map.
- Searches settings by name, in one ECU or across all of them.
- Reads and clears fault codes, with descriptions where they are known.

**Write**
- Unlocks the ECU automatically where its key is known.
- Saves a backup before each write and checks the result afterwards.
- Restores a backup after showing what differs from the car.

**Compare and keep**
- Backs up the whole car, compares two backups, and exports a configuration as text.

The interface is in English and Finnish.

## Supported ECUs

The included `zones.json` describes 14 modules:

| Generation | Modules |
|---|---|
| Newer cars (UDS) | BSI2010 body computer, ABS/ESP, instrument cluster, electric VCU, parking aid, power steering, front radar, camera, RCC/NAC infotainment |
| 2004–2010 cars (KWP2000 over CAN) | BSI2004 body computer, RD4 radio, climate control, parking aid, BSM engine fusebox |

A module being listed doesn't mean every version of it has been tested. For more, run
`build-zones.ps1` in PowerShell 7. It downloads the current maps from
[PyPSADiag](https://github.com/Barracuda09/PyPSADiag) and builds new `zones.json` and
`dtc.json` files. It replaces the included ones, so keep a copy.

For 2004-era body computers, the *Tools* menu also has **Classic BSI (2004)** and **Build mapped
zones (35 table)**, which use open layouts from [PSA-RE](https://github.com/prototux/PSA-RE).

## Build and run on Linux

OpenMesser has no downloads of its own yet. Build it from source:

```bash
sudo apt install mono-devel libgdiplus
git clone https://github.com/RicardoCst/OpenMesser.git
cd OpenMesser
./build-linux.sh
mono build/StellantisConfigMesser.exe
```

Ready-made AppImages of the original app are on the
[upstream releases page](https://github.com/plagu-fin/stellantis-config-messer/releases).

According to upstream, the source also compiles on Windows with the .NET Framework `csc.exe`.
This fork has not tested that.

### If the Arduino isn't found

- Allow your user to open serial ports, then log out and back in:
  `sudo usermod -aG dialout $USER`
- On Ubuntu and Mint, `brltty` can take over CH340 clones: `sudo apt remove brltty`
- `ModemManager` can hold a newly plugged-in port for a few seconds. Wait, then connect.

## Where your files are (Linux)

| What | Where |
|---|---|
| Settings | `~/.config/stellantis-config-messer/StellantisConfigMesser.ini` |
| Backups and logs | `~/.local/share/stellantis-config-messer/` |

Backups are sorted into folders named after the car's **VIN**. Remove the VIN before you share
backups or logs in public.

## ⚠️ Disclaimer

Changing ECU configuration can misconfigure a module or, in rare cases, make it unusable. It can
also enable features the car has no hardware for. **Use this entirely at your own risk**, on a
vehicle you own, with a stable power supply, and keep the automatic backups. The authors take no
responsibility for any damage.

This project is not affiliated with or endorsed by Stellantis or PSA.

## Credits

- **[plagu-fin/stellantis-config-messer](https://github.com/plagu-fin/stellantis-config-messer)**:
  the original application. You can
  [support its author](https://www.buymeacoffee.com/plagufin).
- **[Barracuda09/PyPSADiag](https://github.com/Barracuda09/PyPSADiag)**: setting maps, fault-code
  descriptions and overall reference (GPL).
- **[ludwig-v/arduino-psa-diag](https://github.com/ludwig-v/arduino-psa-diag)**: the Arduino
  firmware, and ECU zone and key documentation.
- **[ludwig-v/psa-seedkey-algorithm](https://github.com/ludwig-v/psa-seedkey-algorithm)**: the
  seed/key algorithm and ECU key list.
- **[prototux/PSA-RE](https://github.com/prototux/PSA-RE)**: the seed/key algorithm source and
  constants, and the open 2004-era BSI layouts.

## License

GPL-3.0, the same as the original. See [LICENSE](LICENSE).
