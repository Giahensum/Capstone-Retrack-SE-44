# Database ReTrack — chỉ chạy một file SQL

**File duy nhất: [`bootstrap/retrack-system.sql`](bootstrap/retrack-system.sql).** Gồm schema toàn hệ thống và seed chung cho Admin, Seller, Depot Owner, Employee, Driver, Factory. Không cần chạy thêm SQL theo role.

## Email đăng nhập Depot và Seller seed — 10/12/2026

| Tài khoản | Email mới | Email seed cũ | Mật khẩu mẫu khi khởi tạo mới |
|---|---|---|---|
| Ngô Sỹ Giá | `giango9981@gmail.com` | `depot@retrack.vn` | `Depot@123` |
| Trần Quốc Bảo | `giansde180117@fpt.edu.vn` | `depot2@retrack.vn` | `Depot@123` |
| Seller chính | `nguyenlanviet224@gmail.com` | `seller@retrack.vn` | `Seller@123` |

Máy mới chạy file SQL chung như bình thường. DB đã dùng email cũ: backup và chạy
**riêng khối `RETRACK_ACCOUNT_EMAIL_SEED_BEGIN/END`** trong Query Tool của đúng DB,
với `BEGIN; SET LOCAL retrack.seed_demo='on';` trước khối và `COMMIT;` sau khối.
Không chạy toàn bộ bootstrap lên DB đang dùng. Sau khi cập nhật, đăng nhập bằng email mới;
thông tin hiển thị trong phiên cũ có thể cần đăng xuất/đăng nhập lại.

Khối giữ UUID, mật khẩu đã lưu, trạng thái hoạt động, ngân hàng và liên kết kho/tồn/giao dịch.
Nếu email mới đã thuộc tài khoản khác hoặc UUID seed không khớp role/email dự kiến,
toàn khối bị hoàn tác; không tự gộp/xóa tài khoản. Chạy lại không tạo trùng audit.
Nút đăng nhập nhanh trên web dùng email mới. Việc này không xác minh quyền sở hữu
các hộp thư và không tự gửi email kiểm thử. Khối nhận diện cả UUID Depot 2 cũ
`063ea15d-151f-5cac-9c09-58555d7e31f9` và UUID chuẩn mới (không đổi ID).
DB production cần TV5 chạy khối này trước
khi phát hành frontend mới; sửa file SQL trên Git không tự đổi dữ liệu production.

## Factory seed nhận đủ danh mục — 10/12/2026

Sau phần khởi tạo hồ sơ bên dưới, khối `RETRACK_FACTORY_ALL_MATERIALS_SEED_BEGIN/END`
bổ sung **đủ 11 loại phế liệu** cho từng Factory seed: PET, HDPE, PVC, giấy,
bìa carton, nhôm, sắt, thép, đồng, phế liệu điện tử và khác.
Áp dụng cho ba tài khoản `factory@retrack.vn`, `factory2@retrack.vn`, `factory3@retrack.vn`
và `factory.driver-local@retrack.test` nếu đã có. Đây là cấu hình để kiểm thử nhiều
vật liệu; không thay giấy phép hoặc phạm vi pháp lý thực tế của nhà máy.

DB đang dùng: backup rồi chạy **riêng khối mới** trong Query Tool của đúng DB,
với `BEGIN; SET LOCAL retrack.seed_demo='on';` trước khối và `COMMIT;` sau khối.
Không chạy toàn bộ bootstrap. Khối chỉ bổ sung vật liệu, giữ trạng thái duyệt,
ngân hàng, nhu cầu và giao dịch hiện tại; có audit riêng. Chạy lại không tạo trùng
hoặc phục hồi vật liệu đã được người dùng tự bỏ sau lần seed này.

## Hồ sơ Factory và ngân hàng Depot — 10/12/2026

Khối `RETRACK_FACTORY_PROFILE_BANK_SEED_BEGIN/END` nằm trong cùng file SQL:

| Tài khoản | Nhà máy | Vật liệu khởi tạo trước khi mở đủ danh mục |
|---|---|---|
| `factory@retrack.vn` | Eco Plastics Vietnam | PET, HDPE, PVC |
| `factory2@retrack.vn` | Công Ty Kim Loại Phú Lợi | Nhôm, sắt, thép, đồng |
| `factory3@retrack.vn` | Nhà Máy Giấy Miền Trung | Giấy, bìa carton |
| `factory.driver-local@retrack.test` | Nhà máy Tái chế Hòa Hải | PET, HDPE, PVC, sắt, nhôm, đồng, phế liệu điện tử |

Bốn hồ sơ seed có trạng thái `APPROVED`, người duyệt là Admin seed và mốc duyệt.
Thêm 9 nhu cầu thu mua có giá/khoảng lượng/hạn để Depot thử tạo lô; giữ nguyên
nhu cầu cũ. Danh sách trên là phần bổ sung tối thiểu, không xóa vật liệu kho đã tự thêm.
DB cũ chưa có tài khoản/nhà máy Hòa Hải của bộ tài xế thì chỉ bổ sung ba nhà máy
chính và ba nhu cầu mới; không tạo thêm tài khoản/chuyến vận chuyển ngoài yêu cầu.
Không tạo giấy phép pháp lý giả hoặc URL tệp không tồn tại. Đây là trạng thái
khởi tạo dữ liệu kiểm thử; hồ sơ người dùng thật vẫn qua quy trình upload/Admin duyệt.

Chỉ tài khoản `giango9981@gmail.com` (Ngô Sỹ Giá, UUID kết thúc `000003`) được seed
ngân hàng **MB Bank**, BIN `970422`, STK `9011010199999`, chủ tài khoản `NGO SY GIA`,
trạng thái `VERIFIED`. Các kho thuộc Owner này dùng chung hồ sơ ngân hàng này;
không cập nhật snapshot nhận tiền của lô cũ, không tạo giao dịch hoặc chuyển tiền.

