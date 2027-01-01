#!/usr/bin/env python3
"""Fetches the products sold in South Africa from the copy of its database that Open Food Facts publishes for programs:
https://huggingface.co/datasets/openfoodfacts/product-database (the website itself asks programs to use its published data).

  python3 fetch.py <new, empty output folder>

Takes about ten minutes. It can be stopped and started again: pages already there are kept.
"""
import json, os, sys, time, urllib.error, urllib.parse, urllib.request

API = "https://datasets-server.huggingface.co/filter"
KEEP = ("code", "brands", "stores_tags", "categories_tags", "quantity", "serving_quantity")
NUTRIENTS = ("energy-kcal", "energy", "proteins", "carbohydrates", "fat")
# South African barcodes, then the shops' own labels, whose barcodes often start with a 2.
QUERIES = {
    "za": "\"code\" >= '600' AND \"code\" < '602'",
    "woolworths": "\"brands\" LIKE 'Woolworths%' AND \"code\" < '3'",
    "picknpay": "\"brands\" LIKE 'Pick%ay%' AND \"code\" < '3'",
    "checkers": "\"brands\" LIKE 'Checkers%' AND \"code\" < '3'",
}


def get(where, offset):
    args = {"dataset": "openfoodfacts/product-database", "config": "default", "split": "food", "where": where, "offset": offset, "length": 100}
    for wait in (5, 15, 40, 90, 0):
        try:
            with urllib.request.urlopen(urllib.request.Request(API + "?" + urllib.parse.urlencode(args), headers={"User-Agent": "HealthMonitor-foodlist/0.1"}), timeout=90) as r:
                return json.load(r)
        except urllib.error.HTTPError as e:
            if e.code in (401, 403) or not wait:
                sys.exit(f"The service refused (HTTP {e.code}).")
        except OSError as e:
            if not wait:
                sys.exit(f"The service could not be reached: {e}")
        time.sleep(wait)


def product(row):
    names = {n["lang"]: n["text"] for n in row.get("product_name") or [] if n}
    return {**{k: row.get(k) for k in KEEP}, "product_name": names.get("main"), "product_name_en": names.get("en"),
            "nutriments": {n["name"] + "_100g": n["100g"] for n in row.get("nutriments") or [] if n["name"] in NUTRIENTS and n["100g"] is not None}}


def main(out):
    os.makedirs(out, exist_ok=True)
    for name, where in QUERIES.items():
        offset, total = 0, 1
        while offset < total:
            file = os.path.join(out, f"page-{name}-{offset:06}.json")
            if os.path.exists(file):
                total = json.load(open(file, encoding="utf-8"))["total"]
            else:
                page = get(where, offset)
                total = page["num_rows_total"]
                sold = [product(r["row"]) for r in page["rows"] if "en:south-africa" in (r["row"].get("countries_tags") or [])]
                with open(file + ".tmp", "w", encoding="utf-8") as f:
                    json.dump({"total": total, "products": sold}, f)
                os.replace(file + ".tmp", file)
                time.sleep(0.7)
            offset += 100
        print(name, total, "rows read", flush=True)


if __name__ == "__main__":
    main(sys.argv[1])
