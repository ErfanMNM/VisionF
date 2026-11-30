# Wiki khách hàng VisionF

Wiki tĩnh tiếng Việt. Không cần gói npm hoặc CDN cho build và tìm kiếm.

```powershell
npm run build
npm test
npm run preview
```

Preview: http://127.0.0.1:4173. Đặt WIKI_PORT để đổi cổng. Public output duy nhất: `customer-wiki/dist/`; không publish repo hoặc thư mục nguồn.

## Nguồn nội dung

`content/base-articles.json` chứa hướng dẫn được biên soạn từ source/docs. Build đọc thêm `docs/handbook/wiki-content.json` khi có, cùng schema `articles`; id trùng ghi đè bài cơ sở, id mới được bổ sung. Sections hỗ trợ plain-text `paragraphs`, `steps`, `bullets`, `table`, `note`, `warning`, `image`. Mọi văn bản đều escape khi render. `sources` được giữ trong source biên tập, không render hoặc chép raw docs ra website.

Ảnh phải được tham chiếu rõ tại section.image, đường dẫn repo-relative nằm dưới docs/handbook hoặc customer-wiki/content. Không thu thập tự động hình từ repo. Chỉ dùng ảnh fixture đã kiểm tra và ghi nhãn minh họa phù hợp.

Build sao chép simulator và PDF final khi có, giữ nguyên thư mục source simulator. PDF lấy từ `output/pdf/VisionF-Huong-dan-van-hanh.pdf`. Build report ghi nhận artifact nào hiện có; chỉ deploy sau khi cả simulator và PDF đã hoàn tất kiểm tra.

`npm test` chạy 5 kiểm tra wiki và 30 kiểm tra engine simulator. Khi PDF nguồn có sẵn, kiểm tra wiki bắt buộc PDF trong dist giống byte-for-byte và có liên kết tải. Có thể đặt `WIKI_RELEASE=1` trước `npm test` để bắt buộc PDF nguồn đã tồn tại ngay cả trong môi trường dựng mới.

## Kiến trúc

- HTML riêng từng bài, có thể đọc với JavaScript tắt; trang 404 riêng.
- Search-index JSON chỉ gồm nội dung công khai. Search Unicode NFD + đ/d, AND nhiều từ, ưu tiên tiêu đề/từ khóa; toàn bộ chạy trên trình duyệt sau khi tải index cùng origin.
- Ctrl K, /, phím mũi tên, Escape; skip link, heading anchors, mục lục và bài trước/sau.
- Cloudflare Workers Static Assets: wrangler.jsonc. Chỉ CEO deploy. Security headers ở dist/_headers.
- Không chứa API/PLC call, credential, config máy hoặc dữ liệu khách hàng.

Build dọn đúng output `customer-wiki/dist` trước khi dựng lại để không giữ bài hoặc artifact cũ. Đường dẫn output được kiểm tra trước khi xóa; cây nguồn và source simulator không bị xóa.