DB đã có dữ liệu: backup, dừng app/worker, mở đúng database và chạy **riêng**
khối trên trong transaction, kèm `SET LOCAL retrack.seed_demo='on';` trước khối.
Không chạy toàn bộ bootstrap để bổ sung seed này. Máy mới vẫn chạy một file đầy đủ.
Khối yêu cầu đúng các tài khoản/UUID seed đã có; sai liên kết sẽ rollback.
Không tự kích hoạt tài khoản bị vô hiệu hóa. Lịch sử có marker nguồn seed và STK
được che trong audit. Chạy lại không tự duyệt lại ngân hàng/hồ sơ đã được sửa
sau lần khởi tạo; không đổi giá/hạn hoặc mở lại nhu cầu đã đóng.

## Hạn nhu cầu Factory và Depot — 06/12/2026

Hạn ngày `06/12/2026` là `23:59:59` giờ Việt Nam, lưu UTC
`2026-12-06T16:59:59Z`. Factory và Depot cùng hiển thị ngày Việt Nam,
không phụ thuộc múi giờ máy người xem. Backend tương thích form cũ gửi cuối ngày UTC.

DB cũ: backup rồi chọn chạy riêng khối `RETRACK_FACTORY_DEMAND_DEADLINE_V1_BEGIN/END`
trong SQL duy nhất. Chỉ sửa hạn đúng `23:59:59 UTC` do form cũ tạo, trừ 7 giờ;
hạn khác giữ nguyên. Mốc hết hạn của những bản ghi lỗi được đưa về đúng cuối ngày
đã chọn (sớm hơn mốc sai 7 giờ), không đổi trạng thái/tiền/lô liên kết/updated_at.
Không chạy toàn bộ seed. Khối có thể chạy lại, không thay đổi schema.

## Nội dung seed trên giao diện — 06/12/2026

Tên, mã lô, mô tả, thông báo và tham chiếu nhập kho dùng cách viết thông thường
(ví dụ `LX-PET-0001`, `Nhập chai PET - Đợt 01`), không gắn chữ “demo”.
Đây vẫn là dữ liệu tạo sẵn để kiểm thử, không phải bằng chứng giao dịch thực tế.
Tài khoản đăng nhập, UUID, marker SQL và cờ `retrack.seed_demo` được giữ nguyên.

DB đã có seed: sao lưu, dừng ứng dụng/worker, chọn đúng database trong pgAdmin,
chạy **riêng** khối `RETRACK_SEED_LABELS_BEGIN` đến `RETRACK_SEED_LABELS_END`.
Khối này chỉ đổi đúng nhãn cũ tại các UUID seed đã biết; giữ nội dung tự sửa,
tiền, lượng, trạng thái, thời gian và tham chiếu thanh toán/chứng từ cũ.
Người chạy cần quyền chủ bảng để tạm ngừng rồi bật lại trigger cập nhật thời gian;
không tắt trigger kiểm tra nghiệp vụ. Có thể chạy lại khối này.
Không chạy toàn bộ bootstrap chỉ để đổi chữ trên DB đang sử dụng.

## Giá vốn và làm tròn thống nhất — 06/12/2026

Backend mới cần ba cột nullable `cost_amount` ở `depot_batch_cost_sources`,
`depot_reuse_sales`, `depot_cost_reconciliations`. Đã gộp schema trong cùng SQL
ở marker `RETRACK_DEPOT_COST_AMOUNT_V2_BEGIN/END`, trước `RETRACK_SCHEMA_END`.

DB đang dùng: backup, dừng app, chọn chạy riêng khối giữa hai marker này trong
transaction rồi bật backend mới. Không chạy seed để thêm cột, không reset DB.
Nếu đang ở main cũ, vẫn cần nâng cột `inventory_batches.payment_account_json`
ở mục bên dưới trước phát hành bản develop. Chờ TV5 xác nhận DB production;
CI/CD không tự nâng schema của volume đã có dữ liệu.

Ba cột lưu thành tiền vốn nguyên đồng sau phân bổ cộng dồn. Không backfill
hoặc sửa snapshot tiền cũ. Lịch sử cũ dùng fallback đơn giá; dữ liệu mới dùng
thành tiền đã chốt, không nhân ngược đơn giá hiển thị trên frontend.
Công thức, ví dụ và giới hạn: [Giá vốn Depot](../docs/DEPOT_COSTING_AND_ROUNDING.md).

## Tài khoản nhận tiền theo lô — 05/12/2026

Backend mới cần cột nullable `inventory_batches.payment_account_json`. Đã gộp vào file SQL duy nhất ở trên, trước marker `RETRACK_SCHEMA_END`.

Nếu DB đã có đủ các cập nhật trước đó: sao lưu, mở Query Tool của đúng DB và chạy riêng đoạn sau trước khi khởi động/deploy backend mới. Không chạy lại seed:

```sql
ALTER TABLE inventory_batches ADD COLUMN IF NOT EXISTS payment_account_json JSONB;
```

Cột này lưu bản chụp tài khoản nhận tiền hàng của từng lô và phiên bản đối chiếu. Không sửa ngân hàng trong `users`, không tự duyệt tài khoản hoàn tiền gói, không backfill thông tin nhận tiền cho lô lịch sử. Máy mới vẫn chỉ chạy một file bootstrap.

## PET nhiều đợt vốn để thử FIFO — 06/12/2026

