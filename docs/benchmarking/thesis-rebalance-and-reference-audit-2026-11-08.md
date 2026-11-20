# Biên tập khóa luận VIA và kiểm nguồn — 08/11/2026

Lượt biên tập theo yêu cầu chủ, bổ sung ADR-088. Đây là hồ sơ của khóa luận bên ngoài
repository, không phải implementation hoặc scientific execution mới. Nguồn tiến độ
vẫn là [status log](../18-status-and-decision-log.md).

## Artifact

Thư mục khóa luận: `C:/Code/Report_INT3508-audit/ridebound`.
PDF chính `main.pdf`; bản giao cùng byte `output/pdf/RideBound_KhoaLuan_BienTap.pdf`.
63 trang vật lý, 16 bảng, 7 hình, 18 mục tài liệu tham khảo.
SHA-256: `0d830defc551c8e13f74c39d233ca9da60ca48be624a453e0fda2ae72a64b0bf`.

Bản đầu vào 59 trang và các tệp LaTeX có thay đổi của chủ đã được sao lưu trước sửa tại
`C:/Code/Report_INT3508-audit/ridebound-scratchpad/rebalance-20261108/before`.
Không reset/clean hoặc xóa bất kỳ thay đổi, dữ liệu, kết quả, corpus hay cấu hình cũ.

## Thay đổi

- Chương 2: 6 → 8 trang; bổ sung nguyên lý DARP, phân biệt khả thi và lựa chọn,
  giới thiệu nguồn gốc hạn cố định, hạn điều chỉnh, Shadow và đối chứng của nghiên cứu.
- Chương 3: 3 → 6 trang; giải thích dữ liệu, trạng thái cam kết, trách nhiệm thành phần,
  xác nhận, khôi phục và phạm vi hai công cụ mô phỏng bằng văn nghiệp vụ.
- Chương 4: 8 → 11 trang; làm rõ tính lịch, giới hạn tập ứng viên, chuyển xe,
  thứ tự mục tiêu, cập nhật cộng dồn, Shadow và tích hợp dự báo.
- Chương 5: 22 → 18 trang; giữ bảng kết quả chính, CI, kiểm khách chung, phân rã,
  phạt đổi xe và kết quả chiều bất lợi; bỏ bảng lặp và đoạn diễn giải trùng.
- Chuẩn hóa tên chỉ số, sửa ngữ pháp tên đề tài, tóm tắt Việt/Anh và kết luận.
  PDF bản nộp không nhúng ZIP mã/hồ sơ; các artifact gốc vẫn được giữ riêng.

Không đổi số liệu hoặc chạy mô phỏng. Các cấu hình đối chứng được mô tả là hiện thực
của các nguyên lý trên cùng hệ, không phải tái lập đầy đủ toàn thuật toán của bài gốc.
Không nâng thành claim mới về ETA, insertion, reassignment, time consistency hoặc hài lòng.

## Review và kiểm bản

Hai agent theo yêu cầu chủ nhận bản đóng băng 64 trang, SHA-256
`f2a980a41173d51708a44d9b4be133026d4061ec4834b449db3d53e4f8ae344f`.
Phiếu nguồn và phiếu cấu trúc/văn phong được giữ nguyên đối tượng ban đầu.
Nguồn median polish thứ 18 được agent nguồn kiểm thêm riêng.

Đã sửa cách gọi Molenbruch, creators Zenodo, ranh giới kế thừa Hörl,
nguồn median polish, năm online Hu, P90, danh sách bốn cấu hình, kết luận khách chung,
sơ đồ tương tác và các câu mang lời văn hồ sơ nội bộ. Giá trị 100 ứng viên chèn/xe
được kiểm trên cấu hình đã lưu của 168 + 192 job đầy đủ; không suy từ HEAD hiện tại.

Hồ sơ ngoài kho:

- `ridebound/BIEN-TAP-VA-KIEM-TRA-2026-11-08.md`;
- `ridebound/chung-cu/rebalance-20261108/{references-review,structure-style-review}.md`;
- `ridebound/chung-cu/rebalance-20261108/final-check.json`;
- thư mục ảnh kiểm trong `ridebound-scratchpad/rebalance-20261108/qa-verified/`.

Sáu bảng kết quả chính giữ nguyên dữ liệu; các hàng giữ lại từ bảng khách chung và
phân rã trùng bản trước, ngoài tên chỉ số và trình bày. Đã biên dịch ba lượt sạch,
kiểm nhãn/citation, đích liên kết và 20 phông nhúng. Đã xem ảnh toàn 63 trang dạng nhóm
và chín trang chi tiết; sau hai sửa cuối, 61 trang không đổi từng điểm ảnh, hai trang
đổi được xem lại. Đây là kiểm bảo toàn biên tập, chưa tái chạy toàn bộ phân tích số liệu.

Mở URL khác đọc toàn văn: agent đã thử mở 17 liên kết gốc và kiểm nguồn thứ 18;
các bài trọng yếu Elmi/Hörl/Schulz/Fielbaum có kiểm toàn văn, một số nguồn khác chỉ
kiểm metadata/abstract đúng mức nhận định đang dẫn. Không nhận đã đọc toàn văn cả 18.

## Ranh giới và bước tiếp theo

Không sửa code RideBound/BeGo, Runner, adapter, solver, dữ liệu hoặc kết quả thực nghiệm;
không copy source tree BeGo vào RideBound. Không chạy `dotnet test` hoặc nhận baseline mới
trong lượt chỉ sửa tài liệu này. Thay đổi mã đang có của chủ được giữ nguyên.
WP14R/WP15, H6 và các quyền thực thi không thay đổi.

Một điểm nội dung còn cần tác giả: tiêu chí chốt phân vị Shadow 72/71 trên tập 55 ngày.
Nguồn hiện có cho ngưỡng nhưng chưa đủ xác định một thủ tục chọn tối ưu. Bản nộp giữ
đúng tham số thực nghiệm; không bịa lý do tối ưu để khép khoảng thiếu này.
