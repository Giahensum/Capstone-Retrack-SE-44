import { useCallback, useEffect, useRef, useState } from "react";
import { ActivityIndicator, Animated, Modal, Pressable, ScrollView, StyleSheet, Text, View, useWindowDimensions } from "react-native";
import { CommonActions, useFocusEffect, useNavigation } from "@react-navigation/native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import Feather from "@expo/vector-icons/Feather";
import { useNotifications } from "./NotificationProvider";
import { AppDialog, StatusBadge } from "./UiKit";
import { notificationDestination } from "../../helpers/notificationFeed";
import { colors, styles as s } from "../../theme";

const STATUS_TEXT = {
  WEIGHED: "Chờ người bán xác nhận",
  AWAITING_PAYMENT: "Chờ chủ kho thanh toán",
  SELLER_CONFIRMED: "Người bán đã đồng ý",
  IN_PROGRESS: "Đang phân loại và cân",
  PAYMENT_SENT: "Đã chuyển tiền",
  DONE: "Hoàn tất",
};

// Định dạng gọn nội dung thông báo cũ (rút gọn GUID 36 ký tự, bỏ "phiên bản X" và mã trạng thái thô).
function formatNoticeMessage(raw) {
  if (!raw) return "";
  let text = String(raw)
    .replace(/\b([0-9a-f]{8})-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi, (_, shortId) => `#${shortId.toUpperCase()}`)
    .replace(/\s*·\s*phiên bản\s+\d+/gi, "")
    .replace(/\s*phiên bản\s+\d+/gi, "")
    .replace(/\s*Bạn không thực hiện thanh toán cho người bán\.?/gi, "");
  Object.entries(STATUS_TEXT).forEach(([code, label]) => {
    text = text.replace(new RegExp(`\\b${code}\\b`, "g"), label);
  });
  return text.replace(/\s{2,}/g, " ").trim();
}

