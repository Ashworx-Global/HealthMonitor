#!/usr/bin/env python3
"""Makes the app's food lists. See README.md here for where the data comes from and how to get it.

  python3 build.py basics   <unzipped USDA SR Legacy CSV folder> <output folder>
  python3 build.py products <folder of Open Food Facts pages>    <output folder>
"""
import csv, glob, html, json, os, re, sys, unicodedata

HERE = os.path.dirname(os.path.abspath(__file__))
HEADER = "id\tname\tbrand\tshop\tkind\tkcal\tprotein\tcarbs\tfat\tportions\twords\n"
DRINKS = {"Coffee with milk", "Coffee with milk, 1 sugar", "Cappuccino or latte", "Tea with milk", "Tea with milk, 1 sugar", "Rooibos with milk", "Banana peanut butter smoothie"}


def num(v):
    return ("%.1f" % v).rstrip("0").rstrip(".") if v is not None else ""


def slug(name):
    return re.sub(r"[^a-z0-9]+", "-", name.lower()).strip("-")


def rows(file):
    for line in open(os.path.join(HERE, file), encoding="utf-8"):
        if line.strip() and not line.startswith("#"):
            yield [x.strip() for x in line.rstrip("\n").split("|")]


def write(path, lines):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(HEADER)
        f.writelines(lines)
    print(os.path.basename(path), len(lines), "foods")


def table(usda):
    """Reads one USDA download: the number of each food by its description, and its energy and nutrients per 100 g."""
    ids, per = {}, {}
    for r in csv.DictReader(open(os.path.join(usda, "food.csv"), encoding="utf-8")):
        ids.setdefault(r["description"].lower(), r["fdc_id"])
    # Energy in kcal, protein, carbohydrate, fat. The survey foods use the older numbers.
    wanted = {"1008": 0, "1003": 1, "1005": 2, "1004": 3, "208": 0, "203": 1, "205": 2, "204": 3}
    for r in csv.DictReader(open(os.path.join(usda, "food_nutrient.csv"), encoding="utf-8")):
        if r["nutrient_id"] in wanted:
            per.setdefault(r["fdc_id"], [0.0] * 4)[wanted[r["nutrient_id"]]] = float(r["amount"])
    return ids, per


def basics(legacy, survey, out):
    foods, lines = {}, []

    def portions(text):
        found = [p.rsplit("=", 1) for p in text.split(";") if p.strip()]
        return "|".join(f"{label.strip()}={float(g):g}" for label, g in found)

    for file, prefix, usda in [("basics.txt", "b-", legacy), ("cooked.txt", "k-", survey)]:
        ids, per = table(usda)
        for f in rows(file):
            name, words, source, sizes = f[:4]
            if name in foods:
                sys.exit(f"{name} is listed twice")
            foods[name] = per[ids[source.lower()]]
            if not name.startswith("."):
                kind = "drink" if len(f) > 4 and f[4] == "d" else "food"
                lines.append("\t".join([prefix + slug(name), name, "", "", kind, *map(num, foods[name]), portions(sizes), words]) + "\n")
    for name, words, whole, parts in rows("combos.txt"):
        used = [(p.rsplit("=", 1)[0].strip(), float(p.rsplit("=", 1)[1])) for p in parts.split(";")]
        weight = sum(g for _, g in used)
        foods[name] = [sum(foods[n][i] * g for n, g in used) / weight for i in range(4)]
        lines.append("\t".join(["c-" + slug(name), name, "", "", "drink" if name in DRINKS else "food", *map(num, foods[name]), f"{whole}={weight:g}", words]) + "\n")
    write(os.path.join(out, "basics.tsv"), lines)


SHOPS = [("woolworths", "Woolworths"), ("pick n pay", "Pick n Pay"), ("pick-n-pay", "Pick n Pay"), ("picknpay", "Pick n Pay"), ("pnp", "Pick n Pay"), ("no name", "Pick n Pay"),
         ("checkers", "Checkers"), ("shoprite", "Checkers"), ("ritebrand", "Checkers"), ("simple truth", "Checkers"), ("forage and feast", "Checkers"), ("spar", "Spar")]


def clean(text, limit):
    text = unicodedata.normalize("NFC", html.unescape(text or ""))
    return re.sub(r"\s+", " ", re.sub(r"[\x00-\x1f\x7f|]", " ", text)).strip(" ,-")[:limit].strip()


