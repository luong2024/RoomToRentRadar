# Sprint 1 Backlog — RoomToRentRadar (Group 5)

> Nguồn: *06. Project Plan - Group 5 (Updated).xlsx* (sheet **Sprint 1**, **Tasks**, **Sprint 1 Tracking**).
> Đây là nguồn chính về **User Story và Tiêu chí chấp thuận (AC)** cho người và AI Agent (xem `CLAUDE.md`).
> User Story và AC đã được dịch sang tiếng Việt. Nếu nghĩa bản dịch khác với bản kế hoạch gốc (tiếng Anh), lấy bản kế hoạch gốc làm chuẩn.
> Mỗi AC được chia thành phần **Backend** (Web API trong Docker) và **Frontend** (ứng dụng MAUI). Số AC giữ nguyên như bản gốc để dễ đối chiếu; một AC có thể xuất hiện ở cả hai phần.
> Khi bảng kế hoạch thay đổi, cập nhật file này trong cùng Pull Request.

## Tóm tắt Sprint 1

| Mục | Giá trị |
|---|---|
| **Mục tiêu Sprint** | Hoàn thiện trải nghiệm tìm phòng cốt lõi: xác thực JWT, tin đăng đã xác minh, chi tiết và ảnh phòng, tìm kiếm theo giá/diện tích/ghim bản đồ, phòng yêu thích, cảnh báo, chủ trọ đăng tin, so sánh phòng, nội quy nhà trọ và báo cáo tin đăng. |
| **Thời gian** | 10 ngày làm việc: 23/11/2026 – 04/12/2026 |
| **Năng lực (NET capacity)** | 120 giờ, 4 developer |
| **Story points** | 50 (13 user story, 26 task, tổng ước lượng 122 giờ) |
| **Sản phẩm** | Ứng dụng .NET MAUI (Android & Windows) + ASP.NET Core Web API + SQLite |

### Thành viên

| Họ tên | Vai trò |
|---|---|
| Vũ Huy Lượng | Product Owner |
| Nguyễn Đăng Quang | Developer, Tech Lead; Scrum Master từ khi Nguyễn Văn Đức rời nhóm |
| Lâm Minh Hiếu | Developer |
| Phạm Thị Thùy | Developer |
| Liễu Hải Nam | Developer |

### Trạng thái task (theo Sprint 1 Tracking)

| Chưa làm | Đang làm | Xong |
|---|---|---|
| 13 | 11 | 2 |

### Phân biệt Backend / Frontend

| Phần | Vị trí code | Ghi chú |
|---|---|---|
| **Backend** | `backend/` (`Infrastructure`, `Api/Controllers`, `Api/Models`) | Chạy trong Docker, cổng 8080. Người gọi xác định từ JWT. |
| **Backend (Core)** | `backend/RoomToRentRadar.Core/` | Chỉ T10.1 và T11.2 được sửa `Core` (theo `AGENTS.md`). |
| **Frontend** | `frontend/RoomToRentRadar/` (`Features/<Feature>/`, `Services/Api/`) | Ứng dụng MAUI, chỉ gọi backend qua HTTP/JSON. |

---

## US01 — Đăng ký & đăng nhập (xác thực người dùng & JWT) · 5 SP

**User story:** Là sinh viên hoặc chủ trọ, tôi muốn đăng ký và đăng nhập bằng email và mật khẩu để sử dụng các tính năng cá nhân hoá.

**Giải thích:** Định danh người dùng ở backend, tạo JWT token, và lưu token an toàn bằng SecureStorage ở ứng dụng.

**Tiêu chí chấp thuận — Backend (T01.1):**
- **AC1:** API đăng ký kiểm tra email đúng định dạng và mật khẩu ≥ 6 ký tự; dữ liệu sai trả 400 kèm thông báo lỗi.
- **AC2:** Đăng nhập thành công trả JWT token chứa User ID và vai trò (Sinh viên, Chủ trọ, Quản trị).
- **AC3:** Các API cần đăng nhập đọc người gọi từ JWT; thiếu hoặc sai token trả 401.
- **AC4:** Sai thông tin đăng nhập trả 401 với thông báo lỗi rõ ràng, thân thiện.

