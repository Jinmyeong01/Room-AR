"""Create the offline Unity product catalog from the team workbook and database."""
import argparse
import json
import re
from collections import Counter
from pathlib import Path
from urllib.parse import urlsplit

import openpyxl


def sheet_products(path):
    book = openpyxl.load_workbook(path, read_only=True, data_only=True)
    try:
        rows = list(book["2_AI_입력용_Input"].values)[1:]
    finally:
        book.close()
    images = Counter(row[9] for row in rows)
    for category, group, name, url, w, d, h, component, _, image in rows:
        slug = urlsplit(url).path.rstrip("/").split("/")[-1]
        if urlsplit(url).hostname == "www.ikea.com":
            key = "ikea-" + slug.split("-")[-1]
        else:
            key = "ohou-" + slug
        item = dict(id=key, name=name, type=category.split()[0], widthMm=int(w),
                    depthMm=int(d), heightMm=int(h), group=group.split(" (")[0],
                    source=url, image=image if images[image] == 1 else "",
                    componentNote=component)
        for phrase, field in [("좌판 높이", "seatMm"), ("상판 두께", "topMm")]:
            match = re.search(phrase + r"\s*:\s*(\d+)", component or "")
            if match:
                item[field] = int(match.group(1))
        yield item


def team_products(path):
    kinds = dict(chair="의자", desk="책상", bed="침대", wardrobe="옷장")
    database = json.loads(path.read_text(encoding="utf-8-sig"))
    if database["unit"] != "mm":
        raise ValueError("Expected millimetres")
    for row in database["furniture_database"]:
        dims = row["input"]["exterior_dimensions_mm"]
        yield dict(id=row["id"], name=row["name"], type=kinds[row["category"]],
                   widthMm=dims["width"], depthMm=dims["depth"], heightMm=dims["height"],
                   group="팀 데이터", source=row["source"]["product_url"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("workbook", "database", "examples", "output"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    products = [*sheet_products(args.workbook), *team_products(args.database),
                *json.loads(args.examples.read_text(encoding="utf-8-sig"))]
    if len({p["id"] for p in products}) != len(products):
        raise ValueError("Duplicate product ID")
    args.output.write_text(json.dumps({"products": products}, ensure_ascii=False, indent=2), encoding="utf-8")
