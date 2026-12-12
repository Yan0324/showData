# -*- coding: utf-8 -*-
"""把 docs/系统设计文档.md 排版为正式的 Word 文档。

用法：python tools/build_docx.py
"""
import json
import os
import re
from datetime import date

from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.table import WD_ALIGN_VERTICAL, WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_LINE_SPACING
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Pt, RGBColor, Emu
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MD_PATH = os.path.join(ROOT, "docs", "系统设计文档.md")
OUT_PATH = os.path.join(ROOT, "docs", "称重传感器精度验证与稳定性分析系统-系统设计文档-V2.0.docx")

CONTENT_W = Cm(16)
NAVY = RGBColor(0x1F, 0x38, 0x64)
INK = RGBColor(0x26, 0x26, 0x26)
GRAY = RGBColor(0x59, 0x59, 0x59)
WHITE = RGBColor(0xFF, 0xFF, 0xFF)


# ------------------------------------------------------------------ 基础工具
def set_run_font(run, east="宋体", ascii_="Times New Roman", size=None, bold=None, color=None):
    run.font.name = ascii_
    rpr = run._element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = OxmlElement("w:rFonts")
        rpr.insert(0, rfonts)
    rfonts.set(qn("w:ascii"), ascii_)
    rfonts.set(qn("w:hAnsi"), ascii_)
    rfonts.set(qn("w:eastAsia"), east)
    if size is not None:
        run.font.size = Pt(size)
    if bold is not None:
        run.font.bold = bold
    if color is not None:
        run.font.color.rgb = color


def style_font(style, east="宋体", ascii_="Times New Roman", size=None, bold=None, color=None):
    style.font.name = ascii_
    rpr = style.element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = OxmlElement("w:rFonts")
        rpr.insert(0, rfonts)
    rfonts.set(qn("w:ascii"), ascii_)
    rfonts.set(qn("w:hAnsi"), ascii_)
    rfonts.set(qn("w:eastAsia"), east)
    if size is not None:
        style.font.size = Pt(size)
    if bold is not None:
        style.font.bold = bold
    if color is not None:
        style.font.color.rgb = color


PPR_AFTER_SHD = (
    "w:tabs", "w:suppressAutoHyphens", "w:kinsoku", "w:wordWrap", "w:overflowPunct",
    "w:topLinePunct", "w:autoSpaceDE", "w:autoSpaceDN", "w:bidi", "w:adjustRightInd",
    "w:snapToGrid", "w:spacing", "w:ind", "w:contextualSpacing", "w:mirrorIndents",
    "w:suppressOverlap", "w:jc", "w:textDirection", "w:textAlignment",
    "w:textboxTightWrap", "w:outlineLvl", "w:divId", "w:cnfStyle", "w:rPr",
    "w:sectPr", "w:pPrChange",
)
TCPR_AFTER_SHD = (
    "w:noWrap", "w:tcMar", "w:textDirection", "w:tcFitText", "w:vAlign",
    "w:hideMark", "w:headers", "w:cellIns", "w:cellDel", "w:cellMerge", "w:tcPrChange",
)
TBLPR_AFTER_BORDERS = ("w:shd", "w:tblLayout", "w:tblCellMar", "w:tblLook",
                       "w:tblCaption", "w:tblDescription", "w:tblPrChange")
TBLPR_AFTER_CELLMAR = ("w:tblLook", "w:tblCaption", "w:tblDescription", "w:tblPrChange")


def shade_paragraph(p, fill):
    pPr = p._p.get_or_add_pPr()
    old = pPr.find(qn("w:shd"))
    if old is not None:
        pPr.remove(old)
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    pPr.insert_element_before(shd, *PPR_AFTER_SHD)


def left_border(p, color="F0B429", sz=18, space=8):
    pPr = p._p.get_or_add_pPr()
    old = pPr.find(qn("w:pBdr"))
    if old is not None:
        pPr.remove(old)
    pBdr = OxmlElement("w:pBdr")
    left = OxmlElement("w:left")
    left.set(qn("w:val"), "single")
    left.set(qn("w:sz"), str(sz))
    left.set(qn("w:space"), str(space))
    left.set(qn("w:color"), color)
    pBdr.append(left)
    pPr.insert_element_before(pBdr, "w:shd", *PPR_AFTER_SHD)