export default function NotificationBell() {
  const context = useNotifications();
  const navigation = useNavigation();
  const [open, setOpen] = useState(false);
  const [detailNotice, setDetailNotice] = useState(null);
  const [panelAnim] = useState(() => new Animated.Value(0));
  const selection = useRef(0);
  const dismiss = useCallback(() => {
    selection.current++;
    setOpen(false);
  }, []);
  const { width, height } = useWindowDimensions();
  const insets = useSafeAreaInsets();
  useFocusEffect(useCallback(() => dismiss, [dismiss]));

  useEffect(() => {
    if (!open) return;
    panelAnim.setValue(0);
    Animated.spring(panelAnim, {
      toValue: 1,
      speed: 24,
      bounciness: 5,
      useNativeDriver: true,
    }).start();
  }, [open, panelAnim]);

  if (!context) return null;
  const { feed, state, role } = context;
  const { data, loading, error, busy } = state;
  const unread = data?.unreadCount;

  async function select(item) {
    const ticket = selection.current;
    if (!(await feed.read(item))) return;
    if (ticket !== selection.current) return;
    const destination = notificationDestination(role, item);
    dismiss();
    if (destination) {
      // API màn chi tiết tiếp tục kiểm tra phạm vi đơn/kho; thông báo không cấp quyền.
      navigation.dispatch(CommonActions.navigate(destination));
    } else {
      setDetailNotice(item);
    }
  }

  const page = data?.page || 1;
  const totalPages = data ? Math.max(1, Math.ceil((data.totalCount || 0) / (data.pageSize || 20))) : 1;

  return (
    <>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={unread == null ? "Mở thông báo" : `Thông báo, ${unread} chưa đọc`}
        accessibilityState={{ expanded: open }}
        style={css.bell}
        onPress={() => {
          selection.current++;
          setOpen(true);
          void feed.load(1);
        }}
      >
        <View style={css.bellIconWrap}>
          <Feather name="bell" size={20} color={colors.primaryDark} />
        </View>
        {unread > 0 ? (
          <View style={css.badge}>
            <Text style={css.badgeText}>{unread > 99 ? "99+" : unread}</Text>
          </View>
        ) : null}
        {error ? <View style={css.errorDot} /> : null}
      </Pressable>

      <Modal transparent statusBarTranslucent visible={open} animationType="fade" onRequestClose={dismiss}>
        <View style={{ flex: 1 }}>
          <Pressable
            style={[StyleSheet.absoluteFill, css.backdrop]}
            accessibilityLabel="Đóng thông báo"
            accessibilityRole="button"
            onPress={dismiss}
          />
          <Animated.View
            accessibilityViewIsModal
            style={[
              css.panel,
              {
                marginTop: insets.top + 52,
                width: Math.min(390, width - 20),
                maxHeight: height - insets.top - insets.bottom - 76,
                opacity: panelAnim,
                transform: [
                  { translateY: panelAnim.interpolate({ inputRange: [0, 1], outputRange: [-12, 0] }) },
                  { scale: panelAnim.interpolate({ inputRange: [0, 1], outputRange: [0.96, 1] }) },
                ],
              },
            ]}
          >
            <View style={css.header}>
              <View style={[s.row, { gap: 8, flex: 1 }]}>
                <View style={css.headerIcon}>
                  <Feather name="bell" size={16} color={colors.primary} />
                </View>
                <Text style={s.sectionTitle}>Thông báo</Text>
                {unread > 0 ? <StatusBadge label={`${unread} mới`} tone="green" /> : null}
              </View>
              <View style={[s.row, { gap: 6 }]}>
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel="Làm mới thông báo"
                  disabled={busy || loading}
                  onPress={() => feed.load(page)}
                  style={css.iconBtn}
                >
                  <Feather name="refresh-cw" size={16} color={colors.primaryDark} />
                </Pressable>
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel="Đóng danh sách thông báo"
                  onPress={dismiss}
                  style={css.iconBtn}
                >
                  <Feather name="x" size={18} color={colors.ink} />
                </Pressable>
              </View>
            </View>

            {loading ? (
              <View style={{ paddingVertical: 24, alignItems: "center" }}>
                <ActivityIndicator color={colors.primary} accessibilityLabel="Đang tải thông báo" />
              </View>
            ) : null}
            {error ? (
              <View style={{ padding: 14 }}>
                <Text accessibilityLiveRegion="polite" style={s.error}>{error}</Text>
              </View>
            ) : null}

            <ScrollView style={{ flexShrink: 1 }} contentContainerStyle={{ padding: 12, gap: 8 }}>
              {!loading && data && !data.items.length ? (
                <View style={{ paddingVertical: 28, alignItems: "center", gap: 6 }}>
                  <Feather name="bell-off" size={24} color={colors.muted} />
                  <Text style={s.muted}>Chưa có thông báo nào.</Text>
                </View>
              ) : null}
              {!loading &&
                data?.items.map((item) => {
                  const hasLink = Boolean(notificationDestination(role, item));
                  return (
                    <Pressable
                      key={item.id}
                      disabled={busy}
                      accessibilityRole="button"
                      accessibilityLabel={`${item.isRead ? "" : "Chưa đọc. "}${item.title}`}
                      onPress={() => { void select(item); }}
                      style={({ pressed }) => [
                        css.item,
                        !item.isRead && css.itemUnread,
                        pressed && { opacity: 0.8 },
                      ]}
                    >
                      <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
                        <Text
                          style={[
                            s.label,
                            { flex: 1 },
                            !item.isRead && { color: colors.primaryDark, fontFamily: "Inter_700Bold" },
                          ]}
                        >
                          {item.title}
                        </Text>
                        {!item.isRead ? <View style={css.unreadDot} /> : null}
                      </View>
                      {item.message ? <Text style={s.text}>{formatNoticeMessage(item.message)}</Text> : null}
                      <View style={[s.row, { justifyContent: "space-between", marginTop: 2 }]}>
                        <Text style={[s.muted, { fontSize: 12 }]}>
                          {new Date(item.createdAt).toLocaleString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh" })}
                        </Text>
                        {hasLink ? (
                          <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 12, color: colors.primary }}>
                            {role === "DRIVER" ? "Xem chuyến →" : "Xem đơn →"}
                          </Text>
                        ) : null}
                      </View>
                    </Pressable>
                  );
                })}
            </ScrollView>

            {busy ? (
              <View style={{ paddingBottom: 8, alignItems: "center" }}>
                <ActivityIndicator size="small" color={colors.primary} accessibilityLabel="Đang mở thông báo" />
              </View>
            ) : null}

            <View style={css.footer}>
              <Pressable
                accessibilityRole="button"
                disabled={busy || loading || page <= 1}
                style={[css.pageBtn, (page <= 1 || busy || loading) && css.disabled]}
                onPress={() => feed.load(page - 1)}
              >
                <Feather name="chevron-left" size={16} color={colors.primaryDark} />
                <Text style={css.pageBtnText}>Trước</Text>
              </Pressable>
              <Text style={s.muted}>Trang {page}/{totalPages}</Text>
              <Pressable
                accessibilityRole="button"
                disabled={busy || loading || !data || page * data.pageSize >= data.totalCount}
                style={[css.pageBtn, (!data || page * data.pageSize >= data.totalCount || busy || loading) && css.disabled]}
                onPress={() => feed.load(page + 1)}
              >
                <Text style={css.pageBtnText}>Sau</Text>
                <Feather name="chevron-right" size={16} color={colors.primaryDark} />
              </Pressable>
            </View>
          </Animated.View>
        </View>
      </Modal>

      <AppDialog
        visible={Boolean(detailNotice)}
        title={detailNotice?.title || "Thông báo"}
        message={formatNoticeMessage(detailNotice?.message || "")}
        tone="green"
        icon="bell"
        confirmLabel="Đã hiểu"
        cancelLabel=""
        onClose={() => setDetailNotice(null)}
      />
    </>
  );
}

