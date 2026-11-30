#!/usr/bin/env python3
"""Reproducibly build VisionF's Vietnamese handbook PDF and source diagrams."""
from __future__ import annotations

import html
import re
from pathlib import Path

from PIL import Image as PILImage
from PIL import ImageDraw, ImageFont
from reportlab.lib import colors
from reportlab.lib.enums import TA_CENTER
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle, getSampleStyleSheet
from reportlab.lib.units import inch, mm
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas
from reportlab.platypus import (
    BaseDocTemplate, Frame, Image, KeepTogether, ListFlowable, ListItem, LongTable,
    PageBreak, PageTemplate, Paragraph, Preformatted, Spacer, Table, TableStyle,
)
from reportlab.platypus.tableofcontents import TableOfContents


ROOT = Path(__file__).resolve().parents[2]
DOCS = ROOT / "docs" / "handbook"
SOURCE = DOCS / "huong-dan-van-hanh.md"
IMAGES = DOCS / "images"
OUTPUT = ROOT / "output" / "pdf" / "VisionF-Huong-dan-van-hanh.pdf"
PAGE_W, PAGE_H = A4
LEFT, RIGHT, TOP, BOTTOM = 18 * mm, 18 * mm, 19 * mm, 17 * mm
NAVY = colors.HexColor("#12324A")
BLUE = colors.HexColor("#1670A8")
CYAN = colors.HexColor("#19A8B5")
GREEN = colors.HexColor("#18845B")
INK = colors.HexColor("#243746")
MUTED = colors.HexColor("#587083")
PALE = colors.HexColor("#EFF6FA")
GRID = colors.HexColor("#D6E2E9")


def find_font(*names: str) -> Path:
    roots = [Path("C:/Windows/Fonts"),
             Path("/usr/share/fonts/truetype/dejavu"),
             Path("/usr/share/fonts/truetype/noto")]
    for root in roots:
        for name in names:
            candidate = root / name
            if candidate.exists():
                return candidate
    raise FileNotFoundError(f"Vietnamese font not found: {names}")


def setup_fonts() -> None:
    regular = find_font("segoeui.ttf", "DejaVuSans.ttf", "NotoSans-Regular.ttf")
    bold = find_font("segoeuib.ttf", "DejaVuSans-Bold.ttf", "NotoSans-Bold.ttf")
    italic = find_font("segoeuii.ttf", "DejaVuSans-Oblique.ttf", "NotoSans-Italic.ttf")
    pdfmetrics.registerFont(TTFont("Vision", str(regular)))
    pdfmetrics.registerFont(TTFont("Vision-Bold", str(bold)))
    pdfmetrics.registerFont(TTFont("Vision-Italic", str(italic)))
    pdfmetrics.registerFontFamily("Vision", normal="Vision", bold="Vision-Bold",
                                  italic="Vision-Italic", boldItalic="Vision-Bold")
    # TableOfContents uses ReportLab's default Helvetica for dot leaders. Map
    # that alias to the embedded Vietnamese-capable face so Poppler does not
    # depend on a machine-local Base-14 font.
    pdfmetrics.registerFont(TTFont("Helvetica", str(regular)))


def pil_font(size: int, bold: bool = False) -> ImageFont.FreeTypeFont:
    path = find_font("segoeuib.ttf" if bold else "segoeui.ttf",
                     "DejaVuSans-Bold.ttf" if bold else "DejaVuSans.ttf",
                     "NotoSans-Bold.ttf" if bold else "NotoSans-Regular.ttf")
    return ImageFont.truetype(str(path), size)


def draw_card(draw, box, title, rows, accent, index=None):
    x1, y1, x2, y2 = box
    draw.rounded_rectangle(box, radius=24, fill="#FFFFFF", outline="#D2E1E9", width=3)
    draw.rounded_rectangle((x1, y1, x2, y1 + 14), radius=7, fill=accent)
    tx = x1 + 24
    if index:
        draw.ellipse((x1 + 22, y1 + 30, x1 + 66, y1 + 74), fill=accent)
        draw.text((x1 + 32, y1 + 36), str(index), font=pil_font(35, True), fill="#FFFFFF")
        tx = x1 + 78
    draw.text((tx, y1 + 30), title, font=pil_font(36, True), fill="#12324A")
    y = y1 + 88
    body_font = pil_font(34)
    max_width = x2 - x1 - 48
    for row in rows:
        words = row.split()
        current = ""
        for word in words:
            candidate = (current + " " + word).strip()
            if draw.textbbox((0, 0), candidate, font=body_font)[2] <= max_width:
                current = candidate
            else:
                if current:
                    draw.text((x1 + 24, y), current, font=body_font, fill="#38566B")
                    y += 39
                current = word
        if current:
            draw.text((x1 + 24, y), current, font=body_font, fill="#38566B")
            y += 40


