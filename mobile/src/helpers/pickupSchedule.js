export const SELLER_TIME_SLOTS = [
  { value: "ALL", label: "Tất cả khung giờ" },
  { value: "07_09", label: "7h–9h" },
  { value: "09_11", label: "9h–11h" },
  { value: "11_13", label: "11h–13h" },
  { value: "13_15", label: "13h–15h" },
  { value: "15_17", label: "15h–17h" },
  { value: "17_19", label: "17h–19h" },
  { value: "FLEXIBLE", label: "Linh hoạt" },
];

export function matchSellerTimeSlot(pickup, slot) {
  if (!slot || slot === "ALL") return true;
  if (slot === "FLEXIBLE") return !pickup?.preferredDatetime;
  if (!pickup?.preferredDatetime) return false;
  const d = new Date(pickup.preferredDatetime);
  if (Number.isNaN(d.getTime())) return false;
  const hour = (d.getUTCHours() + 7) % 24;
  switch (slot) {
    case "07_09": return hour >= 7 && hour < 9;
    case "09_11": return hour >= 9 && hour < 11;
    case "11_13": return hour >= 11 && hour < 13;
    case "13_15": return hour >= 13 && hour < 15;
    case "15_17": return hour >= 15 && hour < 17;
    case "17_19": return hour >= 17 && hour < 19;
    default: return true;
  }
}

export function pickupScheduleLabel(pickup) {
  if (pickup.preferredDatetime) {
    const format = (value) => new Date(value).toLocaleString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh" });
    return `${format(pickup.preferredDatetime)}${pickup.preferredEndDatetime ? ` → ${format(pickup.preferredEndDatetime)}` : ""}`;
  }
  return `${pickup.collectionDate || "Trong ngày"} · Linh hoạt 07:00–19:00`;
}

export function pickupNotStarted(pickup, now = Date.now()) {
  return Boolean(pickup.preferredDatetime && new Date(pickup.preferredDatetime).getTime() > now);
}

export function pickupWindowClosed(pickup, now = Date.now()) {
  const end = pickup.preferredEndDatetime || (pickup.collectionDate ? `${pickup.collectionDate}T19:00:00+07:00` : null);
  return Boolean(end && new Date(end).getTime() <= now);
}
