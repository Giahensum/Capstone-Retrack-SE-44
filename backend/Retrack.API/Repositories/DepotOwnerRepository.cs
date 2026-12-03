using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Repositories.Interfaces;
namespace Retrack.API.Repositories;

public sealed partial class DepotOwnerRepository(AppDbContext db) : IDepotOwnerRepository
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
        var source = db.Factories.AsNoTracking().Where(f => f.Owner != null && f.Owner.IsActive &&
            (f.VerificationStatus == null || f.VerificationStatus == "APPROVED"));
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
        var withDistance = Located(source, depot.Latitude, depot.Longitude);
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
    public async Task<PagedResult<DemandDto>> DemandsAsync(Guid depotId, DemandSearchQuery query, DateTime now)
    {
        var depot = await db.Depots.AsNoTracking().Where(x => x.Id == depotId).Select(x => new { x.Latitude, x.Longitude }).SingleAsync();
        var locations = Located(db.Factories.AsNoTracking().Where(f => f.Owner != null && f.Owner.IsActive &&
            (f.VerificationStatus == null || f.VerificationStatus == "APPROVED")), depot.Latitude, depot.Longitude);
        var rows = from demand in db.FactoryDemands.AsNoTracking()
                   join location in locations on demand.FactoryId equals location.Factory.Id
                   where demand.IsActive && demand.Deadline >= now
                   select new { Demand = demand, Location = location };
        if (query.ProvinceCode.HasValue) rows = rows.Where(x => x.Location.Factory.ProvinceCode == query.ProvinceCode);
        if (query.MaxDistanceKm.HasValue) rows = rows.Where(x => x.Location.DistanceKm <= query.MaxDistanceKm);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            var materials = Retrack.API.Services.Shared.MaterialCatalog.SearchValues(search);
            rows = rows.Where(x => materials.Contains(x.Demand.MaterialType) || x.Demand.MaterialType.ToLower().Contains(search) || x.Location.Factory.Name.ToLower().Contains(search));
        }
        var ordered = query.NearestFirst
            ? rows.OrderBy(x => x.Location.DistanceKm == null).ThenBy(x => x.Location.DistanceKm).ThenBy(x => x.Demand.Deadline).ThenBy(x => x.Demand.Id)
            : rows.OrderBy(x => x.Demand.Deadline).ThenBy(x => x.Demand.Id);
        return await DepotRepositoryPage.ReadAsync(ordered.Select(x => new DemandDto(x.Demand.Id,
            x.Demand.FactoryId, x.Location.Factory.Name, x.Demand.MaterialType, x.Demand.RequiredWeightKg, x.Demand.MinPricePerKg, x.Demand.MaxPricePerKg, x.Demand.Deadline,
            db.FactoryDepotPartnerships.Any(p => p.DepotId == depotId && p.FactoryId == x.Demand.FactoryId &&
                (p.Status == "BLOCKED" || p.BlockedByDepot || p.BlockedByFactory)),
            x.Location.Factory.Address, x.Location.Factory.ProvinceCode, null, x.Location.DistanceKm)), query);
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