def add_field(paragraph, instr, placeholder="1"):
    run = paragraph.add_run()
    fld_begin = OxmlElement("w:fldChar")
    fld_begin.set(qn("w:fldCharType"), "begin")
    run._r.append(fld_begin)

    run2 = paragraph.add_run()
    instr_el = OxmlElement("w:instrText")
    instr_el.set(qn("xml:space"), "preserve")
    instr_el.text = f" {instr} "
    run2._r.append(instr_el)

    run3 = paragraph.add_run()
    fld_sep = OxmlElement("w:fldChar")
    fld_sep.set(qn("w:fldCharType"), "separate")
    run3._r.append(fld_sep)

    run4 = paragraph.add_run(placeholder)

    run5 = paragraph.add_run()
    fld_end = OxmlElement("w:fldChar")
    fld_end.set(qn("w:fldCharType"), "end")
    run5._r.append(fld_end)
    return [run, run2, run3, run4, run5]


def no_borders(table):
    tblPr = table._tbl.tblPr
    style = tblPr.find(qn("w:tblStyle"))
    if style is not None:
        tblPr.remove(style)
    borders = OxmlElement("w:tblBorders")
    for edge in ("top", "left", "bottom", "right", "insideH", "insideV"):
        e = OxmlElement(f"w:{edge}")
        e.set(qn("w:val"), "nil")
        borders.append(e)
    tblPr.insert_element_before(borders, *TBLPR_AFTER_BORDERS)


def table_borders(table, color="CFD7E3", sz=4):
    tblPr = table._tbl.tblPr
    old = tblPr.find(qn("w:tblBorders"))
    if old is not None:
        tblPr.remove(old)
    borders = OxmlElement("w:tblBorders")
    for edge in ("top", "left", "bottom", "right", "insideH", "insideV"):
        e = OxmlElement(f"w:{edge}")
        e.set(qn("w:val"), "single")
        e.set(qn("w:sz"), str(sz))
        e.set(qn("w:space"), "0")
        e.set(qn("w:color"), color)
        borders.append(e)
    tblPr.insert_element_before(borders, *TBLPR_AFTER_BORDERS)


def table_cell_margins(table, top=50, bottom=50, left=95, right=95):
    tblPr = table._tbl.tblPr
    old = tblPr.find(qn("w:tblCellMar"))
    if old is not None:
        tblPr.remove(old)
    mar = OxmlElement("w:tblCellMar")
    for name, val in (("top", top), ("left", left), ("bottom", bottom), ("right", right)):
        el = OxmlElement(f"w:{name}")
        el.set(qn("w:w"), str(val))
        el.set(qn("w:type"), "dxa")
        mar.append(el)
    tblPr.insert_element_before(mar, *TBLPR_AFTER_CELLMAR)


def nil_cell_borders(cell):
    tcPr = cell._tc.get_or_add_tcPr()
    old = tcPr.find(qn("w:tcBorders"))
    if old is not None:
        tcPr.remove(old)
    tb = OxmlElement("w:tcBorders")
    for edge in ("top", "left", "bottom", "right"):
        e = OxmlElement(f"w:{edge}")
        e.set(qn("w:val"), "nil")
        tb.append(e)
    tcPr.insert_element_before(tb, "w:shd", *TCPR_AFTER_SHD)


def shade_cell(cell, fill):
    tcPr = cell._tc.get_or_add_tcPr()
    old = tcPr.find(qn("w:shd"))
    if old is not None:
        tcPr.remove(old)
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    tcPr.insert_element_before(shd, *TCPR_AFTER_SHD)


def cell_text(cell, text, size=9, bold=False, color=INK, align=WD_ALIGN_PARAGRAPH.LEFT):
    cell.text = ""
    p = cell.paragraphs[0]
    p.alignment = align
    p.paragraph_format.space_before = Pt(0)
    p.paragraph_format.space_after = Pt(0)
    p.paragraph_format.line_spacing = 1.15
    add_inline(p, text, size=size, bold=bold, color=color)
    cell.vertical_alignment = WD_ALIGN_VERTICAL.CENTER


def display_width(s):
    s = re.sub(r"\*\*|`", "", s)
    return sum(2 if ord(c) > 127 else 1 for c in s)