**Tiêu chí chấp thuận — Frontend (T01.2):**
- **AC1:** Màn hình Đăng ký/Đăng nhập kiểm tra định dạng email và mật khẩu ≥ 6 ký tự ngay trên máy trước khi gửi.
- **AC3:** Lưu token an toàn bằng SecureStorage và tự động gắn header `Authorization: Bearer <token>` vào các request gọi API.
- **AC4:** Hiển thị thông báo lỗi rõ ràng, thân thiện khi thông tin đăng nhập không đúng hoặc mất kết nối.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T01.1 | Backend | Xây dựng API định danh ASP.NET Core & JWT token với vai trò Sinh viên và Chủ trọ | Nguyễn Đăng Quang | 6 | Cao | Xong | 23/11 | 24/11 |
| T01.2 | Frontend | Xây dựng màn hình Đăng nhập & Đăng ký (MAUI), lưu token bằng SecureStorage | Liễu Hải Nam | 6 | Cao | Xong | 23/11 | 24/11 |

## US02 — Xem danh sách phòng · 4 SP

**User story:** Là sinh viên, tôi muốn xem danh sách phòng trọ đã xác minh gần trường để so sánh các lựa chọn nhanh chóng.

**Giải thích:** Màn hình danh sách chủ yếu đọc dữ liệu, có phân trang và bộ nhớ đệm (cache).

**Tiêu chí chấp thuận — Backend (T02.1):**
- **AC1:** API danh sách mặc định sắp xếp theo khoảng cách tới trường ICTU (gần nhất trước).
- **AC2:** Mỗi phòng trả về đủ tiêu đề, giá thuê theo tháng, diện tích, khoảng cách tới trường và cờ đã xác minh.
- **AC3:** API có phân trang và trả kết quả đủ nhanh để danh sách tải xong trong 2 giây với tối đa 500 tin đăng.
- **AC4:** Chỉ trả về tin đăng có trạng thái Còn trống (Available) và Đã xác minh (Verified).

**Tiêu chí chấp thuận — Frontend (T02.2):**
- **AC1:** Danh sách mặc định hiển thị theo thứ tự gần ICTU nhất.
- **AC2:** Mỗi thẻ phòng hiển thị tiêu đề, giá thuê theo tháng, diện tích, khoảng cách tới trường và huy hiệu đã xác minh.
- **AC3:** Trang đầu hiển thị trong vòng 2 giây; cuộn xuống tự tải thêm (cuộn vô hạn), có bộ nhớ đệm.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T02.1 | Backend | Xây dựng API danh sách phòng có phân trang và sắp xếp | Phạm Thị Thùy | 6 | Cao | Đang làm | 24/11 | 24/11 |
| T02.2 | Frontend | Xây dựng màn hình danh sách, thẻ phòng và cuộn tải thêm vô hạn | Lâm Minh Hiếu | 6 | Cao | Đang làm | 24/11 | 25/11 |

## US03 — Xem chi tiết phòng · 4 SP

**User story:** Là sinh viên, tôi muốn xem đầy đủ thông tin của một phòng để quyết định phòng đó có phù hợp với mình không.

**Giải thích:** Màn hình chỉ đọc, gồm nhiều phần dữ liệu.

**Tiêu chí chấp thuận — Backend (T03.1):**
- **AC1:** API chi tiết phòng trả về mô tả, giá thuê, tiền cọc, diện tích, loại phòng, tiện nghi, địa chỉ, liên hệ chủ trọ và nội quy.
- **AC2:** API trả về trạng thái tin đăng và ngày cập nhật gần nhất.
- **AC3:** Phòng không còn trống vẫn trả về trạng thái; có API trả danh sách phòng tương tự.
- **AC4:** Số điện thoại chủ trọ bị che ngay ở server khi không có JWT hợp lệ; chỉ trả số đầy đủ cho người đã đăng nhập.

