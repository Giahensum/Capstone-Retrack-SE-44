const ROLE_CLAIMS = [
  "http://schemas.microsoft.com/ws/2008/06/identity/claims/role",
  "role",
];
const ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

// Giải mã base64url thủ công để không phụ thuộc atob/Buffer của môi trường React Native.
function base64UrlToBytes(input) {
  const clean = input.replace(/-/g, "+").replace(/_/g, "/").replace(/=+$/, "");
  const bytes = [];
  let bits = 0;
  let value = 0;
  for (const char of clean) {
    const index = ALPHABET.indexOf(char);
    if (index < 0) return null;
    value = (value << 6) | index;
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      bytes.push((value >> bits) & 0xff);
    }
  }
  return bytes;
}

/**
 * Máy chủ không còn trả riêng role trong phản hồi đăng nhập. Vai trò chỉ để chọn màn hình;
 * máy chủ vẫn tự kiểm quyền theo token ở mỗi request.
 */
export function roleFromToken(token) {
  try {
    const bytes = base64UrlToBytes(String(token).split(".")[1] ?? "");
    if (!bytes) return null;
    const payload = JSON.parse(
      decodeURIComponent(bytes.map((b) => `%${b.toString(16).padStart(2, "0")}`).join("")),
    );
    for (const key of ROLE_CLAIMS) {
      const value = Array.isArray(payload[key]) ? payload[key][0] : payload[key];
      if (typeof value === "string" && value) return value;
    }
  } catch {
    // token không đọc được: coi như không có vai trò
  }
  return null;
}
