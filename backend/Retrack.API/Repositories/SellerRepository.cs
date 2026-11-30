using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Repositories.Interfaces;
using Retrack.API.Services.Shared;

namespace Retrack.API.Repositories
{
    public class SellerRepository : ISellerRepository
    {
        private readonly AppDbContext _db;

        public SellerRepository(AppDbContext db)
        {
            _db = db;
        }

        public async Task<User?> GetSellerProfileAsync(Guid sellerId)
        {
            return await _db.Users.FindAsync(sellerId);
        }

        public async Task UpdateSellerProfileAsync(User user)
        {
            user.UpdatedAt = DateTime.UtcNow;
            _db.Users.Update(user);
            await _db.SaveChangesAsync();
        }

        public async Task<(int ActivePickups, int ActiveLiquidations)> CountActiveObligationsAsync(Guid sellerId)
        {
            var activePickups = await _db.PickupRequests
                .AsNoTracking()
                .CountAsync(r => r.SellerId == sellerId && r.Status != "DONE" && r.Status != "CANCELLED");

            var openLots = await _db.LiquidationLots
                .AsNoTracking()
                .CountAsync(l => l.SellerId == sellerId && l.Status == "PUBLISHED");

            var unsettledAgreements = await _db.LiquidationAgreements
                .AsNoTracking()
                .CountAsync(a => a.Lot.SellerId == sellerId
                    && a.Resolution != "CANCELLED"
                    && (a.PaymentConfirmedAt == null || a.SellerHandedOverAt == null));

            return (activePickups, openLots + unsettledAgreements);
        }

        public async Task<PickupRequest?> GetPickupRequestByIdAsync(Guid requestId)
        {
            return await _db.PickupRequests.FindAsync(requestId);
        }

        public async Task UpdatePickupRequestAsync(PickupRequest request)
        {
            request.UpdatedAt = DateTime.UtcNow;
            _db.PickupRequests.Update(request);
            await _db.SaveChangesAsync();
        }

        public async Task<PickupRequest?> LockPickupAsync(Guid requestId)
        {
            var request = await _db.PickupRequests.FromSqlInterpolated($"SELECT * FROM pickup_requests WHERE id = {requestId} FOR UPDATE").SingleOrDefaultAsync();
            if (request != null) await _db.Entry(request).ReloadAsync();
            return request;
        }

        public void AddNotice(Notification notice) => _db.Notifications.Add(notice);

        public async Task<bool> HasSellerReviewedRequestAsync(Guid requestId)
        {
            return await _db.SellerDepotReviews.AnyAsync(r => r.PickupRequestId == requestId);
        }

        public async Task AddReviewAsync(SellerDepotReview review)
        {
            review.CreatedAt = DateTime.UtcNow;
            _db.SellerDepotReviews.Add(review);
            await _db.SaveChangesAsync();
        }

        public async Task<List<NearbyDepotDto>> GetNearbyDepotsAsync(decimal? lat, decimal? lng)
        {
            var rawDepots = await _db.Depots
                .Include(d => d.Owner)
                .Where(d => d.Owner.IsActive && d.Owner.Role == "DEPOT_OWNER" && d.VerificationStatus == "APPROVED")
                .Where(d => !_db.SystemConfigs.Any(c => c.ConfigKey == "BUSINESS_MODEL" && c.ConfigValue == "DEPOT_SUBSCRIPTION") ||
                    _db.DepotSubscriptions.Any(s => s.DepotId == d.Id && (s.PaidUntil > DateTime.UtcNow || s.TrialEndsAt > DateTime.UtcNow)))
                .Select(d => new
                {
                    d.Id,
                    d.Name,
                    d.Address,
                    d.Latitude,
                    d.Longitude,
                    OwnerName = d.Owner.FullName,
                    AvgRating = _db.SellerDepotReviews
                        .Where(r => r.DepotId == d.Id && r.Rating != null)
                        .Average(r => (double?)r.Rating) ?? 0,
                    TotalDone = _db.PickupRequests
                        .Count(r => r.TargetDepotId == d.Id && r.Status == "DONE")
                })
                .ToListAsync();

            var depotIds = rawDepots.Select(x => x.Id).ToArray();
            var prices = await _db.DepotBuyingPrices.AsNoTracking()
                .Where(x => depotIds.Contains(x.DepotId) && x.IsActive).ToListAsync();
            Dictionary<string, decimal> Prices(Guid id) => prices.Where(x => x.DepotId == id).ToDictionary(x => x.MaterialType, x => x.PricePerKg);
            Dictionary<string, string> Conditions(Guid id) => prices.Where(x => x.DepotId == id).ToDictionary(x => x.MaterialType, x => x.ConditionNote);
            DateTime? Updated(Guid id) => prices.Where(x => x.DepotId == id).Select(x => (DateTime?)x.UpdatedAt).Max();
            if (lat.HasValue && lng.HasValue)
            {
                return rawDepots
                    .Select(d => new NearbyDepotDto
                    {
                        Id = d.Id,
                        Name = d.Name,
                        Address = d.Address,
                        Latitude = d.Latitude,
                        Longitude = d.Longitude,
                        OwnerName = d.OwnerName,
                        AvgRating = d.AvgRating,
                        TotalDone = d.TotalDone,
                        Prices = Prices(d.Id), PriceConditions = Conditions(d.Id), PricesUpdatedAt = Updated(d.Id),
                        DistanceKm = (d.Latitude.HasValue && d.Longitude.HasValue)
                            ? GeoUtils.CalculateDistanceKm(
                                (double)lat.Value, (double)lng.Value,
                                (double)d.Latitude.Value, (double)d.Longitude.Value)
                            : null
                    })
                    .OrderBy(d => d.DistanceKm ?? double.MaxValue)
                    .ToList();
            }

            return rawDepots
                .Select(d => new NearbyDepotDto
                {
                    Id = d.Id,
                    Name = d.Name,
                    Address = d.Address,
                    Latitude = d.Latitude,
                    Longitude = d.Longitude,
                    OwnerName = d.OwnerName,
                    AvgRating = d.AvgRating,
                    TotalDone = d.TotalDone,
                    Prices = Prices(d.Id), PriceConditions = Conditions(d.Id), PricesUpdatedAt = Updated(d.Id),
                    DistanceKm = null
                })
                .ToList();
        }

