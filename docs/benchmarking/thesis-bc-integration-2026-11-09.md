# Hợp nhất khóa luận B/C và kiểm bản — 09/11/2026

Bổ sung ADR-088 theo yêu cầu chủ; chỉ sửa khóa luận ngoài kho tại
`C:/Code/Report_INT3508-audit/ridebound`. Nội dung yêu cầu là attachment
`5c96754d-3029-4577-ab91-b48d1b201b5a/Pasted text.txt`, cùng ba PDF A/B/C.

## Kết quả

Bản B 63 trang là nền học thuật; lấy cách dẫn, ví dụ, trình bày kết quả và mục khách
chung của C 52 trang. Đối chiếu A 81 trang nhưng không nhập các khẳng định tuyệt đối.
PDF cuối **65 trang vật lý, 18 bảng, 8 hình, 18 nguồn**, Chương 1–5 lần lượt
4/8/7/12/18 trang; nguồn LaTeX cập nhật trực tiếp. Chương 5 đủ chín mục, giữ dữ liệu,
CI, buổi chiều bất lợi, đối chứng phạt và giới hạn hồi cứu.

PDF: `C:/Code/Report_INT3508-audit/ridebound/output/pdf/RideBound_KhoaLuan_HopNhat_2026-11-09.pdf`.
SHA-256: `81022a3112aacdc7dd751eedafd166867d3f932fb0a0a5d41f50d957b50970f1`.
`main.pdf` cùng byte với tệp bàn giao; `main.tex` và `main-via.tex` đồng bộ.

Ví dụ A/B/C nối phép kiểm hạn mức với ràng buộc phục vụ, lựa chọn toàn đội xe và
xác nhận. Thử hoặc loại ứng viên không trừ hạn mức; tối ưu chỉ trên tập đã sinh.
Hai chuỗi cùng đầu/cuối phân biệt biến động hiển thị với sổ do điều phối. Bảng cuối
Chương 4 tách vai trò cộng dồn, Shadow và dự báo. Không nhận Shadow, ETA, insertion,
reassignment hoặc time consistency là đóng góp mới chung của văn liệu.

## Review và bảo toàn

Hai agent đã rà packet **67 trang**, SHA-256
`e0408b5e9983d370e30b3e464057bf0a38016598104931d3bbf3d6571d512b61`.
Giữ nguyên phiếu; không báo hai agent đã duyệt lại PDF 65 trang. Agent nguồn mở lại
năm nguồn trọng điểm liên quan đoạn mới, kế thừa kiểm 08/11 cho nguồn không đổi;
không nhận đã đọc lại toàn văn 18 tài liệu. Agent cấu trúc đối chiếu ma trận yêu cầu
với B/C; lượt 08/11 đã đối chiếu mẫu Ngô Hải Anh.

Năm điểm đã sửa: phân biệt ETA cuối với đến thực; chọn với xác nhận; định nghĩa
không giới hạn; tên chỉ số; diễn đạt tối đa số lượng yêu cầu mới. Sau đó rút đoạn
lặp và gộp bảng vai trò với lời dẫn; agent chính kiểm lại kết quả dàn trang.

Kiểm tự động so với bản B được sao lưu: 9/9 thân bảng Chương 5, các khối công thức
Chương 2 và 3–4, danh mục tham khảo trùng nguyên văn. Đây là kiểm bảo toàn, không
tái phân tích thống kê. Ba lượt pdfLaTeX sạch; không nhãn/cite/đích liên kết thiếu,
20 font nhúng; PDF không có attachment mã. Xem toàn 65 trang theo nhóm, sáu trang
chi tiết. Không thay số liệu, không chạy mô phỏng.

Hồ sơ ngoài kho:

- `ridebound/HOP-NHAT-VA-KIEM-TRA-2026-11-09.md`;
- `ridebound/chung-cu/combine-ABC-20261109/{inputs.json,final-check.json,references-review.md,structure-style-review.md}`;
- `ridebound-scratchpad/combine-ABC-20261109/{before,review-packet,qa-delivery}/`.

## Phạm vi và điểm còn mở

Không sửa mã RideBound/BeGo hoặc config, solver, dữ liệu, artifact nghiên cứu; không
chạy .NET test trong lượt chỉ sửa tài liệu và không nhận baseline mới. Giữ thay đổi
đang có của chủ. WP14R/WP15, H6, quyền thực thi và kế hoạch benchmark không đổi.

Tiêu chí chốt phân vị Shadow 72/71 trên tập 55 ngày vẫn cần căn cứ từ tác giả.
Khóa luận giữ tham số đã dùng, không tự bịa tiêu chí tối ưu. Đây là khoảng thiếu
giải thích tham số đã ghi từ lượt trước, không có thực nghiệm mới để khép lại.

## Bàn giao Git theo yêu cầu chủ — 09/11/2026

Đã commit và push 32 tệp nguồn/tài liệu/hình/PDF sang `tsunflowerr/Report_INT3508`,
nhánh `thesis/audit-fixes-2026-10-25`, commit
`752c5083524414869b9c0a479a5ee7dd909484fc`. `git ls-remote` xác nhận remote cùng SHA.
Tách đúng 15 tệp phụ thuộc biên dịch từ Git index ra thư mục mới rồi chạy build
ba lượt: exit 0, 65 trang, văn bản từng trang trùng PDF bàn giao. PDF gốc giữ băm
`81022a31…b50970f1`. Hồ sơ kiểm: scratchpad `combine-ABC-20261109/push-verification.json`.
Giữ riêng cấu hình VS Code, `watch.ps1`, phụ lục không nạp và các corpus/raw cục bộ.
Không push mã ứng dụng hoặc kho RideBound-Code trong lượt này.
