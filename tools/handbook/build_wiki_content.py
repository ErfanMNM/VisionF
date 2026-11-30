#!/usr/bin/env python3
"""Export customer-safe wiki article data from the canonical handbook Markdown."""

from __future__ import annotations

import json
import re
import unicodedata
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "docs" / "handbook" / "huong-dan-van-hanh.md"
OUTPUT = ROOT / "docs" / "handbook" / "wiki-content.json"
ROLES = ["Worker", "Operator", "Administrator", "Developer"]
EDIT_ROLES = ["Operator", "Administrator", "Developer"]
INLINE_TICK = chr(96)
OVERVIEW_WARNING = "Chỉ sử dụng endpoint và địa chỉ thiết bị do người phụ trách phê duyệt; không chia sẻ credential."
LINK_RE = re.compile(r"\[([^\]]+)\]\(([^)]+)\)")
IMAGE_RE = re.compile(r"!\[([^\]]*)\]\(([^)]+)\)")
STEP_RE = re.compile(r"^\d+[.)]\s+(.+)$")

SOURCE_MAP = {
    "tai-khoan": ["docs/auth-roles.md", "src/ClassLibraryMT.Auth/RolePermissions.cs"],
    "cai-dat": ["docs/windows-installation.md", "docs/auth-roles.md"],
    "cau-hinh": ["docs/plc-settings.md", "docs/plc-counters.md", "docs/multiconnect.md"],
    "po": ["docs/contract.md", "docs/MES-PO-API.md", "docs/production-order.md"],
    "codecontent": ["docs/application-codecontent.md", "docs/codecontent-validation.md"],
    "camera": ["docs/application-codecontent.md", "docs/async-scan-persistence-20261127.md",
               "src/ClassLibraryMT.Po/ProductionOrderService.cs",
               "TanTienQR/Services/CameraSignalWorker.cs"],
    "plc": ["docs/plc-counters.md", "docs/plc-settings.md",
            "src/ClassLibraryMT.Plc/PlcModels.cs", "TanTienQR/ViewModels/PlcSettingsViewModel.cs"],
    "checkee": ["docs/checkee-codecontent.md", "TanTienQR/Services/CheckeeSendWorker.cs"],
    "pda": ["docs/manual-activation.md", "TanTienQR/Services/ManualActivationService.cs"],
    "tra-cuu": ["docs/logging-sqlite.md", "docs/checkee-codecontent.md"],
    "in-ma": ["docs/printing.md", "src/ClassLibraryMT.Print/PrintQueueStore.cs"],
    "multiconnect": ["docs/multiconnect.md", "src/ClassLibraryMT.MultiConnect/Internal/FrameDecoder.cs",
                     "src/ClassLibraryMT.MultiConnect/Internal/UdpInputSource.cs"],
    "sao-luu": ["docs/logging-sqlite.md", "docs/windows-installation.md",
                "docs/async-scan-persistence-20261127.md"],
    "update": ["docs/windows-installation.md", "docs/cloudflare-updates.md", "docs/release-toolkit.md"],
    "uat": ["docs/async-scan-persistence-20261127.md", "docs/checkee-uat-report-2026-11-25.md"],
}


def clean_text(value: str) -> str:
    value = value.strip()
    value = IMAGE_RE.sub("", value)
    value = LINK_RE.sub(lambda m: f"{m.group(1)} ({m.group(2)})", value)
    value = value.replace("**", "").replace("__", "")
    value = value.replace("*", "")
    value = value.replace(INLINE_TICK, "")
    value = re.sub(r"\s+", " ", value)
    return value.strip()


def slug(value: str) -> str:
    value = unicodedata.normalize("NFKD", value)
    value = "".join(ch for ch in value if not unicodedata.combining(ch))
    value = value.lower()
    value = re.sub(r"^\d+(?:\.\d+)*\.?\s*", "", value)
    value = re.sub(r"[^a-z0-9]+", "-", value).strip("-")
    return value or "muc-noi-dung"


