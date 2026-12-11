import { Form, Input, Select, Textarea } from '@/components/forms/ValidatedForm';
import { FactoryWorkflowHistory, QualityResolutionForm, ReturnHandoverForm, ReturnSummary } from "./FactoryQualityResolution";
import { useState } from "react";
import { paymentMethods } from '@/lib/paymentMethods';
import {
  Attachment,
  Button,
  Card,
  Empty,
  Field,
  Modal,
  Pagination,
  PageHead,
  Status,
  useFactory,
} from "../components/FactoryUI";
import {
  labels,
  materials,
  money,
  number,
  settlement,
  weigh,
} from "../data/factoryState";
import { qualityGrade } from "../data/qualityGrade";
import { useFactoryOrder, useFactoryPage } from "../data/useFactoryData";
import { downloadFactoryAttachment, uploadFactoryFeeProof } from "../data/factoryApi";

const transportStatusLabel = status => ({ EXTERNAL_WAITING: 'Chờ kho xác nhận gọi xe', PENDING: 'Chờ phân công vận chuyển', ACCEPTED: 'Tài xế đã nhận chuyến', PICKED_UP: 'Đã lấy hàng', IN_TRANSIT: 'Đang vận chuyển', ON_THE_WAY: 'Đang vận chuyển', DELIVERED: 'Đã giao hàng' })[status] ?? status;

