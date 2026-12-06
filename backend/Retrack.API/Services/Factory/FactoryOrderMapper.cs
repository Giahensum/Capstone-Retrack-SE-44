using Retrack.API.DTOs.Factory;
using Retrack.API.Models;
using Retrack.API.Services.Depot;

namespace Retrack.API.Services.Factory;

public static class FactoryOrderMapper
{
    public static string Status(InventoryBatch batch) => batch.Status switch
    {
        "PENDING_APPROVAL" or "PENDING_FACTORY" => "PENDING_APPROVAL",
        "TRANSPORT_READY" or "ACCEPTED" => batch.TransportJob?.Status switch
        {
            "PICKED_UP" or "IN_TRANSIT" or "ON_THE_WAY" => "IN_TRANSIT",
            "DELIVERED" => "DELIVERED",
            _ => "ACCEPTED"
        },
        "READY_FOR_PICKUP" => batch.TransportJob?.Status switch
        {
            "PICKED_UP" or "IN_TRANSIT" or "ON_THE_WAY" or "IN_PROGRESS" => "IN_TRANSIT",
            "DELIVERED" => "DELIVERED",
            _ => "ACCEPTED"
        },
        "IN_PROGRESS" or "IN_TRANSIT" => batch.TransportJob?.Status == "DELIVERED" ? "DELIVERED" : "IN_TRANSIT",
        "RECEIVED" => "RECEIVED",
        "WEIGHED" => "WEIGHED",
        "VERIFIED" => "VERIFIED",
        "PAID" => "PAID",
        "COMPLETED" => string.IsNullOrWhiteSpace(batch.QualityCheck?.PaymentProofUrl) ? "SETTLEMENT_RECORDED" : "PAYMENT_REPORTED",
        "REJECTED" or "CANCELLED" => "REJECTED",
        _ => batch.Status
    };

    public static OrderResponse Map(InventoryBatch batch)
    {
        var qc = batch.QualityCheck;
        var transport = batch.TransportJob;
        var status = Status(batch);
        var invoiceStatus = qc?.InvoiceStatus;
        var paymentVisible = status is "SETTLEMENT_ACCEPTED" or "SETTLEMENT_RECORDED" or "PAYMENT_REPORTED" or "PAID";
        var account = paymentVisible ? BatchPaymentAccounts.Read(batch.PaymentAccountJson) : null;
        return new OrderResponse
        {
            Id = batch.Id,
            BatchId = batch.Id,
            BatchCode = batch.Code ?? batch.Id.ToString("N")[..8].ToUpperInvariant(),
            MaterialType = batch.MaterialType,
            EstimatedWeightKg = batch.DeclaredWeightKg,
            ActualWeightKg = batch.ActualWeightKg,
            DepotId = batch.DepotId,
            DepotName = batch.Depot.Name,
            DepotAddress = batch.Depot.Address,
            DepotPhone = batch.Depot.Owner?.Phone,
            DepotBank = account != null
                ? account.Mode == "DIRECT" ? null : new(account.BankName!, account.AccountNumber!, account.AccountName!, account.Mode)
                : paymentVisible
                && batch.Depot.Owner is { IsActive: true, BankStatus: "VERIFIED" } owner
                && !string.IsNullOrWhiteSpace(owner.BankName)
                && !string.IsNullOrWhiteSpace(owner.BankAccountNumber)
                && !string.IsNullOrWhiteSpace(owner.BankAccountName)
                    ? new(owner.BankName, owner.BankAccountNumber, owner.BankAccountName)
                    : null,
            PaymentAccountRevision = account?.Revision,
            PaymentAccountNote = account?.Note,
            AgreedPrice = qc?.AgreedPricePerKg ?? 0,
            TotalAmount = qc?.GrossAmount,
            VatTreatment = qc?.VatTreatment,
            VatPercentage = qc?.VatPercentage,
            VatAmount = qc?.VatAmount,
            InvoiceTotalAmount = qc?.InvoiceTotalAmount,
            PriceIncludesVat = qc?.PriceIncludesVat ?? false,
            InvoiceDate = qc?.InvoiceDate,
            SellerTaxCode = qc?.SellerTaxCode,
            VatLegalBasis = qc?.VatLegalBasis,
            Status = status,
            ReceivedAt = batch.FactoryReceivedAt,
            DecidedAt = batch.FactoryDecidedAt,
            RejectionReason = batch.RejectionReason,
            SettledAt = batch.SettledAt,
            NetPayableAmount = qc?.NetAmount,
            PaymentReference = batch.PaymentReference,
            PaymentProofUrl = qc?.PaymentProofUrl,
            PaymentMethod = batch.PaymentMethod,
            DepotPaymentConfirmedAt = batch.DepotPaymentConfirmedAt,
            SettlementWorkflowVersion = batch.SettlementWorkflowVersion,
            SettlementRevision = batch.SettlementRevision,
            SettlementProposedAt = batch.SettlementProposedAt,
            SettlementApprovedAt = batch.SettlementApprovedAt,
            SettlementDecisionReason = batch.SettlementDecisionReason,
            Return = new(batch.ReturnHandedOverAt, batch.ReturnHandoverProofUrl, batch.ReturnHandoverReference, batch.ReturnHandoverNote, batch.ReturnReceivedAt, batch.ReturnReceiptReference, batch.ReturnReceiptNote),
            CreatedAt = batch.CreatedAt,
            Transport = transport == null ? null : new OrderTransportResponse
            {
                Status = transport.Status,
                DriverId = transport.DriverId
            },
            WeightVerification = qc == null ? null : new OrderWeightVerificationResponse
            {
                DepotWeightKg = batch.DeclaredWeightKg,
                FactoryWeightKg = qc.ActualWeightKg,
                DifferencePercentage = qc.DifferencePercentage ?? 0,
                IsVerified = qc.IsAccepted,
                PurityPercent = qc.PurityPercent,
                MoisturePercent = qc.MoisturePercent,
                ContaminationPercent = qc.ContaminationPercent,
                Grade = qc.Grade == "PENDING" ? null : qc.Grade,
                QualityNote = qc.QualityNote,
                Note = qc.QualityNote, Resolution = qc.Resolution
            },
            WeightTicket = qc == null ? null : new OrderWeightTicketResponse
            {
                TicketNumber = qc.TicketNumber,
                GrossWeightKg = qc.GrossWeightKg,
                TareWeightKg = qc.TareWeightKg,
                NetWeightKg = qc.ActualWeightKg,
                TicketImageUrl = qc.TicketImageUrl
            },
            Invoice = qc?.InvoiceFileUrl == null ? null : new OrderInvoiceResponse
            {
                InvoiceNumber = qc.InvoiceNumber,
                InvoiceFileUrl = qc.InvoiceFileUrl,
                Status = invoiceStatus
            }
        };
    }
}
