import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { GoogleOAuthProvider } from '@react-oauth/google';
import { Toaster } from 'react-hot-toast';
import { AppRoutes } from '@/app/routes/AppRoutes';
import RealtimeBridge from '@/features/realtime/useRealtime';
import { useEffect } from 'react';
import { initSession } from '@/lib/authSession';
import { useAuthStore } from '@/app/store/useAuthStore';
const queryClient = new QueryClient({
    defaultOptions: {
        queries: { retry: 1, staleTime: 30_000 },
    },
});
// Thay bằng Google Client ID thực của bạn
const GOOGLE_CLIENT_ID = import.meta.env.VITE_GOOGLE_CLIENT_ID ?? 'YOUR_GOOGLE_CLIENT_ID';
export default function App() {
    const initialized = useAuthStore((s) => s.initialized);
    // Mở trang/F5: access token trong RAM đã mất, khôi phục bằng cookie refresh HttpOnly trước khi dựng route.
    useEffect(() => { void initSession(); }, []);
    if (!initialized) return <div role="status" aria-live="polite" className="flex min-h-screen items-center justify-center text-sm text-slate-500">Đang khôi phục phiên đăng nhập…</div>;
    return (<GoogleOAuthProvider clientId={GOOGLE_CLIENT_ID}>
      <QueryClientProvider client={queryClient}>
        <RealtimeBridge />
        <AppRoutes />
        <Toaster position="top-right" toastOptions={{
            style: {
                background: '#fff',
                color: '#0b1c30',
                border: '1px solid #e5e7eb',
                borderRadius: '12px',
                fontSize: '14px',
                fontWeight: 500,
            },
            success: { iconTheme: { primary: '#446900', secondary: '#fff' } },
            error: { iconTheme: { primary: '#ba1a1a', secondary: '#fff' } },
        }}/>
      </QueryClientProvider>
    </GoogleOAuthProvider>);
}