**Tiêu chí chấp thuận — Frontend (T03.2):**
- **AC1:** Màn hình chi tiết hiển thị đủ mô tả, giá thuê, tiền cọc, diện tích, loại phòng, tiện nghi, địa chỉ, liên hệ chủ trọ và nội quy.
- **AC2:** Hiển thị trạng thái tin đăng và ngày cập nhật gần nhất.
- **AC3:** Nếu phòng không còn trống, hiển thị thông báo và gợi ý các phòng tương tự (chạm để mở).
- **AC4:** Khách chưa đăng nhập thấy số điện thoại bị che; người đã đăng nhập thấy số đầy đủ.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T03.1 | Backend | Xây dựng API chi tiết phòng (mô tả, tiện nghi, nội quy) | Phạm Thị Thùy | 5 | Cao | Đang làm | 25/11 | 25/11 |
| T03.2 | Frontend | Xây dựng màn hình chi tiết phòng và che số liên hệ với khách | Liễu Hải Nam | 6 | Cao | Đang làm | 25/11 | 26/11 |

## US04 — Thư viện ảnh & ảnh 360° · 3 SP

**User story:** Là sinh viên, tôi muốn xem thư viện ảnh và ảnh 360° của phòng để đánh giá phòng từ xa.

**Giải thích:** Xử lý ảnh: tải lên, lưu bộ nhớ đệm và trình xem ảnh 360°.

**Tiêu chí chấp thuận — Backend (T04.1):**
- **AC1:** API tải ảnh lên và API thư viện hỗ trợ ít nhất 8 ảnh cho mỗi tin đăng.
- **AC2:** Dữ liệu trả về phân biệt được ảnh 360° với ảnh thường.
- **AC3:** File ảnh được trả kèm thông tin cache (ETag, Cache-Control) và hỗ trợ tải từng phần.
- **AC4:** Tin đăng không có ảnh trả về danh sách rỗng để giao diện hiển thị ảnh thay thế.

**Tiêu chí chấp thuận — Frontend (T04.2):**
- **AC1:** Thư viện lướt được ít nhất 8 ảnh cho mỗi tin đăng.
- **AC2:** Ảnh 360° mở trong trình xem tương tác (kéo để xoay).
- **AC3:** Ảnh được lưu bộ nhớ đệm trên máy và hiện dần khi tải (có chỉ báo đang tải).
- **AC4:** Hiển thị ảnh thay thế (placeholder) khi tin đăng không có ảnh.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T04.1 | Backend | Xây dựng luồng tải ảnh lên và API thư viện ảnh | Nguyễn Đăng Quang | 5 | Trung bình | Đang làm | 26/11 | 26/11 |
| T04.2 | Frontend | Xây dựng giao diện thư viện ảnh và trình xem 360° | Lâm Minh Hiếu | 5 | Trung bình | Đang làm | 26/11 | 27/11 |

## US05 — Tìm phòng theo bộ lọc · 5 SP

**User story:** Là sinh viên, tôi muốn tìm phòng theo giá, diện tích và vị trí để thu hẹp kết quả theo ngân sách và nhu cầu của mình.

**Giải thích:** Nhiều bộ lọc kết hợp được với nhau và một API tìm kiếm.

**Tiêu chí chấp thuận — Backend (T05.1):**
- **AC1:** API tìm kiếm nhận khoảng giá, khoảng diện tích, loại phòng và khoảng cách tối đa tới trường; tham số sai trả 400.
- **AC2:** Các bộ lọc kết hợp được với nhau và API phản hồi đủ nhanh để kết quả cập nhật trong vòng 1,5 giây.
- **AC3:** API trả về tổng số kết quả và số bộ lọc đang áp dụng.
- **AC4:** Không có bộ lọc nào thì trả về toàn bộ phòng Còn trống và Đã xác minh.

