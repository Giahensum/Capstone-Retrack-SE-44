using System.Security.Cryptography;
using System.Text;

namespace Retrack.API.Services.Shared;

public static class FreightIdentity
{
    // Chỉ dùng làm định danh ổn định để retry không ghi hai lần; không dùng cho bảo mật.
    public static Guid InternalExpense(Guid batchId) => Guid.Parse(Convert.ToHexString(
        MD5.HashData(Encoding.UTF8.GetBytes("internal-shipping:" + batchId))));
}
