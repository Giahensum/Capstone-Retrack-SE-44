import axios from 'axios';
import { useAuthStore } from '@/app/store/useAuthStore';

// Client riêng cho refresh: không đi qua interceptor của `api` nên không thể tự gọi lại chính nó.
const bare = axios.create({ baseURL: '/api', withCredentials: true, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
let inflight = null;

/** Đổi cookie refresh lấy access token mới. Nhiều nơi cùng gọi sẽ dùng chung một request. */
export function refreshSession() {
    inflight ??= bare.post('/auth/refresh')
        .then((res) => {
            const data = res.data.data;
            useAuthStore.getState().login(data.token, { email: data.email, fullName: data.fullName });
            if (!useAuthStore.getState().isAuthenticated) throw new Error('Token không hợp lệ');
            return data.token;
        })
        .finally(() => { inflight = null; });
    return inflight;
}

// Xóa phiên đời cũ từng lưu token trong localStorage (token đó có thể đã bị lộ).
function clearLegacyStorage() {
    try {
        for (const key of ['retrack-auth', 'retrack.accessToken', 'retrack.user']) localStorage.removeItem(key);
    } catch { /* bỏ qua khi không có storage */ }
}

/** Gọi một lần khi mở trang: khôi phục phiên từ cookie HttpOnly, rồi cho route guard biết đã xong. */
export async function initSession() {
    clearLegacyStorage();
    try {
        await refreshSession();
    } catch {
        useAuthStore.setState({ token: null, user: null, isAuthenticated: false });
    } finally {
        useAuthStore.setState({ initialized: true });
    }
}