**Tiêu chí chấp thuận — Frontend (T05.2):**
- **AC1:** Màn hình lọc có ô nhập/chọn cho khoảng giá, khoảng diện tích, loại phòng và khoảng cách tối đa tới trường.
- **AC2:** Các bộ lọc kết hợp được với nhau và danh sách tự cập nhật trong vòng 1,5 giây, không cần bấm nút tìm.
- **AC3:** Số lượng kết quả và các bộ lọc đang áp dụng luôn được hiển thị (không bị cuộn mất).
- **AC4:** Nút Xoá bộ lọc khôi phục lại danh sách đầy đủ.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T05.1 | Backend | Xây dựng API tìm kiếm với bộ lọc giá, diện tích và khoảng cách | Phạm Thị Thùy | 6 | Cao | Đang làm | 27/11 | 27/11 |
| T05.2 | Frontend | Xây dựng bảng bộ lọc, hiển thị bộ lọc đang áp dụng và bộ đếm kết quả | Liễu Hải Nam | 5 | Cao | Đang làm | 27/11 | 30/11 |

## US06 — Bản đồ có ghim phòng · 5 SP

**User story:** Là sinh viên, tôi muốn xem các phòng trọ trên bản đồ tương tác có ghim và thẻ xem nhanh để biết chính xác vị trí của phòng.

**Giải thích:** SDK bản đồ gốc của nền tảng, ghim tương tác và thẻ xem nhanh ở cuối màn hình.

**Tiêu chí chấp thuận — Backend:** không có task backend riêng; dùng API danh sách phòng của US02 (đã có toạ độ phòng).

**Tiêu chí chấp thuận — Frontend (T06.1, T06.2):**
- **AC1:** Bản đồ hiển thị ghim tương tác cho tất cả phòng đã xác minh quanh ICTU.
- **AC2:** Chạm vào ghim sẽ làm nổi bật ghim đó và hiện thẻ xem nhanh của phòng.
- **AC3:** Chạm vào thẻ xem nhanh sẽ chuyển tới màn hình chi tiết phòng.
- **AC4:** Nút căn giữa bản đồ đưa camera về lại trường ICTU.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T06.1 | Frontend | Tích hợp SDK bản đồ với tâm là toạ độ trường ICTU | Lâm Minh Hiếu | 6 | Cao | Đang làm | 30/11 | 30/11 |
| T06.2 | Frontend | Xây dựng ghim bản đồ, thẻ xem nhanh và điều hướng từ ghim tới phòng | Liễu Hải Nam | 6 | Cao | Chưa làm | 30/11 | 01/12 |

## US07 — Lưu phòng yêu thích · 3 SP

**User story:** Là sinh viên, tôi muốn lưu các phòng yêu thích để xem lại và so sánh sau.

**Giải thích:** Lưu trữ SQLite, đồng bộ theo tài khoản và thông báo nhanh có nút hoàn tác.

**Tiêu chí chấp thuận — Backend (T07.1):**
- **AC1:** API thêm/bỏ phòng yêu thích theo người dùng lấy từ JWT, phản hồi nhanh.
- **AC2:** Danh sách yêu thích lưu theo tài khoản trên server để mọi thiết bị nhận cùng một danh sách.
- **AC3:** API danh sách yêu thích trả về giá hiện tại và tình trạng còn trống mới nhất của từng phòng.
- **AC4:** Bỏ rồi thêm lại cùng một phòng hoạt động đúng (gọi lặp lại không gây lỗi) để hỗ trợ hoàn tác.

**Tiêu chí chấp thuận — Frontend (T07.2):**
- **AC1:** Biểu tượng trái tim thêm hoặc bỏ phòng khỏi danh sách yêu thích ngay lập tức.
- **AC2:** Đăng nhập trên thiết bị khác thấy cùng danh sách yêu thích.
- **AC3:** Màn hình yêu thích hiển thị giá hiện tại và tình trạng còn trống của từng phòng.
- **AC4:** Sau khi bỏ yêu thích, hiện thông báo có nút Hoàn tác trong vòng 5 giây.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T07.1 | Backend | Xây dựng bảng yêu thích SQLite và API đồng bộ | Nguyễn Đăng Quang | 5 | Trung bình | Đang làm | 01/12 | 01/12 |
| T07.2 | Frontend | Xây dựng nút trái tim, màn hình yêu thích và hoàn tác | Lâm Minh Hiếu | 5 | Trung bình | Đang làm | 01/12 | 02/12 |

