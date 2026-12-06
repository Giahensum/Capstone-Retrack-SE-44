import { useQuery } from '@tanstack/react-query';
import api from '@/lib/axios';

export function usePublicPlan() {
  return useQuery({ queryKey: ['public-depot-plan'], staleTime: 60000,
    queryFn: async ({ signal }) => (await api.get('/public/depot-plan', { signal, timeout: 15000 })).data.data });
}
export const planMoney = value => `${Number(value).toLocaleString('vi-VN')} đ`;
