# Giá vốn Depot và quy tắc làm tròn

## Câu trả lời ngắn khi báo cáo

“RETRACK dùng FIFO để xác định nguồn vốn hàng xuất. Backend tính bằng decimal,
database lưu numeric. Khối lượng tối đa 3 số lẻ, đơn giá vốn lưu 9 số lẻ,
thành tiền ghi sổ nguyên đồng. Phân bổ theo cộng dồn rồi lấy chênh lệch với số
đã ghi, để khi xuất hết nguồn thì tổng vốn không bị thiếu hoặc dư do làm tròn.
Frontend lấy số đã chốt từ API, không nhân ngược đơn giá hiển thị để ghi tiền.”

Đây là quy tắc giá vốn nội bộ của sản phẩm, không thay cho sổ kế toán/hóa đơn thuế.
Không tự tính hoa hồng, lương hoặc mức thuế pháp lý chưa được khai báo.

## Nhập, xuất và so sánh giá bán

Ví dụ kho trả 300.000đ mua hàng, ghi thêm 60.000đ đưa hàng về/phân loại.
Sau phân loại nhập thực tế 90kg sắt:

- Vốn nguồn A: 360.000đ; vốn/kg = 360.000 / 90 = 4.000đ.
- Nguồn B nhập sau: 50kg, vốn 250.000đ; vốn/kg = 5.000đ.
- Tổng tồn 140kg, vốn 610.000đ. FIFO vẫn giữ riêng hai nguồn, không đổi
  tất cả thành một đơn giá bình quân mới.
- Xuất 100kg: lấy 90kg A và 10kg B → vốn phần xuất 410.000đ.
- Còn 40kg B → vốn tồn 200.000đ. 410.000 + 200.000 = 610.000đ.
- Giao lên nhà máy thêm 50.000đ → vốn và chi phí giao/bán 460.000đ,
  tương đương 4.600đ/kg cho lô này.
- Nhà máy chốt 6.000đ/kg cho 100kg → tiền hàng 600.000đ; chênh lệch theo
  chi phí đã ghi là 140.000đ, trước các khoản thuế/chi phí chung chưa nhập.

Giá vốn bình quân của riêng lô xuất là tổng vốn các phần FIFO / lượng xuất.
Không lấy trung bình cộng các đơn giá, cũng không lấy giá bình quân toàn kho
để thay FIFO. Xem trước chưa giữ tồn; thao tác tạo lô sẽ khóa kho, kiểm tra lại
và lưu nguồn, lượng, đơn giá và thành tiền cùng transaction.

## Số lẻ và phần dư

Một nguồn 3,333kg có tổng vốn 100.000đ. Đơn giá nội bộ xấp xỉ
30.003,000300030đ/kg. Xuất ba lần, mỗi lần 1,111kg:

| Lần | Lượng xuất cộng dồn | Vốn cộng dồn làm tròn | Đã ghi trước đó | Vốn lần này |
|---|---:|---:|---:|---:|
| 1 | 1,111kg | 33.333đ | 0đ | 33.333đ |
| 2 | 2,222kg | 66.667đ | 33.333đ | 33.334đ |
| 3 | 3,333kg | 100.000đ | 66.667đ | 33.333đ |

Không tính thành tiền từ đơn giá đã rút gọn trên màn hình. Thành tiền của
nguồn xuất được lưu riêng trong `cost_amount`; 9 số lẻ của `unit_cost` phục vụ
truy nguồn/đơn giá tham khảo, không phải căn cứ để frontend tính lại tiền.

Công thức với nguồn còn vốn xác định:

`vốn lần này = làm tròn(vốn nguồn × lượng đã dùng sau lần này / lượng nguồn)
              − làm tròn(vốn đã ghi cho phần còn đang giữ/đã xuất)`.

Khi lấy hết, dùng đúng ngân sách vốn còn lại. Sau hủy lô, phần vốn và lượng đã
hủy được loại khỏi ngân sách đang dùng; không sửa snapshot của lô khác. Nếu
phần dư cũ khiến một lần lấy rất nhỏ có chênh âm, ghi 0 cho lần đó và giữ phần
chênh trong ngân sách còn lại. Không cho phép phân bổ vượt tổng vốn nguồn.

Tiền làm tròn nửa ra xa 0: 2,5 → 3; −2,5 → −3. Mức 3 số lẻ của kg là độ
chính xác sản phẩm (0,001kg), không phải tuyên bố độ chính xác thiết bị cân.
Nhập nhiều số lẻ hơn giới hạn sẽ bị từ chối, không tự cắt dữ liệu người dùng.

## Bổ sung chi phí và hủy

Nếu sau lần xuất đầu ở ví dụ trên phát sinh 50.001đ:

