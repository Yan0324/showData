#!/usr/bin/env python3
"""生成一份符合 WeighSense 导出格式的样例 JSON，用于前端联调与回归验证。

只依赖标准库。用法：
    python3 make_sample.py [输出路径] [记录数]
"""
import json
import math
import random
import sys
from datetime import datetime, timedelta, timezone

OUT = sys.argv[1] if len(sys.argv) > 1 else "sample-export.json"
COUNT = int(sys.argv[2]) if len(sys.argv) > 2 else 420

TZ = timezone(timedelta(hours=8))
random.seed(20261212)

PRODUCTS = [
    {"id": "P1", "name": "产品 A", "nominalG": 5.0, "toleranceG": 0.1, "enabled": True},
    {"id": "P2", "name": "产品 B", "nominalG": 10.0, "toleranceG": 0.2, "enabled": True},
    {"id": "P3", "name": "产品 C", "nominalG": 100.0, "toleranceG": 0.5, "enabled": True},
]

# 每个产品各自的偏差特征（mg），让对比图有区分度
PROFILE = {
    "P1": {"bias": -4.0, "sd": 9.0, "unstable": 0.06, "empty": 0.02},
    "P2": {"bias": 25.0, "sd": 70.0, "unstable": 0.04, "empty": 0.01},
    "P3": {"bias": 90.0, "sd": 180.0, "unstable": 0.10, "empty": 0.03},
}


def make_curve(final_mg, duration_ms=1200, step_ms=20):
    """一条像真的一样的称重曲线：空载 → 上升 → 过冲 → 稳定。"""
    pts = []
    for t in range(0, duration_ms + 1, step_ms):
        if t < 120:
            w = random.gauss(0, 15)
        elif t < 380:
            r = (t - 120) / 260.0
            w = final_mg * (1 - math.exp(-3.2 * r)) + random.gauss(0, final_mg * 0.02)
        else:
            settle = 1 - math.exp(-(t - 380) / 220.0)
            w = final_mg * (1 + 0.012 * (1 - settle)) + random.gauss(0, 12)
        pts.append([t, int(round(w))])
    return pts


def main():
    start = datetime(2026, 12, 11, 8, 0, 0, tzinfo=TZ)
    measurements = []
    for i in range(COUNT):
        p = random.choices(PRODUCTS, weights=[5, 3, 2])[0]
        prof = PROFILE[p["id"]]
        nominal_mg = int(round(p["nominalG"] * 1000))
        at = start + timedelta(seconds=i * 47 + random.randint(0, 20))

        roll = random.random()
        if roll < prof["empty"]:
            status, status_text, weight = "Empty", "空转", 0
            curve = make_curve(random.gauss(0, 20))
            deviation = None
        elif roll < prof["empty"] + prof["unstable"]:
            status, status_text = "Unstable", "不稳定"
            weight = int(round(nominal_mg + random.gauss(prof["bias"] * 8, prof["sd"] * 6)))
            curve = make_curve(weight)
            deviation = weight - nominal_mg
        else:
            status, status_text = "Valid", "有效"
            weight = int(round(nominal_mg + random.gauss(prof["bias"], prof["sd"])))
            curve = make_curve(weight)
            deviation = weight - nominal_mg

        measurements.append({
            "id": i + 1,
            "productId": p["id"],
            "productName": p["name"],
            "nominalMg": nominal_mg,
            "weightMg": weight,
            "deviationMg": deviation,
            "status": status,
            "statusText": status_text,
            "measuredAt": at.isoformat(),
            "stableMs": None if status == "Empty" else random.randint(260, 900),
            "sampleCount": len(curve),
            "stableStdMg": None if status != "Valid" else random.randint(2, 25),
            "peakMg": max(w for _, w in curve),
            "minMg": min(w for _, w in curve),
            "qualityFlags": 0,
            # 少量记录故意不带曲线，验证前端空曲线分支
            "curve": [] if i % 97 == 0 else curve,
        })

    bundle = {
        "schemaVersion": 1,
        "app": "WeighSense",
        "exportedAt": (start + timedelta(days=1)).isoformat(),
        "range": {"productId": None, "from": None, "toExclusive": None, "count": len(measurements)},
        "criteria": {
            "sigmaLimitG": 0.02, "rangeLimitG": 0.05, "minSamples": 30,
            "emptyDetectMs": 3000, "stableBandMg": 20, "stableWindowMs": 200,
            "holdAfterStableMs": 200, "slopeLimitMgS": 50, "maxMeasureMs": 5000,
            "measureTimeoutMs": 8000, "startWeightMg": 500,
        },
        "products": PRODUCTS,
        "measurements": measurements,
    }

    with open(OUT, "w", encoding="utf-8") as f:
        json.dump(bundle, f, ensure_ascii=False, separators=(",", ":"))
    print(f"wrote {OUT}: {len(measurements)} records, {round(len(json.dumps(bundle, ensure_ascii=False)) / 1024)} KB")


if __name__ == "__main__":
    main()