def arrow(draw, p1, p2, color="#1670A8"):
    draw.line([p1, p2], fill=color, width=6)
    dx, dy = p2[0] - p1[0], p2[1] - p1[1]
    if abs(dx) >= abs(dy):
        s = 1 if dx > 0 else -1
        pts = [p2, (p2[0] - s * 16, p2[1] - 11), (p2[0] - s * 16, p2[1] + 11)]
    else:
        s = 1 if dy > 0 else -1
        pts = [p2, (p2[0] - 11, p2[1] - s * 16), (p2[0] + 11, p2[1] - s * 16)]
    draw.polygon(pts, fill=color)


def create_flow_diagram(path: Path) -> None:
    image = PILImage.new("RGB", (2100, 1390), "#F5F9FC")
    d = ImageDraw.Draw(image)
    d.text((70, 40), "VisionF | Luồng xử lý scan hiện tại", font=pil_font(42, True), fill="#12324A")
    d.text((72, 101), "Camera và nguồn thủ công là hai nhánh riêng; PLC chỉ thuộc nhánh camera.",
           font=pil_font(30), fill="#587083")
    camera = [
        ((55, 175, 425, 420), "Camera only", ["Reserve first", "Bounded queue"], "#1670A8"),
        ((455, 175, 825, 420), "Guard / PO", ["GS1 structure", "Exact PO code"], "#18845B"),
        ((855, 175, 1225, 420), "Consume RAM", ["Use eligible code first"], "#C88828"),
        ((1255, 175, 1625, 420), "PLC attempt", ["One Pass attempt", "No automatic retry"], "#B74C42"),
        ((1655, 175, 2045, 420), "Camera event", ["Pass + PlcResult", "Immutable record"], "#586AA6"),
    ]
    for n, (box, title, rows, color) in enumerate(camera, 1):
        draw_card(d, box, title, rows, color, n)
    for x in (425, 825, 1225, 1625):
        arrow(d, (x + 8, 295), (x + 26, 295))
    d.rounded_rectangle((55, 435, 825, 520), radius=14, fill="#FFF4E6", outline="#E7B66B", width=2)
    d.text((75, 451), "PLC offline at first guard: PlcError/Skipped.", font=pil_font(30), fill="#654A22")
    d.text((75, 485), "Code is not consumed into the PO.", font=pil_font(30), fill="#654A22")

    manual = [
        ((55, 550, 480, 770), "Manual / PDA", ["Desktop / PDA", "COM handheld"], "#1670A8"),
        ((520, 550, 1120, 770), "Manual PO accept", ["Validate full CodeContent", "Accept in RAM", "No PLC write"], "#18845B"),
        ((1160, 550, 1670, 770), "Manual event", ["Outcome + PO identity", "Immutable record"], "#586AA6"),
    ]
    for n, (box, title, rows, color) in enumerate(manual, 6):
        draw_card(d, box, title, rows, color, n)
    arrow(d, (480, 655), (512, 655))
    arrow(d, (1120, 655), (1152, 655))
    d.rounded_rectangle((1710, 550, 2045, 770), radius=22, fill="#E9F6F0", outline="#8CCDB2", width=3)
    d.text((1730, 585), "NO PLC WRITE", font=pil_font(34, True), fill="#176947")
    d.text((1730, 630), "Same PO rules", font=pil_font(30), fill="#38566B")
    d.text((1730, 666), "Shared queue", font=pil_font(30), fill="#38566B")

    # Both immutable event branches merge into the same batch worker. The camera
    # route goes around the right edge so it never crosses the manual/PDA lane.
    d.line((1848, 420, 2065, 420), fill="#586AA6", width=4)
    d.line((2065, 420, 2065, 810), fill="#586AA6", width=4)
    d.line((2065, 810, 260, 810), fill="#586AA6", width=4)
    d.line((260, 810, 260, 930), fill="#586AA6", width=4)
    d.line((1415, 770, 1415, 860), fill="#18845B", width=4)
    d.line((1415, 860, 260, 860), fill="#18845B", width=4)
    arrow(d, (260, 860), (260, 930), "#18845B")

    d.text((560, 900), "Common durable path", font=pil_font(34, True), fill="#12324A")
    lower = [
        ((55, 950, 500, 1175), "Batch worker", ["Batch target 100 ms", "Bounded reservations"], "#1670A8"),
        ((565, 950, 1010, 1175), "scans.db", ["History + outbox transaction", "First durable commit"], "#18845B"),
        ((1075, 950, 1520, 1175), "PO database", ["Idempotent apply by PO identity", "Then persistence-ready"], "#C88828"),
        ((1585, 950, 2045, 1175), "Checkee eligibility", ["Admitted PO session only", "Pass + identity/GTIN match"], "#586AA6"),
    ]
    for n, (box, title, rows, color) in enumerate(lower, 9):
        draw_card(d, box, title, rows, color, n)
    for x in (500, 1010, 1520):
        arrow(d, (x + 8, 1060), (x + 52, 1060))
    d.rounded_rectangle((55, 1210, 1010, 1355), radius=20, fill="#FFF4E6", outline="#E7B66B", width=3)
    d.text((80, 1220), "Crash boundary", font=pil_font(32, True), fill="#7A4B00")
    d.text((80, 1260), "RAM + PLC precede the first durable commit.", font=pil_font(30), fill="#654A22")
    d.text((80, 1300), "Power loss can lose the uncommitted tail.", font=pil_font(30), fill="#654A22")
    d.rounded_rectangle((1060, 1210, 2045, 1355), radius=20, fill="#FDECEC", outline="#E0A5A5", width=3)
    d.text((1085, 1220), "Persistence pressure / DB fault", font=pil_font(32, True), fill="#8B3434")
    d.text((1085, 1260), "Intake pauses; failed batch is retained.", font=pil_font(30), fill="#6C3D3D")
    d.text((1085, 1300), "100 ms is a target, not max latency.", font=pil_font(30), fill="#6C3D3D")
    image.save(path)


