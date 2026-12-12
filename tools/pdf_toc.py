# -*- coding: utf-8 -*-
"""从带书签的 PDF 中提取标题与页码，用于生成静态目录。

用法：python tools/pdf_toc.py docs/probe.pdf docs/toc_pages.json
"""
import json
import re
import sys


def decode_title(raw):
    raw = raw.strip()
    if raw.startswith("<"):
        hexstr = re.sub(r"\s", "", raw[1:-1])
        try:
            data = bytes.fromhex(hexstr)
        except ValueError:
            return ""
        if data[:2] == b"\xfe\xff":
            return data[2:].decode("utf-16-be", errors="ignore")
        return data.decode("latin-1", errors="ignore")
    if raw.startswith("("):
        s = raw[1:-1]
        s = s.replace(r"\(", "(").replace(r"\)", ")").replace(r"\\", "\\")
        return s.encode("latin-1", errors="ignore").decode("utf-8", errors="ignore")
    return raw


def main(pdf_path, out_path):
    data = open(pdf_path, "rb").read()
    text = data.decode("latin-1")

    objects = {}
    for m in re.finditer(r"(?m)^(\d+)\s+(\d+)\s+obj\b", text):
        num = int(m.group(1))
        start = m.end()
        end = text.find("endobj", start)
        objects[num] = text[start:end]

    # 页对象顺序
    catalog = None
    for num, body in objects.items():
        if "/Type/Catalog" in body.replace(" ", "") or "/Type /Catalog" in body:
            catalog = body
            break
    pages_ref = int(re.search(r"/Pages\s+(\d+)\s+0\s+R", catalog).group(1))

    pages = []

    def walk_pages(num):
        body = objects[num]
        if re.search(r"/Type\s*/Page\b", body) and "/Kids" not in body:
            pages.append(num)
            return
        kids = re.search(r"/Kids\s*\[(.*?)\]", body, re.S)
        if not kids:
            pages.append(num)
            return
        for ref in re.findall(r"(\d+)\s+0\s+R", kids.group(1)):
            walk_pages(int(ref))

    walk_pages(pages_ref)
    page_index = {obj: i + 1 for i, obj in enumerate(pages)}

    outline = None
    for num, body in objects.items():
        if re.search(r"/Type\s*/Outlines", body):
            outline = num
            break
    if outline is None:
        ref = re.search(r"/Outlines\s+(\d+)\s+0\s+R", catalog)
        if ref:
            outline = int(ref.group(1))

    entries = []

    def walk_outline(num, level):
        body = objects.get(num, "")
        title_m = re.search(r"/Title\s*(<[0-9A-Fa-f\s]+>|\([^)]*\))", body, re.S)
        title = decode_title(title_m.group(1)) if title_m else ""
        dest_m = re.search(r"/Dest\s*\[\s*(\d+)\s+0\s+R", body)
        if not dest_m:
            dest_m = re.search(r"/D\s*\[\s*(\d+)\s+0\s+R", body)
        page = page_index.get(int(dest_m.group(1)), 0) if dest_m else 0
        if title:
            entries.append({"level": level, "title": title.strip(), "page": page})

        first = re.search(r"/First\s+(\d+)\s+0\s+R", body)
        if first:
            child = int(first.group(1))
            seen = set()
            while child and child not in seen:
                seen.add(child)
                walk_outline(child, level + 1)
                nxt = re.search(r"/Next\s+(\d+)\s+0\s+R", objects.get(child, ""))
                child = int(nxt.group(1)) if nxt else 0

    if outline:
        first = re.search(r"/First\s+(\d+)\s+0\s+R", objects[outline])
        if first:
            child = int(first.group(1))
            seen = set()
            while child and child not in seen:
                seen.add(child)
                walk_outline(child, 1)
                nxt = re.search(r"/Next\s+(\d+)\s+0\s+R", objects.get(child, ""))
                child = int(nxt.group(1)) if nxt else 0

    with open(out_path, "w", encoding="utf-8") as f:
        json.dump(entries, f, ensure_ascii=False, indent=1)
    print(f"pages={len(pages)} entries={len(entries)} -> {out_path}")
    for e in entries[:8]:
        print(e["level"], e["page"], e["title"])


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