Đã gộp trong **cùng file `bootstrap/retrack-system.sql`**, giữa hai marker
`-- RETRACK_PET_FIFO_DEMO_BEGIN` và `-- RETRACK_PET_FIFO_DEMO_END`.
Không thêm bảng/cột, không có file seed thứ hai. Máy mới chạy toàn bộ bootstrap như hướng dẫn bên dưới.

Mỗi kho demo có 7 phiếu `Nhập chai PET - Đợt 01` … `07`, mốc nhận tăng dần:

| Đợt | Lượng (kg) | An Phú (đ/kg) | Hòa Bình (đ/kg) | Thành Đạt (đ/kg) | Minh Phát (đ/kg) |
|---|---:|---:|---:|---:|---:|
| 01 | 50 | 6.000 | 6.200 | 6.400 | 6.600 |
| 02 | 50 | 7.000 | 7.200 | 7.400 | 7.600 |
| 03 | 50 | 8.000 | 8.200 | 8.400 | 8.600 |
| 04 | 50 | 9.000 | 9.200 | 9.400 | 9.600 |
| 05 | 50 | 10.000 | 10.200 | 10.400 | 10.600 |
| 06 | 50 | 11.000 | 11.200 | 11.400 | 11.600 |
| 07 | 700 | 8.500 | 8.700 | 8.900 | 9.100 |

Đây là **giá vốn demo**, độc lập với giá thu mua kho công bố cho Seller.
Tổng 1.000 kg là phần khả dụng lúc khởi tạo; nguồn giữ cho lô cũ vẫn được giữ trong tổng tồn.

### TV5 cập nhật riêng trên DB demo production đã có seed 4 kho

1. Pull bản develop có cập nhật này, sao lưu DB và xác minh đúng database. Dừng app/worker trong lúc chạy.
2. Mở file SQL bằng pgAdmin Query Tool. Chọn **chỉ khối PET từ marker BEGIN đến marker END ở trên**, gồm nguyên câu `DO $pet_fifo_demo$ ... END $pet_fifo_demo$;`.
3. Nhấn F5. Khối DO là một giao dịch cho cả 4 kho: một kho không đạt điều kiện thì toàn khối hoàn tác. Nếu Query Tool đang ở transaction lỗi, Rollback trước khi chạy lại.
4. Đọc Messages: lần đầu báo 1.000 kg/kho; lần sau báo đã có 7 đợt và giữ nguyên tồn hiện tại. Bật lại app, tải lại trang Quản lý kho và chọn lần lượt 4 kho.

**Không chạy lại toàn bộ bootstrap/seed để nâng production.** Khối này chỉ thay nguồn tồn đầu kỳ PET demo có UUID cố định, không sửa đơn Seller, lô xuất, giá đã chốt, review, giá thu mua hay vật liệu khác. Kho An Phú còn nguồn PET Driver cũ nên khối giữ đủ tổng lượng cho các lô demo cũ chưa truy nguồn; không cộng chồng thêm 1 tấn lên tồn cũ.

Khối dừng nếu thiếu kho/seed gốc, tồn khả dụng khác 1.000 kg, có lô PET ngoài bộ demo, nguồn gốc đã có snapshot phân bổ/điều chỉnh/chi phí hoặc vốn gốc đã đổi. **Không bỏ guard, không xóa lô hay snapshot để ép chạy**; cần đối soát riêng DB đó. Đã có bộ 7 phiếu thì chạy lại không reset hàng đã giữ/xuất, không đổi giá vốn lịch sử. `retrack.seed_demo='off'` bỏ qua khối này.

Kiểm tra bộ phiếu sau khi chạy (số này là lượng nhập của fixture, không phải tồn khả dụng sau các lần xuất tiếp theo):

```sql
SELECT d.name, count(*) AS so_dot, sum(l.quantity) AS tong_kg
FROM depot_stock_receipts r
JOIN depots d ON d.id=r.depot_id
JOIN depot_stock_lines l ON l.receipt_id=r.id
WHERE r.reference LIKE 'Nhập chai PET - Đợt %' AND l.material_type='PET'
GROUP BY d.id,d.name ORDER BY d.id;
```

Kết quả lần đầu: 4 dòng, mỗi dòng 7 đợt và 1.000 kg. Thử An Phú tạo lô 60 kg: vốn 370.000 đ (50 × 6.000 + 10 × 7.000). Tạo tiếp lô 60 kg khi lô đầu còn chờ duyệt: vốn 440.000 đ (40 × 7.000 + 20 × 8.000), còn 880 kg khả dụng. Hủy lô đầu trả lại 60 kg giữ; vốn lô thứ hai đã chụp không tự đổi.

### Giữ tồn và nhu cầu nhà máy

- Lô chỉ định chưa hợp tác: `PENDING_APPROVAL`; đã hợp tác và được gửi thẳng: `TRANSPORT_READY`. Cả hai giữ tồn ngay khi tạo thành công, không chờ nhà máy duyệt mới giữ.
- Nếu còn 50 kg, tạo lô 15 kg thì còn 35 kg khả dụng. Lô 15 kg tiếp lấy từ 35 kg đó theo FIFO; không lấy lại nguồn đã giữ cho lô đầu. Đây là giữ trên hệ thống, chưa phải hàng đã rời kho.
- Nhu cầu 100 kg hiện kiểm tra **0 < lượng lô ≤ 100 kg** và không vượt tồn khả dụng. Không bắt buộc đúng 100 kg, không cho vượt 100 kg trong lô dựa trên nhu cầu đó. Hợp lý khi nhiều kho có thể đáp ứng từng phần.
- Giới hạn hiện là **từng lô**; chưa trừ tổng nhiều lô đã gửi/đã nhận khỏi nhu cầu. TV4 và TV2 cần thống nhất lượng còn cần mua, thời điểm giữ hạn mức và hoàn hạn mức khi từ chối/hủy nếu muốn chặn tổng đáp ứng vượt nhu cầu. Khối seed này không thay đổi contract đó.

