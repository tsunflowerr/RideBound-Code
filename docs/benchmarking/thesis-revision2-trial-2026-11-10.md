# Bản thử rút gọn khóa luận VIA và hai lượt review — 10/11/2026

Bổ sung hồ sơ biên tập ADR-088; chỉ tạo bản thử ngoài kho, không thay mã hoặc trạng thái nghiên cứu.
Theo yêu cầu chủ, đúng hai agent đọc/nhận xét trước bản77 trang rồi đọc lại ứng viên và chốt bản cuối.

## Artifact và phạm vi

- Đầu vào: `C:/Code/Report_INT3508-audit/ridebound/main.pdf`,77 trang, SHA-256
  `0de58a046eb27e38317237ee76a2a885c344ae00fe28fbfa2f9c5a2afd20fd65`.
- Bản thử: `C:/Code/Report_INT3508-audit/ridebound/output/pdf/RideBound_BanThu_RutGon_2026-11-10.pdf`,
  **66 trang**,19 bảng/8 hình/1 thuật toán/19 nguồn. SHA-256
  `d480080ba713538cd2e05ddee9c3c7ba5e9ac8b3cfa55e29da319b499e8d6032`.
- Nguồn biên dịch, ZIP và phiếu review: `ridebound/output/revision2-trial-20261110/`.
- Bản trước, ứng viên đóng băng và ảnh: `ridebound-scratchpad/revision2-trial-20261110/`.

Nguồn LaTeX và main.pdf gốc được giữ nguyên; đây chưa phải thay bản chính hoặc bàn giao Git mới.
Bản65 trang trong các ghi nhận09/11 là lịch sử trước đầu vào77 trang của chủ lần này.

## Thay đổi và kiểm

Giữ Chương1/2, phần tác giả và8 hình; Chương3 từ8→6 trang, Chương4 từ13→10,
Chương5 từ22→19. Gộp hiện thực lặp, bỏ đếm dòng/tệp; mã giả11 bước và quy mô tính toán
có giả định; kết quả HT lên mục5.3, khách chung liền sau; Shadow đọc sát bảng;
rút Kết luận/tài liệu tham khảo/Phụ lục mỗi phần một trang. Không nén font/lề/giãn dòng.
Bản67 trang qua review được sửa lỗi float và rút hai đoạn lặp để bỏ trang ba dòng, thành66.

9/9 thân bảng số Chương5 trùng đầu vào; các khối công thức, nhómx/c/z, proof phạm vi
L≤B và hình được bảo toàn. Build ba lượt sạch;93 nhãn/19 nguồn không thiếu dẫn chiếu,
không đích PDF hỏng,25/25 font nhúng. Render66 trang và xem các trang trọng điểm.
Các kết quả bất lợi chiều, phân rã có điều kiện và trạng thái thiếu tệp nguồn được giữ.
Đây là kiểm biên tập, không tái chạy thống kê hoặc mô phỏng.

Hai agent có phiếu trước/v1/v2/v3 gắn từng SHA; exact v3 không còn finding bắt buộc sửa
trong phạm vi cấu trúc/văn phong và bảo toàn. Lượt v3 kiểm diff cuối và kế thừa phần không
đổi từ v2; không nhận đã tái kiểm toàn văn19 nguồn hoặc mọi raw thí nghiệm.

Không sửa mã RideBound/BeGo, không chạy dotnet test, không đổi baseline/WP/H6/WP14R/WP15,
quyền thực nghiệm, automation hoặc commit/push. Raw/corpus/config và thay đổi cũ giữ nguyên.
Bước tiếp theo của tài liệu: chủ đọc bản thử66 trang và quyết định có dùng thay bản chính;
không tự mở thực nghiệm hoặc đóng các giới hạn nguồn đã ghi trong Phụ lục A.

## Ghi nhận khi đóng gói nguồn

Bộ theo dõi .tex đệ quy làm main.pdf gốc được biên dịch lại khi xuất nguồn thử vào output; metadata/mã băm thay đổi. Đã so77 trang: văn bản từng trang trùng đầu vào, toàn bộ nguồn chính giữ nguyên. Bản77 đầu vào nguyên byte được giữ ở before/main.pdf; không thay nội dung bản chính bằng bản66. Gói ZIP nguồn thử được build riêng thành66 trang, văn bản từng trang trùng PDF thử đã chốt.
