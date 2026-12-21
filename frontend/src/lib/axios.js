import axios from 'axios';
import { useAuthStore } from '@/app/store/useAuthStore';
import { refreshSession } from '@/lib/authSession';
const api = axios.create({
    baseURL: '/api',
    withCredentials: true,
    headers: { 'Content-Type': 'application/json' },
});
// Interceptor: gắn access token (chỉ nằm trong RAM) vào request
api.interceptors.request.use((config) => {
    const token = useAuthStore.getState().token;
    if (token) {
        config.headers.Authorization = `Bearer ${token}`;
    }
    return config;
});
// Các endpoint xác thực: 401 ở đây là lỗi đăng nhập/làm mới, không thử làm mới phiên lần nữa.
const AUTH_PATHS = ['/auth/login', '/auth/register', '/auth/google', '/auth/refresh', '/auth/logout'];
// Interceptor: access token hết hạn (401) → làm mới bằng cookie HttpOnly rồi gọi lại đúng một lần.
api.interceptors.response.use((res) => res, async (error) => {
    const original = error.config;
    if (error.response?.status !== 401 || !original || AUTH_PATHS.some((p) => original.url?.includes(p))) {
        return Promise.reject(error);
    }
    if (!original._retried && useAuthStore.getState().token) {
        original._retried = true;
        try {
            const token = await refreshSession();
            original.headers.Authorization = `Bearer ${token}`;
            return await api(original);
        } catch (retryError) {
            // Gọi lại vẫn lỗi không phải do phiên hết hạn (ví dụ 403/500) thì trả nguyên lỗi đó.
            if (retryError.response && retryError.response.status !== 401) return Promise.reject(retryError);
        }
    }
    useAuthStore.getState().logout();
    if (!window.location.pathname.startsWith('/login')) window.location.href = '/login';
    return Promise.reject(error);
});
export default api;
