import { useState } from "react";
import { Pressable, RefreshControl, StyleSheet, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Button from "../../components/common/Button";
import Avatar from "../../components/common/Avatar";
import Screen from "../../components/common/Screen";
import { AppDialog, FadeInView, StatusBadge } from "../../components/common/UiKit";
import useAuthStore from "../../store/authStore";
import { getProfile, uploadAvatar } from "../../api/authApi";
import { errorMessage } from "../../api/client";
import { pickAvatar } from "../../helpers/pickAvatar";
import { roleLabel } from "../../helpers/validation";
import { colors, shadows, styles as s } from "../../theme";

export default function ProfileScreen({ navigation }) {
  const { user, role, token, setUser, logout } = useAuthStore();
  const [refreshing, setRefreshing] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [error, setError] = useState("");
  const [dialog, setDialog] = useState(null);
  if (!user) return null;

  const sessionIsCurrent = () => useAuthStore.getState().token === token;

  async function refresh() {
    setRefreshing(true);
    setError("");
    try {
      const profile = await getProfile(role);
      if (sessionIsCurrent()) setUser(profile);
    } catch (e) {
      if (sessionIsCurrent()) setError(errorMessage(e));
    } finally {
      setRefreshing(false);
    }
  }

  async function changeAvatar() {
    if (uploading) return;
    setUploading(true);
    setError("");
    try {
      const uri = await pickAvatar();
      if (!uri || !sessionIsCurrent()) return;
      const profile = await uploadAvatar(role, uri);
      if (sessionIsCurrent()) {
        setUser(profile);
        setDialog({
          title: "Đã cập nhật ảnh",
          message: "Ảnh đại diện mới của bạn đã được lưu.",
          tone: "green",
          icon: "check-circle",
          confirmLabel: "Đóng",
          cancelLabel: "",
          onConfirm: () => setDialog(null),
        });
      }
    } catch (e) {
      if (sessionIsCurrent()) setError(errorMessage(e));
    } finally {
      setUploading(false);
    }
  }

  const signOut = () =>
    setDialog({
      title: "Đăng xuất?",
      message: "Bạn sẽ cần đăng nhập lại để tiếp tục sử dụng ứng dụng.",
      tone: "red",
      icon: "log-out",
      confirmLabel: "Đăng xuất",
      cancelLabel: "Hủy",
      onConfirm: () => {
        setDialog(null);
        logout().catch(() =>
          setDialog({
            title: "Lỗi lưu trữ",
            message: "Không thể xóa phiên đã lưu. Vui lòng thử lại.",
            tone: "red",
            icon: "alert-circle",
            confirmLabel: "Đóng",
            cancelLabel: "",
            onConfirm: () => setDialog(null),
          }),
        );
      },
    });

  return (
    <Screen
      bleedTop
      refreshControl={
        <RefreshControl refreshing={refreshing} onRefresh={refresh} colors={[colors.primary]} />
      }
    >
      {/* Dải nền xanh rừng phía trên + thẻ định danh nổi chồng lấn */}
      <View style={local.topBanner}>
        <Text style={local.bannerRole}>{roleLabel(role)}</Text>
      </View>

      <View style={{ paddingHorizontal: 16, gap: 14, marginTop: -44 }}>
        <FadeInView style={[s.card, local.identity]}>
          <Avatar name={user.fullName} uri={user.avatarUrl} />
          <View style={{ alignItems: "center", gap: 4 }}>
            <Text style={[s.title, { fontSize: 20, textAlign: "center" }]}>{user.fullName}</Text>
            <Text style={s.muted}>
              {role === "DRIVER" ? "Mã tài xế" : "Mã nhân sự"}: <Text style={{ fontFamily: "Inter_700Bold", color: colors.ink }}>{user.employeeCode}</Text>
            </Text>
          </View>
          <StatusBadge
            label={user.isActive ? "Đang hoạt động" : "Ngừng hoạt động"}
            tone={user.isActive ? "green" : "red"}
          />
          <View style={[s.row, { width: "100%", marginTop: 4 }]}>
            <Button
              title="Đổi ảnh"
              icon="camera"
              variant="secondary"
              compact
              style={{ flex: 1 }}
              loading={uploading}
              onPress={changeAvatar}
            />
            <Button
              title="Chỉnh sửa"
              icon="edit-2"
              compact
              style={{ flex: 1 }}
              disabled={uploading}
              onPress={() => navigation.navigate("EditProfile")}
            />
          </View>
        </FadeInView>

        <View style={{ gap: 8 }}>
          <Text style={s.overline}>THÔNG TIN CÔNG VIỆC</Text>
          {/* Danh sách gộp kiểu shadcn / iOS với đường kẻ mảnh */}
          <View style={[local.group, shadows.sm]}>
            <InfoRow
              icon="briefcase"
              label="Kho trực thuộc"
              value={`${user.depotName}\n${user.depotAddress}`}
            />
            <View style={s.divider} />
            <InfoRow
              icon="phone"
              label="Số điện thoại"
              value={user.phone || "Chưa cập nhật"}
              onEdit={() => navigation.navigate("EditProfile")}
            />
            <View style={s.divider} />
            <InfoRow icon="mail" label="Email" value={user.email} />
          </View>
        </View>

        {error ? (
          <Text style={s.error} accessibilityLiveRegion="polite">
            {error}
          </Text>
        ) : null}

        <View style={{ gap: 10 }}>
          <Button
            title="Làm mới hồ sơ"
            icon="refresh-cw"
            variant="secondary"
            loading={refreshing}
            disabled={uploading}
            onPress={refresh}
          />
          <Button title="Đăng xuất" icon="log-out" variant="danger" onPress={signOut} />
        </View>
      </View>

      <AppDialog
        visible={Boolean(dialog)}
        title={dialog?.title || ""}
        message={dialog?.message || ""}
        tone={dialog?.tone || "green"}
        icon={dialog?.icon || "info"}
        confirmLabel={dialog?.confirmLabel || "Xác nhận"}
        cancelLabel={dialog?.cancelLabel ?? "Hủy"}
        onConfirm={dialog?.onConfirm}
        onClose={() => setDialog(null)}
      />
    </Screen>
  );
}

function InfoRow({ icon, label, value, onEdit = undefined }) {
  return (
    <View style={local.infoRow}>
      <View style={local.iconWrap}>
        <Feather name={icon} size={17} color={colors.primaryDark} />
      </View>
      <View style={{ flex: 1, gap: 2 }}>
        <Text style={[s.muted, { fontSize: 12 }]}>{label}</Text>
        <Text selectable style={[s.text, { fontFamily: "Inter_600SemiBold", color: colors.ink }]}>
          {value}
        </Text>
      </View>
      {onEdit ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Sửa số điện thoại"
          onPress={onEdit}
          style={local.editBtn}
        >
          <Feather name="edit-2" size={16} color={colors.primary} />
        </Pressable>
      ) : null}
    </View>
  );
}

const local = StyleSheet.create({
  topBanner: {
    backgroundColor: colors.primaryDark,
    paddingHorizontal: 18,
    paddingTop: 14,
    paddingBottom: 62,
  },
  bannerRole: {
    fontFamily: "Inter_600SemiBold",
    fontSize: 13,
    color: "rgba(255,255,255,0.78)",
  },
  identity: {
    alignItems: "center",
    paddingVertical: 18,
    gap: 10,
    ...shadows.md,
  },
  group: {
    backgroundColor: colors.card,
    borderRadius: 16,
    borderWidth: 1,
    borderColor: colors.border,
    overflow: "hidden",
  },
  infoRow: {
    flexDirection: "row",
    alignItems: "flex-start",
    gap: 12,
    padding: 14,
  },
  iconWrap: {
    width: 34,
    height: 34,
    borderRadius: 10,
    backgroundColor: colors.primarySoft,
    alignItems: "center",
    justifyContent: "center",
  },
  editBtn: {
    width: 34,
    height: 34,
    borderRadius: 10,
    backgroundColor: colors.surface,
    alignItems: "center",
    justifyContent: "center",
  },
});
