using Retrack.API.Models;

namespace Retrack.API.Repositories;

public sealed partial class DepotOwnerRepository
{
    private sealed class FactoryLocation
    {
        public Factory Factory { get; init; } = null!;
        public double? DistanceKm { get; init; }
    }
    // Dùng chung cho danh sách nhà máy và nhu cầu; biểu thức được dịch sang SQL trước phân trang.
    private static IQueryable<FactoryLocation> Located(IQueryable<Factory> source, decimal? depotLatitude, decimal? depotLongitude)
    {
        var latitude = (double)(depotLatitude ?? 0) * Math.PI / 180.0;
        var longitude = (double)(depotLongitude ?? 0);
        return source.Select(f => new FactoryLocation {
            Factory = f,
            DistanceKm = depotLatitude.HasValue && depotLongitude.HasValue && f.Latitude.HasValue && f.Longitude.HasValue &&
                depotLatitude >= -90 && depotLatitude <= 90 && depotLongitude >= -180 && depotLongitude <= 180 &&
                f.Latitude >= -90 && f.Latitude <= 90 && f.Longitude >= -180 && f.Longitude <= 180
                ? (double?)(6371.0088 * Math.Acos(Math.Min(1.0, Math.Max(-1.0,
                    Math.Sin(latitude) * Math.Sin((double)f.Latitude!.Value * Math.PI / 180.0) +
                    Math.Cos(latitude) * Math.Cos((double)f.Latitude!.Value * Math.PI / 180.0) *
                    Math.Cos(((double)f.Longitude!.Value - longitude) * Math.PI / 180.0))))) : null
        });
    }
}