def products(pages, out):
    seen, kept, why = set(), {}, {}

    def drop(reason):
        why[reason] = why.get(reason, 0) + 1

    for page in sorted(glob.glob(os.path.join(pages, "page*.json"))):
        for p in json.load(open(page, encoding="utf-8"))["products"]:
            code = str(p.get("code") or "")
            if not code.isdigit() or code in seen:
                continue
            seen.add(code)
            n = p.get("nutriments") or {}

            def g(key):
                try:
                    v = float(n.get(key + "_100g"))
                    return v if v >= 0 else None
                except (TypeError, ValueError):
                    return None

            name = clean(p.get("product_name_en") or p.get("product_name"), 70)
            if len(name) < 3 or not re.search("[A-Za-z]{3}", name):
                drop("no usable name"); continue
            protein, carbs, fat = g("proteins"), g("carbohydrates"), g("fat")
            kcal = g("energy-kcal")
            if kcal is None and g("energy") is not None:
                kcal = g("energy") / 4.184
            if kcal is None:
                drop("no energy"); continue
            if None in (protein, carbs, fat):
                drop("no protein, carbohydrate or fat"); continue
            if protein + carbs + fat > 105 or kcal > 905:
                drop("impossible amounts"); continue
            tags = " ".join(p.get("categories_tags") or [])
            # Energy has to agree with what it is made of, or somebody typed kJ as kcal or misplaced a decimal point.
            # Alcohol, fibre and sweeteners add energy of their own, so allow some room.
            made = 4 * protein + 4 * carbs + 9 * fat
            if "alcohol" not in tags and "beer" not in tags and "wine" not in tags and abs(kcal - made) > max(25, 0.25 * max(kcal, made)):
                drop("energy does not fit the nutrients"); continue
            if kcal < 15 and re.search(r"(?i)\b(savanna|cider|beer|lager|wine|gin|vodka|whisky|whiskey|brandy|rum|hunter'?s dry|castle lite)\b", f"{name} {p.get('brands') or ''} {tags}") and not re.search(r"(?i)ginger|free|0[.,]0|vinegar|tonic", name):
                drop("alcohol without its energy"); continue
            brand = clean((p.get("brands") or "").split(",")[0], 30)
            if brand.isupper() and len(brand) > 4 or brand.islower():
                brand = brand.title()
            where = f"{p.get('brands') or ''} {' '.join(p.get('stores_tags') or [])}".lower()
            shops = []
            for word, shop in SHOPS:
                if re.search(r"(?<![a-z])" + re.escape(word) + r"(?![a-z])", where) and shop not in shops:
                    shops.append(shop)
            if name.isupper() and len(name) > 5 or name.islower():
                name = name.capitalize()
            name = re.sub(r"( - [^-]+)\1+$", "", name)  # "Muesli - Brand - Brand - Brand"
            # Most products have no category, so go by the name too. Nothing that is drunk as it comes has much more energy than full cream milk.
            named = re.search(r"(?i)\b(juice|water|cola|lemonade|iced tea|ice tea|smoothie|amasi|maas|kombucha|cordial|drink|milk|milkshake|nectar|cooldrink)\b", name)
            drink = bool({"en:beverages", "en:milks"} & set(p.get("categories_tags") or []) or named) and kcal <= 110 and not re.search(
                r"powder|instant|concentrate|syrup|condensed|ice cream|double cream|cream cheese|in (salt )?(juice|water|brine)|water (chestnut|biscuit|cracker)|ice lol|yogh?urt|tuna|coconut milk|jelly|sorbet|porridge|oats|pudding|custard|fruits? in",
                name.lower()) and not re.search("(?<!and-)powder|instant|dehydrated|concentrate|syrup|tea-bags|condensed|yogurt|dessert", tags)
            sizes = []
            try:
                serving = float(p.get("serving_quantity") or 0)
            except ValueError:
                serving = 0
            if 2 <= serving <= 1000:
                sizes.append(f"serving={serving:g}")
            whole = re.fullmatch(r"\s*(\d+(?:[.,]\d+)?)\s*(kg|g|l|ml)\s*", (p.get("quantity") or "").lower())
            if whole:
                size = float(whole[1].replace(",", ".")) * (1000 if whole[2] in ("kg", "l") else 1)
                if 5 <= size <= 1000 and size != serving:
                    sizes.append(f"whole pack={size:g}")
            row = "\t".join(["p-" + code, name, brand, "|".join(shops), "drink" if drink else "food", num(kcal), num(protein), num(carbs), num(fat), "|".join(sizes), ""]) + "\n"
            key = (name.lower(), brand.lower())
            if key in kept:
                drop("same name and brand as another")
            if key not in kept or (len(sizes), code) > kept[key][0]:
                kept[key] = ((len(sizes), code), row)
    print(len(seen), "products read; left out:", ", ".join(f"{v} {k}" for k, v in sorted(why.items(), key=lambda x: -x[1])))
    lines = [r for _, r in sorted(kept.values(), key=lambda x: x[1].split("\t")[1].lower() + x[1])]
    for shop in ("Woolworths", "Pick n Pay", "Checkers", "Spar"):
        print("  ", shop, sum(shop in r.split("\t")[3] for r in lines))
    write(os.path.join(out, "products.tsv"), lines)


if __name__ == "__main__":
    {"basics": basics, "products": products}[sys.argv[1]](*sys.argv[2:])
