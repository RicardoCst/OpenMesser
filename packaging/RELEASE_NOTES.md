OpenMesser is a fork of [Stellantis Config Messer](https://github.com/plagu-fin/stellantis-config-messer) by [plagu-fin](https://github.com/plagu-fin). The application it is built on is plagu-fin's work.

It reads fault codes, live values and settings of Peugeot, Citroën, DS and PSA-platform Opel cars.

## Download

`OpenMesser-14.2-windows.zip`, for Windows 10 and 11. Unpack the whole folder and start `OpenMesser.exe`. Keep the folders `packs` and `lang` and the `.json` files next to it. Pick **Demo** to try it without a car.

The exe isn't signed, so Windows may warn about an unknown publisher. The SHA-256 of the exe is in `START-HERE.txt`.

## New in 14.2

- **Dutch.** Every button, message, report and help page. At the first start the program uses the language of Windows if it has it; pick another at the top right.
- **A new language is one file.** *Tools > Add a language* makes a file with every text in it. Translate as much as you like, and pick it at the top right: no programming, no restart. See `LANGUAGES.md`.
- All windows can be translated now. Before, the newer ones were English only. Finnish has the texts it had; the rest is English.
- Fault-code texts and most names of values and settings come from the car data and stay English in every language.

## Fixed in 14.1

Version 14 read a real car for the first time, a 2009 Peugeot 1007. These are the problems found there and in a check of the whole program:

- A unit that answers "busy" is asked again, up to five times.
- A unit that gave no list of fault codes is no longer shown as free of faults, in the report, in *Read DTC* and in the summary.
- An engine that refuses its live values is now asked to open a diagnostic session first. Not confirmed on a car yet.
- Part numbers no longer contradict a VIN that is certain. The report of the 1007 said its parts belong in a Peugeot 207.
- A unit that says nothing about itself is called unidentified, instead of by the name of what is usually at its address.
- The older brake unit of a 2004-era car no longer also appears as a newer one in the ECU list.
- The window says how the car was chosen: recognised, picked by hand or used last time.
- *Build mapped zones* adds nothing when the body computer doesn't give its table. Before, it added settings at guessed places, which an Arduino cable could have written.
- Three counters of the 2-Tronic gearbox were read in the wrong byte order.
- The report of a recording shows the date of the recording.
- Demo reads back what you write to it.
- Finnish texts no longer appear in the English version.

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

- **On a real car:** version 14, on one 2009 Peugeot 1007 with a CHIPSOFT J2534 Pro on Windows.
- **Not on a real car yet:** the fixes of 14.1, version 14.2, and every other model.
- Version 14.2 was tested with invented cars of all 84 models and used in Demo mode on Linux.
- Names and scales come from volunteers' projects and can be wrong for your car. When a part number isn't known, the program says so.
- Not covered: older cars without CAN diagnostics, cars on Fiat platforms, and most units of the newest cars.

Changing settings, possible with an Arduino cable only, can misconfigure a control unit. Use it at your own risk, on your own car.

**Sessions, backups and logs hold your VIN.** Use *Tools > Sessions > Copy without VIN* before you share one.

## Credits and licence

GPL-3.0. The source this was built from is this release's tag. Data: [PSA-RE](https://github.com/prototux/PSA-RE) (Apache-2.0) and [PyPSADiag](https://github.com/Barracuda09/PyPSADiag) (GPL). Arduino firmware and keys: [arduino-psa-diag](https://github.com/ludwig-v/arduino-psa-diag) and [psa-seedkey-algorithm](https://github.com/ludwig-v/psa-seedkey-algorithm). Not made or approved by Stellantis.
