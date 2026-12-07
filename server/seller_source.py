"""Seller-side extraction for the published option of an IKEA Korea product."""
import json
import os
import re
import ssl
import sys
from decimal import Decimal
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import urlsplit, parse_qsl
from urllib.request import Request, build_opener, HTTPRedirectHandler, HTTPSHandler
from urllib.error import URLError

SAMPLES = Path(__file__).parent / "demo_assets" / "products.json"
ARTICLE = re.compile(r"/kr/ko/p/[a-z0-9-]+-s?(\d{8})/?$")
KINDS = {"chair": "의자", "stool": "의자", "armchair": "의자", "desk": "책상",
         "table": "책상", "wardrobe": "옷장", "bed": "침대"}

def product_key(url):
    if not isinstance(url,str) or not url or len(url)>4096:
        return None
    parts = urlsplit(url)
    if parts.fragment or parts.scheme != "https" or parts.netloc.lower() not in {"www.ikea.com", "ikea.com"}:
        return None
    if any(not (key.startswith("utm_") or key in {"gclid", "fbclid"}) for key, _ in parse_qsl(parts.query, keep_blank_values=True)):
        return None
    match = ARTICLE.fullmatch(parts.path)
    return match.group(1) if match else None

class ProductPage(HTMLParser):
    def __init__(self):
        super().__init__()
        self.capture = ""
        self.parts = []
        self.documents = []
        self.dimensions = {}
        self.label = ""
        self.nested_spans = 0

    def handle_starttag(self, tag, attrs):
        if self.capture:
            if tag == "span" and self.capture in ("name", "value"):
                self.nested_spans += 1
            return
        attrs = dict(attrs)
        if tag == "script" and attrs.get("type") == "application/ld+json":
            self.capture = "json"
        elif tag == "span":
            css = attrs.get("class", "").split()
            for role in ("name", "value"):
                if "pipf-measurements-tab__measurement-" + role in css:
                    self.capture = role
        if self.capture:
            self.parts = []

    def handle_data(self, data):
        if self.capture:
            self.parts.append(data)

    def handle_endtag(self, tag):
        field = self.capture
        if not ((field == "json" and tag == "script") or (field in ("name", "value") and tag == "span")):
            return
        if field in ("name", "value") and self.nested_spans:
            self.nested_spans -= 1
            return
        value = "".join(self.parts).strip()
        if field == "json":
            try:
                node = json.loads(value)
                self.documents.extend(node if isinstance(node, list) else [node])
            except ValueError:
                pass
        elif field == "name":
            self.label = value.rstrip(":：").strip()
        elif self.label:
            # Conflicting values (e.g. measurements for two sizes) need seller confirmation.
            if self.label not in self.dimensions:
                self.dimensions[self.label] = value
            elif mm(self.dimensions[self.label]) != mm(value):
                self.dimensions[self.label] = None
            self.label = ""
        self.capture = ""

def mm(value):
    match = re.fullmatch(r"\s*(\d{1,5}(?:[.,]\d+)?)\s*(mm|cm|m)\s*", str(value))
    if not match:
        return None
    amount = Decimal(match[1].replace(",", ".")) * {"mm": 1, "cm": 10, "m": 1000}[match[2]]
    return round(amount) if 0 < amount <= 20000 else None

def parse_page(url, text):
    sku = product_key(url)
    parser = ProductPage()
    parser.feed(text)
    nodes = [item for obj in parser.documents if isinstance(obj,dict) for item in [obj, *obj.get("@graph", [])] if isinstance(item,dict)]
    product = next((p for p in nodes if p.get("@type") == "Product" and sku and
                    sku in [str(p.get(k, "")).replace(".", "").lower().removeprefix("s") for k in ("sku","mpn","productID")]), None)
    if not product:
        raise ValueError("상품 번호가 일치하는 페이지를 확인하지 못했습니다. 옵션과 자료를 직접 입력해 주세요.")
    kind = next((v for k,v in KINDS.items() if k in urlsplit(url).path.split("/")[-2 if urlsplit(url).path.endswith("/") else -1].split("-")), "")
    dims = {k:mm(v) for k,v in parser.dimensions.items()}
    width = dims.get("폭") or dims.get("최대 폭")
    depth = dims.get("깊이")
    if kind == "책상" and dims.get("길이") and width and not depth:
        width, depth = dims["길이"], width
    if kind == "침대":
        depth = depth or dims.get("길이")
    images = product.get("image", [])
    images = images if isinstance(images,list) else [images]
    photos = []
    for item in images:
        photo = item.get("contentUrl") or item.get("url") if isinstance(item,dict) else item
        if isinstance(photo,str) and urlsplit(photo).netloc == "www.ikea.com" and urlsplit(photo).scheme == "https" and photo not in photos:
            photos.append(photo)
    convertible = "-sofa-bed-" in urlsplit(url).path or "소파베드" in (product.get("name") or "")
    measured_parts = {"seatMm": dims.get("시트 높이"), "seatWidthMm": dims.get("시트 폭"),
                      "seatDepthMm": dims.get("시트 깊이")}
    return dict(source=url, name=product.get("name",""), type=kind, option=product.get("color") or sku,
                categoryChoices=["의자", "침대"] if convertible else [],
                **{k:v for k,v in measured_parts.items() if v},
                widthMm=width,depthMm=depth,heightMm=dims.get("높이") or (dims.get("침대 머리판 높이") if kind=="침대" else None),
                photos=photos[:8],article=sku)

