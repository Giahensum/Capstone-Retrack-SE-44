using Retrack.API.Models;

namespace Retrack.API.Repositories.Interfaces;

public interface IDepotPaymentRepository
{
    Task<PickupRequest?> LockAsync(Guid requestId);
    void AddTransaction(PlatformTransaction transaction);
    void AddNotice(Notification notice);
}
