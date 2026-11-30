using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Retrack.API.Data;
using Retrack.API.DTOs;
using Retrack.API.Models;
using Retrack.API.Models.Enums;
using Retrack.API.Repositories;
using Retrack.API.Services.Interfaces;

namespace Retrack.API.Services
{
    public interface IAdminService
    {
        // Dashboard
        Task<AdminDashboardStatsDto> GetDashboardStatsAsync();

        // Users
        Task<PagedResult<UserListItemDto>> SearchUsersAsync(string? keyword, string? role, bool? isActive, int page, int pageSize);
        Task<UserDetailDto?> GetUserDetailAsync(Guid id);
        Task<UserDetailDto> CreateUserAsync(CreateUserDto dto, Guid actorId);
        Task<UserDetailDto> UpdateUserAsync(Guid id, UpdateUserDto dto, Guid actorId);
        Task<UserDetailDto> SetUserActiveAsync(Guid id, bool isActive, Guid actorId);
        Task DeleteUserAsync(Guid id, Guid actorId);

        // Market prices
        Task<List<MarketPriceDto>> GetMarketPricesAsync(string? materialType);
        Task<MarketPriceDto> CreateMarketPriceAsync(UpsertMarketPriceDto dto, Guid actorId);
        Task<MarketPriceDto> UpdateMarketPriceAsync(Guid id, UpsertMarketPriceDto dto, Guid actorId);
        Task DeleteMarketPriceAsync(Guid id, Guid actorId);

        // Tài khoản nhận tiền gói quản lý kho
        Task<PlatformPaymentAccountDto> GetPaymentAccountAsync();
        Task<PlatformPaymentAccountDto> UpdatePaymentAccountAsync(PlatformPaymentAccountDto dto, Guid actorId);

        // Doanh thu gói quản lý kho
        Task<RevenueReportDto> GetRevenueReportAsync(DateTime from, DateTime to, string groupBy);

        // Audit logs
        Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(string? entityName, Guid? userId, int page, int pageSize);
    }

    public class AdminService : IAdminService
    {
        private static readonly string[] ValidRoles = { "SELLER", "DEPOT_OWNER", "DEPOT_EMPLOYEE", "DRIVER", "FACTORY", "ADMIN" };

        private readonly IUserRepository _userRepo;
        private readonly IMarketPriceRepository _priceRepo;
        private readonly IAuditLogRepository _auditRepo;
        private readonly AppDbContext _db;
        private readonly Depot.DepotCapacityOptions _capacity;
        private readonly Retrack.API.Repositories.Interfaces.IDepotStaffRepository _staffRepository;

        public AdminService(
            IUserRepository userRepo,
            IMarketPriceRepository priceRepo,
            IAuditLogRepository auditRepo,
            AppDbContext db, Retrack.API.Repositories.Interfaces.IDepotStaffRepository staffRepository, Microsoft.Extensions.Options.IOptions<Depot.DepotCapacityOptions>? capacity = null)
        {
            _userRepo = userRepo;
            _priceRepo = priceRepo;
            _auditRepo = auditRepo;
            _db = db;
            _staffRepository = staffRepository;
            _capacity = capacity?.Value ?? new();
        }

