export default function MoneyRulesHelp() {
  return <details className="rounded-xl bg-d-surface-accent p-3 text-sm">
    <summary className="cursor-pointer font-semibold text-d-primary min-h-11 flex items-center">Cách làm tròn và giữ đủ giá vốn</summary>
    <div className="space-y-2 mt-2">
      <p>Khối lượng tối đa 3 số lẻ; vốn/đơn vị lưu 9 số lẻ, hiển thị 2 số lẻ; thành tiền ghi sổ là nguyên đồng. Phần lẻ từ 0,5 đồng được làm tròn ra xa 0.</p>
      <p>Mỗi lần xuất lấy vốn cộng dồn trừ vốn đã ghi. Ví dụ 100.000 ₫ chia ba lần bằng nhau: 33.333 ₫ + 33.334 ₫ + 33.333 ₫. Khi xuất hết nguồn, tổng vốn vẫn đủ 100.000 ₫.</p>
      <p>Thành tiền do máy chủ chốt và lưu. Đơn giá hiển thị được rút gọn nên nhân lại có thể lệch vài đồng. Chi phí bổ sung có lịch sử riêng; không sửa tiền mua/bán đã chốt.</p>
    </div>
  </details>;
}
