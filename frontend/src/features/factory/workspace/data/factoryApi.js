import api from "@/lib/axios";
import { demandDeadlineDay, demandDeadlineIso } from "@/lib/demandDeadline";

export async function request(path, { method = "GET", body } = {}) {
  try {
    const response = await api.request({
      url: path.replace(/^\/api/, ""),
      method,
      ...(body !== undefined ? { data: body } : {}),
    });
    if (response.data?.success === false) throw new Error(response.data.message);
    return response.data?.data;
  } catch (error) {
    const validation = Object.values(error.response?.data?.errors || {}).flat().join(" ");
    throw new Error(error.response?.data?.message || validation || error.message || "Không kết nối được máy chủ.");
  }
}

async function attachmentUrl(attachment) {
  if (!attachment) return null;
  if (!attachment.file) return attachment.data || null;
  const form = new FormData();
  form.append("file", attachment.file);
  try {
    const response = await api.post("/factory/attachments/upload", form, { headers: { "Content-Type": "multipart/form-data" } });
    return response.data.data.url;
  } catch (error) {
    throw new Error(error.response?.data?.message || "Không tải được tệp đính kèm.");
  }
}

export async function uploadFactoryFeeProof(file) {
  const form = new FormData();
  form.append("file", file);
  try {
    const response = await api.post("/factory/attachments/upload", form, { headers: { "Content-Type": undefined } });
    return response.data.data.url;
  } catch (error) {
    throw new Error(error.response?.data?.message || "Không tải được chứng từ.");
  }
}

export async function downloadFactoryAttachment(url, name = "chung-tu") {
  if (!url) return;
  if (!url.startsWith("/api/factory/attachments/")) {
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = name;
    anchor.rel = "noopener noreferrer";
    anchor.click();
    return;
  }
  const response = await api.get(url.replace(/^\/api/, ""), { responseType: "blob" });
  const objectUrl = URL.createObjectURL(response.data);
  const anchor = document.createElement("a");
  anchor.href = objectUrl;
  anchor.download = name;
  anchor.click();
  setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
}

const dateOnly = (value) => value?.slice(0, 10) || "";

function mapProfile(profile) {
  const accepted = profile.acceptedMaterials || [];
  return {
    id: profile.id,
    companyName: profile.companyName || "",
    taxCode: profile.taxCode || "",
    address: profile.address || "",
    provinceCode: profile.provinceCode ?? "",
    industrialZone: profile.industrialZone || "",
    phone: profile.contactPhone || profile.user?.phone || "",
    capacity: profile.capacityKgPerMonth || 0,
    purity: profile.minimumPurityPercent || 0,
    rating: profile.rating ?? 0,
    verificationStatus: profile.verificationStatus || "UNVERIFIED",
    verificationReason: profile.verificationReason || "",
    verificationSubmittedAt: profile.verificationSubmittedAt || null,
    createdAt: dateOnly(profile.createdAt),
    ownerName: profile.user?.fullName || "",
    ownerEmail: profile.user?.email || "",
    ownerPhone: profile.user?.phone || "",
    latitude: profile.latitude ?? "",
    longitude: profile.longitude ?? "",
    materials: accepted,
    primaryMaterial: accepted[0] || "PET",
    businessLicense: profile.businessLicenseUrl
      ? { name: "Giấy phép kinh doanh", data: profile.businessLicenseUrl }
      : null,
    environmentLicense: profile.environmentalLicenseUrl
      ? { name: "Giấy phép môi trường", data: profile.environmentalLicenseUrl }
      : null,
  };
}

export function mapDemand(demand) {
  return {
    id: demand.id,
    material: demand.materialType,
    kg: demand.quantityKg,
    minPrice: demand.minPricePerKg ?? 0,
    maxPrice: demand.maxPricePerKg ?? 0,
    deadline: demandDeadlineDay(demand.deadline),
    note: demand.note || "",
    active: demand.isActive,
  };
}