        // ── Dashboard ──────────────────────────────────────────────────
        public async Task<AdminDashboardStatsDto> GetDashboardStatsAsync()
        {
            var usersByRole = await _userRepo.CountByRoleAsync();
            var now = DateTime.UtcNow;
            var monthStart = now.AddHours(7); monthStart = new DateTime(monthStart.Year, monthStart.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(-7);

            return new AdminDashboardStatsDto
            {
                TotalUsers = usersByRole.Values.Sum(),
                UsersByRole = usersByRole,
                TotalPickupRequests = await _db.PickupRequests.CountAsync(),
                CompletedPickupRequests = await _db.PickupRequests.CountAsync(p => p.Status == "DONE"),
                TotalInventoryBatches = await _db.InventoryBatches.CountAsync(),
                TotalPlatformRevenue = await _db.DepotSubscriptionOrders.Where(o => o.Status == "PAID").SumAsync(o => (decimal?)o.Amount) ?? 0,
                RevenueThisMonth = await _db.DepotSubscriptionOrders.Where(o => o.Status == "PAID" && o.PaidAt >= monthStart).SumAsync(o => (decimal?)o.Amount) ?? 0
            };
        }

        // ── Users ──────────────────────────────────────────────────────
        public async Task<PagedResult<UserListItemDto>> SearchUsersAsync(string? keyword, string? role, bool? isActive, int page, int pageSize)
        {
            var (items, total) = await _userRepo.SearchAsync(keyword, role, isActive, page, pageSize);
            return new PagedResult<UserListItemDto>
            {
                Items = items.Select(MapListItem).ToList(),
                TotalCount = total,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<UserDetailDto?> GetUserDetailAsync(Guid id)
        {
            var user = await _userRepo.GetByIdAsync(id);
            if (user == null) return null;

            var dto = MapDetail(user);

            switch (user.Role)
            {
                case "DEPOT_OWNER":
                    var depot = await _db.Depots.FirstOrDefaultAsync(d => d.OwnerId == id);
                    if (depot != null)
                        dto.DepotProfile = new DepotProfileSummaryDto { DepotId = depot.Id, Name = depot.Name, Address = depot.Address, Rating = depot.Rating };
                    break;
                case "FACTORY":
                    var factory = await _db.Factories.FirstOrDefaultAsync(f => f.OwnerId == id);
                    if (factory != null)
                        dto.FactoryProfile = new FactoryProfileSummaryDto { FactoryId = factory.Id, Name = factory.Name, Address = factory.Address, Rating = factory.Rating };
                    break;
                case "DEPOT_EMPLOYEE":
                case "DRIVER":
                    var staff = await _db.DepotStaffs.Include(s => s.Depot).FirstOrDefaultAsync(s => s.UserId == id);
                    if (staff != null)
                        dto.DepotStaffProfile = new DepotStaffProfileSummaryDto { DepotId = staff.DepotId, DepotName = staff.Depot.Name, StaffType = staff.StaffType, IsActive = staff.IsActive };
                    break;
            }

            return dto;
        }

        public async Task<UserDetailDto> CreateUserAsync(CreateUserDto dto, Guid actorId)
        {
            if (!ValidRoles.Contains(dto.Role))
                throw new ArgumentException("Vai trò không hợp lệ.");
            if (string.IsNullOrWhiteSpace(dto.Email) || !dto.Email.Contains('@') || dto.Email.Length > 255)
                throw new ArgumentException("Email không hợp lệ.");
            if (string.IsNullOrWhiteSpace(dto.Password) || dto.Password.Length < 6)
                throw new ArgumentException("Mật khẩu phải có ít nhất 6 ký tự.");
            if (string.IsNullOrWhiteSpace(dto.FullName))
                throw new ArgumentException("Họ tên không được để trống.");

            var existing = await _userRepo.GetByEmailAsync(dto.Email);
            if (existing != null)
                throw new InvalidOperationException("Email đã được sử dụng.");

            var user = new User
            {
                Email = dto.Email,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
                FullName = dto.FullName,
                Phone = dto.Phone,
                Role = dto.Role,
                IsActive = true
            };
            await _userRepo.CreateAsync(user);

            await LogAsync(actorId, "CREATE", "User", user.Id, null, new { user.Email, user.FullName, user.Role });
            return MapDetail(user);
        }

        public async Task<UserDetailDto> UpdateUserAsync(Guid id, UpdateUserDto dto, Guid actorId)
        {
            var user = await _userRepo.GetByIdAsync(id)
                ?? throw new KeyNotFoundException("Không tìm thấy người dùng.");

            if (string.IsNullOrWhiteSpace(dto.FullName))
                throw new ArgumentException("Họ tên không được để trống.");

            var oldData = new { user.FullName, user.Phone };
            user.FullName = dto.FullName;
            user.Phone = dto.Phone;
            await _userRepo.UpdateAsync(user);

            await LogAsync(actorId, "UPDATE", "User", user.Id, oldData, new { user.FullName, user.Phone });
            return MapDetail(user);
        }

        public async Task<UserDetailDto> SetUserActiveAsync(Guid id, bool isActive, Guid actorId)
        {
            var user = await _userRepo.GetByIdAsync(id)
                ?? throw new KeyNotFoundException("Không tìm thấy người dùng.");

            if (!isActive && user.Role == "ADMIN")
            {
                var activeAdmins = await _db.Users.CountAsync(u => u.Role == "ADMIN" && u.IsActive && u.Id != id);
                if (activeAdmins == 0)
                    throw new InvalidOperationException("Không thể vô hiệu hóa tài khoản Admin cuối cùng.");
            }

            // Dùng cùng khóa với StaffService để Admin không kích hoạt vượt hạn mức kho.
            var staffRepository = _staffRepository;
            var depotIds = await _db.DepotStaffs.Where(s => s.UserId == id).Select(s => s.DepotId).Distinct().ToArrayAsync();
            await using var capacityTransaction = await staffRepository.LockAsync(depotIds);
            await _db.Entry(user).ReloadAsync();
            if (isActive && !user.IsActive)
            {
                foreach (var depotId in depotIds)
                    if (await _db.DepotStaffs.AnyAsync(s => s.UserId == id && s.DepotId == depotId && s.IsActive))
                        _capacity.RequireStaffSlot(await staffRepository.CountActiveAsync(depotId));
            }
            var wasActive = user.IsActive;
            user.IsActive = isActive;
            await _userRepo.UpdateAsync(user);

            await LogAsync(actorId, isActive ? "ACTIVATE" : "DEACTIVATE", "User", user.Id, new { IsActive = wasActive }, new { user.IsActive });
            await capacityTransaction.CommitAsync();
            return MapDetail(user);
        }

        public async Task DeleteUserAsync(Guid id, Guid actorId)
        {
            var user = await _userRepo.GetByIdAsync(id)
                ?? throw new KeyNotFoundException("Không tìm thấy người dùng.");

            if (id == actorId)
                throw new InvalidOperationException("Không thể tự xóa tài khoản đang đăng nhập.");

            if (user.Role == "ADMIN" && user.IsActive)
            {
                var otherAdmins = await _db.Users.CountAsync(u => u.Role == "ADMIN" && u.IsActive && u.Id != id);
                if (otherAdmins == 0)
                    throw new InvalidOperationException("Không thể xóa tài khoản Admin cuối cùng.");
            }

            var hasDependents =
                await _db.Depots.AnyAsync(d => d.OwnerId == id) ||
                await _db.Factories.AnyAsync(f => f.OwnerId == id) ||
                await _db.DepotStaffs.AnyAsync(s => s.UserId == id) ||
                await _db.PickupRequests.AnyAsync(p => p.SellerId == id || p.AcceptedCollectorId == id) ||
                await _db.TransportJobs.AnyAsync(t => t.DriverId == id) ||
                // Giữ người tạo/duyệt trong lịch sử kho kể cả khi liên kết nhân viên đã được gỡ.
                await _db.DepotStockReceipts.AnyAsync(r => r.CreatedBy == id || r.ReviewedBy == id || r.PostedBy == id) ||
                await _db.DepotReuseSales.AnyAsync(s => s.CreatedBy == id) ||
                await _db.DepotBatchExpenses.AnyAsync(e => e.CreatedBy == id);

            if (hasDependents)
                throw new InvalidOperationException("Không thể xóa: tài khoản có dữ liệu liên quan. Hãy vô hiệu hóa thay vì xóa.");

            await _userRepo.DeleteAsync(user);
            await LogAsync(actorId, "DELETE", "User", id, new { user.Email, user.Role }, null);
        }

        private static UserListItemDto MapListItem(User u) => new()
        {
            Id = u.Id,
            Email = u.Email,
            FullName = u.FullName,
            Phone = u.Phone,
            Role = u.Role,
            IsActive = u.IsActive,
            CreatedAt = u.CreatedAt
        };

        private static UserDetailDto MapDetail(User u) => new()
        {
            Id = u.Id,
            Email = u.Email,
            FullName = u.FullName,
            Phone = u.Phone,
            Role = u.Role,
            IsActive = u.IsActive,
            CreatedAt = u.CreatedAt,
            UpdatedAt = u.UpdatedAt
        };

        // ── Market Prices ──────────────────────────────────────────────
        public async Task<List<MarketPriceDto>> GetMarketPricesAsync(string? materialType)
        {
            MaterialType? filter = string.IsNullOrWhiteSpace(materialType) ? null : ParseMaterialType(materialType);
            var prices = await _priceRepo.GetAllAsync(filter);
            return prices.Select(MapPrice).ToList();
        }

        /// <summary>
        /// MarketPrice.MaterialType là enum (lưu DB dạng string qua HasConversion), còn DTO nhận/trả string —
        /// parse tại biên service để giá trị sai trả 400 kèm thông báo thay vì lỗi hệ thống.
        /// </summary>
        private static MaterialType ParseMaterialType(string? value)
        {
            if (!Enum.TryParse<MaterialType>(value?.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                throw new ArgumentException($"Loại vật liệu không hợp lệ. Giá trị cho phép: {string.Join(", ", Enum.GetNames<MaterialType>())}.");
            return parsed;
        }

        public async Task<MarketPriceDto> CreateMarketPriceAsync(UpsertMarketPriceDto dto, Guid actorId)
        {
            if (dto.PricePerKg <= 0)
                throw new ArgumentException("Giá phải lớn hơn 0.");
            var price = new MarketPrice
            {
                MaterialType = ParseMaterialType(dto.MaterialType),
                PricePerKg = dto.PricePerKg,
                EffectiveDate = dto.EffectiveDate,
                Source = dto.Source
            };
            await _priceRepo.CreateAsync(price);
            await LogAsync(actorId, "CREATE", "MarketPrice", price.Id, null, dto);
            return MapPrice(price);
        }

        public async Task<MarketPriceDto> UpdateMarketPriceAsync(Guid id, UpsertMarketPriceDto dto, Guid actorId)
        {
            var price = await _priceRepo.GetByIdAsync(id)
                ?? throw new KeyNotFoundException("Không tìm thấy giá tham khảo.");

            if (dto.PricePerKg <= 0)
                throw new ArgumentException("Giá phải lớn hơn 0.");
            var oldData = new { MaterialType = price.MaterialType.ToString(), price.PricePerKg, price.EffectiveDate, price.Source };
            price.MaterialType = ParseMaterialType(dto.MaterialType);
            price.PricePerKg = dto.PricePerKg;
            price.EffectiveDate = dto.EffectiveDate;
            price.Source = dto.Source;
            await _priceRepo.UpdateAsync(price);

            await LogAsync(actorId, "UPDATE", "MarketPrice", price.Id, oldData, dto);
            return MapPrice(price);
        }

        public async Task DeleteMarketPriceAsync(Guid id, Guid actorId)
        {
            var price = await _priceRepo.GetByIdAsync(id)
                ?? throw new KeyNotFoundException("Không tìm thấy giá tham khảo.");
            await _priceRepo.DeleteAsync(price);
            await LogAsync(actorId, "DELETE", "MarketPrice", id, new { MaterialType = price.MaterialType.ToString(), price.PricePerKg }, null);
        }

        private static MarketPriceDto MapPrice(MarketPrice p) => new()
        {
            Id = p.Id,
            MaterialType = p.MaterialType.ToString(),
            PricePerKg = p.PricePerKg,
            EffectiveDate = p.EffectiveDate,
            Source = p.Source,
            CreatedAt = p.CreatedAt
        };

        // ── Tài khoản nhận tiền gói kho ───────────────────────────────
        // Khóa cấu hình giữ tên cũ để không mất tài khoản đã lưu.
        private static readonly string[] PaymentAccountKeys = ["PLATFORM_FEE_BANK_NAME", "PLATFORM_FEE_ACCOUNT_NUMBER", "PLATFORM_FEE_ACCOUNT_HOLDER"];

        public async Task<PlatformPaymentAccountDto> GetPaymentAccountAsync()
        {
            var settings = await _db.SystemConfigs.AsNoTracking().Where(c => PaymentAccountKeys.Contains(c.ConfigKey))
                .ToDictionaryAsync(c => c.ConfigKey, c => c.ConfigValue);
            return new(settings.GetValueOrDefault(PaymentAccountKeys[0], ""),
                settings.GetValueOrDefault(PaymentAccountKeys[1], ""), settings.GetValueOrDefault(PaymentAccountKeys[2], ""));
        }

        public async Task<PlatformPaymentAccountDto> UpdatePaymentAccountAsync(PlatformPaymentAccountDto dto, Guid actorId)
        {
            var bankName = dto.BankName?.Trim() ?? "";
            var accountNumber = dto.AccountNumber?.Trim() ?? "";
            var accountHolder = dto.AccountHolder?.Trim() ?? "";
            if (bankName.Length is < 2 or > 100 || accountHolder.Length is < 2 or > 120 ||
                !System.Text.RegularExpressions.Regex.IsMatch(accountNumber, "^[0-9]{4,30}$"))
                throw new ArgumentException("Cần nhập tên ngân hàng, số tài khoản 4–30 chữ số và tên chủ tài khoản hợp lệ.");
            var values = new[] { bankName, accountNumber, accountHolder };
            var settings = await _db.SystemConfigs.Where(c => PaymentAccountKeys.Contains(c.ConfigKey))
                .ToDictionaryAsync(c => c.ConfigKey);
            for (var index = 0; index < PaymentAccountKeys.Length; index++)
            {
                var key = PaymentAccountKeys[index];
                if (!settings.TryGetValue(key, out var config))
                {
                    config = new SystemConfig { ConfigKey = key };
                    _db.SystemConfigs.Add(config);
                }
                config.ConfigValue = values[index];
                config.UpdatedAt = DateTime.UtcNow;
            }
            await _db.SaveChangesAsync();
            await LogAsync(actorId, "UPDATE", "PlatformPaymentAccount", null, null, new { Configured = true });
            return new(bankName, accountNumber, accountHolder);
        }

        // ── Doanh thu gói quản lý kho ─────────────────────────────────
        public async Task<RevenueReportDto> GetRevenueReportAsync(DateTime from, DateTime to, string groupBy)
        {
            if (from.Kind != DateTimeKind.Utc || to.Kind != DateTimeKind.Utc || from > to || to - from > TimeSpan.FromDays(3660))
                throw new ArgumentException("Khoảng báo cáo UTC không hợp lệ hoặc dài quá 10 năm.");
            var daily = await _db.DepotSubscriptionOrders.AsNoTracking().Where(o => o.Status == "PAID" && o.PaidAt >= from && o.PaidAt <= to)
                .GroupBy(o => o.PaidAt!.Value.AddHours(7).Date).Select(g => new { Day = g.Key, Amount = g.Sum(o => o.Amount) }).ToListAsync();
            var points = daily.GroupBy(x => PeriodLabel(x.Day, groupBy)).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(g => new RevenuePointDto { PeriodLabel = g.Key, Amount = g.Sum(x => x.Amount) }).ToList();
            return new RevenueReportDto { TotalRevenue = daily.Sum(x => x.Amount), Points = points };
        }

        /// <summary>
        /// Nhãn kỳ dùng để gộp doanh thu. Tuần theo ISO-8601: "ww" không phải custom format
        /// specifier hợp lệ của .NET nên ToString("yyyy-'W'ww") ném FormatException.
        /// </summary>
        private static string PeriodLabel(DateTime at, string? groupBy) => groupBy?.ToLowerInvariant() switch
        {
            "month" => at.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            "week" => $"{ISOWeek.GetYear(at)}-W{ISOWeek.GetWeekOfYear(at):00}",
            _ => at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };

        // ── Audit Logs ─────────────────────────────────────────────────
        public async Task<PagedResult<AuditLogDto>> GetAuditLogsAsync(string? entityName, Guid? userId, int page, int pageSize)
        {
            var (items, total) = await _auditRepo.SearchAsync(entityName, userId, page, pageSize);
            return new PagedResult<AuditLogDto>
            {
                Items = items.Select(a => new AuditLogDto
                {
                    Id = a.Id,
                    UserId = a.UserId,
                    UserName = a.User?.FullName,
                    Action = a.Action,
                    EntityName = a.EntityName,
                    EntityId = a.EntityId,
                    OldData = a.OldData,
                    NewData = a.NewData,
                    CreatedAt = a.CreatedAt
                }).ToList(),
                TotalCount = total,
                Page = page,
                PageSize = pageSize
            };
        }

        private async Task LogAsync(Guid? actorId, string action, string entityName, Guid? entityId, object? oldData, object? newData)
        {
            await _auditRepo.CreateAsync(new AuditLog
            {
                UserId = actorId,
                Action = action,
                EntityName = entityName,
                EntityId = entityId,
                OldData = oldData == null ? null : JsonSerializer.Serialize(oldData),
                NewData = newData == null ? null : JsonSerializer.Serialize(newData)
            });
        }
    }
}