        public async Task<SellerStatsDto> GetSellerStatsAsync(Guid sellerId)
        {
            var vietnamToday = DateTime.UtcNow.AddHours(7);
            var monthStart = new DateTime(vietnamToday.Year, vietnamToday.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);
            var nextMonthStart = monthStart.AddMonths(1);

            var requests = _db.PickupRequests.AsNoTracking().Where(r => r.SellerId == sellerId);
            // Lô thanh lý chỉ tính thu nhập khi Seller đã xác nhận nhận đủ tiền (payment_confirmed_at).
            var sales = _db.LiquidationAgreements.AsNoTracking()
                .Where(a => a.Lot.SellerId == sellerId && a.PaymentConfirmedAt != null && a.Resolution != "CANCELLED");

            var pickupIncome = await requests.Where(r => r.Status == "DONE").SumAsync(r => (decimal?)r.NetAmount) ?? 0;
            var pickupMonthly = await requests.Where(r => r.Status == "DONE" && r.UpdatedAt >= monthStart && r.UpdatedAt < nextMonthStart).SumAsync(r => (decimal?)r.NetAmount) ?? 0;
            var liquidationIncome = await sales.SumAsync(a => (decimal?)a.Amount) ?? 0;
            var liquidationMonthly = await sales.Where(a => a.PaymentConfirmedAt >= monthStart && a.PaymentConfirmedAt < nextMonthStart).SumAsync(a => (decimal?)a.Amount) ?? 0;
            var recentSales = await sales.OrderByDescending(a => a.PaymentConfirmedAt).ThenBy(a => a.Id).Take(50)
                .Select(a => new SellerLiquidationSaleDto { LotId = a.LotId, Title = a.Lot.Title, DepotName = a.Depot.Name, Amount = a.Amount, ConfirmedAt = a.PaymentConfirmedAt!.Value, FormatVersion = a.FormatVersion })
                .ToListAsync();

            return new SellerStatsDto
            {
                Total = await requests.CountAsync(),
                Pending = await requests.CountAsync(r => r.Status == "PENDING"),
                InProgress = await requests.CountAsync(r =>
                    r.Status == "SCHEDULED" ||
                    r.Status == "IN_PROGRESS" ||
                    r.Status == "WEIGHED" ||
                    r.Status == "SELLER_CONFIRMED" ||
                    r.Status == "AWAITING_PAYMENT" ||
                    r.Status == "PAYMENT_SENT"),
                Done = await requests.CountAsync(r => r.Status == "DONE"),
                PickupIncome = pickupIncome,
                LiquidationIncome = liquidationIncome,
                LiquidationSold = await sales.CountAsync(),
                LiquidationSales = recentSales,
                TotalIncome = pickupIncome + liquidationIncome,
                MonthlyIncome = pickupMonthly + liquidationMonthly
            };
        }

        public async Task SaveChangesAsync()
        {
            await _db.SaveChangesAsync();
        }
    }
}