# ------------------------------------------------------------------ 解析 Markdown
def parse_front_matter(lines):
    meta = {}
    if lines and lines[0].strip() == "---":
        i = 1
        while i < len(lines) and lines[i].strip() != "---":
            if ":" in lines[i]:
                k, v = lines[i].split(":", 1)
                meta[k.strip()] = v.strip()
            i += 1
        return meta, i + 1
    return meta, 0


def split_row(line):
    line = line.strip()
    if line.startswith("|"):
        line = line[1:]
    if line.endswith("|"):
        line = line[:-1]
    return [c.strip() for c in line.split("|")]


def is_sep(line):
    s = line.strip()
    return bool(re.match(r"^\|?[\s:\-|]+\|?$", s)) and "-" in s


def blocks(lines):
    i = 0
    n = len(lines)
    while i < n:
        raw = lines[i]
        line = raw.rstrip("\n")
        if not line.strip():
            i += 1
            continue
        if line.strip() == "---":
            i += 1
            continue
        if line.startswith("```"):
            j = i + 1
            buf = []
            while j < n and not lines[j].startswith("```"):
                buf.append(lines[j].rstrip("\n"))
                j += 1
            yield ("code", buf)
            i = j + 1
            continue
        if line.startswith("#"):
            m = re.match(r"^(#{1,4})\s+(.*)$", line)
            if m:
                yield ("h", len(m.group(1)), m.group(2).strip())
                i += 1
                continue
        if line.lstrip().startswith("|") and i + 1 < n and is_sep(lines[i + 1]):
            header = split_row(line)
            j = i + 2
            rows = []
            while j < n and lines[j].lstrip().startswith("|"):
                rows.append(split_row(lines[j]))
                j += 1
            yield ("table", header, rows)
            i = j
            continue
        m = re.match(r"^!\[(.*?)\]\((.*?)\)\s*$", line.strip())
        if m:
            yield ("img", m.group(1), m.group(2))
            i += 1
            continue
        if line.startswith("> "):
            buf = []
            while i < n and lines[i].startswith(">"):
                buf.append(lines[i].lstrip(">").strip())
                i += 1
            yield ("quote", " ".join(buf))
            continue
        if re.match(r"^- \[ \]\s*", line):
            yield ("check", re.sub(r"^- \[ \]\s*", "", line))
            i += 1
            continue
        if re.match(r"^[-*]\s+", line):
            yield ("bullet", re.sub(r"^[-*]\s+", "", line))
            i += 1
            continue
        if re.match(r"^\d+\.\s+", line):
            yield ("num", line.strip())
            i += 1
            continue
        # 普通段落：合并连续非空行
        buf = [line.strip()]
        i += 1
        while i < n and lines[i].strip() and not re.match(
            r"^(#{1,4}\s|```|\||>\s|[-*]\s|\d+\.\s|---\s*$)", lines[i]
        ):
            buf.append(lines[i].strip())
            i += 1
        yield ("p", " ".join(buf))


# ------------------------------------------------------------------ 内容写入
INLINE_RE = re.compile(r"(\*\*.+?\*\*|`.+?`)")


def add_inline(p, s, size=None, color=None, bold=False):
    for token in INLINE_RE.split(s):
        if not token:
            continue
        if token.startswith("**") and token.endswith("**") and len(token) > 4:
            r = p.add_run(token[2:-2])
            set_run_font(r, size=size, bold=True, color=color)
        elif token.startswith("`") and token.endswith("`") and len(token) > 2:
            r = p.add_run(token[1:-1])
            set_run_font(r, east="宋体", ascii_="Consolas", size=(size - 0.5 if size else 9), color=color)
        else:
            r = p.add_run(token)
            set_run_font(r, size=size, bold=bold, color=color)


def add_heading(doc, level, text):
    p = doc.add_paragraph(style=f"Heading {level}")
    if level == 1:
        p.paragraph_format.page_break_before = True
    add_inline(p, text)
    return p


def add_caption(doc, text):
    p = doc.add_paragraph(style="DocCaption")
    p.add_run(text)
    return p


def add_body(doc, text, size=10.5):
    p = doc.add_paragraph(style="BodyText2")
    add_inline(p, text, size=size)
    return p


