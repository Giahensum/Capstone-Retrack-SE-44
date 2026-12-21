// Đọc claim từ access token chỉ để HIỂN THỊ và điều hướng giao diện. Chữ ký không được kiểm ở client:
// server luôn tự xác thực token và kiểm quyền cho từng request, nên sửa claim ở client không có tác dụng.
const MS = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/';
const XML = 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/';
const pick = (payload, keys) => {
  for (const key of keys) {
    const value = payload[key];
    if (typeof value === 'string' && value) return value;
    if (Array.isArray(value) && typeof value[0] === 'string') return value[0];
  }
  return null;
};

export function decodeJwtPayload(token) {
  try {
    const part = String(token).split('.')[1];
    if (!part) return null;
    const base64 = part.replace(/-/g, '+').replace(/_/g, '/');
    const binary = atob(base64.padEnd(Math.ceil(base64.length / 4) * 4, '='));
    const json = decodeURIComponent(Array.from(binary, (c) => `%${c.charCodeAt(0).toString(16).padStart(2, '0')}`).join(''));
    const payload = JSON.parse(json);
    return payload && typeof payload === 'object' ? payload : null;
  } catch {
    return null;
  }
}

/** Trả về { userId, role, email, fullName, expiresAt } hoặc null nếu token không đọc được. */
export function claimsFromToken(token) {
  const payload = decodeJwtPayload(token);
  if (!payload) return null;
  const userId = pick(payload, [`${XML}nameidentifier`, 'nameid', 'sub']);
  const role = pick(payload, [`${MS}role`, 'role']);
  if (!userId || !role) return null;
  return {
    userId,
    role,
    email: pick(payload, [`${XML}emailaddress`, 'email']),
    fullName: pick(payload, [`${XML}name`, 'unique_name', 'name']),
    expiresAt: typeof payload.exp === 'number' ? payload.exp * 1000 : null,
  };
}