def create_architecture_diagram(path: Path) -> None:
    image = PILImage.new("RGB", (1900, 940), "#F5F9FC")
    d = ImageDraw.Draw(image)
    d.text((68, 45), "VisionF | Kiến trúc logic và vùng dữ liệu", font=pil_font(42, True), fill="#12324A")
    d.text((70, 105), "Luồng UI, thiết bị và kho dữ liệu; không minh họa địa chỉ mạng.",
           font=pil_font(30), fill="#587083")
    cards = [
        ((60, 190, 470, 465), "Giao diện", ["Thông tin: PO card", "Sản xuất: embedded", "Thêm: tools"], "#1670A8"),
        ((545, 190, 965, 465), "Ứng dụng", ["Auth + roles", "PO / full code", "Camera / intake"], "#18845B"),
        ((1040, 155, 1435, 375), "PLC / camera", ["Reader frames", "FINS/UDP PLC", "Mapping by line"], "#B74C42"),
        ((1040, 400, 1435, 620), "Dịch vụ ngoài", ["PO source", "Checkee session", "Printer / RDP"], "#586AA6"),
        ((1510, 145, 1850, 320), "users.db", ["User roles"], "#1670A8"),
        ((1510, 335, 1850, 510), "app.db", ["Logs", "UserActions"], "#18845B"),
        ((1510, 525, 1850, 700), "scans.db", ["History / outbox"], "#C88828"),
        ((1510, 715, 1850, 890), "Per-PO SQLite", ["Codes / metadata", "PrintCodeStates"], "#586AA6"),
    ]
    for box, title, rows, color in cards:
        draw_card(d, box, title, rows, color)
    arrow(d, (470, 307), (540, 307))
    arrow(d, (965, 270), (1035, 250))
    arrow(d, (965, 350), (1035, 485))
    for y1, y2 in ((250, 215), (400, 375), (500, 535), (560, 695)):
        arrow(d, (1435, y1), (1505, y2))
    d.rounded_rectangle((60, 520, 965, 840), radius=22, fill="#FFFFFF", outline="#D2E1E9", width=3)
    d.text((90, 550), "Điểm truy cập theo source", font=pil_font(36, True), fill="#12324A")
    rows = [
        "Thông tin > THÔNG TIN SẢN XUẤT: PO controls.",
        "Sản xuất > embedded view; no PO start controls.",
        "Thêm > Truy xuất SX / Tra cứu mã / Thêm mã.",
        "Thêm > Cấu hình / Máy in / MultiConnect.",
        "PLC params > plc.db; print state > PO DB.",
    ]
    for i, row in enumerate(rows):
        d.text((95, 600 + i * 48), row, font=pil_font(32), fill="#38566B")
    image.save(path)