## Nhu cầu Factory theo vị trí — 01/12/2026

- Bản này thêm `factories.province_code` (nullable) và index `ix_factories_province_code`. **Nâng schema trước khi chạy backend mới**, kể cả khi chỉ dùng role khác vì các truy vấn Factory đọc trường này.
- DB đang có dữ liệu: sao lưu, áp phần schema đến `-- RETRACK_SCHEMA_END` rồi thêm `COMMIT;`, không chạy seed. Ứng dụng không tự migrate. Không xóa/tạo lại database.
- Factory vào **Hồ sơ nhà máy → Tỉnh/thành phố nhà máy → Lưu**. Hồ sơ cũ chưa có tỉnh vẫn hiện khi Depot chọn Toàn quốc; không đoán tỉnh từ chuỗi địa chỉ. Khi lọc tỉnh, chỉ hiện nhà máy đã khai đúng mã tỉnh.
- Kho có tọa độ sẽ mặc định xem nhu cầu gần trước. Có thể chọn tỉnh, bán kính 1–2.000 km hoặc xem toàn quốc; đây là bộ lọc, không chặn mua bán liên tỉnh. Khoảng cách đường chim bay không phải cước/tuyến vận tải.
- Database demo mới: bốn nhà máy Đà Nẵng của seed được khai tỉnh 48. Chạy seed lại không tự sửa tỉnh đã lưu trong hồ sơ cũ.

## Máy mới: chạy thủ công trong pgAdmin

### Seed 4 kho cập nhật 30/11/2026

File `bootstrap/retrack-system.sql` trên nhánh này giữ 4 kho demo và bổ sung:

- Mỗi kho có **1.000 kg khả dụng cho từng mã trong 11 vật liệu** (tổng 11 tấn khả dụng/kho). Tổng nhập cao hơn phần khả dụng nếu có lô đang giữ hoặc đã xuất.
- Các vật liệu ngoài PET có hai dòng vốn khác nhau; PET dùng 7 đợt theo cập nhật 06/12 ở trên. Mức vốn giữa các kho cũng khác để kiểm tra FIFO. Ví dụ sắt An Phú: 6.000 và 6.300 đ/kg; Hòa Bình: 6.180 và 6.489 đ/kg. Tiền mua phiếu bằng tổng vốn các dòng.
- **44 giá thu mua** công bố cho Seller, mỗi kho có giá riêng. Đây là giá demo, không phải giá Factory cam kết hoặc giá thị trường đã xác minh.
- Hai kho đầu giữ các review cũ. Hai kho còn lại có review gắn với đơn demo DONE đã cân và trả tiền; cột sao được đồng bộ theo trung bình review.

Các số lượng trên được kiểm tra trên **database mới**. Chạy seed lại không tự bơm thêm hàng vào phiếu đã tồn tại, không sửa giá người dùng đã chỉnh. Không chạy toàn bộ seed trên DB vận hành để ép tồn về 1 tấn; hãy dùng DB demo mới hoặc phiếu nhập có lịch sử nếu muốn bổ sung tồn vào DB hiện có.

1. Tạo database mới, rỗng, ví dụ `Retrack_DB`.
2. Nhấp phải đúng database → Query Tool → Open File.
3. Mở `db/bootstrap/retrack-system.sql` từ source vừa pull.
4. Bỏ vùng chọn nếu đang chọn một đoạn; nhấn F5 chạy toàn bộ file.
5. Khi thấy COMMIT/Query returned successfully, Refresh Schemas → public → Tables.
6. Trỏ backend tới DB đó bằng `ConnectionStrings__DefaultConnection` trong `backend/Retrack.API/.env` local. Giữ tài khoản/mật khẩu PostgreSQL của máy mình.
7. Giữ `Database__Initialize=false`, rồi chạy backend theo README dự án.

Không cần terminal để dựng DB, không cần file seed thứ hai hoặc `dotnet ef database update`. Backend không tự migrate khi `dotnet run`.

## Cập nhật 25/11/2026: gói quản lý Depot và thanh toán trực tiếp

- Cùng file SQL trên bổ sung hai bảng `depot_subscriptions`, `depot_subscription_orders`, chỉ mục và cột ghi hình thức thanh toán trực tiếp. Không drop bảng, không sửa số tiền đã chốt của đơn cũ.
- Mặc định `BUSINESS_MODEL=DEPOT_SUBSCRIPTION`: chỉ bán gói cho Depot, 199.000đ/kho/tháng lịch, giá thay đổi được tại Admin → Gói dịch vụ. RETRACK không tính phí hay hoa hồng trên giao dịch; các role còn lại không mua gói.
- Owner chọn từng kho → Gói dịch vụ → **Dùng thử 14 ngày** một lần cho kho đã xác minh, hoặc mua/gia hạn. Chạy SQL lại không bắt đầu/kéo dài dùng thử. Mua gói không thay cho việc Admin duyệt hồ sơ kho.
- DB cũ: sao lưu, dừng backend và áp phần schema của file, kết thúc trước `-- RETRACK_SCHEMA_END`, thêm `COMMIT;`; không chạy seed. Giữ nguyên `.env` và tài khoản PostgreSQL của máy mình. Sau đó khởi động lại backend và tải lại frontend.
- Hai bên tự thanh toán tiền hàng: chuyển khoản kèm chứng từ, tiền mặt hoặc hình thức khác có căn cứ; bên nhận vẫn xác nhận tiền thực nhận. PayOS chỉ dùng để mua gói Depot.
- PayOS dùng cấu hình local `PayOS__*` hiện có, webhook chung `/api/payos/webhook`. Server xác minh chữ ký/số tiền hoặc truy vấn provider; URL quay về không tự kích hoạt gói. Có nút kiểm tra và tác vụ đối soát lại. Không bật thanh toán mô phỏng thành tiền thật.
- Chuyển khoản mua gói thủ công: Admin cấu hình tài khoản nhận tiền, Owner gửi chứng từ; Admin kiểm tra thực nhận rồi kích hoạt hoặc yêu cầu bổ sung. Phiếu mua gói chưa thay thế hóa đơn điện tử hợp pháp.

