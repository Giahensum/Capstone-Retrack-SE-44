# Quy ước trình bày và nhập tiền RETRACK

## Quy ước chung

- Tổng tiền: `500.000 ₫`, nguyên đồng; đơn giá/giá vốn trình bày tối đa hai số lẻ, ví dụ `10.333,33 ₫/kg`.
- Dấu chấm phân nhóm nghìn; dấu phẩy cho phần thập phân. Không có dữ liệu hoặc giá trị không hợp lệ hiển thị `—`, không suy diễn thành số 0.
- Ô nhập tiền có phân cách hàng nghìn nhưng state/callback/FormData dùng chuỗi số gốc: màn hình `12.500` → state `12500` → request số `12500` tại nơi gọi API như trước.
- Không định dạng số tài khoản, điện thoại, khối lượng, phần trăm thành tiền.
- Không làm tròn trong ô nhập. Số lẻ, giới hạn, bước nhập và quyền vẫn theo validation hiện hành của từng nghiệp vụ; BE là nơi quyết định.

## Dùng trong code

Web dùng `src/lib/money.js`: `money` cho tổng tiền, `unitMoney` cho đơn giá. Wrapper `features/depot/money.js`, `lib/utils.formatCurrency`, Factory `factoryState.money` dùng chung formatter này. Không nhân lại đơn giá hiển thị để tính thành tiền.

Với `Input` từ `components/forms/ValidatedForm` hoặc `components/ui/kit`, thêm `currency` vào đúng trường tiền và giữ `type/min/max/step/required`, handler và giá trị hiện có. `Field` của Factory chuyển tiếp thuộc tính này. Trường gốc dùng `components/forms/MoneyInput`; không gắn `currency` lên phần tử HTML trực tiếp. Ví dụ:

```jsx
<Input currency required type="number" min="1" max="1000000000" step="1"
  value={price} onChange={e => setPrice(e.target.value)} />
```

`MoneyInput` giữ kiểm tra giới hạn/bước nhập bằng constraint validation số, liên kết với tổng hợp lỗi của Form. Khi đọc FormData, tiền được chuyển về chuỗi số gốc. Chỉ nhập dấu phân cách ở lớp trình bày; không gửi chuỗi `12.500 ₫` lên API và không tự xóa dấu chấm của số thập phân từ API.

Mobile dùng `helpers/money.js`, `helpers/format.formatCurrency`, `helpers/collection.money`; ô đơn giá Employee dùng `MoneyTextInput`, callback giữ chuỗi gốc cho `parsePrice`. Formatter/parser ở hai app có bài kiểm tra đối chiếu để tránh lệch quy ước.

## Phạm vi giữ nguyên

Không đổi backend, database, công thức thu gom/đấu giá/phân bổ FIFO, cách làm tròn thành tiền hoặc giá mua/bán đã chốt. Giá vốn nội bộ giữ độ chính xác hiện hành; số hai chữ số trên giao diện chỉ để đọc. Xem [quy tắc giá vốn và làm tròn](DEPOT_COSTING_AND_ROUNDING.md).

Web cần phát hành bản frontend mới. Mobile cần build/phát hành bản app hoặc cập nhật OTA đúng quy trình của TV3; push Git không tự cập nhật app đã cài. Không cần chạy SQL hay seed cho thay đổi trình bày này.
