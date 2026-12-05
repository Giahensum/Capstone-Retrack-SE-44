using System.ComponentModel.DataAnnotations;

namespace Retrack.API.DTOs.Depot;

public sealed class BatchPaymentAccountInput
{
    public string Mode { get; set; } = "DIRECT";
    [StringLength(100)] public string? BankName { get; set; }
    [StringLength(20)] public string? AccountNumber { get; set; }
    [StringLength(100)] public string? AccountName { get; set; }
    [StringLength(500)] public string? Note { get; set; }
}
public sealed class UpdateBatchPaymentAccountRequest
{
    [Range(0, int.MaxValue)] public int ExpectedRevision { get; set; }
    [Required] public BatchPaymentAccountInput Account { get; set; } = new();
}
// Bản chụp theo lô, không thay tài khoản hoàn tiền gói của chủ kho.
public sealed record BatchPaymentAccountDto(string Mode, string? BankName, string? AccountNumber,
    string? AccountName, string? Note, int Revision, DateTime ConfirmedAt);
public sealed record BatchPaymentAccountOptions(BatchPaymentAccountDto? Current,
    BatchPaymentAccountDto? VerifiedProfile, bool CanEdit);