export function mapOrder(order) {
  const ticket = order.weightTicket;
  const verification = order.weightVerification;
  const net = verification?.factoryWeightKg || ticket?.netWeightKg || 0;
  const invoice = order.invoice;
  const transportStatus = order.transport?.status;
  const apiStatus = order.status === "COMPLETED" ? "SETTLEMENT_RECORDED" : order.status;
  const status = ["ACCEPTED", "IN_TRANSIT"].includes(apiStatus) && transportStatus === "DELIVERED"
    ? "DELIVERED"
    : ["ACCEPTED", "IN_TRANSIT"].includes(apiStatus) && ["PICKED_UP", "ON_THE_WAY", "IN_PROGRESS"].includes(transportStatus)
      ? "IN_TRANSIT"
      : apiStatus;
  const normalizedStatus = status === "CANCELLED" ? "REJECTED" : status;
  // Chỉ dùng timestamp thực có trong API, không gán giờ tạo lô cho các bước chưa xảy ra.
  const history = [
    { label: "Tạo lô", at: order.createdAt },
    { status: "RECEIVED", at: order.receivedAt },
    verification?.grade && verification.grade !== "PENDING" ? { status: verification.isVerified ? "VERIFIED" : "REJECTED", at: order.decidedAt } : null,
    { status: "SETTLEMENT_PENDING", at: order.settlementProposedAt },
    { status: "SETTLEMENT_ACCEPTED", at: order.settlementApprovedAt },
    { status: "PAID", at: order.depotPaymentConfirmedAt },
    { status: "RETURNING", at: order.return?.handedOverAt },
    { status: "RETURNED", at: order.return?.receivedAt },
  ].filter(entry => entry?.at).sort((a,b)=>new Date(a.at)-new Date(b.at));
  return {
    id: order.id,
    batchId: order.batchCode || order.batchId,
    return: order.return || null,
    settlementWorkflowVersion: order.settlementWorkflowVersion || 0,
    settlementRevision: order.settlementRevision || 0,
    settlementDecisionReason: order.settlementDecisionReason || "",
    depotId: order.depotId,
    material: order.materialType,
    kg: order.estimatedWeightKg,
    status: normalizedStatus,
    createdAt: order.createdAt,
    receivedAt: order.receivedAt,
    transport: order.transport,
    rejectionReason: order.rejectionReason,
    history,
    weight: verification || ticket ? {
      gross: ticket?.grossWeightKg || net,
      tare: ticket?.tareWeightKg || 0,
      net,
      difference: verification?.differencePercentage || 0,
      flagged: Math.abs(verification?.differencePercentage || 0) > 5,
      note: verification?.note || "",
      ticketNumber: ticket?.ticketNumber || "",
      attachment: ticket?.ticketImageUrl ? { name: ticket.ticketNumber || "Phiếu cân", data: ticket.ticketImageUrl } : null,
    } : null,
    qc: verification?.grade ? {
      purity: verification.purityPercent,
      moisture: verification.moisturePercent,
      contamination: verification.contaminationPercent,
      grade: verification.grade,
      decision: verification.isVerified ? "accept" : "reject",
      note: verification.qualityNote || order.rejectionReason || "",
      resolution: verification.resolution === "RENEGOTIATE" || verification.qualityNote?.startsWith("RENEGOTIATE:") ? "RENEGOTIATE" : "RETURN",
    } : null,
    payment: order.settledAt || order.settlementProposedAt ? {
      price: order.agreedPrice,
      total: order.totalAmount || net * order.agreedPrice,
      vatTreatment: order.vatTreatment || "NOT_APPLICABLE",
      vatPercentage: order.vatPercentage || 0,
      priceIncludesVat: order.priceIncludesVat || false,
      vat: order.vatAmount || 0,
      invoiceTotal: order.invoiceTotalAmount || order.totalAmount || net * order.agreedPrice,
      payable: order.netPayableAmount || 0,
      reference: order.paymentReference || "",
      method: order.paymentMethod || 'BANK_TRANSFER',
      proofUrl: order.paymentProofUrl || "",
      confirmedAt: order.depotPaymentConfirmedAt || null,
      at: order.settledAt || order.settlementProposedAt,
    } : null,
    invoice: invoice?.invoiceFileUrl ? {
      name: invoice.invoiceNumber || "Hóa đơn",
      data: invoice.invoiceFileUrl,
      invoiceNumber: invoice.invoiceNumber,
      status: invoice.status,
    } : null,
    rating: order.rating?.rating ? { stars: order.rating.rating, comment: order.rating.comment || "" } : null,
    depotName: order.depotName,
    depotPhone: order.depotPhone,
    depotAddress: order.depotAddress,
    depotBank: order.depotBank || null,
    paymentAccountRevision: order.paymentAccountRevision,
    paymentAccountNote: order.paymentAccountNote,
  };
}