def add_quote(doc, text):
    p = doc.add_paragraph()
    p.paragraph_format.left_indent = Cm(0.2)
    p.paragraph_format.right_indent = Cm(0.2)
    p.paragraph_format.space_before = Pt(6)
    p.paragraph_format.space_after = Pt(8)
    p.paragraph_format.line_spacing = 1.3
    shade_paragraph(p, "FFF8E6")
    left_border(p, "F0B429", 18)
    add_inline(p, text, size=9.5, color=RGBColor(0x5B, 0x43, 0x00))


def add_code(doc, lines):
    if not lines:
        return
    for idx, line in enumerate(lines):
        p = doc.add_paragraph()
        pf = p.paragraph_format
        pf.left_indent = Cm(0.35)
        pf.right_indent = Cm(0.2)
        pf.space_before = Pt(6 if idx == 0 else 0)
        pf.space_after = Pt(6 if idx == len(lines) - 1 else 0)
        pf.line_spacing = 1.0
        shade_paragraph(p, "F4F6F9")
        # 段落标记字号与代码一致，避免行间出现额外空白
        pPr = p._p.get_or_add_pPr()
        rPr = OxmlElement("w:rPr")
        sz = OxmlElement("w:sz")
        sz.set(qn("w:val"), "16")
        rPr.append(sz)
        pPr.append(rPr)
        r = p.add_run(line if line else " ")
        set_run_font(r, east="宋体", ascii_="Consolas", size=8.2, color=RGBColor(0x1E, 0x29, 0x3B))


def add_bullet(doc, text):
    p = doc.add_paragraph(style="List Bullet")
    p.paragraph_format.space_before = Pt(0)
    p.paragraph_format.space_after = Pt(2)
    p.paragraph_format.line_spacing = 1.35
    add_inline(p, text, size=10.5)


def add_number(doc, text):
    m = re.match(r"^(\d+)\.\s+(.*)$", text)
    num, body = (m.group(1), m.group(2)) if m else ("", text)
    p = doc.add_paragraph()
    p.paragraph_format.left_indent = Cm(0.74)
    p.paragraph_format.first_line_indent = Cm(-0.74)
    p.paragraph_format.space_before = Pt(0)
    p.paragraph_format.space_after = Pt(2)
    p.paragraph_format.line_spacing = 1.35
    r = p.add_run(f"{num}. " if num else "")
    set_run_font(r, size=10.5)
    add_inline(p, body, size=10.5)


def add_image(doc, alt, path):
    full = os.path.join(os.path.dirname(MD_PATH), path.replace("/", os.sep))
    if not os.path.exists(full):
        add_body(doc, f"[缺少图片：{path}]")
        return
    with Image.open(full) as im:
        w, h = im.size
    width = CONTENT_W
    if h / w * width > Cm(19.5):
        width = Emu(int(Cm(19.5) * w / h))
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_before = Pt(8)
    p.paragraph_format.space_after = Pt(2)
    p.paragraph_format.keep_with_next = True
    p.add_run().add_picture(full, width=width)
    cap = doc.add_paragraph(style="DocCaption")
    cap.paragraph_format.keep_with_next = False
    cap.add_run(alt)


