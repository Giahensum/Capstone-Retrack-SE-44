using Retrack.API.Data;
using Retrack.API.DTOs.Factory;
using Retrack.API.Models;
using Retrack.API.Models.Enums;
using Retrack.API.Services.Interfaces;
using Retrack.API.Services.Shared;
using Retrack.API.Repositories;
using Retrack.API.Repositories.Interfaces;

namespace Retrack.API.Services.Factory;

public class FactoryProfileService(AppDbContext db, FactoryAttachmentService? attachments = null, IFactoryProfileReadRepository? reads = null,
    IFactoryProfileRepository? profiles = null, IFactoryUnitOfWork? work = null) : FactoryServiceBase(db, unitOfWork: work, profiles: profiles), IFactoryProfileService
{
    private readonly IFactoryProfileReadRepository profileReads = reads ?? new FactoryProfileReadRepository(db);
    public async Task<ServiceResult<ProfileResponse>> GetAsync(Guid userId, CancellationToken ct)
    {
        var current = await CurrentFactory(userId, ct);
        var snapshot = await profileReads.GetAsync(current.Id, ct);
        var factory = snapshot.Factory;
        return ServiceResult<ProfileResponse>.Success(data: new ProfileResponse
        {
            Id = factory.Id,
            CompanyName = factory.Name,
            TaxCode = factory.TaxCode,
            Address = factory.Address,
            ProvinceCode = factory.ProvinceCode,
            ProvinceName = VietnamProvinces.Name(factory.ProvinceCode),
            IndustrialZone = factory.IndustrialZone,
            ContactPhone = factory.ContactPhone ?? factory.Owner?.Phone,
            BusinessLicenseUrl = factory.BusinessLicenseUrl,
            EnvironmentalLicenseUrl = factory.EnvironmentalLicenseUrl,
            CapacityKgPerMonth = factory.CapacityKgPerMonth,
            MinimumPurityPercent = factory.MinimumPurityPercent,
            Rating = factory.Rating,
            CreatedAt = factory.CreatedAt,
            AcceptedMaterials = factory.AcceptedMaterialsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries),
            Latitude = factory.Latitude,
            Longitude = factory.Longitude,
            User = factory.Owner is null ? null : new ProfileOwnerResponse
            {
                FullName = factory.Owner.FullName,
                Email = factory.Owner.Email,
                Phone = factory.Owner.Phone
            }
        });
    }

    public async Task<ServiceResult<ProfileUpdatedResponse>> UpdateAsync(Guid userId, ProfileRequest request, CancellationToken ct)
    {
        VietnamProvinces.Validate(request.ProvinceCode);
        var factory = await Profiles.FindByOwnerAsync(userId, ct);
        if (factory is null)
        {
            factory = new Retrack.API.Models.Factory { OwnerId = userId, Name = request.CompanyName.Trim(), Address = request.Address.Trim() };
            Profiles.Add(factory);
        }
        if (attachments is not null &&
            ((request.BusinessLicenseUrl != factory.BusinessLicenseUrl && !attachments.IsOwnedUrl(request.BusinessLicenseUrl, userId)) ||
             (request.EnvironmentalLicenseUrl != factory.EnvironmentalLicenseUrl && !attachments.IsOwnedUrl(request.EnvironmentalLicenseUrl, userId))))
            return ServiceResult<ProfileUpdatedResponse>.Invalid("Tệp hồ sơ phải được tải lên qua chức năng đính kèm của nhà máy.");
        factory.Name = request.CompanyName.Trim();
        factory.TaxCode = request.TaxCode?.Trim();
        // Client cũ không gửi tỉnh vẫn lưu được; đổi địa chỉ phải bỏ tỉnh cũ để tránh lọc sai.
        factory.ProvinceCode = request.ProvinceCode ?? (factory.Address == request.Address.Trim() ? factory.ProvinceCode : null);
        factory.Address = request.Address.Trim();
        factory.IndustrialZone = request.IndustrialZone?.Trim();
        factory.ContactPhone = request.ContactPhone?.Trim();
        factory.BusinessLicenseUrl = request.BusinessLicenseUrl;
        factory.EnvironmentalLicenseUrl = request.EnvironmentalLicenseUrl;
        factory.CapacityKgPerMonth = request.CapacityKgPerMonth;
        factory.MinimumPurityPercent = request.MinimumPurityPercent;
        factory.AcceptedMaterialsCsv = string.Join(',', request.AcceptedMaterials.Distinct());
        factory.Latitude = request.Latitude;
        factory.Longitude = request.Longitude;
        await Work.SaveAsync(ct);
        return ServiceResult<ProfileUpdatedResponse>.Success(data: new ProfileUpdatedResponse
        {
            Id = factory.Id
        }, message: "Đã lưu hồ sơ nhà máy.");
    }
}