export async function loadFactoryState() {
  const [profileResult, dashboard] = await Promise.all([
    request("/api/factory/profile"),
    request("/api/factory/dashboard"),
  ]);
  return {
    version: 3,
    profile: mapProfile(profileResult),
    dashboard,
  };
}

export async function loadFactoryPrices() {
  const pricesResult = await request("/api/factory/marketplace/prices");
  return pricesResult.map((price) => ({
    material: price.materialType,
    price: price.pricePerKg,
    date: dateOnly(price.effectiveDate),
    source: price.source || "",
  }));
}

export async function performFactoryAction(type, payload) {
  const id = encodeURIComponent(payload.id || "");
  switch (type) {
    case "SUBMIT_VERIFICATION":
      return request("/api/factory/verification/submit", { method: "POST" });
    case "PROFILE":
      {
      const businessLicenseUrl = await attachmentUrl(payload.businessLicense);
      const environmentalLicenseUrl = await attachmentUrl(payload.environmentLicense);
      const acceptedMaterials = [payload.primaryMaterial, ...payload.materials]
        .filter((material, index, values) => material && values.indexOf(material) === index);
      return request("/api/factory/profile", { method: "PUT", body: {
        companyName: payload.companyName,
        taxCode: payload.taxCode,
        address: payload.address,
        provinceCode: payload.provinceCode === "" || payload.provinceCode == null ? null : Number(payload.provinceCode),
        industrialZone: payload.industrialZone,
        contactPhone: payload.phone,
        latitude: payload.latitude === "" ? null : Number(payload.latitude),
        longitude: payload.longitude === "" ? null : Number(payload.longitude),
        capacityKgPerMonth: Number(payload.capacity),
        minimumPurityPercent: Number(payload.purity),
        acceptedMaterials,
        businessLicenseUrl,
        environmentalLicenseUrl,
      } });
      }
    case "SAVE_DEMAND":
      return request(`/api/factory/demands${payload.id ? `/${id}` : ""}`, {
        method: payload.id ? "PUT" : "POST",
        body: {
          materialType: payload.material,
          quantityKg: Number(payload.kg),
          minPricePerKg: Number(payload.minPrice),
          maxPricePerKg: Number(payload.maxPrice),
          deadline: payload.deadline ? demandDeadlineIso(payload.deadline) : null,
          isActive: payload.active,
          note: payload.note,
        },
      });
  case "TOGGLE_DEMAND":
      return request(`/api/factory/demands/${id}/status`, { method: "PATCH", body: { isActive: payload.isActive } });
    case "DELETE_DEMAND":
      return request(`/api/factory/demands/${id}`, { method: "DELETE" });
    case "ACCEPT_BATCH":
      return request(`/api/factory/marketplace/batches/${id}/accept`, { method: "POST", body: { agreedPricePerKg: 0 } });
    case "REJECT_OFFER":
      return request(`/api/factory/marketplace/offers/${id}/reject`, { method: "POST", body: { reason: payload.reason } });
    case "RECEIVE":
      return request(`/api/factory/orders/${id}/receive`, { method: "POST", body: {} });
    case "WEIGH":
      {
      const ticketImageUrl = await attachmentUrl(payload.attachment);
      return request(`/api/factory/qc/orders/${id}/weigh`, { method: "POST", body: {
        grossWeightKg: Number(payload.gross),
        tareWeightKg: Number(payload.tare),
        ticketNumber: payload.ticketNumber || null,
        ticketImageUrl,
        note: payload.note,
      } });
      }
    case "QC":
      return request(`/api/factory/qc/orders/${id}/quality`, { method: "POST", body: {
        accept: payload.decision === "accept",
        purityPercent: Number(payload.purity),
        moisturePercent: Number(payload.moisture),
        contaminationPercent: Number(payload.contamination),
        grade: payload.grade,
        note: payload.note,
        resolution: payload.decision === "reject" ? payload.resolution : null,
      } });
    case "SETTLE":
      return request(`/api/factory/orders/${id}/settle`, { method: "POST", body: {
        agreedPricePerKg: Number(payload.price),
        vatTreatment: payload.vatTreatment,
        vatPercentage: Number(payload.vatPercentage),
        priceIncludesVat: payload.priceIncludesVat,
        invoiceNumber: payload.invoiceNumber || null,
        invoiceDate: payload.invoiceDate || null,
        sellerTaxCode: payload.sellerTaxCode || null,
        vatLegalBasis: payload.vatLegalBasis || null,
        paymentReference: payload.reference,
        paymentProofUrl: payload.paymentProofUrl,
      } });
    case "QUALITY_RESOLUTION":
      return request(`/api/factory/orders/${id}/quality-resolution`,{method:"POST",body:{resolution:payload.resolution,note:payload.note}});
    case "RETURN_HANDOVER":
      return request(`/api/factory/orders/${id}/return-handover`,{method:"POST",body:{reference:payload.reference,proofUrl:payload.proofUrl,note:payload.note}});
    case "REPORT_PAYMENT":
      return request(`/api/factory/orders/${id}/payment-proof`, { method: "POST", body: {
        paymentReference: payload.reference,
        paymentProofUrl: payload.paymentProofUrl,
        paymentMethod: payload.paymentMethod || 'BANK_TRANSFER',
        paymentAccountRevision: payload.paymentAccountRevision,
      } });
    case "INVOICE":
      {
      const invoiceFileUrl = await attachmentUrl(payload.file);
      return request(`/api/factory/orders/${id}/invoice`, { method: "PUT", body: {
        invoiceNumber: payload.file.invoiceNumber || payload.file.name,
        invoiceFileUrl,
      } });
      }
    case "RATE":
      return request(`/api/factory/partners/orders/${id}/rating`, { method: "POST", body: {
        rating: Number(payload.stars),
        comment: payload.comment,
        blockPartner: false,
        partnershipStatus: payload.partnership === "UNCHANGED" ? null : payload.partnership,
      } });
    case "PARTNER_STATUS":
      return request(`/api/factory/partners/${encodeURIComponent(payload.id)}/status`, { method: "PUT", body: { status: payload.status } });
    case "PROPOSE_CONTRACT":
      return request(`/api/factory/partners/${encodeURIComponent(payload.id)}/contract`, { method: "POST", body: {
        terms: payload.terms,
        validMonths: Number(payload.validMonths),
        confirmElectronicSignature: payload.confirmElectronicSignature,
      } });
    case "REQUEST_CONTRACT_TERMINATION":
      return request(`/api/factory/partners/${encodeURIComponent(payload.id)}/contract/termination`, { method: "POST", body: { reason: payload.reason } });
    case "DECIDE_CONTRACT_TERMINATION":
      return request(`/api/factory/partners/${encodeURIComponent(payload.id)}/contract/termination/decision`, { method: "POST", body: { decision: payload.decision } });
    case "SIMULATE_TRANSPORT":
      throw new Error("Trạng thái vận chuyển do luồng tài xế cập nhật; Factory không thể tự mô phỏng trên dữ liệu máy chủ.");
    default:
      throw new Error("Thao tác này chưa được nối với API.");
  }
}
