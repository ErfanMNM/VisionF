# VisionF handbook build

The canonical customer-facing content is docs/handbook/huong-dan-van-hanh.md. Update that Markdown first; the PDF, source diagrams and wiki article data are generated outputs. Keep fixtures synthetic, use only approved screenshots, and do not add machine addresses, credentials, real PO identifiers or production codes.

## Rebuild

From the repository root, use the bundled Python runtime with ReportLab and Pillow:

    python -X utf8 tools/handbook/build_handbook.py

This regenerates the source diagrams in docs/handbook/images/ and the searchable A4 PDF at output/pdf/VisionF-Huong-dan-van-hanh.pdf. The generator embeds a Vietnamese-capable TrueType font and creates a numbered table of contents, page footer and PDF outline.

Rebuild the static Wiki article data from the same canonical source:

    python -X utf8 tools/handbook/build_wiki_content.py

This writes docs/handbook/wiki-content.json in schema v1. Image sources remain repository-relative under docs/handbook/images/; the Wiki build should copy only images referenced by articles.

## Render and inspect the PDF

Render every page with Poppler:

    New-Item -ItemType Directory -Force tools/handbook/evidence/pdf/render | Out-Null
    pdftoppm -png -r 90 output/pdf/VisionF-Huong-dan-van-hanh.pdf tools/handbook/evidence/pdf/render/page
    pdfinfo output/pdf/VisionF-Huong-dan-van-hanh.pdf

Inspect all rendered pages in contact sheets, then inspect the cover, table of contents, dense tables, diagrams, screenshots, and final pages at full size. Verify Vietnamese text extraction, font embedding, table-of-contents destinations, PDF outline targets, page numbering, links, image paths and absence of clipping/overlap before release.

Current visual and command evidence belongs in tools/handbook/evidence/pdf/; keep generated page PNGs and contact sheets out of the handbook public images. The operator UI fixtures and runner logs are under tools/handbook/evidence/ui/.

The PDF pipeline does not build .NET projects or start the application. Real camera/PLC/Checkee/G10/remote hardware and release services require their own approved UAT.
