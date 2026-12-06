import { useCallback, useRef, useState } from "react";
import { Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { AppDialog, FadeInView, RouteTimeline, StatusBadge, StepProgress } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { driverApi } from "../../api/driverApi";
import { errorMessage } from "../../api/client";
import { jobStatus } from "../../helpers/driverJobs";
import { materialLabel } from "../../helpers/collection";
import { colors, styles as s } from "../../theme";

const DRIVER_STEPS = ["Nhận", "Lấy hàng", "Đang giao", "Đã giao"];

function driverStepIndex(status) {
  if (status === "PENDING") return 0;
  if (status === "ACCEPTED") return 1;
  if (status === "PICKED_UP" || status === "IN_TRANSIT") return 2;
  return 4;
}

export default function JobDetailScreen({ route, navigation }) {
  const id = route.params.jobId;
  const loader = useCallback((signal) => driverApi.detail(id, signal), [id]);
  const { data, setData, loading, error, reload } = usePickupResource(loader);
  const pending = useRef(false);
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState("");
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [acceptedOpen, setAcceptedOpen] = useState(false);

  async function accept() {
    if (pending.current) return;
    setConfirmOpen(false);
    pending.current = true;
    setBusy(true);
    setFailure("");
    try {
      setData(await driverApi.accept(id));
      setAcceptedOpen(true);
    } catch (e) {
      setFailure(errorMessage(e));
      if (e.response?.status === 409) void reload();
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
          <StepProgress steps={DRIVER_STEPS} activeIndex={driverStepIndex(data.status)} />

          <FadeInView style={s.card}>
            <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
              <View style={{ flex: 1, gap: 4 }}>
                <Text style={[s.title, { fontSize: 19 }]}>{data.batchCode || "Chi tiết chuyến"}</Text>
                <View style={[s.row, { gap: 6 }]}>
                  <Feather name="package" size={14} color={colors.primary} />
                  <Text style={s.label}>{materialLabel(data.materialType)} · {data.weightKg} kg</Text>
                </View>
              </View>
              <StatusBadge
                label={jobStatus(data.status)}
                tone={data.status === "DELIVERED" ? "green" : data.status === "PENDING" ? "amber" : "blue"}
              />
            </View>
          </FadeInView>

          <RouteTimeline
            fromLabel="Lấy hàng tại kho"
            fromTitle={data.depot.name}
            fromAddress={data.depot.address}
            toLabel="Giao đến nhà máy"
            toTitle={data.factory.name}
            toAddress={data.factory.address}
          />

          <View style={{ gap: 10 }}>
            {!data.isMine && data.status === "PENDING" ? (
              <Button
                title="Nhận chuyến vận chuyển"
                loading={busy}
                onPress={() => setConfirmOpen(true)}
              />
            ) : null}
            <Button
              title="Bản đồ Kho → Nhà máy"
              variant={data.isMine ? "primary" : "secondary"}
              disabled={busy}
              onPress={() => navigation.navigate("JobMap", { jobId: id })}
            />
            <Button
              title={data.isMine ? "Cập nhật lấy hàng / giao hàng" : "Từ chối chuyến"}
              variant="secondary"
              disabled={busy}
              onPress={() => navigation.navigate("DriverDelivery", { jobId: id })}
            />
          </View>
        </>
      ) : null}

      {failure ? <Text style={s.error}>{failure}</Text> : null}

      <AppDialog
        visible={confirmOpen}
        title="Nhận chuyến này?"
        message="Xác nhận bạn sẽ nhận và vận chuyển lô hàng tới nhà máy đã chọn."
        tone="green"
        icon="truck"
        confirmLabel="Nhận chuyến"
        cancelLabel="Hủy"
        onConfirm={() => { void accept(); }}
        onClose={() => setConfirmOpen(false)}
      />

      <AppDialog
        visible={acceptedOpen}
        title="Đã nhận chuyến"
        message="Bạn đã được phân công vận chuyển lô hàng này."
        tone="green"
        icon="check-circle"
        confirmLabel="Bắt đầu"
        cancelLabel=""
        onClose={() => setAcceptedOpen(false)}
      />
    </Screen>
  );
}