def make_diagrams() -> None:
    IMAGES.mkdir(parents=True, exist_ok=True)
    create_flow_diagram(IMAGES / "luong-xu-ly-visionf.png")
    create_architecture_diagram(IMAGES / "kien-truc-data.png")


def styles():
    s = getSampleStyleSheet()
    s.add(ParagraphStyle("VBody", fontName="Vision", fontSize=9.1, leading=12.6,
                         textColor=INK, spaceAfter=5.5, splitLongWords=True))
    s.add(ParagraphStyle("VH1", fontName="Vision-Bold", fontSize=16.2, leading=20,
                         textColor=NAVY, spaceBefore=10, spaceAfter=7, keepWithNext=True))
    s.add(ParagraphStyle("VH2", fontName="Vision-Bold", fontSize=11.8, leading=15,
                         textColor=BLUE, spaceBefore=7, spaceAfter=4, keepWithNext=True))
    s.add(ParagraphStyle("VH3", fontName="Vision-Bold", fontSize=10.1, leading=13,
                         textColor=GREEN, spaceBefore=5, spaceAfter=3, keepWithNext=True))
    s.add(ParagraphStyle("VNote", fontName="Vision", fontSize=8.6, leading=11.8,
                         textColor=NAVY, spaceAfter=0))
    s.add(ParagraphStyle("VCaption", fontName="Vision-Italic", fontSize=7.9, leading=10,
                         textColor=MUTED, alignment=TA_CENTER, spaceBefore=3, spaceAfter=7))
    s.add(ParagraphStyle("VCell", fontName="Vision", fontSize=7.2, leading=9.1,
                         textColor=INK, spaceAfter=0, splitLongWords=True))
    s.add(ParagraphStyle("VHead", fontName="Vision-Bold", fontSize=7.5, leading=9.2,
                         textColor=colors.white, spaceAfter=0))
    s.add(ParagraphStyle("VCode", fontName="Vision", fontSize=7.6, leading=9.8, textColor=INK))
    s.add(ParagraphStyle("VTitle", fontName="Vision-Bold", fontSize=29, leading=36, textColor=NAVY))
    s.add(ParagraphStyle("VSub", fontName="Vision", fontSize=13.5, leading=19, textColor=MUTED))
    s.add(ParagraphStyle("VTOC0", fontName="Vision-Bold", fontSize=9.1, leading=12.4,
                         leftIndent=0, firstLineIndent=0, textColor=NAVY, spaceBefore=2))
    s.add(ParagraphStyle("VTOC1", fontName="Vision", fontSize=8, leading=10.4,
                         leftIndent=13, firstLineIndent=0, textColor=MUTED))
    return s


def markup(text: str) -> str:
    link_parts = []

    def replace_link(match):
        token = f"LINKPLACEHOLDER{len(link_parts)}"
        label, url = match.group(1), match.group(2)
        link_parts.append(
            f'<link href="{html.escape(url, quote=True)}" color="#1670A8">{html.escape(label)}</link>'
        )
        return token

    text = re.sub(r"\[([^\]]+)\]\((https?://[^)]+)\)", replace_link, text)
    text = html.escape(text, quote=False)
    text = re.sub(r"\*\*(.+?)\*\*", r"<b>\1</b>", text)
    text = re.sub(r"\*([^*]+)\*", r"<i>\1</i>", text)
    for i, part in enumerate(link_parts):
        text = text.replace(f"LINKPLACEHOLDER{i}", part)
    return text


