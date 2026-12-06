import { useState } from "react";
import { LayoutAnimation, Platform, Pressable, Text, TextInput, UIManager, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Button from "../common/Button";
import { AppDialog, StatusBadge } from "../common/UiKit";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
import { errorMessage } from "../../api/client";
import { colors, styles as s } from "../../theme";

if (Platform.OS === "android" && UIManager.setLayoutAnimationEnabledExperimental) {
  UIManager.setLayoutAnimationEnabledExperimental(true);
}

const AVAILABILITY = {
  AVAILABLE: { label: "Đang nhận đơn", tone: "green" },
  FULL: { label: "Đầy xe · Tạm dừng", tone: "amber" },
  STOPPED: { label: "Đã ngừng ca", tone: "gray" },
};

const VEHICLE_LABELS = {
  motorcycle: "Xe máy",
  truck: "Xe tải",
  van: "Xe van",
  tricycle: "Xe ba gác",
};

const formatHour = (iso) => {
  if (!iso) return "";
  return new Date(iso).toLocaleTimeString("vi-VN", {
    hour: "2-digit",
    minute: "2-digit",
    timeZone: "Asia/Ho_Chi_Minh",
  });
};

export default function DispatchAvailability({ onChanged }) {
  const { data, loading, error, reload } = usePickupResource(pickupApi.getShifts, 30000);
  const [expanded, setExpanded] = useState(false);
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState("");
  const [confirmState, setConfirmState] = useState(null);

  function toggle() {
    LayoutAnimation.configureNext(LayoutAnimation.Presets.easeInEaseOut);
    setExpanded((v) => !v);
  }

  async function update(id, status) {
    if (busy) return;
    setConfirmState(null);
    setBusy(true);
    setFailure("");
    try {
      await pickupApi.setAvailability(id, status, reason.trim());
      setReason("");
      await reload(true);
      await onChanged();
      setExpanded(false);
    } catch (e) {
      setFailure(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  function confirm(id, status) {
    if (status !== "AVAILABLE" && reason.trim().length < 10) {
      setFailure("Vui lòng nhập lý do ít nhất 10 ký tự.");
      return;
    }
    setFailure("");
    setConfirmState({
      id,
      status,
      title: "Cập nhật trạng thái ca",
      message:
        status === "AVAILABLE"
          ? "Mở nhận đơn lại và khôi phục các đơn đang tạm giữ?"
          : status === "FULL"
            ? "Đơn đã thu gom sẽ tạo phiếu bàn giao về kho. Các đơn chưa check-in được giữ tạm cho đến khi bạn mở nhận đơn lại."
            : "Đơn đã thu gom sẽ tạo phiếu bàn giao về kho. Các đơn chưa check-in sẽ được điều phối sang nhân viên lân cận cùng kho.",
    });
  }

  const shifts = data || [];
  const primary = shifts[0];
  const badge = primary ? AVAILABILITY[primary.availability] || AVAILABILITY.AVAILABLE : null;

  return (
    <View style={[s.card, { padding: 13, gap: 10 }]}>
      <Pressable
        accessibilityRole="button"
        onPress={toggle}
        style={[s.row, { justifyContent: "space-between" }]}
      >
        <View style={[s.row, { flex: 1, gap: 10 }]}>
          <View
            style={{
              width: 36,
              height: 36,
              borderRadius: 11,
              backgroundColor: colors.primarySoft,
              alignItems: "center",
              justifyContent: "center",
            }}
          >
            <Feather name="calendar" size={16} color={colors.primaryDark} />
          </View>
          <View style={{ flex: 1, gap: 3 }}>
            <View style={[s.row, { gap: 6, flexWrap: "wrap" }]}>
              <Text style={[s.label, { fontSize: 13.5 }]} numberOfLines={1}>
                {primary ? primary.name : "Ca thu gom hôm nay"}
              </Text>
              {badge ? <StatusBadge label={badge.label} tone={badge.tone} /> : null}
            </View>
            {primary ? (
              <Text style={[s.muted, { fontSize: 12 }]}>
                {VEHICLE_LABELS[String(primary.vehicle || "").toLowerCase()] || primary.vehicle}
                {primary.capacityKg ? ` · ${primary.capacityKg} kg` : ""}
                {primary.endsAt ? ` · Đến ${formatHour(primary.endsAt)}` : ""}
              </Text>
            ) : loading ? (
              <Text style={s.muted}>Đang tải thông tin ca...</Text>
            ) : (
              <Text style={s.muted}>Chưa có ca hoạt động</Text>
            )}
          </View>
        </View>
        <Feather name={expanded ? "chevron-up" : "chevron-down"} size={18} color={colors.muted} />
      </Pressable>

      {error ? <Text style={s.error}>{error}</Text> : null}

      {expanded && shifts.length > 0 ? (
        <View style={{ gap: 10, borderTopWidth: 1, borderTopColor: colors.border, paddingTop: 10 }}>
          {shifts.map((shift) => (
            <View key={shift.id} style={{ gap: 8 }}>
              {shift.availability !== "STOPPED" ? (
                <>
                  <TextInput
                    accessibilityLabel="Lý do tạm dừng nhận đơn"
                    placeholder="Nhập lý do nếu tạm dừng / ngừng ca (tối thiểu 10 ký tự)"
                    placeholderTextColor={colors.subtle}
                    multiline
                    maxLength={1000}
                    value={reason}
                    onChangeText={setReason}
                    editable={!busy}
                    style={[s.input, { minHeight: 50 }]}
                  />
                  <View style={s.row}>
                    {shift.availability === "FULL" ? (
                      <Button
                        title="Tiếp tục nhận đơn"
                        disabled={busy}
                        compact
                        style={{ flex: 1 }}
                        onPress={() => confirm(shift.id, "AVAILABLE")}
                      />
                    ) : (
                      <Button
                        title="Báo đầy xe"
                        disabled={busy}
                        compact
                        style={{ flex: 1 }}
                        onPress={() => confirm(shift.id, "FULL")}
                      />
                    )}
                    <Button
                      title="Ngừng ca"
                      variant="secondary"
                      disabled={busy}
                      compact
                      style={{ flex: 1 }}
                      onPress={() => confirm(shift.id, "STOPPED")}
                    />
                  </View>
                </>
              ) : null}
            </View>
          ))}
          {failure ? <Text accessibilityRole="alert" style={s.error}>{failure}</Text> : null}
        </View>
      ) : null}

      <AppDialog
        visible={Boolean(confirmState)}
        title={confirmState?.title || ""}
        message={confirmState?.message || ""}
        tone={confirmState?.status === "AVAILABLE" ? "green" : "amber"}
        icon="clock"
        confirmLabel="Xác nhận"
        cancelLabel="Hủy"
        onConfirm={() => {
          if (confirmState) void update(confirmState.id, confirmState.status);
        }}
        onClose={() => setConfirmState(null)}
      />
    </View>
  );
}