const css = StyleSheet.create({
  bell: { width: 44, height: 44, marginRight: 10, alignItems: "center", justifyContent: "center" },
  bellIconWrap: {
    width: 36,
    height: 36,
    borderRadius: 18,
    backgroundColor: colors.primarySoft,
    alignItems: "center",
    justifyContent: "center",
  },
  badge: {
    position: "absolute",
    top: 2,
    right: 0,
    minWidth: 18,
    height: 18,
    borderRadius: 9,
    backgroundColor: colors.error,
    paddingHorizontal: 4,
    alignItems: "center",
    justifyContent: "center",
  },
  badgeText: { color: "#fff", fontSize: 10, fontFamily: "Inter_700Bold" },
  errorDot: {
    position: "absolute",
    bottom: 4,
    right: 4,
    width: 8,
    height: 8,
    borderRadius: 4,
    backgroundColor: colors.error,
  },
  backdrop: { backgroundColor: "rgba(16, 32, 22, 0.42)" },
  panel: {
    alignSelf: "flex-end",
    marginRight: 10,
    backgroundColor: colors.card,
    borderRadius: 22,
    overflow: "hidden",
    elevation: 10,
    borderWidth: 1,
    borderColor: colors.border,
  },
  header: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    paddingHorizontal: 14,
    paddingVertical: 12,
    backgroundColor: colors.surface,
    borderBottomWidth: 1,
    borderBottomColor: colors.border,
  },
  headerIcon: {
    width: 30,
    height: 30,
    borderRadius: 10,
    backgroundColor: colors.primarySoft,
    alignItems: "center",
    justifyContent: "center",
  },
  iconBtn: {
    width: 34,
    height: 34,
    borderRadius: 17,
    backgroundColor: colors.card,
    borderWidth: 1,
    borderColor: colors.border,
    alignItems: "center",
    justifyContent: "center",
  },
  item: {
    padding: 12,
    gap: 5,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.card,
  },
  itemUnread: {
    backgroundColor: colors.primarySoft,
    borderColor: colors.lime,
  },
  unreadDot: {
    width: 8,
    height: 8,
    borderRadius: 4,
    backgroundColor: colors.primary,
    marginTop: 5,
  },
  footer: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    paddingHorizontal: 12,
    paddingVertical: 10,
    borderTopWidth: 1,
    borderTopColor: colors.border,
    backgroundColor: colors.surface,
  },
  pageBtn: {
    flexDirection: "row",
    alignItems: "center",
    gap: 4,
    paddingVertical: 6,
    paddingHorizontal: 10,
    borderRadius: 10,
    backgroundColor: colors.card,
    borderWidth: 1,
    borderColor: colors.border,
  },
  pageBtnText: {
    fontFamily: "Inter_600SemiBold",
    fontSize: 13,
    color: colors.primaryDark,
  },
  disabled: { opacity: 0.4 },
});
