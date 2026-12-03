using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;
using Retrack.API.Models;
using Retrack.API.Repositories.Interfaces;

namespace Retrack.API.Repositories;

public sealed class DepotBuyingPriceRepository(AppDbContext db) : IDepotBuyingPriceRepository
{
    public async Task<List<DepotMarketReferenceDto>> ReferencesAsync(DateTime now)
    {
        // Chỉ lấy một giá đang có hiệu lực cho mỗi mã; không đưa toàn bộ lịch sử về trình duyệt.
        var materials = Enum.GetValues<Retrack.API.Models.Enums.MaterialType>();
        var eligible = db.MarketPrices.AsNoTracking().Where(x => x.EffectiveDate <= now && x.PricePerKg > 0 &&
            materials.Contains(x.MaterialType));
        var latest = await eligible.GroupBy(x => x.MaterialType).Select(group => group
            .OrderByDescending(x => x.EffectiveDate).ThenByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).First()).ToListAsync();
        // Kết quả tối đa bằng số mã vật liệu; không phải tải lịch sử rồi lọc trong bộ nhớ.
        return latest.OrderBy(x => x.MaterialType).Select(x =>
            new DepotMarketReferenceDto(x.MaterialType.ToString(), x.PricePerKg, x.EffectiveDate, x.Source)).ToList();
    }

    public async Task<PagedResult<DepotBuyingPriceDto>> ListAsync(Guid depotId, DepotQuery query)
    {
        var rows = db.DepotBuyingPrices.AsNoTracking().Where(x => x.DepotId == depotId);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLowerInvariant();
            var materials = Retrack.API.Services.Shared.MaterialCatalog.SearchValues(search);
            rows = rows.Where(x => materials.Contains(x.MaterialType) || x.MaterialType.ToLower().Contains(search));
        }
        if (!string.IsNullOrEmpty(query.Status)) rows = rows.Where(x => x.IsActive == (query.Status == "ACTIVE"));
        var count = await rows.CountAsync();
        var offset = (long)(query.Page - 1) * query.PageSize;
        return new() { Page = query.Page, PageSize = query.PageSize, TotalCount = count,
            Items = offset > int.MaxValue ? [] : await rows.OrderBy(x => x.MaterialType).Skip((int)offset).Take(query.PageSize)
                .Select(x => new DepotBuyingPriceDto(x.MaterialType, x.PricePerKg, x.ConditionNote, x.IsActive, x.UpdatedAt)).ToListAsync() };
    }
    public async Task<DepotBuyingPrice?> FindAsync(Guid depotId, string material)
    {
        var row = await db.DepotBuyingPrices.SingleOrDefaultAsync(x => x.DepotId == depotId && x.MaterialType == material);
        if (row != null) await db.Entry(row).ReloadAsync();
        return row;
    }
    public void Add(DepotBuyingPrice price) => db.DepotBuyingPrices.Add(price);
}