class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None

PRODUCT_PHOTO = re.compile(r"https://www\.ikea\.com/[a-z]{2}/[a-z]{2}/images/products/[a-zA-Z0-9_-]+\.(?:jpg|jpeg|png|webp|avif)(?:\?f=[a-z]{1,3})?")

def download_product_photo(draft, url, limit, allowed_types):
    if not isinstance(url, str) or url not in draft["photos"] or not PRODUCT_PHOTO.fullmatch(url):
        raise ValueError("상품에서 가져온 사진을 선택하거나 사진 파일을 직접 올려 주세요.")
    request = Request(url, headers={"User-Agent":"Room-AR seller catalog demo/1.0",
                                    "Accept":", ".join(sorted(allowed_types))})
    opener = build_opener(NoRedirect(), HTTPSHandler(context=product_tls_context()))
    try:
        with opener.open(request, timeout=8) as response:
            mime = response.headers.get_content_type()
            if mime not in allowed_types:
                raise ValueError("선택한 상품 사진의 파일 형식을 읽을 수 없습니다. 다른 사진을 선택해 주세요.")
            raw = response.read(limit + 1)
    except (URLError, TimeoutError, OSError) as exc:
        raise ValueError("선택한 상품 사진을 불러오지 못했습니다. 다른 사진을 고르거나 직접 올려 주세요.") from exc
    if not raw or len(raw) > limit:
        raise ValueError("8 MB 이하의 상품 사진을 선택해 주세요.")
    return raw, mime

def product_tls_context():
    # A bundled python.org installation on Mac can lack its OpenSSL CA bundle.
    # Use the macOS trust roots in this case, keeping HTTPS verification enabled.
    if sys.platform == "darwin" and not any(os.environ.get(key) for key in ("SSL_CERT_FILE", "SSL_CERT_DIR")):
        roots = ssl.get_default_verify_paths()
        system_bundle = Path("/etc/ssl/cert.pem")
        if not (roots.cafile or roots.capath) and system_bundle.is_file():
            return ssl.create_default_context(cafile=str(system_bundle))
    return ssl.create_default_context()

def inspect_product(url):
    sku = product_key(url)
    if not sku:
        raise ValueError("자동 수집은 IKEA 한국 상품 링크를 지원합니다. 다른 판매처는 사진 주소·옵션·치수를 입력해 주세요.")
    if SAMPLES.exists():
        for row in json.loads(SAMPLES.read_text())["products"]:
            if product_key(row["source"]) == sku:
                return {**row["snapshot"], "source":url, "dataSource":"실험 때 저장한 상품 페이지"}
    request = Request(url, headers={"User-Agent":"Room-AR seller catalog demo/1.0", "Accept":"text/html"})
    try:
        opener = build_opener(NoRedirect(), HTTPSHandler(context=product_tls_context()))
        with opener.open(request,timeout=8) as response:
            raw = response.read(4 * 1024 * 1024 + 1)
            if len(raw) > 4 * 1024 * 1024:
                raise ValueError("상품 페이지가 너무 큽니다.")
    except (URLError, TimeoutError, OSError) as exc:
        raise ValueError("판매 페이지를 읽을 수 없습니다. 상품 자료를 직접 입력해 주세요.") from exc
    return {**parse_page(url,raw.decode("utf-8","replace")), "dataSource":"판매 페이지"}