def parse_markdown(md: str, doc, style):
    lines = md.splitlines()
    output = []
    paragraph = []
    list_items = []
    code = []
    in_code = False
    index = 0

    def flush_paragraph():
        if paragraph:
            output.append(Paragraph(markup(" ".join(x.strip() for x in paragraph)), style["VBody"]))
            paragraph.clear()

    def flush_list():
        if not list_items:
            return
        numbered = list_items[0][1]
        items = [ListItem(Paragraph(markup(text), style["VBody"]), leftIndent=13)
                 for text, _ in list_items]
        options = {"bulletType": "1" if numbered else "bullet",
                   "leftIndent": 22 if numbered else 17,
                   "bulletFontName": "Vision", "bulletFontSize": 7.5,
                   "bulletColor": BLUE, "spaceAfter": 4}
        if numbered:
            options["start"] = "1"
        output.append(ListFlowable(items, **options))
        list_items.clear()

    while index < len(lines):
        raw = lines[index]
        line = raw.strip()
        if line.startswith(chr(96) * 3):
            flush_paragraph()
            flush_list()
            if in_code:
                output.append(Preformatted("\n".join(code), style["VCode"],
                                           maxLineLength=105, splitChars=" ,/&"))
                code.clear()
                in_code = False
            else:
                in_code = True
            index += 1
            continue
        if in_code:
            code.append(raw.rstrip())
            index += 1
            continue
        if not line:
            flush_paragraph()
            flush_list()
            index += 1
            continue
        if line.startswith("# "):
            flush_paragraph(); flush_list()
            output.append(Paragraph(markup(line[2:].strip()), style["VH1"]))
            index += 1
            continue
        if line.startswith("## "):
            flush_paragraph(); flush_list()
            output.append(Paragraph(markup(line[3:].strip()), style["VH2"]))
            index += 1
            continue
        if line.startswith("### "):
            flush_paragraph(); flush_list()
            output.append(Paragraph(markup(line[4:].strip()), style["VH3"]))
            index += 1
            continue
        image = re.fullmatch(r"!\[([^\]]*)\]\(([^)]+)\)", line)
        if image:
            flush_paragraph(); flush_list()
            alt, relative = image.groups()
            path = DOCS / relative
            if not path.exists():
                raise FileNotFoundError(f"Missing handbook image {path}")
            with PILImage.open(path) as im:
                ratio = im.height / im.width
            w = min(doc.width, 7.05 * inch)
            h = w * ratio
            max_h = 5.0 * inch if path.name == "luong-xu-ly-visionf.png" else 4.05 * inch
            if h > max_h:
                h = max_h
                w = h / ratio
            output.append(Image(str(path), width=w, height=h, hAlign="CENTER"))
            if index + 1 < len(lines) and lines[index + 1].strip().startswith("*") and lines[index + 1].strip().endswith("*"):
                caption = lines[index + 1].strip().strip("*")
                output.append(Paragraph(markup(caption or alt), style["VCaption"]))
                index += 2
            else:
                output.append(Paragraph(markup(alt), style["VCaption"]))
                index += 1
            continue
        if line.startswith("|"):
            flush_paragraph(); flush_list()
            rows = []
            while index < len(lines) and lines[index].strip().startswith("|"):
                raw_row = lines[index].strip()
                if not (set(raw_row.replace("|", "").replace(":", "").replace("-", "").strip()) == set()):
                    cells = [c.strip() for c in raw_row.strip("|").split("|")]
                    if not all(re.fullmatch(r":?-{2,}:?", c) for c in cells):
                        rows.append(cells)
                index += 1
            if rows:
                n = max(len(r) for r in rows)
                rows = [r + [""] * (n - len(r)) for r in rows]
                data = [[Paragraph(markup(c), style["VHead"] if j == 0 else style["VCell"])
                         for c in row] for j, row in enumerate(rows)]
                ratios = {1: [1.0], 2: [0.31, 0.69], 3: [0.23, 0.39, 0.38]}.get(
                    n, [1.0 / n] * n)
                table = LongTable(data, colWidths=[doc.width * x for x in ratios],
                                  repeatRows=1, splitByRow=1, hAlign="LEFT",
                                  spaceBefore=2, spaceAfter=7)
                table.setStyle(TableStyle([
                    ("BACKGROUND", (0, 0), (-1, 0), NAVY),
                    ("ROWBACKGROUNDS", (0, 1), (-1, -1), [colors.white, PALE]),
                    ("GRID", (0, 0), (-1, -1), 0.35, GRID),
                    ("VALIGN", (0, 0), (-1, -1), "TOP"),
                    ("LEFTPADDING", (0, 0), (-1, -1), 5),
                    ("RIGHTPADDING", (0, 0), (-1, -1), 5),
                    ("TOPPADDING", (0, 0), (-1, -1), 4),
                    ("BOTTOMPADDING", (0, 0), (-1, -1), 4),
                ]))
                output.append(table)
            continue
        if line.startswith(">"):
            flush_paragraph(); flush_list()
            note = Table([[Paragraph(markup(line.lstrip("> ").strip()), style["VNote"])]],
                         colWidths=[doc.width])
            note.setStyle(TableStyle([
                ("BACKGROUND", (0, 0), (-1, -1), PALE),
                ("BOX", (0, 0), (-1, -1), 0.7, colors.HexColor("#B7D3E2")),
                ("LINEBEFORE", (0, 0), (0, -1), 3, CYAN),
                ("LEFTPADDING", (0, 0), (-1, -1), 9),
                ("RIGHTPADDING", (0, 0), (-1, -1), 9),
                ("TOPPADDING", (0, 0), (-1, -1), 8),
                ("BOTTOMPADDING", (0, 0), (-1, -1), 8),
            ]))
            output.extend([note, Spacer(1, 4)])
            index += 1
            continue
        if re.match(r"^[-*] ", line):
            flush_paragraph()
            if list_items and list_items[0][1]:
                flush_list()
            list_items.append((line[2:].strip(), False))
            index += 1
            continue
        numbered = re.match(r"^\d+[.)]\s+", line)
        if numbered:
            flush_paragraph()
            if list_items and not list_items[0][1]:
                flush_list()
            list_items.append((re.sub(r"^\d+[.)]\s+", "", line), True))
            index += 1
            continue
        flush_list()
        if raw.startswith("    "):
            flush_paragraph()
            code_block = [raw[4:]]
            index += 1
            while index < len(lines) and lines[index].startswith("    "):
                code_block.append(lines[index][4:])
                index += 1
            output.append(Preformatted("\n".join(code_block), style["VCode"],
                                       maxLineLength=110, splitChars=" ,/&"))
            continue
        paragraph.append(line)
        index += 1

    flush_paragraph()
    flush_list()
    return output