def add_table(doc, header, rows, size=None):
    cols = len(header)
    if size is None:
        size = 9 if cols >= 5 else 9.5
    # 含长英文标识符的表降一档字号，避免 WeighingCurve 之类的名字被折断
    longest = 0
    for cell in list(header) + [c for r in rows for c in r]:
        for token in re.findall(r"[A-Za-z0-9_\.]+", str(cell)):
            longest = max(longest, len(token))
    if longest >= 12 and size > 9:
        size = 9

    req = []
    for c in range(cols):
        vals = [header[c]] + [r[c] for r in rows if c < len(r)]
        mx = 0.0
        for v in vals:
            v = re.sub(r"\*\*|`", "", v)
            cw = size / 72 * 2.54
            mx = max(mx, sum(cw if ord(ch) > 127 else cw * 0.55 for ch in v))
            # 英文标识符不能被随意折断，按最长单词给最小宽度
            for token in re.findall(r"[A-Za-z0-9_\.]+", v):
                mx = max(mx, len(token) * cw * 0.65)
        req.append(min(11.5, max(1.5, mx + 0.45)))

    total = sum(req)
    col_cm = [r * 16.0 / total for r in req]

    table = doc.add_table(rows=1, cols=cols)
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    table_borders(table)
    table_cell_margins(table)

    hdr = table.rows[0]
    trPr = hdr._tr.get_or_add_trPr()
    cant = OxmlElement("w:cantSplit")
    cant.set(qn("w:val"), "true")
    trPr.append(cant)
    th = OxmlElement("w:tblHeader")
    th.set(qn("w:val"), "true")
    trPr.append(th)

    for i, text in enumerate(header):
        c = hdr.cells[i]
        c.width = Cm(col_cm[i])
        cell_text(c, text, size=size, bold=True, color=WHITE)
        shade_cell(c, "1F3864")
        for para in c.paragraphs:
            para.paragraph_format.keep_with_next = True

    for i in range(cols):
        table.columns[i].width = Cm(col_cm[i])

    for ri, row in enumerate(rows):
        tr = table.add_row()
        trPr = tr._tr.get_or_add_trPr()
        cant = OxmlElement("w:cantSplit")
        cant.set(qn("w:val"), "true")
        trPr.append(cant)
        for ci in range(cols):
            c = tr.cells[ci]
            c.width = Cm(col_cm[ci])
            txt = row[ci] if ci < len(row) else ""
            cell_text(c, txt, size=size)
            if ri % 2 == 1:
                shade_cell(c, "F4F7FB")
        if len(rows) <= 8 and ri < len(rows) - 1:
            for c in tr.cells:
                for para in c.paragraphs:
                    para.paragraph_format.keep_with_next = True

    # 表后留白
    sp = doc.add_paragraph()
    sp.paragraph_format.space_before = Pt(0)
    sp.paragraph_format.space_after = Pt(0)
    sp.paragraph_format.line_spacing = 0.6
    r = sp.add_run("")
    set_run_font(r, size=4)


# ------------------------------------------------------------------ 文档骨架
def setup_document():
    doc = Document()
    sec = doc.sections[0]
    sec.page_width = Cm(21)
    sec.page_height = Cm(29.7)
    sec.top_margin = Cm(2.5)
    sec.bottom_margin = Cm(2.4)
    sec.left_margin = Cm(2.5)
    sec.right_margin = Cm(2.5)
    sec.header_distance = Cm(1.3)
    sec.footer_distance = Cm(1.4)
    sec.different_first_page_header_footer = True

    normal = doc.styles["Normal"]
    style_font(normal, size=10.5, color=INK)
    normal.paragraph_format.line_spacing = 1.45
    normal.paragraph_format.space_after = Pt(5)
    normal.paragraph_format.space_before = Pt(0)

    for name, size, color, before, after in (
        ("Heading 1", 17, NAVY, 6, 12),
        ("Heading 2", 13.5, NAVY, 14, 6),
        ("Heading 3", 11.5, RGBColor(0x1A, 0x1A, 0x1A), 10, 4),
    ):
        st = doc.styles[name]
        style_font(st, east="黑体", ascii_="Arial", size=size, bold=True, color=color)
        st.paragraph_format.space_before = Pt(before)
        st.paragraph_format.space_after = Pt(after)
        st.paragraph_format.keep_with_next = True
        st.paragraph_format.line_spacing = 1.2

    from docx.enum.style import WD_STYLE_TYPE

    cap = doc.styles.add_style("DocCaption", WD_STYLE_TYPE.PARAGRAPH)
    cap.base_style = doc.styles["Normal"]
    style_font(cap, east="宋体", ascii_="Times New Roman", size=9, bold=True,
               color=RGBColor(0x40, 0x40, 0x40))
    cap.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
    cap.paragraph_format.space_before = Pt(5)
    cap.paragraph_format.space_after = Pt(3)
    cap.paragraph_format.keep_with_next = True
    cap.paragraph_format.line_spacing = 1.1

    body = doc.styles.add_style("BodyText2", WD_STYLE_TYPE.PARAGRAPH)
    body.base_style = doc.styles["Normal"]
    body.paragraph_format.first_line_indent = Cm(0.74)
    body.paragraph_format.line_spacing = 1.5
    body.paragraph_format.space_after = Pt(6)
    body.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.JUSTIFY

    # 目录字段打开时自动更新
    settings = doc.settings.element
    update = OxmlElement("w:updateFields")
    update.set(qn("w:val"), "true")
    settings.append(update)
    return doc