## Dữ liệu demo đã gộp

Bổ sung kế hoạch tự động theo ngày: 12 đơn, 12 Seller và 8 Employee ở hai kho mới không có vùng/ca seed. Worker tự chuẩn bị danh mục và phân công; xem [AUTO_DAILY_COLLECTION.md](../docs/AUTO_DAILY_COLLECTION.md). DB cũ cần chạy riêng khối `RETRACK_AUTO_DISPATCH_DAY_V1_BEGIN/END` trước backend mới, không chạy seed trên production. Bộ 6 Employee cũ vẫn giữ để đối chiếu, bộ mới dùng `employee.dispatch09` đến `employee.dispatch16`.

Mặc định file có `SET LOCAL retrack.seed_demo = 'on';` để nạp:

| Nhóm | Dữ liệu |
|---|---|
| Tài khoản | 52 tài khoản: 1 Admin, 1 Depot Owner, 16 Employee (14 hoạt động), 2 Driver, 4 Factory, 28 Seller. Tên và mô tả tự nhiên, dữ liệu chỉ dùng demo |
| Kho/nhà máy | 8 kho, 4 nhà máy, 23 liên kết nhân sự; thêm Thành Đạt và Minh Phát để test tự lập ca |
| Thu gom | 40 đơn gồm dữ liệu lịch sử liên role, 12 đơn dispatch tại địa điểm công cộng và 12 đơn bổ sung gọn cho hai kho mới |
| Điều phối | dispatch01–03 thuộc An Phú, dispatch04–06 thuộc Hòa Bình. dispatch09–12 thuộc Thành Đạt, dispatch13–16 thuộc Minh Phát; hai kho mới không seed ca/vùng, worker tự lập. Đơn hẹn ngày sau chờ đúng ngày |
| Vận chuyển | 12 chuyến, gồm 3 lô `VC-PET-01/02/03` và 3 lô `VC-NHS-01/02/03`, giữ UUID cũ để mobile tiếp tục test |
| Tồn/chi phí | Phiếu sắt+ghế cùng chi phí; thêm 900 kg PET nguồn demo cho hai bộ lô Driver, giá vốn chưa xác định |
| Liên role | Hợp tác, nhu cầu, lô xuất/cân/KCS, thanh toán/hóa đơn, thông báo, bảng giá và lô thanh lý |

- `employee.dispatch01@retrack.test`…`employee.dispatch06@retrack.test` và Seller dispatch sao chép hash từ tài khoản Employee/Seller nguồn khi tạo lần đầu. `factory.driver-local@retrack.test` sao chép hash Factory nguồn khi tạo lần đầu; không đổi mật khẩu tài khoản đã có.
- Lô Driver tại chỗ dùng điểm `X7P4+XF9 Ngũ Hành Sơn, Đà Nẵng`. Kho và nhà máy cùng tọa độ chỉ để thử camera/giao nhận tại chỗ, không dùng đánh giá thuật toán tuyến đường.
- Dữ liệu chỉ mô phỏng, không phải yêu cầu thu gom/giao hàng/thanh toán thật. Nguồn Driver chưa khai giá vốn không được coi vốn bằng 0 để báo lãi.
- Ca demo hết giờ sau khoảng 20 giờ. Hôm khác Owner tạo ca mới ở Điều phối thu gom; chạy lại file không bật ca STOPPED/FULL hoặc kéo dài ca đã dùng.
- Hướng dẫn tài khoản, địa điểm, chuyển đơn trong cùng kho và tạo đơn bất chợt: [Kịch bản điều phối Employee](../docs/EMPLOYEE_DISPATCH_DEMO.md).
- `employee.dispatch07@retrack.test` và `employee.dispatch08@retrack.test` là hai hồ sơ lịch sử **bị khóa**, không dùng đăng nhập. Không xóa vật lý vì các đơn cân/thanh toán cũ còn tham chiếu ID. Bộ mới không tạo email `employee@retrack.vn`, `employee2@retrack.vn` hoặc `dispatch.v2.*`.
- DB đã seed phiên bản trước không tự mất fixture cũ khi pull code. Bộ mới dùng UUID riêng để không ghi đè lịch sử; nếu cần demo sạch, dựng một **database test mới** rồi trỏ backend vào đó, giữ DB cũ để đối chiếu.

## Chỉ lấy schema

Đổi chính dòng đầu file thành `SET LOCAL retrack.seed_demo = 'off';`, rồi chạy toàn bộ. Tất cả bộ demo cùng tuân theo tùy chọn này. Cấu hình hệ thống mặc định vẫn được tạo để API hoạt động; không tạo tài khoản/đơn demo. Không bật seed demo ở production.

## Chạy lại và lỗi thường gặp

Schema và seed nằm trong một transaction. Chạy lại trên DB demo cùng cấu trúc không nhân đôi UUID, reset đơn/chuyến đã xử lý, thay mật khẩu hoặc mở lại ca đã ngừng. Không có tùy chọn reset dữ liệu trong file chung. Dừng backend trước khi chạy lại trên các đơn demo đang dùng.

