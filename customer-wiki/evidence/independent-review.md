fix

Independent finish/content review — 2026-12-01 01:30 +07:00

- [P2, content audience] `docs/handbook/wiki-content.json:31`, article `tong-quan-visionf`, section `luong-chinh.warning`: the public warning says “Không kết nối PLC/Checkee thật ... vào nội dung wiki.” This is an author/test instruction inside the customer operating guide and may imply production integrations must stay disconnected. Replace it with customer instructions about approved device configuration and safe handling of support evidence; keep publishing instructions in internal author notes.
- [P2, Gate 40] `customer-wiki/assets/wiki.css:105`: the clickable article heading `#` uses `--color-rule-2` (OKLCH lightness 83%) on white, below the 3:1 threshold for an interactive icon and far below ordinary text contrast. Use the muted/accent ink token and recapture one article at desktop/mobile; home-only render gates do not exercise this selector.
- [P2, explicit delivery requirement] `customer-wiki/build.mjs:56`: simulator copying still recursively admits files by extension. Current `dist` contains only the six runtime files, but the requested concrete runtime allowlist is not implemented. Copy `index.html`, `engine.js`, `ui.js`, `tokens.css`, `base.css`, and `simulator.css`, with any later asset named explicitly; keep tests/evidence outside output.
- [P2, flow precision] `customer-wiki/render.mjs:29`, home `luong-van-hanh`: “nhận mã đúng PO trong RAM” is less explicit than the approved source rule and the short flow never states batch persistence. Say the complete CodeContent is consumed in RAM before the PLC command, and persistence applies a batch before Checkee eligibility. The detailed `van-hanh-camera-plc` article already explains this correctly.

Resolved while review ran: `assets/wiki.js` empty-query path now deletes `q` and checks request freshness after loading the index. The initial reviewed version left the old query in the URL when clearing the search results page; the source now addresses that defect. Runtime confirmation belongs to the owner’s E2E run.

The Cobalt theme describes the page: cool paper, precise hairlines, restrained cobalt controls and a functional documentation hierarchy. No overall visual gap requires a rebuild, a marketing hero or decorative photography. Preserve the clear article rows, compact navigation and the separation of scan/PLC/Checkee states while fixing.

Review scope and provenance: read all 16 base articles, the one merged handbook article, rendering/build/search sources, and the current source audit. Visually inspected the owner-supplied 1440 full page and 375 full page in `.hallmark/shots` (file timestamps 01:24:42 +07:00), the earlier initial desktop capture and the Cobalt reference image. This reviewer did not capture a browser session or execute device/API/browser tests, did not change the owner’s shared browser state, and makes no runtime test-pass claim. Supplied images cover the home page only; article tables, anchor focus, open mobile navigation and search states require the owner’s E2E/capture evidence. No source/config/office files were observed in the current public `dist` inventory. The PDF was not present in this reviewed build inventory.

## One scoring round — 2026-12-01 01:37 +07:00

This scores only the original findings and the noted search correction. No new full review was performed, and no source files were changed by the reviewer.

| Finding | Score | Evidence |
| --- | --- | --- |
| Public handbook warning addresses wiki authors | **unresolved, documentation owner** | `docs/handbook/wiki-content.json:31` still contains the same warning. The wiki owner has referred it to the documentation owner; it remains an open content correction before publication. |
| Gate 40: article heading-anchor contrast | **resolved** | `assets/wiki.css:106` now uses `--color-muted`; the 01:35 recaptures `article-mobile-final.png` and `article-illustrated-desktop.png` visibly show legible heading anchors. Owner-supplied `hallmark-final.json` reports render ran, 0 FAIL / 0 REFLEX / 0 WARN across the final inspected files, including the counter article. |
| Strict simulator runtime allowlist | **resolved** | `build.mjs` now copies exactly `index.html`, `engine.js`, `ui.js`, `simulator.css`, `tokens.css`, `base.css`; the recursive extension copier has been removed. |
| Home RAM/PLC/batch flow wording | **resolved** | `render.mjs:29` now says “tiêu thụ RAM trước PLC” and “sau khi lưu batch lịch sử và cập nhật PO.” |
| Clearing search query preserves stale URL | **resolved** | `assets/wiki.js:14-16` removes `q`, guards asynchronous replacement and handles index load failure. Owner-supplied `browser-qa.json` reports both “Clearing full search removes query from URL” and “Cleared search survives refresh” passed, with 37 passed checks overall, no page errors and no external requests. |

All wiki-owned fixes are resolved. The only remaining original finding is the handbook warning owned outside `customer-wiki/**`. The recaptured illustrated article also labels its application screenshot as synthetic fixture data and offers a full-size image link; this is evidence context, not an additional finding. Test execution and screenshot capture belong to the wiki owner; the reviewer inspected their results and images without re-running the suite or changing shared browser state.