def add_header_footer(doc, title):
    sec = doc.sections[0]
    hp = sec.header.paragraphs[0]
    hp.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    r = hp.add_run(title)
    set_run_font(r, size=8.5, color=RGBColor(0x80, 0x80, 0x80))
    pPr = hp._p.get_or_add_pPr()
    pBdr = OxmlElement("w:pBdr")
    bottom = OxmlElement("w:bottom")
    bottom.set(qn("w:val"), "single")
    bottom.set(qn("w:sz"), "4")
    bottom.set(qn("w:space"), "4")
    bottom.set(qn("w:color"), "D0D7E2")
    pBdr.append(bottom)
    pPr.insert_element_before(pBdr, "w:shd", *PPR_AFTER_SHD)

    fp = sec.footer.paragraphs[0]
    fp.alignment = WD_ALIGN_PARAGRAPH.CENTER
    r1 = fp.add_run("第 ")
    set_run_font(r1, size=8.5, color=GRAY)
    for rr in add_field(fp, "PAGE", "1"):
        set_run_font(rr, size=8.5, color=GRAY)
    r2 = fp.add_run(" 页 / 共 ")
    set_run_font(r2, size=8.5, color=GRAY)
    for rr in add_field(fp, "NUMPAGES", "1"):
        set_run_font(rr, size=8.5, color=GRAY)
    r3 = fp.add_run(" 页")
    set_run_font(r3, size=8.5, color=GRAY)


def add_cover(doc, meta):
    for _ in range(4):
        p = doc.add_paragraph()
        p.paragraph_format.space_after = Pt(0)

    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_after = Pt(4)
    r = p.add_run("系 统 设 计 文 档")
    set_run_font(r, east="黑体", ascii_="Arial", size=14, bold=False, color=RGBColor(0x5B, 0x6B, 0x8A))

    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_before = Pt(18)
    p.paragraph_format.space_after = Pt(6)
    title = meta.get("title", "PLC 称重数据采集与统计分析系统")
    r = p.add_run(title)
    set_run_font(r, east="黑体", ascii_="Arial", size=26 if len(title) <= 16 else 22,
                 bold=True, color=NAVY)

    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_after = Pt(10)
    r = p.add_run("精 度 验 证 · 稳 定 性 分 析 · 全 程 追 溯")
    set_run_font(r, east="宋体", ascii_="Arial", size=11, color=RGBColor(0x70, 0x80, 0x99))

    line = doc.add_paragraph()
    line.alignment = WD_ALIGN_PARAGRAPH.CENTER
    pPr = line._p.get_or_add_pPr()
    pBdr = OxmlElement("w:pBdr")
    top = OxmlElement("w:top")
    top.set(qn("w:val"), "single")
    top.set(qn("w:sz"), "12")
    top.set(qn("w:space"), "1")
    top.set(qn("w:color"), "1F3864")
    pBdr.append(top)
    pPr.insert_element_before(pBdr, "w:shd", *PPR_AFTER_SHD)
    line.paragraph_format.space_before = Pt(4)
    line.paragraph_format.space_after = Pt(26)

    info = [
        ("文档编号", meta.get("docNo", "")),
        ("版　　本", meta.get("version", "")),
        ("文档状态", meta.get("status", "")),
        ("编制单位", meta.get("author", "")),
        ("编制日期", meta.get("date", "")),
    ]
    t = doc.add_table(rows=0, cols=2)
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    no_borders(t)
    t.columns[0].width = Cm(3.2)
    t.columns[1].width = Cm(6.5)
    for k, v in info:
        row = t.add_row()
        row.cells[0].width = Cm(3.2)
        row.cells[1].width = Cm(6.5)
        cell_text(row.cells[0], k, size=10.5, color=GRAY, align=WD_ALIGN_PARAGRAPH.RIGHT)
        cell_text(row.cells[1], v, size=10.5, color=INK)
        nil_cell_borders(row.cells[0])
        nil_cell_borders(row.cells[1])

    for _ in range(6):
        doc.add_paragraph()

    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    r = p.add_run("二〇二六年十二月")
    set_run_font(r, east="宋体", size=11, color=GRAY)

    doc.add_page_break()