const modes = {
  orders: {
    title: "Đơn hàng & Vận chuyển",
    text: "Theo dõi từng lô từ lúc nhận đơn đến khi tài xế giao tại nhà máy.",
    states: Object.keys(labels).filter(
      (s) => !["APPROVED", "PENDING", "BLOCKED"].includes(s),
    ),
  },
  qc: {
    title: "Trạm cân & Kiểm soát chất lượng",
    text: "Xác nhận nhận hàng → Cân Gross/Tare → Kiểm tra chất lượng → Nghiệm thu.",
    states: ["DELIVERED", "RECEIVED", "WEIGHED", "VERIFIED", "REJECTED", "NEGOTIATING", "RETURN_REQUESTED", "RETURNING", "RETURNED"],
  },
  settlements: {
    title: "Quyết toán thu mua",
    text: "Chốt đơn giá sau KCS và ghi nhận thanh toán cho vựa.",
    states: ["VERIFIED", "NEGOTIATING", "SETTLEMENT_PENDING", "SETTLEMENT_DISPUTED", "SETTLEMENT_ACCEPTED", "SETTLEMENT_RECORDED", "PAYMENT_REPORTED", "PAID"],
  },
};
export function Operations({ mode, focusId, navigate }) {
  const { state, act, notify } = useFactory();
  const config = modes[mode];
  const [selectedId, setSelectedId] = useState(focusId || null);
  const [filter, setFilter] = useState("");
  const [search, setSearch] = useState("");
  const [action, setAction] = useState(null);
  const [page, setPage] = useState(1);
  const { data, isPending, error } = useFactoryPage("orders", { page, stage: mode, displayStatus: filter, search });
  const orders = data?.items || [];
  const { data: order } = useFactoryOrder(selectedId);
  const depot = order && { name: order.depotName, address: order.depotAddress, phone: order.depotPhone };
  return (
    <>
      <PageHead title={config.title} text={config.text} />
      {mode === "settlements" && (
        <div className="info-box">
          <strong>Tiền quyết toán = khối lượng nghiệm thu × đơn giá.</strong>
          <span>Factory gửi đề xuất để vựa đồng ý, sau đó chuyển đúng số tiền đã chốt và gửi chứng từ.</span>
        </div>
      )}
      <div className="filter-bar">
        <Field
          label="Tìm đơn / vựa"
          value={search}
          placeholder="Nhập mã đơn, mã lô hoặc tên vựa"
          onChange={(e) => { setSearch(e.target.value); setPage(1); }}
        />
        <Field label="Trạng thái">
          <Select value={filter} onChange={(e) => { setFilter(e.target.value); setPage(1); }}>
            <option value="">Tất cả trạng thái</option>
            {mode === "qc" && <option value="QC_REJECTED_HISTORY">Lô từng không đạt KCS</option>}
            {config.states.map((s) => (
              <option key={s} value={s}>
                {labels[s]}
              </option>
            ))}
          </Select>
        </Field>
      </div>
      {filter === "QC_REJECTED_HISTORY" && <p className="info-box">Hiển thị các lô từng không đạt KCS, kể cả khi đã chuyển sang thỏa thuận giá hoặc quyết toán. Cột trạng thái cho biết bước hiện tại của lô.</p>}
      <Card title={`${data?.totalCount ?? 0} đơn hàng`}>
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Đơn / Lô hàng</th>
                <th>Vựa / Nguyên liệu</th>
                <th>Khai báo / Thực cân</th>
                <th>Trạng thái</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {orders.map((o) => (
                <tr
                  key={o.id}
                  className={selectedId === o.id ? "selected-row" : ""}
                >
                  <td>
                    <strong>{o.id}</strong>
                    <small>{o.batchId}</small>
                  </td>
                  <td>
                    {o.depotName}
                    <small>{materials[o.material]}</small>
                  </td>
                  <td>
                    {number(o.kg)} kg
                    <small>
                      {o.weight
                        ? `${number(o.weight.net)} kg thực cân`
                        : "Chưa cân tại nhà máy"}
                    </small>
                  </td>
                  <td>
                    <Status value={o.status} />
                  </td>
                  <td>
                    <Button secondary onClick={() => setSelectedId(o.id)}>
                      Chi tiết →
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!orders.length && !isPending && !error && <Empty text="Chưa có đơn phù hợp" />}
        </div>
      </Card>
      {isPending && <p role="status">Đang tải đơn hàng…</p>}
      {error && <p role="alert">{error.message}</p>}
      <Pagination page={page} totalPages={data?.totalPages} totalCount={data?.totalCount} onChange={setPage} />
      {order && (
        <section className="order-detail">
          <div className="section-toolbar">
            <div>
              <span className="eyebrow">HỒ SƠ LÔ HÀNG</span>
              <h2>
                {order.id} <span className="muted">/ {order.batchId}</span>
              </h2>
            </div>
            <Button secondary onClick={() => setSelectedId(null)}>
              Đóng chi tiết
            </Button>
          </div>
          <div className="two-columns detail-columns">
            <Card
              title={materials[order.material]}
              action={<Status value={order.status} />}
            >
              <dl className="detail-list">
                <div>
                  <dt>Vựa cung cấp</dt>
                  <dd>{depot.name}</dd>
                </div>
                <div>
                  <dt>Liên hệ</dt>
                  <dd>{depot.phone}</dd>
                </div>
                <div>
                  <dt>Địa điểm giao</dt>
                  <dd>{state.profile.address}</dd>
                </div>
                <div>
                  <dt>Vận chuyển</dt>
                  <dd>
                    {transportStatusLabel(order.transport?.status) || (order.status === "ACCEPTED" ? "Chưa nhận chuyến" : "Đang chờ cập nhật")}
                  </dd>
                </div>
                <div>
                  <dt>Khối lượng vựa</dt>
                  <dd>{number(order.kg)} kg</dd>
                </div>
                {order.weight && (
                  <>
                    <div>
                      <dt>Gross / Tare</dt>
                      <dd>
                        {number(order.weight.gross)} /{" "}
                        {number(order.weight.tare)} kg
                      </dd>
                    </div>
                    <div>
                      <dt>Khối lượng thực</dt>
                      <dd>{number(order.weight.net)} kg</dd>
                    </div>
                    <div>
                      <dt>Chênh lệch</dt>
                      <dd className={order.weight.flagged ? "text-danger" : ""}>
                        {number(order.weight.difference)}%{" "}
                        {order.weight.flagged && "• Vượt 5%"}
                      </dd>
                    </div>
                  </>
                )}
              </dl>
              {order.weight?.note && (
                <p className="info-box">Biên bản cân: {order.weight.note}</p>
              )}
              {order.weight?.attachment && (
                <button type="button" onClick={() => void downloadFactoryAttachment(order.weight.attachment.data, order.weight.attachment.name).catch((error) => notify(error.message, true))}>
                  ↓ Phiếu cân: {order.weight.attachment.name}
                </button>
              )}
              {order.qc && (
                <div className="quality-summary">
                  <strong>KCS • Grade {order.qc.grade}</strong>
                  <p>
                    Tinh khiết {order.qc.purity}% · Độ ẩm {order.qc.moisture}% ·
                    Tạp chất {order.qc.contamination}%
                  </p>
                  {order.qc.note && <p><strong>{order.qc.decision === "reject" ? "Lý do KCS đã gửi cho vựa: " : "Ghi chú KCS: "}</strong>{order.qc.note}</p>}
                  {order.qc.decision === "reject" && (
                    <>
                      <p className="text-danger">Hướng xử lý: {order.qc.resolution === "RETURN" ? "Trả hàng về vựa (lô cũ)" : "Liên hệ vựa để thỏa thuận lại"}.</p>
                      <p className="muted">Xem ghi chú đã gửi và phản hồi của vựa ở mục “Lịch sử xử lý” bên dưới. Từ chối KCS chưa phải đề xuất giá; nếu vẫn mua lô, hãy gửi đề xuất giá riêng để vựa xác nhận.</p>
                    </>
                  )}
                </div>
              )}
              <ReturnSummary order={order}/>
              <div className="actions">
                {order.qc?.decision === "reject" && ["REJECTED","NEGOTIATING","RETURN_REQUESTED","SETTLEMENT_DISPUTED"].includes(order.status) && <Button secondary onClick={()=>setAction("resolution")}>Liên hệ vựa để thỏa thuận</Button>}
                {order.status === "RETURN_REQUESTED" && <Button onClick={()=>setAction("return-handover")}>Hoàn tất bàn giao trả đã lập trước đây</Button>}
                {order.status === "DELIVERED" && (
                  <Button
                    onClick={() =>
                      void act(
                        "RECEIVE",
                        { id: order.id },
                        "Đã xác nhận xe giao hàng. Có thể lập phiếu cân.",
                      )
                    }
                  >
                    Xác nhận nhận hàng
                  </Button>
                )}
                {["RECEIVED", "WEIGHED"].includes(order.status) && (
                  <Button onClick={() => setAction("weigh")}>
                    {order.weight ? "Sửa phiếu cân" : "Lập phiếu cân"}
                  </Button>
                )}
                {order.status === "WEIGHED" && (
                  <Button onClick={() => setAction("qc")}>
                    Kiểm tra & Chốt KCS
                  </Button>
                )}
                {["VERIFIED", "NEGOTIATING", "SETTLEMENT_DISPUTED"].includes(order.status) && (
                  <Button onClick={() => setAction("settle")}>
                    Gửi đề xuất giá cho vựa
                  </Button>
                )}
                {["SETTLEMENT_RECORDED", "SETTLEMENT_ACCEPTED"].includes(order.status) && (
                  <Button onClick={() => setAction("payment-proof")}>Xác nhận đã chuyển tiền</Button>
                )}
                {order.status === "PAID" && !order.rating && (
                  <Button onClick={() => setAction("rate")}>
                    Đánh giá lô & Hợp tác
                  </Button>
                )}
              </div>
              {["ACCEPTED", "IN_TRANSIT"].includes(order.status) && (
                <div className="simulation-box">
                  <strong>{order.status === "IN_TRANSIT" ? "Hàng đang trên đường đến nhà máy" : "Chờ lấy hàng tại kho"}</strong>
                  <p>{order.transport?.status === "EXTERNAL_WAITING" ? "Kho đã chọn thuê ngoài nhưng chưa xác nhận gọi xe. Kho cần mở chi tiết lô và hoàn tất thông tin giao nhận." : "Hệ thống tự cập nhật khi có thông tin lấy hàng và giao hàng. Nhà máy vẫn cần xác nhận tiếp nhận sau khi hàng đến."}</p>
                </div>
              )}
            </Card>
            <Card title="Lịch sử xử lý">
              <FactoryWorkflowHistory key={order.id} order={order}/>

            </Card>
          </div>
          {order.settlementDecisionReason && <p className="info-box">Vựa phản hồi: {order.settlementDecisionReason}</p>}
      {order.status === "SETTLEMENT_PENDING" && <p className="info-box">Đã gửi đề xuất. Chờ vựa đồng ý giá trước khi chuyển khoản.</p>}
      {order.payment && (
            <Card title={order.settlementWorkflowVersion && !order.payment.confirmedAt ? "Đề xuất và đối chiếu tiền" : "Bảng kê đã quyết toán"}>
              <Financial values={order.payment} net={order.weight.net} />
              <p className="muted">
                Mã tham chiếu: {order.payment.reference} ·{" "}
                {new Date(order.payment.at).toLocaleString("vi-VN")}
              </p>
              <p className="muted">{order.payment.confirmedAt ? `Vựa đã xác nhận nhận tiền: ${new Date(order.payment.confirmedAt).toLocaleString("vi-VN")}` : "Đang chờ vựa đối chiếu và xác nhận nhận tiền."}</p>
              {order.payment.proofUrl && <button type="button" className="text-link" onClick={() => void downloadFactoryAttachment(order.payment.proofUrl, "chung-tu-chuyen-khoan")}>Tải chứng từ chuyển khoản</button>}
            </Card>
          )}
          {["VERIFIED", "SETTLEMENT_PENDING", "SETTLEMENT_DISPUTED", "SETTLEMENT_ACCEPTED", "SETTLEMENT_RECORDED", "PAYMENT_REPORTED", "PAID"].includes(order.status) && (
            <Card title="Hóa đơn đính kèm">
              <Attachment
                key={order.id}
                label="Đính kèm hóa đơn"
                value={order.invoice}
                onChange={(file) =>
                  void act(
                    "INVOICE",
                    { id: order.id, file },
            "Đã lưu tệp hóa đơn trên hệ thống.",
                  )
                }
              />
            </Card>
          )}
          {order.rating && (
            <Card title="Đánh giá sau quyết toán">
              <div className="factory-rating-stars" aria-label={`${order.rating.stars} trên 5 sao`}>
                {[1, 2, 3, 4, 5].map((n) => (
                  <span key={n} className={n <= order.rating.stars ? "selected" : ""} aria-hidden="true">★</span>
                ))}
              </div>
              {order.rating.comment && (
                <p className="factory-rating-comment">
                  “{order.rating.comment}”
                </p>
              )}
              <Button secondary onClick={() => navigate("partners")}>
                Xem quan hệ đối tác →
              </Button>
            </Card>
          )}
        </section>
      )}
      {order && action && (
        <Modal
          title={
            {
              resolution: `Liên hệ vựa về KCS • ${order.id}`,
              "return-handover": `Bàn giao trả lô • ${order.id}`,
              weigh: `Phiếu cân • ${order.id}`,
              qc: `Kiểm tra chất lượng • ${order.id}`,
              settle: `Quyết toán • ${order.id}`,
              "payment-proof": `Chứng từ chuyển khoản • ${order.id}`,
              rate: `Đánh giá lô • ${order.id}`,
            }[action]
          }
          onClose={() => setAction(null)}
        >
          {action === "resolution" && <QualityResolutionForm key={order.id} order={order} close={()=>setAction(null)}/>}
          {action === "return-handover" && <ReturnHandoverForm key={order.id} order={order} close={()=>setAction(null)}/>}
          {action === "weigh" && (
            <WeighForm
              key={order.id}
              order={order}
              close={() => setAction(null)}
              next={() => setAction("qc")}
            />
          )}
          {action === "qc" && (
            <QualityForm
              key={order.id}
              order={order}
              close={() => setAction(null)}
            />
          )}
          {action === "settle" && (
            <SettlementForm
              key={order.id}
              order={order}
              close={() => setAction(null)}
            />
          )}
          {action === "payment-proof" && (
            <PaymentProofForm key={order.id} order={order} close={() => setAction(null)} />
          )}
          {action === "rate" && (
            <RatingForm
              key={order.id}
              order={order}
              close={() => setAction(null)}
            />
          )}
        </Modal>
      )}
    </>
  );
}
function Financial({ values, net }) {
  const simple = Number(values.vat || 0) === 0;
  return (
    <dl className="financial">
      <div>
        <dt>Khối lượng nghiệm thu</dt>
        <dd>{number(net)} kg</dd>
      </div>
      <div>
        <dt>Đơn giá thỏa thuận</dt>
        <dd>{money(values.price)}/kg</dd>
      </div>
      <div>
        <dt>Tổng tiền hàng</dt>
        <dd>{money(values.total)}</dd>
      </div>
      {!simple && <div>
        <dt>{values.vatTreatment === "NOT_APPLICABLE" ? "VAT" : `VAT (${values.vatPercentage}%)`}</dt>
        <dd>{values.vatTreatment === "NOT_APPLICABLE" ? "Không áp dụng" : `+ ${money(values.vat)}`}</dd>
      </div>}
      {!simple && <div>
        <dt>Tổng giá trị hóa đơn</dt>
        <dd>{money(values.invoiceTotal)}</dd>
      </div>}
      <div className="financial-total">
        <dt>Thực trả cho vựa</dt>
        <dd>{money(values.payable)}</dd>
      </div>
    </dl>
  );
}
function WeighForm({ order, close, next }) {
  const { act } = useFactory();
  const [form, setForm] = useState({
    gross: order.weight?.gross ?? "",
    tare: order.weight?.tare ?? "",
    note: order.weight?.note || "",
    ticketNumber: order.weight?.ticketNumber || "",
    attachment: order.weight?.attachment,
  });
  const set = (key, value) => setForm((f) => ({ ...f, [key]: value }));
  let result;
  try {
    result = weigh(form.gross, form.tare, order.kg);
  } catch {
    /* Show preview only for valid readings. */
  }
  return (
    <Form
        onSubmit={async (e) => {
          e.preventDefault();
          if (await act(
            "WEIGH",
            { id: order.id, ...form },
            "Đã lưu phiếu cân. Tiếp tục nhập kết quả KCS.",
          )) next();
      }}
    >
      <div className="info-box">
        Vựa khai báo <strong>{number(order.kg)} kg</strong>. Cảnh báo khi chênh
        lệch tuyệt đối lớn hơn 5%.
      </div>
      <div className="form-grid">
        <Field
          label="Gross • Xe có hàng (kg)"
          required
          type="number"
          min="0.01"
          step="any"
          value={form.gross}
          onChange={(e) => set("gross", e.target.value)}
        />
        <Field
          label="Tare • Xe rỗng (kg)"
          required
          type="number"
          min="0"
          step="any"
          value={form.tare}
          onChange={(e) => set("tare", e.target.value)}
        />
      </div>
      {result && (
        <div className={`weight-preview ${result.flagged ? "warning" : ""}`}>
          <div>
            <small>KHỐI LƯỢNG TỊNH</small>
            <strong>{number(result.net)} kg</strong>
          </div>
          <div>
            <small>CHÊNH LỆCH</small>
            <strong>{number(result.difference)}%</strong>
          </div>
        </div>
      )}
      <Field
        label={`Biên bản / Ghi chú${result?.flagged ? " (bắt buộc khi lệch trên 5%)" : ""}`}
      >
        <Textarea
          required={result?.flagged}
          value={form.note}
          onChange={(e) => set("note", e.target.value)}
        />
      </Field>
      <Attachment
        label="Ảnh hoặc PDF phiếu cân"
        value={form.attachment}
        onChange={(file) => set("attachment", file)}
      />
      <Field
        label="Số phiếu cân (không bắt buộc)"
        maxLength={100}
        value={form.ticketNumber}
        onChange={(e) => set("ticketNumber", e.target.value)}
      />
      <div className="form-actions">
        <Button secondary onClick={close}>
          Hủy
        </Button>
        <Button type="submit" disabled={!result}>Lưu và chuyển sang KCS</Button>
      </div>
    </Form>
  );
}
function QualityForm({ order, close }) {
  const { act, state } = useFactory();
  const [form, setForm] = useState({
    purity: "",
    moisture: "",
    contamination: "",
    decision: "accept",
    note: "",
    resolution: "RENEGOTIATE",
  });
  const set = (key, value) => setForm((f) => ({ ...f, [key]: value }));
  return (
    <Form
        onSubmit={async (e) => {
          e.preventDefault();
          if (
          await act(
            "QC",
            { id: order.id, ...form },
            form.decision === "accept"
              ? "KCS đạt. Đã chuyển lô sang chờ quyết toán."
              : "Đã ghi nhận KCS không đạt; hãy liên hệ vựa để thỏa thuận lại.",
          )
        )
          close();
      }}
    >
      <div className="info-box">
        Khối lượng thực cân: <strong>{number(order.weight.net)} kg</strong>. Sau
        khi chốt, phiếu cân và KCS được khóa.
      </div>
      <div className="form-grid">
        {[
          ["purity", "Độ tinh khiết (%)"],
          ["moisture", "Độ ẩm (%)"],
          ["contamination", "Tạp chất (%)"],
        ].map(([key, label]) => (
          <Field
            key={key}
            label={label}
            required
            type="number"
            min="0"
            max="100"
            step=".01"
            value={form[key]}
            onChange={(e) => set(key, e.target.value)}
          />
        ))}
        <Field label="Phẩm cấp (tự động)">
          <input
            readOnly
            value={
              form.purity !== "" && form.contamination !== ""
                ? `Loại ${qualityGrade(form.purity, form.contamination)}`
                : "Nhập độ tinh khiết và tạp chất"
            }
          />
        </Field>
      </div>
      {form.purity !== "" &&
        Number(form.purity) < Number(state.profile.purity) && (
          <div className="info-box warning">
            Độ tinh khiết thấp hơn yêu cầu hồ sơ ({state.profile.purity}%). Cân
            nhắc từ chối hoặc ghi rõ căn cứ nghiệm thu.
          </div>
        )}
      <Field label="Quyết định">
        <Select
          value={form.decision}
          onChange={(e) => set("decision", e.target.value)}
        >
          <option value="accept">Chấp nhận • Chuyển quyết toán</option>
          <option value="reject">Từ chối lô</option>
        </Select>
      </Field>
      {form.decision === "reject" && <p className="info-box">KCS không đạt: nhà máy liên hệ vựa để thỏa thuận lại. Nếu thống nhất mua theo hiện trạng, hãy gửi đề xuất giá sau khi chốt KCS; vựa phải đồng ý trước khi chuyển tiền.</p>}
      <Field
        label={
          form.decision === "reject"
            ? "Lý do từ chối (bắt buộc)"
            : "Ghi chú nghiệm thu"
        }
      >
        <Textarea
          required={form.decision === "reject"}
          value={form.note}
          onChange={(e) => set("note", e.target.value)}
        />
      </Field>
      <div className="form-actions">
        <Button secondary onClick={close}>
          Hủy
        </Button>
        <Button type="submit" danger={form.decision === "reject"}>
          Chốt kết quả KCS
        </Button>
      </div>
    </Form>
  );
}
function SettlementForm({ order, close }) {
  const { act } = useFactory();
  const [price, setPrice] = useState("");
  const [confirmed, setConfirmed] = useState(false);
  let preview;
  try {
    preview = settlement(order.weight.net, Number(price), "NOT_CALCULATED", 0, false);
  } catch {
    /* Price has not been entered. */
  }
  return (
    <Form
        onSubmit={async (e) => {
        e.preventDefault();
        if (!confirmed) return;
        if (await act(
            "SETTLE",
            { id: order.id, price, priceIncludesVat: false, vatTreatment: "NOT_CALCULATED", vatPercentage: 0 },
            "Đã gửi đề xuất; chờ vựa xác nhận giá.",
          )) close();
      }}
    >
      <div className="info-box">
        {order.qc.decision === "reject" ? "Mua theo hiện trạng KCS không đạt" : "KCS đạt"} · Grade {order.qc.grade}. Gửi đề xuất giá để vựa xác nhận trước khi Factory chuyển tiền và gửi chứng từ.
      </div>
      <Field currency
        label="Đơn giá đã thỏa thuận sau KCS (₫/kg)"
        required
        type="number"
        min="1"
        step="1"
        value={price}
        onChange={(e) => setPrice(e.target.value)}
      />
      <p className="muted">Số tiền quyết toán = khối lượng nghiệm thu × đơn giá thỏa thuận. Phần này không cộng VAT.</p>
      {preview && <Financial values={preview} net={order.weight.net} />}
      <label className="checkbox-line">
        <Input
          type="checkbox"
          required
          checked={confirmed}
          onChange={(e) => setConfirmed(e.target.checked)}
        />
        Tôi đã kiểm tra đơn giá và khối lượng; gửi đề xuất để vựa xác nhận.
      </label>
      <div className="form-actions">
        <Button secondary onClick={close}>
          Hủy
        </Button>
        <Button type="submit" disabled={!preview || !confirmed}>
          Gửi đề xuất giá
        </Button>
      </div>
    </Form>
  );
}
function PaymentProofForm({ order, close }) {
  const { act } = useFactory();
  const bank = order.depotBank;
  const [reviewedRevision] = useState(order.paymentAccountRevision);
  const accountChanged = reviewedRevision !== order.paymentAccountRevision;
  const [reference, setReference] = useState(order.payment?.reference || "");
  const [file, setFile] = useState(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [method, setMethod] = useState('BANK_TRANSFER');
  const [confirmed, setConfirmed] = useState(false);
  const [copied, setCopied] = useState('');
  const copy = async (text, label) => {
    try { await navigator.clipboard.writeText(text); setCopied(`Đã sao chép ${label}.`); }
    catch { setCopied('Chưa sao chép được. Bạn có thể chọn và sao chép nội dung bên trên.'); }
  };
  return <Form onSubmit={async (e) => {
    e.preventDefault();
    if ((method === 'BANK_TRANSFER' && (!file || !bank)) || !confirmed || busy || accountChanged) return;
    setBusy(true); setError("");
    try {
      const paymentProofUrl = file ? await uploadFactoryFeeProof(file) : null;
      if (await act("REPORT_PAYMENT", { id: order.id, reference, paymentProofUrl, paymentMethod: method, paymentAccountRevision: reviewedRevision }, "Đã ghi nhận thanh toán; chờ vựa xác nhận tiền thực nhận.")) close();
    } catch (cause) { setError(cause.message); }
    finally { setBusy(false); }
  }}>
    <fieldset disabled={busy}>
    {accountChanged && <p role="alert" className="factory-transfer-warning">Kho vừa đổi thông tin nhận tiền. Đóng và mở lại biểu mẫu để đối chiếu người nhận trước khi thanh toán.</p>}
    <p className="muted">Hai bên tự thanh toán {money(order.payment?.payable)} theo thỏa thuận. RETRACK ghi nhận, không thu hộ tiền hàng mới. Vựa xác nhận sau khi đã nhận đủ tiền.</p>
    {method === 'BANK_TRANSFER' && (bank ? <div className="factory-transfer-account">
      <strong>Chuyển khoản cho {order.depotName}</strong>
      <p>{bank.source === 'MANUAL' ? 'Do kho cung cấp — chưa được Admin xác minh.' : 'Tài khoản đã được Admin duyệt khi kho chốt thông tin nhận tiền.'}</p>
      <dl>
        <div><dt>Ngân hàng</dt><dd>{bank.bankName}</dd></div>
        <div><dt>Số tài khoản</dt><dd>{bank.accountNumber}</dd></div>
        <div><dt>Chủ tài khoản</dt><dd>{bank.accountName}</dd></div>
        <div><dt>Số tiền</dt><dd>{money(order.payment?.payable)}</dd></div>
        <div><dt>Nội dung gợi ý</dt><dd>Thanh toan lo {order.id}</dd></div>
      </dl>
      <div className="form-actions"><Button type="button" secondary onClick={() => copy(bank.accountNumber, 'số tài khoản')}>Sao chép số tài khoản</Button><Button type="button" secondary onClick={() => copy(`Thanh toan lo ${order.id}`, 'nội dung chuyển khoản')}>Sao chép nội dung</Button></div>
      {copied && <p role="status">{copied}</p>}
      <p>Đối chiếu đúng người nhận trên ứng dụng ngân hàng trước khi chuyển. Chỉ gửi chứng từ sau khi đã chuyển tiền.</p>
    </div> : <p role="status" className="factory-transfer-warning">Kho chưa chốt tài khoản chuyển khoản cho lô. Liên hệ kho bổ sung hoặc dùng hình thức thanh toán đã thống nhất.</p>)}
    {order.paymentAccountNote && <p className="info-box">Ghi chú nhận tiền: {order.paymentAccountNote}</p>}
    <Field label="Hình thức đã thanh toán"><Select value={method} onChange={e => { setMethod(e.target.value); setConfirmed(false); }}>{Object.entries(paymentMethods).map(([key, label]) => <option key={key} value={key}>{label}</option>)}</Select></Field>
    <Field label="Mã giao dịch / căn cứ giao tiền" required value={reference} maxLength={200} onChange={(e) => setReference(e.target.value)} />
    <Field label={method === 'BANK_TRANSFER' ? 'Chứng từ chuyển khoản (PDF, JPG, PNG; tối đa 700 KB)' : 'Biên nhận giao tiền (tùy chọn)'} required={method === 'BANK_TRANSFER'}>
      <Input type="file" required={method === 'BANK_TRANSFER'} accept=".pdf,.jpg,.jpeg,.png" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
    </Field>
    <label className="check-line"><Input type="checkbox" checked={confirmed} onChange={e => setConfirmed(e.target.checked)} />Tôi đã trả đủ số tiền theo thỏa thuận và chịu trách nhiệm về xác nhận này.</label>
    {error && <p role="alert" className="text-error">{error}</p>}
    <div className="form-actions"><Button secondary onClick={close}>Hủy</Button><Button type="submit" disabled={method === 'BANK_TRANSFER' && (!file || !bank) || !confirmed || busy || accountChanged}>{busy ? "Đang gửi…" : "Xác nhận đã trả tiền"}</Button></div>
    </fieldset>
  </Form>;
}
function RatingForm({ order, close }) {
  const { act } = useFactory();
  const [form, setForm] = useState({
    stars: "5",
    comment: "",
    partnership: "UNCHANGED",
  });
  return (
    <Form
        onSubmit={async (e) => {
          e.preventDefault();
          if (
          await act(
            "RATE",
            { id: order.id, ...form },
            form.partnership === "UNCHANGED"
              ? "Đã lưu đánh giá lô hàng."
              : "Đã lưu đánh giá và quyết định không hợp tác.",
          )
        )
          close();
      }}
    >
      <p>
        Đánh giá gắn với đơn <strong>{order.id}</strong> đã quyết toán.
      </p>
      <Field label="Chất lượng lô hàng">
        <div className="factory-rating-stars" role="group" aria-label="Chất lượng lô hàng">
          {[1, 2, 3, 4, 5].map((n) => (
            <button
              key={n}
              type="button"
              aria-label={`${n} sao`}
              aria-pressed={Number(form.stars) === n}
              onClick={() => setForm({ ...form, stars: String(n) })}
              className={n <= Number(form.stars) ? "selected" : ""}
            >
              ★
            </button>
          ))}
        </div>
      </Field>
      <Field label="Nhận xét">
        <Textarea
          value={form.comment}
          onChange={(e) => setForm({ ...form, comment: e.target.value })}
          placeholder="Nhận xét về chất lượng lô hàng và trải nghiệm hợp tác (tùy chọn)..."
          rows={3}
        />
      </Field>
      <Field label="Quyết định sau đánh giá">
        <Select
          value={form.partnership}
          onChange={(e) => setForm({ ...form, partnership: e.target.value })}
        >
          <option value="UNCHANGED">Chưa quyết định</option>
          <option value="DECLINED">Không hợp tác lâu dài</option>
        </Select>
      </Field>
      <p className="muted">
        Muốn hợp tác lâu dài, vào mục Vựa đối tác để lập hợp đồng điện tử và chờ
        chủ vựa ký. Không hợp tác thì mỗi lô tiếp theo phải được duyệt lại.
      </p>
      <div className="form-actions">
        <Button secondary onClick={close}>
          Hủy
        </Button>
        <Button type="submit">Lưu đánh giá</Button>
      </div>
    </Form>
  );
}
