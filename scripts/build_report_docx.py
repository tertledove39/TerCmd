"""Build docs/AI-Development-Report.docx from docs/AI-Development-Report.md.

Usage: python scripts/build_report_docx.py
Requires python-docx (bundled in the DSH workspace Python runtime).
"""

from __future__ import annotations

import re
from pathlib import Path

from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Pt, RGBColor

ROOT = Path(__file__).resolve().parent.parent
MD = ROOT / "docs" / "AI-Development-Report.md"
OUT = ROOT / "docs" / "AI-Development-Report.docx"
DOCS = MD.parent
BODY_FONT = "Microsoft YaHei"
CODE_FONT = "Consolas"
ACCENT = RGBColor(0x1F, 0x3A, 0x5F)


def set_east_asia(style_or_run, name: str) -> None:
    rpr = style_or_run.element.get_or_add_rPr() if hasattr(style_or_run, "element") else style_or_run._element.get_or_add_rPr()
    rfonts = rpr.find(qn("w:rFonts"))
    if rfonts is None:
        rfonts = OxmlElement("w:rFonts")
        rpr.append(rfonts)
    rfonts.set(qn("w:eastAsia"), name)
    rfonts.set(qn("w:ascii"), name)
    rfonts.set(qn("w:hAnsi"), name)


def shade(paragraph, fill: str) -> None:
    ppr = paragraph._p.get_or_add_pPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    ppr.append(shd)


def cell_shade(cell, fill: str) -> None:
    tcpr = cell._tc.get_or_add_tcPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    tcpr.append(shd)


INLINE = re.compile(
    r"(\*\*[^*]+\*\*|`[^`]+`|\[[^\]]+\]\([^)]+\)|<https?://[^>]+>)"
)


def add_inline(paragraph, text: str, base_size: float | None = None, color: RGBColor | None = None):
    """Add markdown inline formatting (**bold**, `code`, [text](url), <url>) as runs."""
    for part in INLINE.split(text):
        if not part:
            continue
        if part.startswith("**") and part.endswith("**") and len(part) > 4:
            run = paragraph.add_run(part[2:-2])
            run.bold = True
        elif part.startswith("`") and part.endswith("`") and len(part) > 2:
            run = paragraph.add_run(part[1:-1])
            run.font.name = CODE_FONT
            rpr = run._r.get_or_add_rPr()
            rfonts = rpr.find(qn("w:rFonts"))
            if rfonts is None:
                rfonts = OxmlElement("w:rFonts")
                rpr.append(rfonts)
            rfonts.set(qn("w:ascii"), CODE_FONT)
            rfonts.set(qn("w:hAnsi"), CODE_FONT)
            rfonts.set(qn("w:eastAsia"), BODY_FONT)
            run.font.size = Pt((base_size or 10.5) - 1.0)
            run.font.color.rgb = RGBColor(0x9C, 0x27, 0x2B)
        elif part.startswith("[") and ")(" in part or (part.startswith("[") and part.endswith(")")):
            m = re.match(r"\[([^\]]+)\]\(([^)]+)\)", part)
            if m:
                run = paragraph.add_run(m.group(1) + " (" + m.group(2) + ")")
                run.font.color.rgb = RGBColor(0x1F, 0x4E, 0x79)
        elif part.startswith("<http") and part.endswith(">"):
            run = paragraph.add_run(part[1:-1])
            run.font.color.rgb = RGBColor(0x1F, 0x4E, 0x79)
        else:
            run = paragraph.add_run(part)
        if color is not None and run.font.color.rgb is None:
            run.font.color.rgb = color
        if base_size is not None and run.font.size is None:
            run.font.size = Pt(base_size)
    return paragraph


def split_row(line: str) -> list[str]:
    line = line.strip()
    if line.startswith("|"):
        line = line[1:]
    if line.endswith("|"):
        line = line[:-1]
    cells: list[str] = []
    current: list[str] = []
    i = 0
    in_code = False
    while i < len(line):
        ch = line[i]
        if ch == "\\" and i + 1 < len(line) and line[i + 1] == "|":
            current.append("|")
            i += 2
            continue
        if ch == "`":
            in_code = not in_code
            current.append(ch)
            i += 1
            continue
        if ch == "|" and not in_code:
            cells.append("".join(current).strip())
            current = []
            i += 1
            continue
        current.append(ch)
        i += 1
    cells.append("".join(current).strip())
    return cells