def add_doc_control(doc, meta):
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(0)
    r = p.add_run("文档控制")
    set_run_font(r, east="黑体", ascii_="Arial", size=18, bold=True, color=NAVY)
    p.paragraph_format.space_after = Pt(10)

    def section_title(text):
        pp = doc.add_paragraph()
        pp.paragraph_format.space_before = Pt(10)
        pp.paragraph_format.space_after = Pt(4)
        rr = pp.add_run(text)
        set_run_font(rr, east="黑体", ascii_="Arial", size=11, bold=True, color=INK)

    section_title("一、文档信息")
    rows = [
        ("文档名称", f"{meta.get('title', '')} 系统设计文档"),
        ("文档编号", meta.get("docNo", "")),
        ("当前版本", meta.get("version", "")),
        ("文档状态", meta.get("status", "")),
        ("编制单位", meta.get("author", "")),
        ("编制日期", meta.get("date", "")),
        ("适用范围", "需求确认、设计评审、开发实现、测试验收、运维移交"),
    ]
    t = doc.add_table(rows=0, cols=2)
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    t.autofit = False
    table_borders(t)
    table_cell_margins(t)
    t.columns[0].width = Cm(3.2)
    t.columns[1].width = Cm(12.8)
    for k, v in rows:
        row = t.add_row()
        row.cells[0].width = Cm(3.2)
        row.cells[1].width = Cm(12.8)
        cell_text(row.cells[0], k, size=9.5, bold=True, color=NAVY)
        shade_cell(row.cells[0], "EDF2F9")
        cell_text(row.cells[1], v, size=9.5)

    section_title("二、修订记录")
    rev = [["V1.0", meta.get("date", ""), "首次发布，提交评审", meta.get("author", "")]]
    table = doc.add_table(rows=1, cols=4)
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    table_borders(table)
    table_cell_margins(table)
    widths = [2.2, 3.2, 8.0, 2.6]
    for i, w in enumerate(widths):
        table.columns[i].width = Cm(w)
    for i, h in enumerate(["版本", "日期", "修订说明", "编制"]):
        c = table.rows[0].cells[i]
        c.width = Cm(widths[i])
        cell_text(c, h, size=9.5, bold=True, color=WHITE, align=WD_ALIGN_PARAGRAPH.CENTER)
        shade_cell(c, "1F3864")
    for r in rev:
        row = table.add_row()
        for i, v in enumerate(r):
            row.cells[i].width = Cm(widths[i])
            cell_text(row.cells[i], v, size=9.5, align=WD_ALIGN_PARAGRAPH.CENTER if i != 2 else WD_ALIGN_PARAGRAPH.LEFT)

    section_title("三、审批记录")
    appr = [("编制", "", "", ""), ("审核", "", "", ""), ("批准", "", "", "")]
    table = doc.add_table(rows=1, cols=4)
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    table_borders(table)
    table_cell_margins(table, top=110, bottom=110)
    widths = [3.5, 4.0, 4.5, 4.0]
    for i, w in enumerate(widths):
        table.columns[i].width = Cm(w)
    for i, h in enumerate(["角色", "姓名", "签字", "日期"]):
        c = table.rows[0].cells[i]
        c.width = Cm(widths[i])
        cell_text(c, h, size=9.5, bold=True, color=WHITE, align=WD_ALIGN_PARAGRAPH.CENTER)
        shade_cell(c, "1F3864")
    for r in appr:
        row = table.add_row()
        for i, v in enumerate(r):
            row.cells[i].width = Cm(widths[i])
            cell_text(row.cells[i], v, size=9.5, align=WD_ALIGN_PARAGRAPH.CENTER)

    doc.add_page_break()


