import hashlib
import json
from pathlib import Path
from seller_source import product_key, SAMPLES

def mesh_for_draft(draft):
    for row in json.loads(SAMPLES.read_text())["products"]:
        snapshot=row["snapshot"]
        if (product_key(draft["source"]) != product_key(row["source"]) or
            any(draft.get(k) != snapshot[k] for k in ("type","option","widthMm","depthMm","heightMm")) or
            (draft.get("visualHeightMm") or draft["heightMm"]) != snapshot["heightMm"]):
            continue
        data=(SAMPLES.parent / row["file"]).read_bytes()
        if hashlib.sha256(data).hexdigest() != row["sha256"]:
            raise ValueError("저장한 데모 모델을 검증할 수 없습니다.")
        return data
    raise ValueError("이 상품·옵션·치수에 맞는 실험 모델이 없습니다. 해당 옵션의 모델을 업로드해 주세요.")