## US08 — Cảnh báo tin mới · 4 SP

**User story:** Là sinh viên, tôi muốn nhận cảnh báo khi có phòng mới khớp với tìm kiếm đã lưu để không bỏ lỡ lựa chọn tốt.

**Giải thích:** Thông báo trong ứng dụng, tiêu chí tìm kiếm đã lưu và cài đặt cảnh báo.

**Tiêu chí chấp thuận — Backend (T08.1):**
- **AC1:** API lưu tiêu chí tìm kiếm và bật cảnh báo cho tiêu chí đó.
- **AC2:** Khi tin đăng khớp được đăng lên, tạo cảnh báo cho các tìm kiếm đã lưu tương ứng; API trả số cảnh báo chưa đọc.
- **AC3:** API tạm dừng, bật lại hoặc xoá cảnh báo.
- **AC4:** Server giới hạn tối đa 3 cảnh báo cho mỗi tìm kiếm đã lưu mỗi ngày.

**Tiêu chí chấp thuận — Frontend (T08.2):**
- **AC1:** Giao diện cho phép bật cảnh báo trong ứng dụng cho bất kỳ tìm kiếm đã lưu nào.
- **AC2:** Hiển thị huy hiệu cảnh báo khi có tin đăng khớp được đăng lên.
- **AC3:** Người dùng có thể tạm dừng hoặc xoá cảnh báo bất cứ lúc nào.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T08.1 | Backend | Xây dựng mô hình tìm kiếm đã lưu và API tiêu chí cảnh báo | Phạm Thị Thùy | 5 | Cao | Chưa làm | 02/12 | 02/12 |
| T08.2 | Frontend | Xây dựng giao diện cài đặt thông báo cảnh báo trong ứng dụng | Liễu Hải Nam | 5 | Cao | Chưa làm | 02/12 | 02/12 |

## US09 — Chủ trọ đăng tin · 5 SP

**User story:** Là chủ trọ, tôi muốn đăng tin cho thuê phòng kèm ảnh và thông tin chi tiết để sinh viên tìm thấy phòng của tôi.

**Giải thích:** Luồng tạo/cập nhật tin có kiểm tra dữ liệu và tải ảnh lên.

**Tiêu chí chấp thuận — Backend (T09.2):**
- **AC1:** API tạo/sửa tin kiểm tra đủ các trường bắt buộc (tiêu đề, địa chỉ, giá thuê, tiền cọc, diện tích, loại phòng) và ít nhất 3 ảnh; thiếu thì trả 400 chỉ rõ trường lỗi.
- **AC2:** Tin mới được lưu ở trạng thái Chờ duyệt và không hiện trong danh sách công khai cho tới khi Quản trị ICTU xác minh.
- **AC3:** Chủ trọ sửa hoặc gỡ được tin của mình bất cứ lúc nào; người khác không sửa được (403).
- **AC4:** Chỉ nhận ảnh JPG hoặc PNG, mỗi ảnh tối đa 10 MB; sai thì trả 400.

**Tiêu chí chấp thuận — Frontend (T09.1):**
- **AC1:** Biểu mẫu báo lỗi ngay ở từng trường bắt buộc và yêu cầu ít nhất 3 ảnh trước khi gửi.
- **AC2:** Sau khi gửi, tin hiển thị trạng thái Chờ duyệt.
- **AC3:** Chủ trọ có thao tác sửa hoặc gỡ tin đăng của mình.
- **AC4:** Chặn chọn ảnh không phải JPG/PNG hoặc lớn hơn 10 MB, kèm thông báo rõ ràng.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T09.1 | Frontend | Xây dựng biểu mẫu tạo tin đăng và kiểm tra dữ liệu nhập | Nguyễn Đăng Quang | 6 | Cao | Chưa làm | 02/12 | 03/12 |
| T09.2 | Backend | Xây dựng API tạo/sửa tin đăng với trạng thái chờ duyệt | Lâm Minh Hiếu | 6 | Cao | Chưa làm | 02/12 | 03/12 |

