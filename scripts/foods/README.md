# Making the food lists

These scripts make the two lists in `dotnet/HealthMonitor.Desktop/foods`. They need only Python 3.

- `basics.txt`: everyday foods, each tied to one entry of the USDA's food table by its exact description, with South African names and portions.
- `cooked.txt`: cooked and ready-made foods, such as crumbed chicken, pies and wraps, each tied to one entry of the USDA's table of foods as people eat them.
- `combos.txt`: common dishes, as grams of foods in `basics.txt` and `cooked.txt`.

To change a portion, a search word or a recipe, edit those files and run the first step.

1. Basics: download "SR Legacy" and "FNDDS" (Survey) as CSV from [FoodData Central](https://fdc.nal.usda.gov/download-datasets), unzip them, then run `python3 build.py basics <SR Legacy folder> <FNDDS folder> ../../dotnet/HealthMonitor.Desktop/foods`.
2. Products: `python3 fetch.py <new folder>` (about ten minutes), then `python3 build.py products <that folder> ../../dotnet/HealthMonitor.Desktop/foods`. It prints what it left out and why.
3. Run the `food` checks: `dotnet run --project dotnet/HealthMonitor.Smoke -- food`.

Do not add data copied from the shops' websites: it is not ours to share.