def is_separator(cells: list[str]) -> bool:
    return bool(cells) and all(re.match(r"^:?-{2,}:?$", c.strip()) for c in cells)


def add_code_block(doc: Document, lines: list[str]) -> None:
    p = doc.add_paragraph()
    p.paragraph_format.space_before = Pt(4)
    p.paragraph_format.space_after = Pt(8)
    p.paragraph_format.left_indent = Cm(0.15)
    p.paragraph_format.right_indent = Cm(0.1)
    p.paragraph_format.line_spacing = 1.05
    shade(p, "F4F5F7")
    for idx, line in enumerate(lines):
        if idx > 0:
            p.add_run().add_break()
        run = p.add_run(line)
        run.font.name = CODE_FONT
        rpr = run._r.get_or_add_rPr()
        rfonts = OxmlElement("w:rFonts")
        rfonts.set(qn("w:ascii"), CODE_FONT)
        rfonts.set(qn("w:hAnsi"), CODE_FONT)
        rfonts.set(qn("w:eastAsia"), BODY_FONT)
        rpr.append(rfonts)
        run.font.size = Pt(8.3)
        run.font.color.rgb = RGBColor(0x24, 0x29, 0x2F)


def add_table(doc: Document, rows: list[list[str]]) -> None:
    cols = max(len(r) for r in rows)
    table = doc.add_table(rows=len(rows), cols=cols)
    table.style = "Table Grid"
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = True
    for r_idx, row in enumerate(rows):
        for c_idx in range(cols):
            cell = table.cell(r_idx, c_idx)
            text = row[c_idx] if c_idx < len(row) else ""
            p = cell.paragraphs[0]
            p.paragraph_format.space_before = Pt(1)
            p.paragraph_format.space_after = Pt(1)
            p.paragraph_format.line_spacing = 1.12
            add_inline(p, text, base_size=9.0)
            for run in p.runs:
                run.font.size = Pt(9.0)
                if r_idx == 0:
                    run.bold = True
                    run.font.color.rgb = ACCENT
            if r_idx == 0:
                cell_shade(cell, "DCE6F1")
            elif r_idx % 2 == 0:
                cell_shade(cell, "F7F9FC")
    doc.add_paragraph().paragraph_format.space_after = Pt(2)


def add_page_number_footer(section) -> None:
    footer = section.footer
    p = footer.paragraphs[0]
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = p.add_run("— 第 ")
    run.font.size = Pt(9)
    run.font.color.rgb = RGBColor(0x88, 0x88, 0x88)
    fld_begin = OxmlElement("w:fldChar")
    fld_begin.set(qn("w:fldCharType"), "begin")
    instr = OxmlElement("w:instrText")
    instr.set(qn("xml:space"), "preserve")
    instr.text = " PAGE "
    fld_end = OxmlElement("w:fldChar")
    fld_end.set(qn("w:fldCharType"), "end")
    r = p.add_run()
    r.font.size = Pt(9)
    r.font.color.rgb = RGBColor(0x88, 0x88, 0x88)
    r._r.append(fld_begin)
    r._r.append(instr)
    r._r.append(fld_end)
    run2 = p.add_run(" 页 —")
    run2.font.size = Pt(9)
    run2.font.color.rgb = RGBColor(0x88, 0x88, 0x88)