class PageCanvas(canvas.Canvas):
    def showPage(self):
        self.saveState()
        self.setStrokeColor(GRID)
        self.setLineWidth(0.5)
        self.line(LEFT, 12 * mm, PAGE_W - RIGHT, 12 * mm)
        self.setFont("Vision", 7.2)
        self.setFillColor(MUTED)
        self.drawString(LEFT, 7.4 * mm, "VisionF | Sổ tay cài đặt và vận hành")
        self.drawRightString(PAGE_W - RIGHT, 7.4 * mm, f"Trang {self.getPageNumber()}")
        self.restoreState()
        super().showPage()


class ManualDoc(BaseDocTemplate):
    def __init__(self, filename):
        super().__init__(filename, pagesize=A4, leftMargin=LEFT, rightMargin=RIGHT,
                         topMargin=TOP, bottomMargin=BOTTOM,
                         title="VisionF - Sổ tay cài đặt và vận hành",
                         author="VisionF Documentation")
        self.heading_counter = 0
        frame = Frame(LEFT, BOTTOM + 3 * mm, PAGE_W - LEFT - RIGHT,
                      PAGE_H - TOP - BOTTOM, id="body", leftPadding=0, rightPadding=0,
                      topPadding=0, bottomPadding=0)
        self.addPageTemplates([PageTemplate(id="body", frames=[frame], onPage=self.header)])

    def header(self, c, doc):
        if doc.page == 1:
            return
        c.saveState()
        c.setFillColor(NAVY)
        c.setFont("Vision-Bold", 8)
        c.drawString(LEFT, PAGE_H - 10 * mm, "VISIONF")
        c.setFillColor(MUTED)
        c.setFont("Vision", 8)
        c.drawRightString(PAGE_W - RIGHT, PAGE_H - 10 * mm, "HƯỚNG DẪN VẬN HÀNH")
        c.setStrokeColor(GRID)
        c.line(LEFT, PAGE_H - 12 * mm, PAGE_W - RIGHT, PAGE_H - 12 * mm)
        c.restoreState()

    def afterFlowable(self, flowable):
        candidates = [flowable] if isinstance(flowable, Paragraph) else []
        if isinstance(flowable, KeepTogether):
            candidates = [child for child in getattr(flowable, "_content", [])
                          if isinstance(child, Paragraph)]
        for heading in candidates:
            if heading.style.name not in ("VH1", "VH2", "VH3"):
                continue
            title = heading.getPlainText()
            self.heading_counter += 1
            key = f"section-{self.heading_counter}"
            self.canv.bookmarkPage(key)
            if heading.style.name in ("VH1", "VH2"):
                level = 0 if heading.style.name == "VH1" else 1
                self.canv.addOutlineEntry(title, key, level=level, closed=False)
                self.notify("TOCEntry", (level, title, self.page, key))

    def beforeDocument(self):
        self.heading_counter = 0
        super().beforeDocument()


