using Microsoft.AspNetCore.SignalR;

namespace Retrack.API.Services.Realtime;

/// <summary>
/// Kênh đẩy tín hiệu "dữ liệu đã đổi". Hub không có phương thức cho client gọi và không gửi dữ liệu nghiệp vụ:
/// nhận tín hiệu xong, giao diện tải lại qua API thường (đã kiểm tra quyền).
/// </summary>
public sealed class RealtimeHub(RealtimeTicketStore tickets) : Hub
{
    public const string Path = "/hubs/realtime";
    public const string ChangedEvent = "changed";
    public static string UserGroup(Guid userId) => $"user:{userId:N}";
    public static string RoleGroup(string role) => $"role:{role}";

    public override async Task OnConnectedAsync()
    {
        var identity = tickets.Consume(Context.GetHttpContext()?.Request.Query["access_token"]);
        if (identity == null) { Context.Abort(); return; }
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(identity.UserId));
        await Groups.AddToGroupAsync(Context.ConnectionId, RoleGroup(identity.Role));
        await base.OnConnectedAsync();
    }
}