- `NOTICE ... already exists, skipping`: đối tượng đã có, không phải lỗi.
- Nếu có ERROR, đọc lỗi đầu tiên; chạy `ROLLBACK;` trong cùng Query Tool, sửa nguyên nhân rồi thử lại. Không xóa database để sửa lỗi.
- Xung đột ID/email/role hoặc fixture dở dang sẽ dừng transaction, không ghi đè dữ liệu để ép seed thành công.
- Upload/PayOS/Google/Goong cần cấu hình riêng. SQL không chứa token hoặc mật khẩu kết nối PostgreSQL.

## DB cũ đã có dữ liệu

Pull code không tự sửa PostgreSQL. Sao lưu, kiểm tra `SELECT current_database();` và đối chiếu schema trước khi nâng cấp. Dùng cùng file SQL để chọn khối schema cần thiết, kết thúc trước `-- RETRACK_SCHEMA_END`, chạy trong transaction riêng. Không chọn sang `-- RETRACK_SEED_BEGIN` khi nâng cấp dữ liệu thật.

Marker chính: `RETRACK_DEPOT_STOCK_V1`, `RETRACK_LIQUIDATION_DEPOSIT_V1`, `RETRACK_DEPOT_NOTIFICATIONS_V1`, `RETRACK_EMPLOYEE_DISPATCH_BEGIN/END`. CREATE TABLE IF NOT EXISTS không tự sửa mọi cột/kiểu/bảng legacy; bootstrap không chuyển đổi mọi DB lịch sử. Không áp EF migration chồng lên SQL để thử hết lỗi.

Các SQL cũ đã gộp/xóa khỏi Git. Script kiểm kê/dọn PascalCase lưu local trong `.ai-context`, không chạy kèm bootstrap hoặc tự xóa bảng legacy. Tra lịch sử Git trước commit hợp nhất khi cần đối chiếu. Tệp Factory trên ổ đĩa vẫn phải lưu bền vững và sao lưu cùng DB; SQL không chứa nội dung tệp.

## Khi nhóm thêm bảng/cột hoặc seed

### Cập nhật 17/11/2026: lô Factory, trả hàng và hóa đơn cuối kỳ

Máy mới vẫn chạy toàn bộ **một file SQL duy nhất** như hướng dẫn đầu trang.
DB đã có dữ liệu cần sao lưu và dừng backend trước khi nâng; không chạy seed.
Trong Query Tool của đúng database, chạy các khối sau trong một transaction
riêng, bao bởi BEGIN; và COMMIT;:

- RETRACK_CLOSED_PERIOD_BILLING_V1 đến RETRACK_CLOSED_PERIOD_BILLING_V1_END:
  revision/liên kết hóa đơn bổ sung và unique index theo lần phát hành.
- RETRACK_BATCH_SETTLEMENT_APPROVAL_V1 đến RETRACK_BATCH_SETTLEMENT_APPROVAL_V1_END:
  phiên bản thỏa thuận giá, xác nhận Depot và bảng lịch sử.
- RETRACK_DEMAND_ORIGIN_V1 đến RETRACK_DEMAND_ORIGIN_V1_END:
  liên kết lô với nhu cầu Factory.
- RETRACK_BATCH_QUALITY_RESOLUTION_V1_BEGIN đến RETRACK_BATCH_QUALITY_RESOLUTION_V1_END:
  chứng từ bàn giao trả và xác nhận nhận đủ.

Nếu chưa nâng các cập nhật trước, cần đối chiếu toàn bộ phần schema trước
RETRACK_SCHEMA_END; các khối trên không thay thế lịch sử nâng DB.
Develop cũng có thêm các cột esign_* trong factory_depot_partnerships cho
DocuSign; cần giữ phần này khi nâng schema từ bản cũ. Chưa cấu hình DocuSign
thì ký điện tử chưa sẵn sàng; không ảnh hưởng đăng nhập hoặc nhập kho.

Lô cũ giữ settlement_workflow_version=0. Lô mới tạo qua API dùng phiên bản 1:
Factory đề xuất giá → Depot đồng ý → Factory gửi chứng từ → Depot xác nhận
nhận đủ tiền mới PAID. Chỉ bước cuối ghi sổ khoản tiền của lô.
QC bị từ chối chưa có nghĩa hàng đã về; chỉ RETURNED sau xác nhận hai phía
mới hoàn nguồn tồn. Không cập nhật hàng loạt trạng thái cũ để ép theo luồng mới.
Backend không tự chạy các khối SQL khi dotnet run.

Bổ sung 14/11/2026: hồ sơ kho có phân loại giấy tờ kinh doanh, ảnh kho và tài liệu
bổ sung. DB cũ cần chạy khối
`RETRACK_DEPOT_VERIFICATION_DOCUMENTS_V2_BEGIN/END` trong chính file SQL chung
trước khi chạy backend mới. Khối này chỉ thêm cột `kind`, hồ sơ cũ giữ
`LEGACY`; không sửa nội dung tệp, trạng thái duyệt hoặc chạy seed.
Ảnh kho là tài liệu hỗ trợ tùy chọn, không thay cho giấy tờ kinh doanh.

Bổ sung kiểm tra an toàn tệp 14/11/2026:
`RETRACK_DEPOT_VERIFICATION_SCANNING_V1_BEGIN/END` thêm `scan_status` và
`scanned_at` vào tài liệu xác minh. DB cũ cần chạy khối này trước backend mới.
Hồ sơ cũ giữ `NOT_SCANNED`, không đổi thành sạch và không mất nội dung.
Mọi bổ sung vẫn nằm trong chính một file `bootstrap/retrack-system.sql`.
Chi tiết cấu hình scanner ở mục “Bảo vệ hồ sơ Depot” trong README gốc.

