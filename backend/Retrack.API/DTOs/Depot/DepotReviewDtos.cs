using Retrack.API.DTOs;

namespace Retrack.API.DTOs.Depot;

public sealed class DepotReviewQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public string? Source { get; set; }
    public int? Rating { get; set; }
}

public sealed record DepotReviewItemDto(
    Guid Id,
    string Source,
    int Rating,
    string? Comment,
    string ReviewerName,
    string? ReferenceCode,
    Guid ReferenceId,
    DateTime CreatedAt);

public sealed record DepotReviewSummaryDto(
    int TotalCount,
    decimal AverageRating,
    int SellerCount,
    decimal SellerAverageRating,
    int FactoryCount,
    decimal FactoryAverageRating);

public sealed record DepotReviewListDto(
    DepotReviewSummaryDto Summary,
    PagedResult<DepotReviewItemDto> Reviews);