def read_source():
    text = SOURCE.read_text(encoding="utf-8-sig")
    parts = text.split("\n---\n", 1)
    if len(parts) != 2:
        raise ValueError("Expected title metadata followed by a --- separator.")
    meta = {}
    for row in parts[0].splitlines():
        if ":" in row:
            key, value = row.split(":", 1)
            meta[key.strip()] = value.strip()
    return meta, parts[1]


def build_pdf() -> Path:
    setup_fonts()
    make_diagrams()
    s = styles()
    meta, body = read_source()
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    doc = ManualDoc(str(OUTPUT))
    story = [
        Spacer(1, 22 * mm),
        Paragraph(markup(meta.get("title", "VisionF - Sổ tay vận hành")), s["VTitle"]),
        Spacer(1, 2 * mm),
        Paragraph(markup(meta.get("subtitle", "Hướng dẫn sử dụng")), s["VSub"]),
        Spacer(1, 12 * mm),
        Table([[Paragraph("<b>TỪ PO ĐẾN VẬN HÀNH CÓ ĐỐI SOÁT</b><br/>"
                          "CodeContent nguyên chuỗi &nbsp; | &nbsp; PLC result độc lập"
                          "<br/>Lịch sử, backup và bàn giao rõ ràng",
                          ParagraphStyle("cover-card", fontName="Vision", fontSize=12,
                                         leading=20, textColor=colors.white))]],
              colWidths=[doc.width], rowHeights=[122],
              style=TableStyle([("BACKGROUND", (0, 0), (-1, -1), NAVY),
                                ("BOX", (0, 0), (-1, -1), 0, NAVY),
                                ("LEFTPADDING", (0, 0), (-1, -1), 24),
                                ("RIGHTPADDING", (0, 0), (-1, -1), 24),
                                ("VALIGN", (0, 0), (-1, -1), "MIDDLE")])),
        Spacer(1, 13 * mm),
        Paragraph("Tài liệu tiếng Việt | Bản 1.0 | Dành cho vận hành, quản trị và kỹ thuật hỗ trợ",
                  ParagraphStyle("cover-meta", fontName="Vision", fontSize=8.8,
                                 leading=12, textColor=MUTED)),
        PageBreak(),
        Paragraph("Mục lục", s["VTitle"]),
    ]
    toc = TableOfContents()
    toc.levelStyles = [s["VTOC0"], s["VTOC1"]]
    story.extend([toc, PageBreak()])
    content = parse_markdown(body, doc, s)
    paired = []
    i = 0
    heading_styles = ("VH1", "VH2", "VH3")
    while i < len(content):
        current = content[i]
        if isinstance(current, Paragraph) and current.style.name in heading_styles:
            group = [current]
            j = i + 1
            while (j < len(content) and isinstance(content[j], Paragraph)
                   and content[j].style.name in heading_styles):
                group.append(content[j])
                j += 1
            if j < len(content) and not isinstance(content[j], PageBreak):
                group.append(content[j])
                j += 1
            paired.append(KeepTogether(group))
            i = j
            continue
        paired.append(current)
        i += 1
    story.extend(paired)
    doc.multiBuild(story, canvasmaker=PageCanvas, maxPasses=5)
    return OUTPUT


if __name__ == "__main__":
    result = build_pdf()
    print(f"Built {result}")
