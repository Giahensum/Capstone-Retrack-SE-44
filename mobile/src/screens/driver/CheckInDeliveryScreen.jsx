import { useCallback, useRef, useState } from "react";
import { Image, Linking, Text, TextInput, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { AppDialog, FadeInView, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { driverApi } from "../../api/driverApi";
import { errorMessage } from "../../api/client";
import { captureCheckInPhoto, captureCheckInLocation } from "../../helpers/checkInCapture";
import { checkInLocationError, distanceToSeller } from "../../helpers/collection";
import { jobStatus } from "../../helpers/driverJobs";
import { colors, styles as s } from "../../theme";

// Mã chống gửi trùng, không dùng làm token xác thực hay bí mật.
function operationId() {
  return "xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx".replace(/[xy]/g, (c) => {
    const value = Math.floor(Math.random() * 16);
    return (c === "x" ? value : (value & 3) | 8).toString(16);
  });
}

const labels = {
  checkin: "Đã lấy hàng tại kho",
  start: "Đã khởi hành",
  checkout: "Đã báo giao hàng",
  cancel: "Đã trả chuyến",
  reject: "Đã từ chối",
  incident: "Đã báo sự cố",
};

export default function CheckInDeliveryScreen({ route, navigation }) {
  const id = route.params.jobId;
  const loader = useCallback((signal) => driverApi.delivery(id, signal), [id]);
  const { data, setData, loading, error, reload } = usePickupResource(loader);
  const [capturedPhoto, setPhoto] = useState(null);
  const [location, setLocation] = useState(null);
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState("");
  const [failure, setFailure] = useState("");
  const [dialog, setDialog] = useState(null);
  const pending = useRef(false);
  const operation = useRef(null);

  async function run(name, work) {
    if (pending.current) return;
    pending.current = true;
    setBusy(name);
    setFailure("");
    try {
      await work();
    } catch (e) {
      setFailure(errorMessage(e));
    } finally {
      pending.current = false;
      setBusy("");
    }
  }

  const job = data?.job;
  const stage =
    job?.status === "ACCEPTED"
      ? "checkin"
      : ["IN_TRANSIT", "ON_THE_WAY"].includes(job?.status)
        ? "checkout"
        : null;
  // Không dùng lại ảnh lấy hàng nếu chuyến chuyển sang bước giao hàng ở phiên khác.
  const photo = capturedPhoto?.stage === stage ? capturedPhoto : null;
  const destination = job ? { ...(stage === "checkin" ? job.depot : job.factory), policy: data.policy } : null;
  const distance = location && destination ? distanceToSeller(location, destination) : null;
  const reasonAction = job?.isMine ? (job.status === "ACCEPTED" ? "cancel" : "incident") : "reject";
  const canReason =
    job &&
    ((!job.isMine && job.status === "PENDING") ||
      (job.isMine && ["ACCEPTED", "PICKED_UP", "IN_TRANSIT", "ON_THE_WAY"].includes(job.status)));

  async function submit(action) {
    setDialog(null);
    await run(action, async () => {
      const text = ["cancel", "reject", "incident"].includes(action) ? reason.trim() : undefined;
      if (text !== undefined && (text.length < 10 || text.length > 1000)) {
        throw new Error("Lý do cần từ 10 đến 1.000 ký tự.");
      }
      const signature = JSON.stringify([action, text, photo?.uri, location]);
      if (operation.current?.signature !== signature) operation.current = { signature, id: operationId() };
      if (action === "checkin" || action === "checkout") {
        if (!photo) throw new Error("Hãy chụp ảnh tại địa điểm.");
        const validation = checkInLocationError(location, destination);
        if (validation) throw new Error(validation);
        if (Date.now() - Date.parse(photo.takenAt) > 600000) throw new Error("Ảnh đã quá 10 phút. Hãy chụp lại.");
        await driverApi.evidence(id, action, operation.current.id, photo, location);
      } else {
        await driverApi.action(id, action, operation.current.id, text);
      }
      if (action === "cancel" || action === "reject") {
        setDialog({
          title: labels[action],
          message:
            action === "cancel"
              ? "Chuyến đã được trả về danh sách chờ. Chủ kho đã nhận thông báo."
              : "Chuyến vẫn mở cho tài xế khác.",
          tone: "green",
          icon: "check-circle",
          confirmLabel: "Quay lại",
          cancelLabel: "",
          onConfirm: () => {
            setDialog(null);
            navigation.popToTop();
          },
        });
        return;
      }
      setData(await driverApi.delivery(id));
      operation.current = null;
      setPhoto(null);
      setLocation(null);
      setReason("");
      setDialog({
        title: labels[action],
        message:
          action === "checkout"
            ? "Đã báo giao hàng. Chờ nhà máy xác nhận nhận hàng và kiểm định."
            : action === "incident"
              ? "Chủ kho và nhà máy đã được thông báo. Giữ hàng an toàn và liên hệ chủ kho."
              : "Đã lưu cập nhật thành công.",
        tone: "green",
        icon: "check-circle",
        confirmLabel: "Đã hiểu",
        cancelLabel: "",
        onConfirm: () => setDialog(null),
      });
    });
  }

  const confirm = (action, title, message) =>
    setDialog({
      title,
      message,
      tone: action === "incident" || action === "cancel" ? "amber" : "green",
      icon: action === "incident" ? "alert-triangle" : "help-circle",
      confirmLabel: "Xác nhận",
      cancelLabel: "Quay lại",
      onConfirm: () => {
        void submit(action);
      },
    });

  return (
    <Screen>
      <ResourceState loading={loading} error={error} retry={() => reload()} />
      {job && !loading ? (
        <>
          <FadeInView style={s.card}>
            <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
              <View style={{ flex: 1, gap: 4 }}>
                <Text style={s.overline}>MÃ LÔ HÀNG</Text>
                <Text style={[s.title, { fontSize: 18 }]}>{job.batchCode || job.batchId}</Text>
              </View>
              <StatusBadge
                label={jobStatus(job.status)}
                tone={job.status === "DELIVERED" ? "green" : "blue"}
              />
            </View>
            <Button
              title="Làm mới trạng thái"
              icon="refresh-cw"
              variant="secondary"
              compact
              disabled={!!busy}
              onPress={() => reload()}
            />
          </FadeInView>

          {stage && job.isMine ? (
            <FadeInView delay={40} style={s.card}>
              <Text style={s.sectionTitle}>
                {stage === "checkin" ? "Check-in lấy hàng tại kho" : "Check-out giao hàng tại nhà máy"}
              </Text>
              <View style={[s.row, { alignItems: "flex-start", gap: 7 }]}>
                <Feather name="map-pin" size={14} color={colors.primary} style={{ marginTop: 3 }} />
                <Text style={[s.text, { flex: 1 }]}>
                  {destination.name} · {destination.address}
                </Text>
              </View>
              {photo ? (
                <Image
                  source={{ uri: photo.uri }}
                  accessibilityLabel="Ảnh bằng chứng vận chuyển"
                  style={{ width: "100%", height: 240, borderRadius: 12, backgroundColor: colors.surface }}
                  resizeMode="cover"
                />
              ) : (
                <View
                  style={{
                    minHeight: 150,
                    borderRadius: 12,
                    borderWidth: 1,
                    borderStyle: "dashed",
                    borderColor: colors.borderStrong,
                    backgroundColor: colors.surface,
                    alignItems: "center",
                    justifyContent: "center",
                    padding: 16,
                    gap: 8,
                  }}
                >
                  <Feather name="camera" size={22} color={colors.primary} />
                  <Text style={[s.muted, { textAlign: "center" }]}>
                    Chụp ảnh trực tiếp tại địa điểm để xác nhận bàn giao.
                  </Text>
                </View>
              )}

              <Button
                title={photo ? "Chụp lại ảnh" : "Chụp ảnh tại địa điểm"}
                icon="camera"
                variant={photo ? "secondary" : "primary"}
                disabled={!!busy}
                loading={busy === "photo"}
                onPress={() =>
                  run("photo", async () => {
                    const value = await captureCheckInPhoto();
                    if (value) {
                      setPhoto({ ...value, stage });
                      setLocation(null);
                    }
                  })
                }
              />

              {location ? (
                <Text style={s.muted}>
                  Sai số GPS: {Math.round(location.accuracyMeters ?? 0)} m
                  {distance != null ? ` · Cách địa điểm: ${Math.round(distance)} m` : ""}
                </Text>
              ) : null}

              <View style={s.row}>
                <Button
                  title="Lấy GPS (tùy chọn)"
                  variant="secondary"
                  compact
                  style={{ flex: 1 }}
                  disabled={!!busy}
                  loading={busy === "gps"}
                  onPress={() => run("gps", async () => setLocation(await captureCheckInLocation()))}
                />
                <Button
                  title="Quyền ứng dụng"
                  variant="secondary"
                  compact
                  style={{ flex: 1 }}
                  disabled={!!busy}
                  onPress={() => run("settings", () => Linking.openSettings())}
                />
              </View>

              <Button
                title={stage === "checkin" ? "Xác nhận đã lấy hàng" : "Xác nhận đã giao hàng"}
                icon="check"
                disabled={!photo || !!busy}
                loading={busy === stage}
                onPress={() =>
                  confirm(
                    stage,
                    "Xác nhận bàn giao",
                    stage === "checkin"
                      ? "Bạn đã nhận đúng lô và chịu trách nhiệm vận chuyển?"
                      : "Bạn đã bàn giao lô tại nhà máy? Nhà máy vẫn cần xác nhận nhận hàng riêng.",
                  )
                }
              />
            </FadeInView>
          ) : null}

          {job.isMine && job.status === "PICKED_UP" ? (
            <Button
              title="Bắt đầu vận chuyển"
              icon="navigation"
              disabled={!!busy}
              loading={busy === "start"}
              onPress={() => confirm("start", "Khởi hành", "Xác nhận đã xếp hàng an toàn và bắt đầu đến nhà máy?")}
            />
          ) : null}

          {job.status === "DELIVERED" ? (
            <View style={[s.card, { backgroundColor: colors.primarySoft, borderColor: colors.lime }]}>
              <Text style={[s.label, { color: colors.primaryDark }]}>
                Đã báo giao hàng. Chờ nhà máy xác nhận nhận hàng và kiểm định.
              </Text>
            </View>
          ) : null}

          {canReason ? (
            <FadeInView delay={70} style={s.card}>
              <Text style={s.sectionTitle}>
                {reasonAction === "cancel"
                  ? "Trả chuyến trước khi lấy hàng"
                  : reasonAction === "reject"
                    ? "Từ chối chuyến chờ"
                    : "Báo sự cố sau khi lấy hàng"}
              </Text>
              {reasonAction === "incident" ? (
                <Text style={s.muted}>
                  Mô tả sự cố đang gặp phải để chủ kho và nhà máy phối hợp xử lý.
                </Text>
              ) : null}
              <TextInput
                accessibilityLabel="Lý do"
                placeholder="Nhập lý do (10–1.000 ký tự)"
                placeholderTextColor={colors.subtle}
                multiline
                maxLength={1000}
                editable={!busy}
                value={reason}
                onChangeText={setReason}
                style={[s.input, { minHeight: 60 }]}
              />
              <Button
                title={
                  reasonAction === "incident"
                    ? "Gửi báo cáo sự cố"
                    : reasonAction === "cancel"
                      ? "Trả chuyến"
                      : "Từ chối chuyến"
                }
                variant="danger"
                compact
                disabled={!!busy || reason.trim().length < 10}
                loading={busy === reasonAction}
                onPress={() => confirm(reasonAction, "Xác nhận thao tác", "Lý do sẽ được lưu và gửi đến bên phụ trách.")}
              />
            </FadeInView>
          ) : null}

          <View style={{ gap: 10 }}>
            <Text style={s.overline}>LỊCH SỬ BẰNG CHỨNG ({data.events.length})</Text>
            {!data.events.length ? (
              <Text style={s.muted}>Chưa có bằng chứng vận chuyển.</Text>
            ) : (
              data.events.map((event, index) => (
                <FadeInView key={`${event.createdAt}-${index}`} style={s.card}>
                  <View style={[s.row, { justifyContent: "space-between" }]}>
                    <Text style={s.label}>{labels[event.action] || event.action}</Text>
                    <Text style={[s.muted, { fontSize: 12 }]}>
                      {new Date(event.createdAt).toLocaleString("vi-VN")}
                    </Text>
                  </View>
                  {event.reason ? <Text style={s.text}>{event.reason}</Text> : null}
                  {event.imageUrl ? (
                    <Image
                      source={{ uri: event.imageUrl }}
                      accessibilityLabel="Bằng chứng đã lưu"
                      style={{ height: 200, width: "100%", borderRadius: 12, backgroundColor: colors.surface }}
                      resizeMode="cover"
                    />
                  ) : null}
                  {event.distanceMeters != null ? (
                    <Text style={s.muted}>
                      Cách địa điểm {Math.round(event.distanceMeters)} m · Sai số {Math.round(event.accuracyMeters)} m
                    </Text>
                  ) : null}
                </FadeInView>
              ))
            )}
          </View>
        </>
      ) : null}

      {failure ? <Text accessibilityRole="alert" style={s.error}>{failure}</Text> : null}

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
