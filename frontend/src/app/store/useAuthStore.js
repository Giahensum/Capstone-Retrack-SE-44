import { create } from 'zustand';
import { claimsFromToken } from '../../lib/jwt.js';

// Access token CHỈ nằm trong RAM của tab này (không persist, không localStorage/sessionStorage).
// Phiên sống qua F5 nhờ refresh token trong cookie HttpOnly mà JavaScript không đọc được (xem lib/authSession.js).
// userId/role không do server gửi riêng: lấy từ claim trong access token, chỉ để điều hướng/hiển thị.
const cleared = { token: null, user: null, isAuthenticated: false };

/** Báo server thu hồi refresh token và xóa cookie. Không chờ kết quả; lỗi mạng vẫn đăng xuất cục bộ. */
function revokeServerSession() {
    if (typeof fetch !== 'function') return;
    try {
        void fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin', headers: { 'X-Requested-With': 'XMLHttpRequest' } }).catch(() => { });
    } catch { /* bỏ qua */ }
}

export const useAuthStore = create()((set) => ({
    ...cleared,
    /** true khi đã thử khôi phục phiên lúc mở trang; route guard chờ cờ này để không đá ra /login nhầm. */
    initialized: false,
    login: (token, profile = {}) => {
        const claims = claimsFromToken(token);
        if (!claims) { set({ ...cleared, initialized: true }); return; }
        set({
            token,
            user: { userId: claims.userId, role: claims.role, email: profile.email ?? claims.email, fullName: profile.fullName ?? claims.fullName },
            isAuthenticated: true,
            initialized: true,
        });
    },
    logout: () => { revokeServerSession(); set({ ...cleared }); },
}));