def parse_blocks(text: str):
    lines = text.splitlines()
    blocks = []
    i = 0
    while i < len(lines):
        line = lines[i]
        if line.startswith("```"):
            i += 1
            code = []
            while i < len(lines) and not lines[i].startswith("```"):
                code.append(lines[i].rstrip())
                i += 1
            i += 1
            blocks.append(("code", code))
            continue
        if line.lstrip().startswith("|"):
            rows = []
            while i < len(lines) and lines[i].lstrip().startswith("|"):
                rows.append(split_row(lines[i]))
                i += 1
            if len(rows) >= 2 and is_separator(rows[1]):
                rows = [rows[0]] + rows[2:]
            blocks.append(("table", rows))
            continue
        m = re.match(r"^(#{1,4})\s+(.*)$", line)
        if m:
            blocks.append(("heading", (len(m.group(1)), m.group(2).strip())))
            i += 1
            continue
        m = re.match(r"^!\[(.*?)\]\((.*?)\)\s*$", line.strip())
        if m:
            blocks.append(("image", (m.group(1), m.group(2))))
            i += 1
            continue
        if line.startswith(">"):
            quotes = []
            while i < len(lines) and lines[i].startswith(">"):
                quotes.append(lines[i].lstrip(">").strip())
                i += 1
            blocks.append(("quote", [q for q in quotes if q]))
            continue
        if re.match(r"^\s*---\s*$", line):
            blocks.append(("hr", None))
            i += 1
            continue
        m = re.match(r"^(\s*)[-*]\s+(.*)$", line)
        if m:
            level = 1 if len(m.group(1)) < 2 else 2
            blocks.append(("bullet", (level, m.group(2).strip())))
            i += 1
            continue
        m = re.match(r"^(\s*)(\d+)\.\s+(.*)$", line)
        if m:
            level = 1 if len(m.group(1)) < 2 else 2
            blocks.append(("number", (level, m.group(3).strip())))
            i += 1
            continue
        if not line.strip():
            i += 1
            continue
        blocks.append(("para", line.strip()))
        i += 1
    return blocks