def category_for(title: str) -> str:
    value = title.lower()
    if any(word in value for word in ("tài khoản", "đăng nhập", "phân quyền")):
        return "Tài khoản"
    if any(word in value for word in ("cài đặt", "cấu hình", "license")):
        return "Cài đặt"
    if any(word in value for word in ("po", "codecontent")):
        return "PO và dữ liệu"
    if "plc" in value:
        return "PLC"
    if "checkee" in value:
        return "Checkee"
    if any(word in value for word in ("mã thủ công", "pda", "handheld")):
        return "Thêm mã"
    if any(word in value for word in ("tra cứu", "lịch sử")):
        return "Tra cứu"
    if "in mã" in value or "máy in" in value:
        return "Máy in"
    if "multiconnect" in value:
        return "Tích hợp thiết bị"
    if any(word in value for word in ("sao lưu", "phục hồi", "update", "cập nhật")):
        return "Bảo trì"
    if any(word in value for word in ("sự cố", "lỗi", "uat", "bàn giao")):
        return "Vận hành"
    if "tổng quan" in value or "mục đích" in value:
        return "Tổng quan"
    return "Vận hành"


def source_paths(title: str) -> list[str]:
    value = title.lower()
    selected: list[str] = []
    for key, paths in SOURCE_MAP.items():
        if key in value:
            selected.extend(paths)
    if not selected:
        selected.extend([
            "docs/project-layout.md",
            "docs/async-scan-persistence-20261127.md",
            "TanTienQR/Services/ProductionOrdersViewModel.cs",
        ])
    return list(dict.fromkeys(selected))


def new_section(title: str, identifier: str) -> dict:
    return {
        "id": identifier,
        "title": title,
        "paragraphs": [],
        "steps": [],
        "bullets": [],
        "table": None,
        "note": "",
        "warning": "",
        "image": None,
    }


def add_table(article_section: dict, rows: list[list[str]], section_number: int) -> dict:
    headers = [clean_text(cell) for cell in rows[0]]
    body_rows = [[clean_text(cell) for cell in row] for row in rows[1:]]
    if article_section["table"] is None:
        article_section["table"] = {"headers": headers, "rows": body_rows}
        return article_section
    return {
        "id": f"{article_section['id']}-bang-{section_number}",
        "title": f"{article_section['title']} - Bảng {section_number}",
        "paragraphs": [],
        "steps": [],
        "bullets": [],
        "table": {"headers": headers, "rows": body_rows},
        "note": "",
        "warning": "",
        "image": None,
    }


def is_table_separator(line: str) -> bool:
    cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
    return bool(cells) and all(re.fullmatch(r":?-{3,}:?", cell) for cell in cells)


