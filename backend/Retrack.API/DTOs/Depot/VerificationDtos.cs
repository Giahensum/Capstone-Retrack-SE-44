namespace Retrack.API.DTOs.Depot;

public sealed class CreateDepotDto
{
    public Guid OperationId { get; set; }
    public UpdateDepotProfileDto Profile { get; set; } = new();
}
public record VerificationFileDto(Guid Id, string Name, string ContentType, int Size, string Kind = "LEGACY",
    string ScanStatus = "NOT_SCANNED", DateTime? ScannedAt = null);
public record VerificationSubmissionDto(Guid Id, Guid DepotId, string DepotName, string Status, string Note,
    DateTime SubmittedAt, DateTime? ReviewedAt, string? ReviewReason, List<VerificationFileDto> Files, string DepotAddress, string? TaxCode,
    // Chỉ điền cho hàng đợi của Admin; phía Chủ kho luôn nhận null.
    string? ReviewedByName = null, string? OwnerName = null, string? ContactPhone = null);
public record VerificationReviewDto(bool Approve, string Reason);
public record VerificationScanPolicy(bool AcceptsUploads, string Mode, string Message);