- Tổng vốn mới 150.001đ. Snapshot lần đầu vẫn 33.333đ.
- Bút toán đối soát ghi vốn hiệu lực lần đầu 50.000đ, có lý do và thời điểm.
- Hai lần xuất tiếp theo nhận 50.001đ và 50.000đ. Tổng vốn sau đối soát đủ
  150.001đ. Không đổi số tiền đã mua/bán với Seller/Factory.
- Lô đã hủy/đã nhận trả đủ không chiếm ngân sách vốn hiện còn dùng.
- Đồ cũ tính theo nguyên cái/bộ cũng dùng chung quy tắc ngân sách này.

Đảo phiếu `VOIDED` chỉ dành cho phiếu đã ghi sổ mà toàn bộ hàng còn nguyên,
chưa được giữ/xuất/bán. Đảo cả phiếu loại lượng đó khỏi tồn, giữ lịch sử/lý do;
không tự hoàn tiền hay xác nhận vận chuyển trả hàng. Chỉ thiếu tiền chi phí
thì ghi điều chỉnh, không đảo phiếu.

## Backend, frontend và DB đồng bộ

- `DepotMoney`: điểm định nghĩa làm tròn và phân bổ ngân sách vốn.
- Service giữ kiểm tra quyền, validation, tính toán, transaction và khóa depot.
  Repository đọc/lưu số liệu, không có công thức tiền độc lập.
- `PreviewSaleAsync` và thao tác tạo lô gọi cùng hàm `TakeCost`.
  Bán đồ cũ có API xem trước cùng quy tắc với ghi bán. Máy tính giá đề xuất
  theo tỷ lệ cũng gọi backend. Kết quả xem trước có thể đổi nếu tồn/chi phí
  thay đổi trước lúc lưu; backend luôn kiểm tra lại khi ghi.
- API bổ sung `amounts`: các số tiền/đơn giá dưới dạng chuỗi decimal chính xác,
  giữ trường số cũ để tương thích. UI dùng `amounts` và định dạng thập phân
  bằng BigInt, không ép qua Number để nhân/chia số tiền. Number chỉ dùng cho
  các input đã có giới hạn và hình vẽ/kiểm tra giao diện, không ghi sổ vốn.
- UI thành tiền hiển thị nguyên đồng; đơn giá hiển thị tối đa 2 số lẻ.
  Mọi số rút gọn chỉ dùng để đọc. Chưa biết vốn thì giữ null, không thay bằng 0.
- DB thêm nullable `cost_amount NUMERIC(18,0)` cho nguồn lô xuất, lần bán đồ cũ
  và bút toán đối soát. Không thêm bảng. Không backfill hoặc sửa snapshot cũ.
  Bản ghi cũ thiếu thành tiền tiếp tục đọc theo đơn giá cũ; chỉ bút toán đối
  soát mới có thể xác định/chuẩn hóa phần vốn có lịch sử đó. Không khẳng định
  dữ liệu legacy chưa truy nguồn có độ chính xác như dữ liệu mới.
- Chi tiết lô, lịch sử bán và báo cáo cùng ưu tiên thành tiền đã lưu hoặc
  bút toán đối soát mới nhất. Quy tắc làm tròn tổng hiển thị là nửa ra xa 0,
  thống nhất với PostgreSQL numeric; có thể sửa chênh hiển thị 1đ ở dữ liệu
  legacy trước đây dùng làm tròn nửa về số chẵn, không thay tiền thanh toán cũ.

## Chạy DB và kiểm thử

Schema gộp trong `db/bootstrap/retrack-system.sql`, marker
`RETRACK_DEPOT_COST_AMOUNT_V2_BEGIN/END`, trước `RETRACK_SCHEMA_END`.
DB cũ cần backup và chạy riêng khối schema này trước backend mới, không seed.
Máy mới vẫn chạy một bootstrap. Không đổi .env hay tự chạy EF migration.

Kiểm tra: phân bổ nhiều lần có lượng lẻ, xem trước/lưu/tải lại, số nhỏ,
lô hủy/trả, điều chỉnh tăng/giảm/xác nhận vốn thiếu, retry, xuất đồng thời,
scope kho/owner, tổng báo cáo, chuỗi tiền lớn, UI mobile và dropdown cùng tên.

Căn cứ kỹ thuật: [PostgreSQL numeric](https://www.postgresql.org/docs/17/datatype-numeric.html)
lưu số thập phân chính xác và làm tròn nửa ra xa 0. Quy tắc phân bổ ngân sách
là lựa chọn nghiệp vụ của RETRACK để bảo toàn tổng vốn, không phải một mức
thuế hoặc yêu cầu pháp lý được suy ra từ tài liệu PostgreSQL.