## US10 — Thời gian di chuyển tới trường · 3 SP

**User story:** Là sinh viên, tôi muốn xem thời gian di chuyển ước tính từ phòng tới trường để đánh giá quãng đường đi học.

**Giải thích:** Dịch vụ tính thời gian di chuyển và phương án dự phòng tính theo khoảng cách.

**Tiêu chí chấp thuận — Backend (T10.1):**
- **AC1:** Dịch vụ tính khoảng cách và thời gian di chuyển ước tính bằng xe máy, xe buýt và đi bộ.
- **AC2:** Ước tính lấy toạ độ trường ICTU làm điểm đến.
- **AC3:** Nếu dịch vụ chỉ đường không hoạt động, trả về khoảng cách đường chim bay và đánh dấu đây là kết quả dự phòng.

**Tiêu chí chấp thuận — Frontend (T10.2):**
- **AC1:** Màn hình chi tiết hiển thị thẻ khoảng cách và thời gian di chuyển ước tính cho xe máy, xe buýt và đi bộ.
- **AC3:** Khi dùng kết quả dự phòng, hiển thị khoảng cách đường chim bay kèm ghi chú.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T10.1 | Backend (Core) | Xây dựng dịch vụ tính khoảng cách & thời gian di chuyển ước tính | Phạm Thị Thùy | 5 | Trung bình | Chưa làm | 03/12 | 03/12 |
| T10.2 | Frontend | Hiển thị thẻ thời gian di chuyển (xe máy, xe buýt, đi bộ) trên màn hình chi tiết | Nguyễn Đăng Quang | 4 | Trung bình | Chưa làm | 03/12 | 03/12 |

## US11 — So sánh phòng · 3 SP

**User story:** Là sinh viên, tôi muốn so sánh tối đa ba phòng cạnh nhau để lựa chọn tự tin hơn.

**Giải thích:** Bảng so sánh dạng ma trận và chia sẻ dưới dạng ảnh.

**Tiêu chí chấp thuận — Backend:** không có task backend riêng; dùng API chi tiết phòng của US03. Logic giỏ so sánh nằm ở `Core/Services/ComparisonBasketService.cs`.

**Tiêu chí chấp thuận — Frontend (T11.1, T11.2):**
- **AC1:** Người dùng có thể thêm tối đa 3 phòng vào bảng so sánh; thêm phòng thứ 4 bị chặn kèm thông báo.
- **AC2:** Bảng so sánh giá thuê, tiền cọc, diện tích, khoảng cách tới ICTU, tiện nghi và điểm an ninh.
- **AC3:** Có thể chia sẻ bảng so sánh dưới dạng ảnh.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T11.1 | Frontend | Xây dựng mô hình dữ liệu so sánh phòng và màn hình so sánh | Lâm Minh Hiếu | 5 | Thấp | Chưa làm | 03/12 | 04/12 |
| T11.2 | Frontend (kiểm thử) | Kiểm thử bảng so sánh và chức năng chia sẻ bảng so sánh | Phạm Thị Thùy | 3 | Thấp | Chưa làm | 04/12 | 04/12 |

## US12 — Nội quy nhà trọ · 3 SP

**User story:** Là sinh viên, tôi muốn xem nội quy và quy định của khu trọ để biết cuộc sống ở đó như thế nào.

**Giải thích:** Mô hình dữ liệu nội quy có cấu trúc và giao diện mở rộng/thu gọn.

**Tiêu chí chấp thuận — Backend (T12.1):**
- **AC1:** API trả về nội quy có cấu trúc: giờ giữ yên lặng, quy định khách đến chơi, quy định nấu ăn và quy định gửi xe.
- **AC3:** Chỉ chủ trọ của phòng được cập nhật nội quy; lần đọc tiếp theo trả ngay bản mới.

