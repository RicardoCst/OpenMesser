# Where things come from

OpenMesser is an independent fork of [Stellantis Config Messer](https://github.com/plagu-fin/stellantis-config-messer)
by plagu-fin (GPL-3.0), forked at commit `578417c`. The program as a whole is under the GPL-3.0, see [LICENSE](LICENSE).

| Files | From | Licence |
|---|---|---|
| `packs/` | [PSA-RE](https://github.com/prototux/PSA-RE) by prototux and contributors, converted | Apache-2.0, see `packs/NOTICE.txt` and `packs/LICENSE-PSA-RE.txt` |
| `bsi-open-zones.json`, `bsi-mapped-params.json`, `bsi2004-variants.json`, BSI2004 in `zones.json` | PSA-RE, converted | Apache-2.0, same licence text |
| the rest of `zones.json`, `dtc.json` | [PyPSADiag](https://github.com/Barracuda09/PyPSADiag) by Barracuda09, through Stellantis Config Messer | GPL-3.0 |
| seed/key algorithm | [ludwig-v/psa-seedkey-algorithm](https://github.com/ludwig-v/psa-seedkey-algorithm), PSA-RE | see there |

Not made or approved by Stellantis.
