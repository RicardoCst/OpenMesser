# Car packs

What OpenMesser knows about a car is in data files, not in the program. A new car or a correction needs no
new version of the program.

Packs are read when the program starts, from two places:

1. `packs/` next to the program,
2. `packs/` in the program's data folder (Windows: `Documents\OpenMesser\packs`, Linux: `~/.local/share/openmesser/packs`).

A mistake in one pack is written in the log and the other packs still load.

## The open packs

`index.json`, `parts.txt`, `ecus/` and `cars/` are made from [PSA-RE](https://github.com/prototux/PSA-RE)
(Apache-2.0) and hold 84 cars and 386 kinds of control unit. To make them again from a newer PSA-RE:

```bash
git clone https://github.com/prototux/PSA-RE.git
pip install pyyaml
python3 tools/mk_packs.py PSA-RE .
```

This deletes and rebuilds `packs/`. Don't correct files in there by hand: correct PSA-RE, or make your own pack.
Which VIN belongs to which car is in `tools/vin_codes.py`.

## Your own pack: one file for one car

Put a `.json` file in `packs/`, or in `packs/private/` when it holds data you may not pass on (git ignores that
folder). If its `code` is the same as that of an open pack, yours takes its place.
[tests/example-pack.json](tests/example-pack.json) is a small complete example.

```json
{
  "pack": {
    "code": "EXAMPLE",
    "names": ["Example car", "Example car estate"],
    "years": "2006-2009",
    "vin": [["VF3ZZ", 1]],
    "private": 1,
    "source": "Where the data comes from"
  },
  "sets": [ [[0, "Shut"], [1, "Open"]] ],
  "modules": [ ... ]
}
```

- `vin`: how the VIN starts, as a regular expression. `1` = checked, `0` = a guess.
- `sets`: lists of names for values, used by number: the first one is `0`.

### A module

```json
{
  "id": "BSI", "name": "BSI: body computer",
  "tx": "752", "rx": "652",
  "open": ["10C0"],
  "codes": { "9234": "Text of the fault" },
  "var": [ { "name": "all versions", "parts": ["9664180580"], "recs": { "A0": [ ... ] } } ]
}
```

- `tx`, `rx`: CAN addresses the program sends to and gets answers from.
- `open`: what opens a session. `10C0` for body units until about 2010, `81` for engines and brakes of that time,
  `1003` for newer ones.
- `codes`: four hex digits as the unit sends them. For the numbers other tools show: P0405 is `0405`, C1234 is `5234`,
  B1234 is `9234`, U1234 is `D234`.
- `var`: one entry for each layout, with the part numbers it belongs to. The last one is used when the part number isn't listed.
- `recs`: records. Two hex digits are read with service 21, four with service 22.

### A value

| Key | Meaning |
|---|---|
| `n` | name |
| `b` | byte, the first one after the record's number is `0` |
| `l` | how many bytes, normally 1 |
| `m` | which bits, as a decimal number: 1, 2, 4 ... 128 |
| `k` | `n` number, `s` signed number, `e` one of a set, `b` digits, `h` hex, `a` text |
| `s` | the set with the names, by number |
| `f`, `o`, `u`, `d` | factor, offset, unit, decimals: shown value = raw × `f` + `o` |
| `r` | `1` = low byte first |
| `g` | group, shown behind the name |

Records C0 to DF are read all the time and offered for graphs. Others are read once.

## Check a pack

Start the program, pick the car in *Tools > Which car is this?*, choose **Demo** and run a full scan: an invented car
answers with the modules of your pack.