Bổ sung cloud riêng tư: `RETRACK_DEPOT_PRIVATE_CLOUD_V1_BEGIN/END` thêm provider,
key, kích thước và SHA-256 vào metadata hồ sơ; điều chỉnh CHECK để cloud có
byte DB rỗng và đủ metadata, còn hồ sơ DATABASE vẫn phải có nội dung hợp lệ.
Không chuyển/xóa nội dung hồ sơ cũ. Máy đã nâng đến af6446a chỉ cần sao lưu
rồi chạy khối này trước backend mới, không chọn seed. Máy mới chạy một file
chung như trên. Cấu hình cloud dùng account Cloudinary hiện có; xem README gốc.

## Cột và bảng không còn dùng

Ứng dụng đã gỡ phí nền tảng, hóa đơn phí, thu - chi qua sàn và phiên thanh lý
trọn lô. File SQL chung vẫn giữ các cột phí (`fee_policy`, `platform_fee_*`,
`fee_percentage_snapshot`), bảng `platform_invoices` và các bảng thu - chi để
không mất dữ liệu cũ; **không dựa vào chúng để mô tả nghiệp vụ hay vẽ use case**.
Riêng `platform_transactions` vẫn dùng làm sổ ghi khoản đã trả: mỗi nguồn đúng
một dòng, `fee_amount` luôn bằng 0.

Khối `RETRACK_DEPOT_QUERY_INDEXES_V1_BEGIN/END` bổ sung ba index cho danh sách
lô theo kho/thời gian, lịch sử hồ sơ theo kho/thời gian và tệp theo hồ sơ.
Không đổi trạng thái, số tiền, tồn kho hoặc quyền của role khác.
EF chỉ mô tả index tương ứng; ứng dụng vẫn không tự migrate.

Bổ sung 08/11/2026: bảng giá thu mua riêng của từng kho nằm trong khối
`-- RETRACK_DEPOT_BUYING_PRICES_V1_BEGIN` đến `-- RETRACK_DEPOT_BUYING_PRICES_V1_END`
trong chính file SQL chung. DB cũ đã có schema khác đầy đủ chỉ cần chạy khối này
trong transaction sau khi kiểm tra đúng database; không chọn sang seed.
Không cần EF update. Máy mới vẫn chạy một file đầy đủ như trên.
Giá thị trường Admin và giá kho công bố là hai nguồn khác nhau; kho chưa công bố
thì Seller thấy thông báo chưa có giá, không lấy giá thị trường gán cho tất cả kho.

Chỉnh cùng `bootstrap/retrack-system.sql`: schema trước RETRACK_SCHEMA_END, seed giữa RETRACK_SEED_BEGIN/END. Mọi seed phải kiểm retrack.seed_demo, giữ UUID và trạng thái đã dùng. Không thêm bootstrap/seed theo role song song. Giữ các marker mà tests đang dùng; trước push kiểm bootstrap mới, schema-only, chạy lại và rollback khi lỗi.

## Triển khai có người dùng và theo dõi hiệu năng

Máy mới tiếp tục chạy một file bootstrap. Với DB cũ nhỏ, sao lưu và chọn đúng
hai khối nâng cấp ở trên trong giờ bảo trì, đặt `lock_timeout` ngắn để dừng nếu
đang có giao dịch giữ khóa. Không chạy lại seed để tối ưu DB.

Với DB đang có nhiều ghi, người phụ trách hạ tầng có thể tạo lần lượt ba index
dưới đây trong Query Tool bật Auto-commit, **ngoài BEGIN/COMMIT**. Không chạy
khối tạo index thông thường trong bootstrap đồng thời với thao tác này:

```sql
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_inventory_batches_depot_newest
    ON inventory_batches(depot_id, created_at DESC, id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_depot_verification_history
    ON depot_verification_submissions(depot_id, submitted_at DESC, id);
CREATE INDEX CONCURRENTLY IF NOT EXISTS ix_depot_verification_documents_submission
    ON depot_verification_documents(submission_id);
```