def parse_body(body: str, chapter_title: str, chapter_id: str) -> list[dict]:
    sections: list[dict] = []
    section_index = 0
    table_index = 0

    def start_section(title: str) -> dict:
        nonlocal section_index
        section_index += 1
        section = new_section(title, f"{chapter_id}-{slug(title)}-{section_index}")
        sections.append(section)
        return section

    current = start_section(chapter_title)
    paragraph_lines: list[str] = []
    lines = body.splitlines()
    index = 0

    def flush_paragraph() -> None:
        nonlocal paragraph_lines
        if paragraph_lines:
            paragraph = clean_text(" ".join(part.strip() for part in paragraph_lines))
            if paragraph:
                current["paragraphs"].append(paragraph)
            paragraph_lines = []

    while index < len(lines):
        raw = lines[index]
        line = raw.strip()
        if not line:
            flush_paragraph()
            index += 1
            continue
        if line.startswith("## "):
            flush_paragraph()
            current = start_section(clean_text(line[3:]))
            index += 1
            continue
        if line.startswith("### "):
            flush_paragraph()
            current = start_section(clean_text(line[4:]))
            index += 1
            continue
        image_match = IMAGE_RE.fullmatch(line)
        if image_match:
            flush_paragraph()
            alt, relative = image_match.groups()
            if current["image"] is not None:
                current = start_section(clean_text(alt) or f"Hình minh họa {section_index + 1}")
            image_path = (ROOT / "docs" / "handbook" / relative).resolve()
            if not image_path.exists():
                raise FileNotFoundError(f"Markdown image does not exist: {image_path}")
            caption = ""
            if index + 1 < len(lines):
                next_line = lines[index + 1].strip()
                if next_line.startswith("*") and next_line.endswith("*"):
                    caption = clean_text(next_line)
                    index += 1
            current["image"] = {
                "src": f"docs/handbook/{relative.replace(chr(92), '/')}",
                "alt": clean_text(alt),
                "caption": caption or clean_text(alt),
            }
            index += 1
            continue
        if line.startswith("|"):
            flush_paragraph()
            table_rows = []
            while index < len(lines) and lines[index].strip().startswith("|"):
                table_line = lines[index].strip()
                if not is_table_separator(table_line):
                    table_rows.append([cell.strip() for cell in table_line.strip("|").split("|")])
                index += 1
            if table_rows:
                table_index += 1
                target = add_table(current, table_rows, table_index)
                if target is not current:
                    sections.append(target)
                    current = target
            continue
        if line.startswith(">"):
            flush_paragraph()
            note = clean_text(line.lstrip("> "))
            if "giới hạn" in note.lower() or "cảnh báo" in note.lower():
                current["warning"] = note
            else:
                current["note"] = note
            index += 1
            continue
        step_match = STEP_RE.match(line)
        if step_match:
            flush_paragraph()
            current["steps"].append(clean_text(step_match.group(1)))
            index += 1
            continue
        if re.match(r"^[-*]\s+", line):
            flush_paragraph()
            current["bullets"].append(clean_text(re.sub(r"^[-*]\s+", "", line)))
            index += 1
            continue
        if raw.startswith("    "):
            flush_paragraph()
            code_lines = []
            while index < len(lines) and lines[index].startswith("    "):
                code_lines.append(lines[index][4:])
                index += 1
            current["paragraphs"].append("Ví dụ tổng hợp: " + "\n".join(code_lines))
            continue
        paragraph_lines.append(line)
        index += 1
    flush_paragraph()
    return [section for section in sections if section["paragraphs"] or section["steps"] or
            section["bullets"] or section["table"] or section["note"] or section["warning"] or
            section["image"]]


def main() -> None:
    source = SOURCE.read_text(encoding="utf-8-sig")
    body = source.split("\n---\n", 1)[-1]
    chapter_parts = re.split(r"(?m)(?=^#\s+)", body)
    chapters: list[tuple[str, str]] = []
    for part in chapter_parts:
        match = re.match(r"(?m)^#\s+(.+)$", part)
        if match:
            title = clean_text(match.group(1))
            content = part[match.end():]
            chapters.append((title, content))

    articles = []
    stable_ids = {
        "2. Tổng quan dự án và kiến trúc": "tong-quan-visionf",
        "1. Mục đích, phạm vi và giới hạn": "pham-vi-va-cach-su-dung",
    }
    for position, (title, content) in enumerate(chapters):
        identifier = stable_ids.get(title, slug(title))
        sections = parse_body(content, title, identifier)
        summary = next((p for section in sections for p in section["paragraphs"] if p), title)
        roles = EDIT_ROLES if any(key in title.lower() for key in
                                  ("cấu hình", "plc", "in mã", "máy in", "multiconnect")) else ROLES
        keywords = list(dict.fromkeys(re.findall(r"[A-Za-zÀ-ỹ0-9]+", title + " " + summary)))[:18]
        articles.append({
            "id": identifier,
            "title": re.sub(r"^\d+(?:\.\d+)*\.?\s*", "", title),
            "category": category_for(title),
            "summary": summary[:420],
            "roles": roles,
            "keywords": keywords,
            "sections": sections,
            "related": [],
            "sources": source_paths(title),
        })

    for index, article in enumerate(articles):
        related = []
        if index > 0:
            related.append(articles[index - 1]["id"])
        if index + 1 < len(articles):
            related.append(articles[index + 1]["id"])
        article["related"] = related
        if article["id"] == "tong-quan-visionf" and article["sections"]:
            article["sections"][0]["warning"] = OVERVIEW_WARNING
            article["sections"][0]["note"] = "Số liệu, mã và endpoint trong ảnh giao diện được gắn nhãn fixture; hãy đọc caption trước khi đối chiếu."

    payload = {"version": 1, "articles": articles}
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    OUTPUT.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote {OUTPUT} ({len(articles)} articles; "
          f"{sum(len(article['sections']) for article in articles)} sections)")


if __name__ == "__main__":
    main()
