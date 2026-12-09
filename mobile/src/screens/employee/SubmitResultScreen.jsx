import { useCallback, useEffect, useRef, useState } from "react";
import { Text, View } from "react-native";
import { CommonActions } from "@react-navigation/native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { AppDialog, FadeInView, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
import { errorMessage } from "../../api/client";
import { money, pickupStatus } from "../../helpers/collection";
import { colors, styles as s } from "../../theme";

const MATERIAL_LABELS = {
  PET: "Nhựa PET",
  HDPE: "Nhựa HDPE",
  PVC: "Nhựa PVC",
  PAPER: "Giấy",
  CARDBOARD: "Giấy carton",
  ALUMINUM: "Nhôm",
  IRON: "Sắt",
  STEEL: "Thép",
  COPPER: "Đồng",
  ELECTRONIC_WASTE: "Rác thải điện tử",
};

const LOCKED_BACK_STATUSES = new Set([
  "WEIGHED",
  "SELLER_CONFIRMED",
  "AWAITING_PAYMENT",
  "PAYMENT_SENT",
  "DONE",
  "CANCELLED",
  "SCHEDULED",
]);

export default function SubmitResultScreen({ route, navigation }) {
  const id = route.params.pickupId;
  const loader = useCallback((signal) => pickupApi.getCollection(id, signal), [id]);
  // Tự cập nhật ngầm mỗi 10 giây để phản ánh ngay khi Seller xác nhận hoặc từ chối.
  const { data, setData, loading, error, reload } = usePickupResource(loader, 10000);
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState("");
  const [dialog, setDialog] = useState(null);
  const pending = useRef(false);

  // Sau khi đã gửi kết quả cân (WEIGHED) hoặc Seller đã xác nhận (SELLER_CONFIRMED...),
  // loại bỏ các bước trước (ClassifyWeigh, CheckIn) khỏi stack để nút lùi không quay lại bước cân.
  useEffect(() => {
    if (!data?.status || !LOCKED_BACK_STATUSES.has(data.status)) return;
    const state = navigation.getState?.();
    if (!state?.routes) return;
    const hasPriorSteps = state.routes.some(
      (r) => r.name === "ClassifyWeigh" || r.name === "CheckIn",
    );
    if (!hasPriorSteps) return;

    const cleaned = state.routes.filter(
      (r) => r.name !== "ClassifyWeigh" && r.name !== "CheckIn",
    );
    if (cleaned.length > 0) {
      navigation.dispatch(
        CommonActions.reset({
          ...state,
          routes: cleaned,
          index: cleaned.length - 1,
        }),
      );
    }
  }, [data?.status, navigation]);

  function confirm(action, title, message) {
    setDialog({ action, title, message });
  }

  async function runConfirmed() {
    if (!dialog || pending.current) return;
    const { action } = dialog;
    setDialog(null);
    pending.current = true;
    setBusy(true);
    setActionError("");
    try {
      const updated = await pickupApi.transition(id, action, data.revision);
      setData(updated);
      // Nếu Seller từ chối và nhân viên mở lại bản cân, chuyển thẳng sang màn cân lại.
      if (action === "reopen-weigh") {
        navigation.replace("ClassifyWeigh", { pickupId: id });
      }
    } catch (e) {
      setActionError(errorMessage(e));
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }

  return (
    <Screen>
      <ResourceState loading={loading} error={error} retry={() => reload()} />
      {data && !loading ? (
        <>
          <FadeInView style={s.card}>
            <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
              <View style={[s.row, { flex: 1, alignItems: "flex-start", gap: 7 }]}>
                <Feather name="map-pin" size={15} color={colors.primary} style={{ marginTop: 3 }} />
                <Text style={[s.text, { flex: 1 }]}>{data.address}</Text>
              </View>
            </View>
            <StatusBadge
              label={pickupStatus(data.status)}
              tone={
                data.status === "DONE" || data.status === "SELLER_CONFIRMED"
                  ? "green"
                  : data.status === "CANCELLED"
                    ? "red"
                    : "blue"
              }
            />
          </FadeInView>

          {data.status === "AWAITING_PAYMENT" ? (
            <FadeInView
              delay={25}
              style={[s.card, { backgroundColor: colors.amberBg, borderColor: "#FCD34D" }]}
            >
              <View style={[s.row, { gap: 8 }]}>
                <Feather name="truck" size={18} color={colors.amberText} />
                <Text style={[s.label, { flex: 1, color: colors.amberText }]}>
                  Hàng đang lưu trên xe. Hãy bấm “Báo đầy xe” hoặc “Ngừng ca” khi chở hàng về kho để Chủ kho kiểm đếm thực tế, nhập kho và thanh toán cho người bán.
                </Text>
              </View>
            </FadeInView>
          ) : null}

          {data.status === "SELLER_CONFIRMED" ? (
            <FadeInView
              delay={25}
              style={[s.card, { backgroundColor: colors.primarySoft, borderColor: colors.lime }]}
            >
              <View style={[s.row, { gap: 8 }]}>
                <Feather name="check-circle" size={18} color={colors.primaryDark} />
                <Text style={[s.label, { flex: 1, color: colors.primaryDark }]}>
                  Người bán đã đồng ý khối lượng &amp; số tiền. Vui lòng hoàn tất bàn giao cho chủ kho.
                </Text>
              </View>
            </FadeInView>
          ) : null}

          <FadeInView delay={50} style={s.card}>
            <Text style={s.sectionTitle}>Chi tiết phế liệu ({data.items.length} loại)</Text>
            {data.items.map((i, idx) => (
              <View
                key={i.id}
                style={{
                  flexDirection: "row",
                  justifyContent: "space-between",
                  alignItems: "center",
                  paddingTop: idx === 0 ? 4 : 10,
                  borderTopWidth: idx === 0 ? 0 : 1,
                  borderTopColor: colors.border,
                }}
              >
                <View style={{ flex: 1, gap: 2 }}>
                  <Text style={s.label}>{MATERIAL_LABELS[i.materialType] || i.materialType}</Text>
                  <Text style={s.muted}>{i.weightKg} kg × {money(i.pricePerKg)}/kg</Text>
                </View>
                <Text style={{ fontFamily: "Inter_700Bold", fontSize: 15, color: colors.ink }}>
                  {money(i.subTotal)}
                </Text>
              </View>
            ))}
          </FadeInView>

          <FadeInView delay={90} style={[s.card, { backgroundColor: colors.primaryDark, borderColor: colors.primaryDark }]}>
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: "rgba(255,255,255,0.8)" }}>
                Tổng khối lượng
              </Text>
              <Text style={{ fontFamily: "Inter_700Bold", fontSize: 15, color: "#FFFFFF" }}>
                {data.totalWeightKg} kg
              </Text>
            </View>
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <Text style={{ fontFamily: "Inter_700Bold", fontSize: 15, color: "#FFFFFF" }}>
                Tổng tiền người bán nhận
              </Text>
              <Text style={{ fontFamily: "Inter_700Bold", fontSize: 21, color: colors.mint }}>
                {money(data.netAmount ?? data.grossAmount)}
              </Text>
            </View>
          </FadeInView>

          {data.status === "IN_PROGRESS" ? (
            <Button
              title="Xác nhận & gửi người bán"
              icon="send"
              disabled={busy || !data.items.length}
              loading={busy}
              onPress={() =>
                confirm(
                  "submit-weigh",
                  "Gửi kết quả cân?",
                  "Sau khi gửi, bạn sẽ không thể quay lại sửa bảng cân trừ khi người bán từ chối.",
                )
              }
            />
          ) : null}

          {data.status === "WEIGHED" ? (
            <View style={[s.card, { backgroundColor: colors.blueBg, borderColor: colors.blueBorder }]}>
              <View style={[s.row, { gap: 8 }]}>
                <Feather name="clock" size={16} color={colors.blueText} />
                <Text style={[s.label, { flex: 1, color: colors.blueText }]}>
                  Đã gửi kết quả cân. Đang chờ người bán xác nhận...
                </Text>
              </View>
            </View>
          ) : null}

          {data.status === "SELLER_CONFIRMED" ? (
            <Button
              title="Hoàn tất & bàn giao chủ kho"
              icon="check-circle"
              disabled={busy}
              loading={busy}
              onPress={() =>
                confirm(
                  "finalize",
                  "Bàn giao chủ kho?",
                  "Người bán đã đồng ý kết quả cân. Chuyển đơn sang chủ kho thanh toán.",
                )
              }
            />
          ) : null}

          {data.status === "SCHEDULED" && data.checkIn ? (
            <Button
              title="Mở lại để cân & định giá lại"
              icon="edit-3"
              disabled={busy}
              loading={busy}
              onPress={() =>
                confirm("reopen-weigh", "Mở lại bản cân?", "Người bán đã từ chối kết quả trước đó. Mở lại để cân và định giá lại?")
              }
            />
          ) : null}

          <View style={s.row}>
            {data.canEdit && data.status === "IN_PROGRESS" ? (
              <Button
                title="Sửa kết quả cân"
                icon="edit-2"
                variant="secondary"
                compact
                style={{ flex: 1 }}
                disabled={busy}
                onPress={() => navigation.navigate("ClassifyWeigh", { pickupId: id })}
              />
            ) : null}
            <Button
              title="Làm mới"
              icon="refresh-cw"
              variant="secondary"
              compact
              style={{ flex: 1 }}
              disabled={busy}
              onPress={() => reload(true)}
            />
          </View>
          {actionError ? <Text style={s.error} accessibilityRole="alert">{actionError}</Text> : null}
        </>
      ) : null}

      <AppDialog
        visible={Boolean(dialog)}
        title={dialog?.title || ""}
        message={dialog?.message || ""}
        tone="green"
        icon="help-circle"
        confirmLabel="Xác nhận"
        cancelLabel="Hủy"
        onConfirm={() => { void runConfirmed(); }}
        onClose={() => setDialog(null)}
      />
    </Screen>
  );
}