def add_toc(doc, entries, pages):
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.space_before = Pt(0)
    p.paragraph_format.space_after = Pt(16)
    r = p.add_run("目　　录")
    set_run_font(r, east="黑体", ascii_="Arial", size=18, bold=True, color=NAVY)

    from docx.enum.text import WD_TAB_ALIGNMENT, WD_TAB_LEADER

    for level, title in entries:
        para = doc.add_paragraph()
        pf = para.paragraph_format
        pf.tab_stops.add_tab_stop(Cm(15.9), WD_TAB_ALIGNMENT.RIGHT, WD_TAB_LEADER.DOTS)
        pf.space_before = Pt(9 if level == 1 else 1)
        pf.space_after = Pt(3 if level == 1 else 1)
        pf.line_spacing = 1.25 if level == 1 else 1.15
        if level == 2:
            pf.left_indent = Cm(0.8)
            pf.first_line_indent = Cm(-0.8)

        page_no = pages.get(title)
        if page_no is None:
            page_no = pages.get(re.sub(r"\s+", "", title), "00")

        r = para.add_run(title)
        set_run_font(r, east="黑体" if level == 1 else "宋体", ascii_="Arial",
                     size=11 if level == 1 else 10, bold=(level == 1),
                     color=NAVY if level == 1 else INK)
        r2 = para.add_run("\t" + str(page_no))
        set_run_font(r2, east="宋体", ascii_="Arial",
                     size=10.5 if level == 1 else 10, bold=(level == 1),
                     color=NAVY if level == 1 else INK)


def collect_toc_entries(lines):
    out = []
    for blk in blocks(lines):
        if blk[0] == "h" and blk[1] <= 2:
            out.append((blk[1], blk[2]))
    return out


def load_pages():
    path = os.path.join(ROOT, "docs", "toc_pages.json")
    if not os.path.exists(path):
        return {}
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    return {item["title"]: item["page"] for item in data}


def add_body_doc(doc, meta, lines):
    first_h1 = True
    prev_para = None
    for blk in blocks(lines):
        kind = blk[0]
        if kind == "h":
            _, level, text = blk
            p = add_heading(doc, min(level, 3), text)
            if level == 1:
                if first_h1:
                    p.paragraph_format.page_break_before = True
                    first_h1 = False
                else:
                    p.paragraph_format.page_break_before = True
            prev_para = p
        elif kind == "p":
            text = blk[1]
            if re.match(r"^表\s*\d", text):
                add_caption(doc, text)
                prev_para = None
            elif text.startswith("**文档结束**"):
                p = doc.add_paragraph()
                p.alignment = WD_ALIGN_PARAGRAPH.CENTER
                p.paragraph_format.space_before = Pt(18)
                r = p.add_run("— 文档结束 —")
                set_run_font(r, size=9.5, color=GRAY)
                prev_para = p
            else:
                prev_para = add_body(doc, text)
        elif kind == "bullet":
            add_bullet(doc, blk[1])
            prev_para = None
        elif kind == "num":
            add_number(doc, blk[1])
            prev_para = None
        elif kind == "check":
            p = doc.add_paragraph()
            p.paragraph_format.left_indent = Cm(0.74)
            p.paragraph_format.first_line_indent = Cm(-0.74)
            p.paragraph_format.space_after = Pt(2)
            p.paragraph_format.line_spacing = 1.35
            r = p.add_run("□　")
            set_run_font(r, size=10.5, color=NAVY)
            add_inline(p, blk[1], size=10.5)
            prev_para = p
        elif kind == "quote":
            add_quote(doc, blk[1])
            prev_para = None
        elif kind == "code":
            add_code(doc, blk[1])
            prev_para = None
        elif kind == "img":
            if prev_para is not None:
                prev_para.paragraph_format.keep_with_next = True
            add_image(doc, blk[1], blk[2])
            prev_para = None
        elif kind == "table":
            _, header, rows = blk
            add_table(doc, header, rows)
            prev_para = None


def main():
    with open(MD_PATH, encoding="utf-8") as f:
        lines = f.read().splitlines()
    meta, start = parse_front_matter(lines)
    content = lines[start:]

    doc = setup_document()
    add_header_footer(doc, "称重传感器精度验证与稳定性分析系统 · 系统设计文档")
    add_cover(doc, meta)
    add_doc_control(doc, meta)
    entries = collect_toc_entries(content)
    add_toc(doc, entries, load_pages())
    add_body_doc(doc, meta, content)

    # 文档属性
    doc.core_properties.title = f"{meta.get('title', '')} 系统设计文档"
    doc.core_properties.author = meta.get("author", "项目开发组")
    doc.core_properties.subject = "PLC 称重数据采集与统计分析"
    doc.core_properties.comments = "V1.0 评审稿"
    doc.save(OUT_PATH)
    print("saved", OUT_PATH)


if __name__ == "__main__":
    main()