**Tiêu chí chấp thuận — Frontend (T12.2):**
- **AC1:** Màn hình chi tiết có phần nội quy mở rộng/thu gọn, liệt kê đủ 4 mục.
- **AC2:** Phần nội quy nằm trước phần liên hệ chủ trọ.
- **AC3:** Mở lại màn hình chi tiết thấy nội quy mới nhất sau khi chủ trọ cập nhật.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T12.1 | Backend | Xây dựng mô hình và API nội quy nhà trọ | Liễu Hải Nam | 4 | Thấp | Chưa làm | 04/12 | 04/12 |
| T12.2 | Frontend | Xây dựng phần giao diện nội quy dạng mở rộng/thu gọn | Nguyễn Đăng Quang | 4 | Thấp | Chưa làm | 04/12 | 04/12 |

## US13 — Báo cáo tin đăng · 3 SP

**User story:** Là sinh viên, tôi muốn báo cáo tin đăng đáng ngờ hoặc sai thông tin để nền tảng luôn đáng tin cậy.

**Giải thích:** Tích hợp hàng đợi kiểm duyệt và hộp thoại báo cáo cho người dùng.

**Tiêu chí chấp thuận — Backend (T13.1):**
- **AC2:** API báo cáo nhận lý do (lừa đảo, sai giá, đã cho thuê) và ghi chú; lý do không hợp lệ trả 400.
- **AC3:** Báo cáo được lưu vào hàng đợi chờ Quản trị ICTU xem xét và API trả về xác nhận.

**Tiêu chí chấp thuận — Frontend (T13.2):**
- **AC1:** Mọi màn hình chi tiết tin đăng đều có thao tác Báo cáo.
- **AC2:** Hộp thoại cho người dùng chọn lý do (lừa đảo, sai giá, đã cho thuê) và thêm ghi chú.
- **AC3:** Gửi thành công thì hiển thị thông báo xác nhận.

| Task | Phần | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|---|
| T13.1 | Backend | Xây dựng API báo cáo tin đăng và đưa vào hàng đợi kiểm duyệt | Lâm Minh Hiếu | 4 | Trung bình | Chưa làm | 04/12 | 04/12 |
| T13.2 | Frontend | Xây dựng hộp thoại báo cáo và thông báo xác nhận cho người dùng | Phạm Thị Thùy | 3 | Trung bình | Chưa làm | 04/12 | 04/12 |

---

## Tổng hợp theo người làm

| Người làm | Task | Tổng giờ |
|---|---|---|
| Nguyễn Đăng Quang | T01.1, T04.1, T07.1, T09.1, T10.2, T12.2 | 30 |
| Lâm Minh Hiếu | T02.2, T04.2, T06.1, T07.2, T09.2, T11.1, T13.1 | 37 |
| Phạm Thị Thùy | T02.1, T03.1, T05.1, T08.1, T10.1, T11.2, T13.2 | 33 |
| Liễu Hải Nam | T01.2, T03.2, T05.2, T06.2, T08.2, T12.1 | 32 |
| **Tổng** | **26 task** | **132** |

## Tổng hợp theo phần

| Phần | Task | Số task | Tổng giờ |
|---|---|---|---|
| Backend | T01.1, T02.1, T03.1, T04.1, T05.1, T07.1, T08.1, T09.2, T10.1 (Core), T12.1, T13.1 | 11 | 57 |
| Frontend | T01.2, T02.2, T03.2, T04.2, T05.2, T06.1, T06.2, T07.2, T08.2, T09.1, T10.2, T11.1, T11.2, T12.2, T13.2 | 15 | 75 |
| **Tổng** | | **26** | **132** |

> Bảng **Tasks** của kế hoạch ghi tổng 122 giờ, trong khi cộng ước lượng 26 task ra 132 giờ. Cần PO/Scrum Master xác nhận lại con số.
