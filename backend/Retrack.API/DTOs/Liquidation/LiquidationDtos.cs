using System.ComponentModel.DataAnnotations;

namespace Retrack.API.DTOs.Liquidation;

public record LiquidationConsentInput(bool Accepted);
public record LiquidationPaymentInput([Required, StringLength(255)] string Reference);
