using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Repositories.Interfaces;
namespace Retrack.API.Repositories;

public sealed class DepotOwnerRepository(AppDbContext db) : IDepotOwnerRepository
{
    public Task<bool> IsActiveOwnerAsync(Guid ownerId) => db.Users.AnyAsync(u => u.Id == ownerId && u.IsActive && u.Role == "DEPOT_OWNER");
    public Task<bool> OwnsAsync(Guid ownerId, Guid depotId) => db.Depots.AnyAsync(d => d.Id == depotId && d.OwnerId == ownerId);
    public Task<List<DepotSummaryDto>> ListAsync(Guid ownerId) => db.Depots.AsNoTracking().Where(d => d.OwnerId == ownerId)
        .OrderBy(d => d.Name).ThenBy(d => d.Id).Select(d => new DepotSummaryDto(d.Id, d.Name)).ToListAsync();
    public Task<Models.Depot> FindAsync(Guid depotId) => db.Depots.SingleAsync(d => d.Id == depotId);
    public async Task<IDepotTransaction> LockProfileAsync(Guid id)
    {
        var transaction = await new DepotUnitOfWork(db).BeginAsync();
        if (db.Database.IsNpgsql())
        {
            var depot = await db.Depots.FromSqlInterpolated($"SELECT * FROM depots WHERE id = {id} FOR UPDATE").SingleAsync();
            await db.Entry(depot).ReloadAsync();
        }
        return transaction;
    }
    public async Task SaveAsync() => await db.SaveChangesAsync();
    public async Task<DepotProfileDto> ProfileAsync(Guid depotId)
    {
        return await db.Depots.AsNoTracking().Where(d => d.Id == depotId).Select(d => new DepotProfileDto(d.Id,
            d.Name, d.Address, d.TaxCode, d.ContactPhone, d.Description, d.Latitude, d.Longitude, d.Rating, d.Owner.Email, d.VerificationStatus)).SingleAsync();
    }
    public async Task<PagedResult<FactoryPartnerDto>> FactoriesAsync(Guid depotId, FactorySearchQuery query)
    {
        var now = DateTime.UtcNow;
        var source = db.Factories.AsNoTracking().Where(f => f.Owner != null && f.Owner.IsActive);
        if (query.FactoryId.HasValue) source = source.Where(f => f.Id == query.FactoryId.Value);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            source = source.Where(f => f.Name.ToLower().Contains(search));
        }
        if (!string.IsNullOrWhiteSpace(query.MaterialType))
        {
            var materialCode = Retrack.API.Services.Shared.MaterialCatalog.RequireCode(query.MaterialType);
            var acceptedValues = Retrack.API.Services.Shared.MaterialCatalog.Values(materialCode);
            // CSV vật liệu chấp nhận có dữ liệu cũ dưới dạng mã hoặc nhãn tiếng Việt.
            var matchingSources = acceptedValues.Select(value =>
            {
                var normalizedValue = value.Replace(" ", "");
                return source.Where(f => f.AcceptedMaterialsCsv != "" &&
                    EF.Functions.ILike("," + f.AcceptedMaterialsCsv.Replace(" ", "") + ",", $"%,{normalizedValue},%"));
            });
            source = matchingSources.Aggregate(Queryable.Union);
        }
        if (!string.IsNullOrEmpty(query.Status))
        {
            source = source.Where(f =>
                query.Status == "PENDING" && !db.FactoryDepotPartnerships.Any(p => p.DepotId == depotId && p.FactoryId == f.Id) ||
                db.FactoryDepotPartnerships.Any(p => p.DepotId == depotId && p.FactoryId == f.Id && (p.Status == "BLOCKED" || p.BlockedByDepot || p.BlockedByFactory ? "BLOCKED" : p.Status) == query.Status));
        }
        var depot = await db.Depots.AsNoTracking().Where(d => d.Id == depotId)
            .Select(d => new { d.Latitude, d.Longitude }).SingleAsync();
        if ((query.MaxDistanceKm.HasValue || query.NearestFirst) && (!depot.Latitude.HasValue || !depot.Longitude.HasValue))
            throw new ArgumentException("Cần cập nhật tọa độ kho trước khi lọc khoảng cách.");
        var latitude = depot.Latitude.HasValue ? (double)depot.Latitude.Value * Math.PI / 180.0 : 0;
        var longitude = depot.Longitude.HasValue ? (double)depot.Longitude.Value : 0;
        // Khoảng cách đường chim bay chỉ để gợi ý; tính trong SQL trước khi phân trang.
        var withDistance = source.Select(f => new {
            Factory = f,
            DistanceKm = depot.Latitude.HasValue && depot.Longitude.HasValue && f.Latitude.HasValue && f.Longitude.HasValue
                ? (double?)(6371.0088 * Math.Acos(Math.Min(1.0, Math.Max(-1.0,
                    Math.Sin(latitude) * Math.Sin((double)f.Latitude!.Value * Math.PI / 180.0) +
                    Math.Cos(latitude) * Math.Cos((double)f.Latitude!.Value * Math.PI / 180.0) *
                    Math.Cos(((double)f.Longitude!.Value - longitude) * Math.PI / 180.0)))))
                : null
        });
        if (query.MaxDistanceKm.HasValue)
            withDistance = withDistance.Where(x => x.DistanceKm <= query.MaxDistanceKm.Value);
        var ordered = query.NearestFirst
            ? withDistance.OrderBy(x => x.DistanceKm == null).ThenBy(x => x.DistanceKm).ThenBy(x => x.Factory.Name).ThenBy(x => x.Factory.Id)
            : withDistance.OrderBy(x => x.Factory.Name).ThenBy(x => x.Factory.Id);
        return await DepotRepositoryPage.ReadAsync(ordered.Select(x => new FactoryPartnerDto(x.Factory.Id,
            x.Factory.Name, x.Factory.Address, x.Factory.Rating,
            db.FactoryDepotPartnerships.Where(p => p.DepotId == depotId && p.FactoryId == x.Factory.Id)
                .Select(p => p.Status == "BLOCKED" || p.BlockedByDepot || p.BlockedByFactory ? "BLOCKED" : p.Status).FirstOrDefault(),
            x.Factory.AcceptedMaterialsCsv, x.DistanceKm,
            db.FactoryDepotPartnerships.Any(p => p.DepotId == depotId && p.FactoryId == x.Factory.Id &&
                p.Status == "APPROVED" && !p.BlockedByDepot && !p.BlockedByFactory &&
                ((p.ContractStatus == null || p.ContractStatus == "") && (p.ContractCode == null || p.ContractCode == "") &&
                    p.ContractEffectiveAt == null && p.ContractExpiresAt == null ||
                 p.ContractStatus == "ACTIVE" && (p.ContractEffectiveAt == null || p.ContractEffectiveAt <= now) &&
                    (p.ContractExpiresAt == null || p.ContractExpiresAt > now))))), query);
    }
    public async Task<PagedResult<DemandDto>> DemandsAsync(Guid depotId, DepotQuery query, DateTime now)
    {
        var source = db.FactoryDemands.AsNoTracking().Where(d => d.IsActive && d.Deadline >= now && d.Factory.Owner != null && d.Factory.Owner.IsActive);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            var materials = Retrack.API.Services.Shared.MaterialCatalog.SearchValues(search);
            source = source.Where(d => materials.Contains(d.MaterialType) || d.MaterialType.ToLower().Contains(search) || d.Factory.Name.ToLower().Contains(search));
        }
        return await DepotRepositoryPage.ReadAsync(source.OrderBy(d => d.Deadline).ThenBy(d => d.Id).Select(d => new DemandDto(d.Id,
            d.FactoryId, d.Factory.Name, d.MaterialType, d.RequiredWeightKg, d.MinPricePerKg, d.MaxPricePerKg, d.Deadline,
            db.FactoryDepotPartnerships.Any(p => p.DepotId == depotId && p.FactoryId == d.FactoryId &&
                (p.Status == "BLOCKED" || p.BlockedByDepot || p.BlockedByFactory)))), query);
    }

    public async Task<DepotReviewListDto> ReviewsAsync(Guid depotId, DepotReviewQuery query)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 50);
        var sourceFilter = (query.Source ?? "").Trim().ToUpperInvariant();

        var sellerBase = db.SellerDepotReviews.AsNoTracking().Where(r => r.DepotId == depotId && r.Rating != null);
        var factoryBase = db.FactoryDepotReviews.AsNoTracking().Where(r => r.DepotId == depotId && r.Rating != null);

        var sellerStats = await sellerBase
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Sum = g.Sum(r => r.Rating!.Value) })
            .FirstOrDefaultAsync();
        var factoryStats = await factoryBase
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Sum = g.Sum(r => r.Rating!.Value) })
            .FirstOrDefaultAsync();

        var sellerCount = sellerStats?.Count ?? 0;
        var sellerSum = sellerStats?.Sum ?? 0;
        var factoryCount = factoryStats?.Count ?? 0;
        var factorySum = factoryStats?.Sum ?? 0;
        var totalAll = sellerCount + factoryCount;

        var summary = new DepotReviewSummaryDto(
            totalAll,
            totalAll > 0 ? Math.Round((decimal)(sellerSum + factorySum) / totalAll, 2) : 0m,
            sellerCount,
            sellerCount > 0 ? Math.Round((decimal)sellerSum / sellerCount, 2) : 0m,
            factoryCount,
            factoryCount > 0 ? Math.Round((decimal)factorySum / factoryCount, 2) : 0m);

        var sellerItems = sellerBase
            .Where(r => !query.Rating.HasValue || r.Rating == query.Rating.Value)
            .Select(r => new
            {
                r.Id,
                Source = "SELLER",
                Rating = r.Rating!.Value,
                r.Comment,
                ReviewerName = r.PickupRequest.Seller.FullName,
                ReferenceCode = (string?)null,
                ReferenceId = r.PickupRequestId,
                r.CreatedAt
            });

        var factoryItems = factoryBase
            .Where(r => !query.Rating.HasValue || r.Rating == query.Rating.Value)
            .Select(r => new
            {
                r.Id,
                Source = "FACTORY",
                Rating = r.Rating!.Value,
                r.Comment,
                ReviewerName = r.Factory.Name,
                ReferenceCode = (string?)r.Batch.Code,
                ReferenceId = r.BatchId,
                r.CreatedAt
            });

        var combined = sourceFilter switch
        {
            "SELLER" => sellerItems,
            "FACTORY" => factoryItems,
            _ => sellerItems.Concat(factoryItems)
        };

        var totalFiltered = await combined.CountAsync();
        var rows = await combined
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var items = rows
            .Select(x => new DepotReviewItemDto(x.Id, x.Source, x.Rating, x.Comment, x.ReviewerName, x.ReferenceCode, x.ReferenceId, x.CreatedAt))
            .ToList();

        return new DepotReviewListDto(summary, new PagedResult<DepotReviewItemDto>
        {
            Items = items,
            TotalCount = totalFiltered,
            Page = page,
            PageSize = pageSize
        });
    }
}
