# Food lists

Used by the Food tab to look foods up. Both files are tab-separated, with energy in kcal and protein, carbohydrate and fat in grams per 100 g, or per 100 ml for a drink.

| File | What it has | Source and licence |
| --- | --- | --- |
| `products.tsv` | Packaged products sold in South Africa, with the shop where that is known | © [Open Food Facts](https://world.openfoodfacts.org) contributors. Made available here under the [Open Database License 1.0](https://opendatacommons.org/licenses/odbl/1-0/); the individual contents are under the [Database Contents License](https://opendatacommons.org/licenses/dbcl/1-0/) |
| `basics.tsv`, ids starting `b-` | Everyday foods | [USDA FoodData Central](https://fdc.nal.usda.gov), SR Legacy, April 2018: public domain (CC0). The names, search words and usual portions are ours |
| `basics.tsv`, ids starting `k-` | Cooked and ready-made foods | USDA FoodData Central, FNDDS 2021-2023: public domain (CC0). It has no air-fryer entries, so those named "air fried" use the oven-baked ones |
| `basics.tsv`, ids starting `c-` | Combinations such as pap and wors | Worked out from the foods above with recipes of our own, in `scripts/foods/combos.txt` |

`products.tsv` is a database derived from Open Food Facts. You may copy, change and share it under the same Open Database License, if you credit Open Food Facts. The licence of the rest of the app does not apply to it.

The products were typed in from their labels by volunteers. Ones with missing or impossible numbers are left out, but a mistake can remain, and recipes change: the label on the packet is always right. The shops did not supply or check any of this. American foods stand in for some South African ones in `basics.tsv`, so treat those as good estimates.

To update the lists, see `scripts/foods/README.md` in the repository.
