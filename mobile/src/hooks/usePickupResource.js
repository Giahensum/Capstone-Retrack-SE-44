import { useCallback, useRef, useState } from "react";
import { useFocusEffect } from "@react-navigation/native";
import { errorMessage } from "../api/client";

// Screen-scoped data: abort on blur/unmount and ignore an older refresh response.
// mode: false = tải lần đầu (loading), true = người dùng kéo làm mới (refreshing), "silent" = tự động cập nhật ngầm không hiện spinner.
export default function usePickupResource(loader, pollInterval = 0) {
  const [data, setData] = useState(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState("");
  const pending = useRef(null);
  const load = useCallback(
    async (mode = false) => {
      pending.current?.abort();
      const controller = new AbortController();
      pending.current = controller;
      const isSilent = mode === "silent";
      const isManualRefresh = mode === true;
      if (!isSilent) {
        setError("");
        setLoading(!isManualRefresh);
        setRefreshing(isManualRefresh);
      }
      try {
        const result = await loader(controller.signal);
        if (!controller.signal.aborted) {
          setData(result);
          if (isSilent) setError("");
        }
      } catch (e) {
        if (!controller.signal.aborted && !isSilent) {
          setData(null);
          setError(errorMessage(e));
        }
      } finally {
        if (!controller.signal.aborted && !isSilent) {
          setLoading(false);
          setRefreshing(false);
        }
      }
    },
    [loader],
  );
  useFocusEffect(
    useCallback(() => {
      let active = true;
      let timer;
      // Chờ request hoàn tất trước lần kế tiếp để mạng chậm không bị hủy liên tục.
      const refresh = async (mode = false) => {
        await load(mode);
        if (active && pollInterval > 0) timer = setTimeout(() => { void refresh("silent"); }, pollInterval);
      };
      void refresh(false);
      return () => { active = false; clearTimeout(timer); pending.current?.abort(); };
    }, [load, pollInterval]),
  );
  return { data, setData, loading, refreshing, error, reload: load };
}