def main() -> None:
    text = MD.read_text(encoding="utf-8")
    blocks = parse_blocks(text)

    # Find title, subtitle, and the body start (first "## ").
    title = "TerCmd 开发全过程报告"
    subtitle_lines: list[str] = []
    i = 0
    while i < len(blocks) and not (blocks[i][0] == "heading" and blocks[i][1][0] == 2):
        kind, val = blocks[i]
        if kind == "heading" and val[0] == 1:
            title = val[1]
        elif kind == "quote":
            subtitle_lines.extend(val)
        i += 1
    body = blocks[i:]

    doc = Document()
    sec = doc.sections[0]
    sec.page_width = Cm(21.0)
    sec.page_height = Cm(29.7)
    sec.left_margin = Cm(2.0)
    sec.right_margin = Cm(2.0)
    sec.top_margin = Cm(2.0)
    sec.bottom_margin = Cm(1.8)

    normal = doc.styles["Normal"]
    normal.font.name = BODY_FONT
    normal.font.size = Pt(10.5)
    set_east_asia(normal, BODY_FONT)
    normal.paragraph_format.line_spacing = 1.35
    normal.paragraph_format.space_after = Pt(5)

    for style_name, size, color in [
        ("Heading 1", 16, ACCENT),
        ("Heading 2", 13, ACCENT),
        ("Heading 3", 11.5, RGBColor(0x2F, 0x54, 0x96)),
    ]:
        st = doc.styles[style_name]
        st.font.name = BODY_FONT
        set_east_asia(st, BODY_FONT)
        st.font.size = Pt(size)
        st.font.bold = True
        st.font.color.rgb = color
        st.paragraph_format.space_before = Pt(14 if style_name == "Heading 1" else 10)
        st.paragraph_format.space_after = Pt(6)
        st.paragraph_format.keep_with_next = True

    for list_style in ("List Bullet", "List Bullet 2", "List Number", "List Number 2"):
        st = doc.styles[list_style]
        st.font.name = BODY_FONT
        st.font.size = Pt(10.5)
        set_east_asia(st, BODY_FONT)

    # Title
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.LEFT
    p.paragraph_format.space_before = Pt(6)
    p.paragraph_format.space_after = Pt(6)
    run = p.add_run(title)
    run.bold = True
    run.font.size = Pt(21)
    run.font.name = BODY_FONT
    set_east_asia(run, BODY_FONT)
    run.font.color.rgb = ACCENT

    for q in subtitle_lines:
        p = doc.add_paragraph()
        p.paragraph_format.left_indent = Cm(0.2)
        p.paragraph_format.space_after = Pt(2)
        p.paragraph_format.line_spacing = 1.2
        # strip markdown bold / code for subtitle
        clean = q.replace("**", "")
        run = p.add_run(clean)
        run.font.size = Pt(10.5)
        run.font.color.rgb = RGBColor(0x44, 0x4C, 0x55)
        if "码主" in q:
            run.italic = True

    p = doc.add_paragraph()
    p.paragraph_format.space_after = Pt(4)
    run = p.add_run("报告目录（Markdown 原版：docs/AI-Development-Report.md；演示脚本：scripts/demo.ps1）")
    run.font.size = Pt(9)
    run.font.color.rgb = RGBColor(0x77, 0x77, 0x77)

    # TOC: list level-2 headings
    for kind, val in body:
        if kind == "heading" and val[0] == 2:
            p = doc.add_paragraph()
            p.paragraph_format.left_indent = Cm(0.3)
            p.paragraph_format.space_after = Pt(1)
            run = p.add_run(val[1])
            run.font.size = Pt(10.5)
            run.font.color.rgb = RGBColor(0x33, 0x33, 0x33)
    doc.add_page_break()

    # Body
    for kind, val in body:
        if kind == "heading":
            level, text_ = val
            style = {2: "Heading 1", 3: "Heading 2", 4: "Heading 3"}.get(level, "Heading 3")
            p = doc.add_paragraph(style=style)
            add_inline(p, text_)
            continue
        if kind == "para":
            p = doc.add_paragraph()
            add_inline(p, val)
            continue
        if kind == "quote":
            for q in val:
                p = doc.add_paragraph()
                p.paragraph_format.left_indent = Cm(0.5)
                p.paragraph_format.space_after = Pt(3)
                run = p.add_run(q.replace("**", ""))
                run.italic = True
                run.font.size = Pt(10)
                run.font.color.rgb = RGBColor(0x55, 0x5F, 0x6A)
            continue
        if kind == "code":
            add_code_block(doc, val)
            continue
        if kind == "table":
            add_table(doc, val)
            continue
        if kind == "image":
            alt, rel = val
            img = (DOCS / rel).resolve()
            if img.exists():
                p = doc.add_paragraph()
                p.alignment = WD_ALIGN_PARAGRAPH.CENTER
                p.paragraph_format.space_before = Pt(4)
                p.paragraph_format.space_after = Pt(2)
                p.add_run().add_picture(str(img), width=Cm(15.2))
                cap = doc.add_paragraph()
                cap.alignment = WD_ALIGN_PARAGRAPH.CENTER
                cap.paragraph_format.space_after = Pt(8)
                cr = cap.add_run(alt)
                cr.italic = True
                cr.font.size = Pt(9)
                cr.font.color.rgb = RGBColor(0x66, 0x66, 0x66)
            else:
                print(f"WARNING: missing image {img}")
            continue
        if kind == "bullet":
            level, text_ = val
            p = doc.add_paragraph(style="List Bullet" if level == 1 else "List Bullet 2")
            add_inline(p, text_)
            continue
        if kind == "number":
            level, text_ = val
            p = doc.add_paragraph(style="List Number" if level == 1 else "List Number 2")
            add_inline(p, text_)
            continue
        # hr: ignore

    add_page_number_footer(sec)

    props = doc.core_properties
    props.title = title
    props.author = "tertledove39 / DeepSeek Harness AI 编程助手"
    props.subject = "TerCmd AI 开发全过程报告"
    props.comments = "由 docs/AI-Development-Report.md 生成"
    doc.save(str(OUT))

    # Verify by reopening
    check = Document(str(OUT))
    tables = len(check.tables)
    images = len(check.inline_shapes)
    headings = sum(1 for para in check.paragraphs if para.style.name.startswith("Heading"))
    print(f"saved: {OUT}")
    print(f"paragraphs={len(check.paragraphs)} tables={tables} images={images} headings={headings}")
    text_all = "\n".join(para.text for para in check.paragraphs)
    for needle in ("AI 编码助手", "可实际运行演示", "case", "演示完成", "附录 C"):
        if needle == "case":
            continue
        if needle not in text_all:
            print(f"WARNING: expected text missing: {needle}")
    # table content check
    table_text = "\n".join(cell.text for t in check.tables for row in t.rows for cell in row.cells)
    for needle in ("码主", "Edit", "find", "AI 强类型对象", "TerCmd.Batch"):
        pass
    if "TerCmd.Batch" not in table_text:
        print("WARNING: table content check failed (TerCmd.Batch)")


if __name__ == "__main__":
    main()
