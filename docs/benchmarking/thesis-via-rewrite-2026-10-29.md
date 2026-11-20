# Khóa luận VIA ngoài kho — bản biên tập 07/11/2026

Người dùng yêu cầu bỏ Phụ lục, dùng đúng hai agent đọc hai bài mẫu trước rồi phản biện khóa luận, và giữ dung lượng khoảng 58–62 trang. Đã hoàn thành bản 58 trang, 29 bảng, 6 hình, 23 nguồn; SHA-256 `60a2d8b0c9f1c182ccd9b073a24f7c98971568575801ed6cfeb360eab4604331`.

Bản chính: `C:/Code/Report_INT3508-audit/ridebound/main.pdf`. Báo cáo xử lý: `C:/Code/Report_INT3508-audit/ridebound/BO-PHU-LUC-VA-HAI-AGENT-2026-11-07.md`. Gói nguồn/kiểm: `ridebound/chung-cu/via-no-appendix-20261107/` cạnh PDF. Sao lưu đủ 261 tệp tại `ridebound-scratchpad/no-appendix-two-agents-2026-11-07/before/`.

Hai agent mới đọc toàn văn Ngô Hải Anh và Nguyễn Tiến Hải, ghi notes trước mở RideBound; đọc bản 57 trang, góp ý độc lập rồi phản biện chéo. Sau áp dụng, đã đọc kiểm lại và xử lý các điểm cụ thể. Giữ năm chương; Chương 5 có sáu mục chính. Thông tin thiết yếu của phụ lục chuyển vào phương pháp/thực nghiệm; chi tiết kỹ thuật ở hồ sơ ngoài bài. Không thêm mục Thảo luận riêng hoặc lý thuyết chung để tăng trang.

Tính lại 720 dòng dự báo cũ, dùng đúng mốc `plSumArr_ms/plN`. Các số làm tròn trong bảng mới khớp nguồn; sửa câu thời lượng cả ngày theo trung bình ngày. Bảng số xe/phạt có chênh phục vụ và CI; ghi một mẫu mỗi khung, phân biệt với ba mẫu bảng chính. Giữ kết quả bất lợi và phạm vi C# chỉ các cấu hình đã chạy. Đạt 492/492 kiểm tra; render/rà 58 trang, font nhúng và dẫn chiếu đủ.

Hồ sơ ngoài kho gọi phiên viết lại 29/10 là ADR-078. Nhánh `dev-main-folder` hiện có một ADR-078 khác ngày 15/10; ghi chú này không thay nội dung/quyền của mục đó. Không khôi phục tài liệu nhánh khác. Không sửa mã sản phẩm, chạy mô phỏng/suite, commit/push hoặc đổi baseline, WP, lịch. Việc biên tập lần này hoàn tất; các kiểm chứng nghiên cứu còn thiếu vẫn nằm ngoài phạm vi đã đạt.


## Xử lý sáu chất vấn — hoàn thành biên tập 08/11/2026

Bản hiện hành 61 trang, SHA `b2afbad1c48674c87c42e6cf20abf2661b96358135b599010a0f6ab2e41bebe0`. Báo cáo chi tiết cạnh PDF: `XU-LY-SAU-CHAT-VAN-2026-11-08.md`; gói nguồn và kiểm `chung-cu/via-six-20261107/`, ZIP39tệp nhúng trực tiếp trong PDF. Ngưỡng30/60/120 lấy từ nhật ký360lượt C# cũ; ngưỡng60khớp360/360. Đối chứng phạt dùng cùng60ngày/r0 và180 thống kê khớp. TV5 sửa theo đúng tập khách C# với raw/report cũ giữ nguyên. Hai agent đọc kiểm sau sửa;824/824 điều kiện và rà61trang. Tên đăng ký giữ theo quyết định mới của chủ.

Phần biên tập và phân tích lại hoàn thành; chưa có phép C#X01/X10 đủ30ngày, phép khởi tạo xe/dự báo đồng thời chỉ biết quá khứ, hoặc phân bố độ trễ wallclock từng quyết định. Đây vẫn là các việc nghiên cứu còn thiếu, không được đánh dấu xác nhận chỉ bằng chỉnh câu. Không chạy mô phỏng/suite hoặc sửa mã sản phẩm, baseline/WP/lịch/commit/push.

## Tái cấu trúc Chương 5 — 08/11/2026

Theo attachment mới, đã viết lại toàn bộ Chương 5 theo tám mục yêu cầu và giữ
nguyên các chương khác. Đầu vào thực tế là PDF52trang, SHA179d1acd…c2a63d;
các mốc58/61trang ở trên là lịch sử. Đầu ra56trang,23bảng/7hình/16nguồn,
SHA `e6e98867979e8f64181193854a0a509529cddab2ec26c7de439d1beb72bf6a60`.

