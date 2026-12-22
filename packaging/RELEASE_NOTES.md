OpenMesser 14 is the first release of this fork of [Stellantis Config Messer](https://github.com/plagu-fin/stellantis-config-messer) by [plagu-fin](https://github.com/plagu-fin). The application it is built on is plagu-fin's work.

It reads fault codes, live values and settings of Peugeot, Citroën, DS and PSA-platform Opel cars.

## Download

`OpenMesser-14-windows.zip`, for Windows 10 and 11. Unpack the whole folder and start `OpenMesser.exe`. Keep the `packs` folder and the `.json` files next to it. Pick **Demo** to try it without a car.

The exe isn't signed, so Windows may warn about an unknown publisher. The SHA-256 of the exe is in `START-HERE.txt`.

## New in 14

- **Recognises the car** from its VIN and the part number of its body computer, and loads the right list of control units.
- **Full scan**: one button asks every unit for its fault codes and writes a report in plain language, with the raw answers below.
- **Live values and graphs**: up to 8 values of different units at once. Save them for Excel or as a picture.
- **Sessions**: every connection is saved. Replay it without the car, compare two to see what changed after a repair, or make a copy without the VIN.
- **Car packs**: what the program knows about a car is in data files. 84 models are included, and you can add your own (see `PACKS.md`).

## Also new since the original app

- **J2534 adapters on Windows**, read-only: writing, unlocking, resets and clearing codes are refused before they reach the car.
- Cars of 2004 to 2010 are read with the right commands, and fault codes of units that send two bytes for each code are read correctly.
- Settings of the 2004 body computer are decoded with the computer's own table.
- Windows for central locking (for a car that locks itself again) and for the Peugeot 1007's sliding doors, each with a guided test.
- An answer that comes late is no longer taken for the answer to the next question.
- Backups made with Stellantis Config Messer are copied over at the first start.

## What was tested

- **On a real car:** only an earlier build (12), on one 2009 Peugeot 1007 with a CHIPSOFT J2534 Pro.
- **Not on a real car yet:** version 14 itself, and every other model.
- Version 14 was tested with invented cars of all 84 models and with answers recorded from that 1007. It was started on Linux with Mono, not yet on Windows.
- Names and scales come from volunteers' projects and can be wrong for your car. When a part number isn't known, the program says so.
- Not covered: older cars without CAN diagnostics, cars on Fiat platforms, and most units of the newest cars.

Changing settings, possible with an Arduino cable only, can misconfigure a control unit. Use it at your own risk, on your own car.

**Sessions, backups and logs hold your VIN.** Use *Tools > Sessions > Copy without VIN* before you share one.

## Credits and licence

GPL-3.0. The source this was built from is this release's tag. Data: [PSA-RE](https://github.com/prototux/PSA-RE) (Apache-2.0) and [PyPSADiag](https://github.com/Barracuda09/PyPSADiag) (GPL). Arduino firmware and keys: [arduino-psa-diag](https://github.com/ludwig-v/arduino-psa-diag) and [psa-seedkey-algorithm](https://github.com/ludwig-v/psa-seedkey-algorithm). Not made or approved by Stellantis.