Nếu thao tác bị ngắt, kiểm tra `pg_index.indisvalid` trước khi thử lại:
`IF NOT EXISTS` chỉ kiểm tra tên, không sửa index sai định nghĩa hoặc INVALID.
Không tự xóa index cũ vì có thể được role khác sử dụng.
[Tạo index PostgreSQL](https://www.postgresql.org/docs/17/sql-createindex.html).

Trước và sau mỗi đợt tối ưu, đo truy vấn thực bằng
`EXPLAIN (ANALYZE, BUFFERS)` trên dữ liệu đại diện; ghi cả thời gian, số dòng,
buffer và điều kiện lọc. ANALYZE thực thi truy vấn: dùng SELECT đã review.
Index mới ưu tiên trang đầu theo thời gian; tìm kiếm chứa chuỗi, đếm tổng,
trang OFFSET rất sâu và các báo cáo tổng hợp vẫn cần đo riêng.
[Đọc kế hoạch truy vấn](https://www.postgresql.org/docs/17/using-explain.html).

Người vận hành nên thiết lập các việc sau ở môi trường staging trước:

- Thu thập p50/p95/p99 HTTP, tỷ lệ 5xx, truy vấn chậm, lock wait, kết nối đang dùng,
  dung lượng DB/index và dung lượng sao lưu. Không ghi JWT, mật khẩu, nội dung
  giấy tờ hoặc tham số nhạy cảm vào log.
- Cân nhắc `pg_stat_statements` để xác định truy vấn tiêu tốn tổng thời gian;
  module có thể cần thay cấu hình server và restart, nên không tự bật từ
  bootstrap hay lúc ứng dụng khởi động.
  [Thống kê truy vấn](https://www.postgresql.org/docs/17/pgstatstatements.html).
- Theo dõi `n_dead_tup`, `last_autovacuum`, `last_autoanalyze` và thống kê
  từng bảng. Giữ autovacuum hoạt động; không chạy `VACUUM FULL` định kỳ trên
  DB đang phục vụ người dùng.
  [Bảo trì PostgreSQL](https://www.postgresql.org/docs/17/routine-vacuuming.html).
- Npgsql đã có connection pool. Tính tổng pool của mọi replica, worker và
  dịch vụ, chừa kết nối vận hành trong ngân sách PostgreSQL. Không tăng
  `Maximum Pool Size`, `max_connections` hoặc `work_mem` chỉ vì có thêm user;
  cần đo CPU/RAM, thời gian chờ và cấu hình máy chủ thực.
  [Cấu hình Npgsql](https://www.npgsql.org/doc/connection-string-parameters.html).
- Tách tài khoản chạy app khỏi tài khoản DDL/backup, dùng TLS xác minh
  chứng chỉ khi kết nối qua mạng; cấu hình secret trên nơi deploy.
- Kiểm thử khôi phục backup, thống nhất RPO/RTO, theo dõi WAL/dung lượng đĩa;
  quét malware cho hồ sơ trước khi mở dịch vụ công khai. Khi số tệp lớn,
  cân nhắc object storage riêng tư có kiểm quyền và thời hạn truy cập;
  không chuyển giấy tờ sang URL Cloudinary công khai.

Các mục hạ tầng này là hướng dẫn triển khai, chưa có số liệu tải thực hoặc
xác nhận vận hành trên máy chủ của nhóm. Không bật cache tồn kho/thanh toán,
replica đọc trễ, partition hay sharding khi chưa có nhu cầu đã đo và phương án
giữ tính nhất quán.


### Nâng cấp riêng phần vận chuyển thuê ngoài

Schema vận chuyển nằm trong `bootstrap/retrack-system.sql`, giữa `-- RETRACK_SHIPPING_BEGIN` và `-- RETRACK_SHIPPING_END`, trước `-- RETRACK_SCHEMA_END`. Không có file SQL Shipping riêng.

Với DB đang có dữ liệu: sao lưu, xác minh đúng database, chọn duy nhất nội dung giữa hai marker Shipping và chạy trong transaction `BEGIN;` … `COMMIT;`. Không chạy kèm phần seed hoặc thay toàn bộ database chỉ để thêm vận chuyển. Khối này bổ sung hai cột `shipping_method`, `shipping_quote_id` vào `inventory_batches` và ba bảng `shipping_quotes`, `external_shipments`, `shipping_events`. Lô cũ mặc định dùng `INTERNAL`.

Bài test `ShippingPostgresTests` chỉ đọc bootstrap chung, tắt seed rồi chạy lại khối Shipping từ chính nội dung đã đọc để kiểm tra tính lặp an toàn và đặt xe đồng thời. Khi đưa code lên Git cần giữ cả hai marker Shipping trong bootstrap.


### Bộ kiểm thử điều phối bảo vệ ngày 07/12/2026

Bootstrap hiện seed 10 Employee dispatch01–10 (5 người Thành Đạt, 5 người Minh Phát), 20 Seller và 160 đơn tại vị trí tra cứu Goong. Không seed ca hoặc phân công; worker tự tạo ca 07:00–19:00. Mỗi vùng có 16 đơn: 4 linh hoạt và 2 đơn cho mỗi khung 07–09, 09–11, 11–13, 13–15, 15–17, 17–19. Giữ nguyên ID 001–100, thêm 101–160. Đơn quá giờ/ngày phải chờ Owner hẹn lại, không tự dời ngày. Ngày demo cố định tại biến `demo_day` trong khối `RETRACK_AUTO_DISPATCH_BULK_SEED_BEGIN/END`; chạy lại file không reset lịch sử đã sử dụng.

Schema lịch mới nằm trong khối `RETRACK_PICKUP_SCHEDULE_V2_BEGIN/END` trước `RETRACK_SCHEMA_END`; DB cũ chỉ nâng schema sau backup, không seed chồng. Hướng dẫn test từng tình huống và cập nhật APK: [AUTO_DAILY_COLLECTION.md](../docs/AUTO_DAILY_COLLECTION.md).


Theo yêu cầu chuẩn bị bảo vệ, có tác vụ riêng `employee/prepare_defense_demo.sql` để nâng bộ 100 lên 160 và đổi lịch bộ demo trên DB demo đã có bootstrap mới; không phải bootstrap thứ hai. Chỉnh một dòng `SET LOCAL retrack.demo_date = '2026-12-07';`. File không reset đơn đã check-in/kết thúc, chỉ thêm 60 mã mở rộng còn thiếu, không tạo lại tài khoản/100 mã gốc. Upload, backup, chạy và kiểm tra theo [DEFENSE_DEMO_DEPLOY_GUIDE.md](../docs/DEFENSE_DEMO_DEPLOY_GUIDE.md). Cài APK/test local và chuyển HTTPS deploy xem [MOBILE_APK_LOCAL_AND_DEPLOY.md](../docs/MOBILE_APK_LOCAL_AND_DEPLOY.md).

Giữ file tác vụ này trong Git tại đúng đường dẫn `db/employee/prepare_defense_demo.sql`, kể cả khi chưa đến ngày sử dụng: `DefenseDemoPostgresTests` đọc file để kiểm thử trên DB test. Không cut ra ngoài repo. Có file trong Git không có nghĩa ứng dụng/CI/CD tự áp lịch lên DB deploy; bước đó vẫn chạy thủ công theo hướng dẫn.
