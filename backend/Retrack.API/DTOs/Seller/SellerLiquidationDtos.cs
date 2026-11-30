using System.ComponentModel.DataAnnotations;

namespace Retrack.API.DTOs.Seller;

public class CancelLiquidationLotDto
{
    [Required, StringLength(1000, MinimumLength = 5)] public string Reason { get; set; } = "";
}