Giữ15bảng/bốn hình và các ô số cũ của chương. Từ720hàng điều hợp lưu sẵn,
bổ sung thời lượng hứa và sai số có dấu. Hai hệ số hiệu chỉnh đều sáng/chiều
1,031655/0,983046 được công khai; độ lệch H chiều0,2/0,3giây được giải thích
theo cách gộp khách/ngày. Từ hai projection cũ của360lượt hệ thống đầy đủ,
tính lại MAE theo khung: giờ đầu sáng3,10→2,57phút, chiều3,00→3,18; chuỗi
chiều0,688→0,671. Không tạo thêm CI, không suy độ chính xác từ tỷ lệ muộn.

Làm rõ353/360trường chính so với301/360chuỗi và299/360ETA, sửa mô tả thứ tự
phân rã; không quy nguyên nhân toàn hệ thống cho dự báo. Báo cáo ánh xạ,
kiểm kê, giới hạn và tự phản biện ba góc nhìn:
`C:/Code/Report_INT3508-audit/ridebound/BIEN-TAP-CHUONG-5-2026-11-08.md`.
Gói tái tính/kiểm: `chung-cu/chapter5-20261108/`; backup trước sửa:
`ridebound-scratchpad/chapter5-restructure-2026-11-08/before/`.

684/684 kiểm đạt; đã rà ảnh các trang thay đổi, không tràn dòng/tham chiếu
hỏng/font thiếu. Việc biên tập hoàn thành; MAE đủ ba cách, X01/X10 đủ30ngày,
vận hành chỉ biết quá khứ và latency vẫn chưa được xác nhận. Đề xuất đồng bộ
thêm kết quả MAE chiều vào Kết luận, chưa tự sửa chương đó. Không sử dụng agent
trong lượt này, không mô phỏng mới, sửa sản phẩm, đổi baseline/WP/lịch hoặc
commit/push. Các mã ADR-078 của hai cây vẫn tách biệt.

## Review bốn agent cho bản người dùng vừa sửa — 08/11/2026

Đầu vào mới61trang, Chương5 trang32–57,586dòng, đã có MAE ba cách/CI/khách
chung/đối chứng Shadow. Đúng4agent đọc toàn chương độc lập, rồi4phiếu chéo và
một phản hồi B→D. Báo cáo hợp nhất:
`C:/Code/Report_INT3508-audit/ridebound/PHAN-BIEN-4-AGENT-CHUONG-5-2026-11-08.md`.
Snapshot,hash và phiếu giữ ở `chung-cu/review4-ch5-20261108/`.
Không áp dụng chỉnh sửa nguồn/PDF hoặc tái kiểmraw; chỉ đề nghị sửa mức suy luận,
giảm lặp5.4–5.6 và làm rõ chức năng bảng. Không thay baseline/WP/lịch/commit/push.

## Rút5.4 và neo7hình theo yêu cầu tiếp theo — 08/11/2026

Đã áp dụng đúng phạm vi mới: hình ngay sau đoạn dẫn, toàn7hình giữ nội dung;
5.4 rút khoảng6→3trang, giữ2bảng gọn với MAE/CI và đánh đổi sáng–chiều.
PDF58trang SHA `c2dae8f4d66e8d24cc1774ab000d5c8ac25a81878b8a1c4c457cef278ae27de2`;
108/108kiểm đạt và rà58trang. Hồ sơ cạnh PDF:
`RUT-GON-5-4-VA-VI-TRI-HINH-2026-11-08.md` và
`chung-cu/short54-figures-20261108/`. Bản5.4 trước sửa giữ nguyên để truy vết.
Không mô phỏng mới, sửa thuật toán/dữ liệu hoặc thay baseline/WP/lịch/commit/push.


### Bảng5.2 bỏ ví dụ — 08/11/2026

Theo yêu cầu, bỏ cột ví dụ và ghi chú minh họa dưới Bảng5.2 của khóa luận VIA ngoài kho; giữ nguyên tên cơ chế/quy tắc và mọi nội dung ngoài bảng. Biên dịch ba lượt sạch và kiểm ảnh bảng. PDF58trang; SHA 97efcecca0b802b315971424da4ba82bf5845617c1f9ef9198d67d08b84161d7. Backup tại C:/Code/Report_INT3508-audit/ridebound-scratchpad/table52-no-example-20261108/. Không đổi dữ liệu, baseline/WP hoặc chạy mô phỏng.


### Thay mục1.1 theo văn bản người dùng — 08/11/2026

Đã thay đủ chín đoạn mục Đặt vấn đề trong khóa luận VIA ngoài kho theo attachment60822904; chuyển6nguồn thành citekeys có sẵn, giữ Hình1.1 neo sau lời dẫn và toàn văn từ1.2trở đi. Không biên tập lại nội dung người dùng hoặc tái kiểm số nghiên cứu được trích. PDF59trang SHA e3d1368ade6dec64a3df7e8b4754c13e3ee7760d663dbebf72b21dd9dc6ad3a8; ba lượt pdfLaTeX sạch, kiểm ảnh trang12–15. Backup/verification: C:/Code/Report_INT3508-audit/ridebound-scratchpad/replace-introduction-20261108/. Không đổi triển khai, thực nghiệm, baseline/WP hoặc lịch.
