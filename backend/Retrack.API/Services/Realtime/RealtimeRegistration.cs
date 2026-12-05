using Microsoft.AspNetCore.Http.Connections;

namespace Retrack.API.Services.Realtime;

public static class RealtimeRegistration
{
    public static IServiceCollection AddRealtime(this IServiceCollection services)
    {
        services.AddSignalR();
        services.AddSingleton<RealtimeTicketStore>(_ => new RealtimeTicketStore());
        services.AddSingleton<RealtimeSignalPublisher>();
        services.AddSingleton<IRealtimeSignalQueue>(sp => sp.GetRequiredService<RealtimeSignalPublisher>());
        services.AddHostedService(sp => sp.GetRequiredService<RealtimeSignalPublisher>());
        services.AddSingleton<RealtimeChangeInterceptor>();
        return services;
    }

    // Chỉ WebSocket: client bỏ bước negotiate nên mỗi lần nối dùng đúng một vé.
    public static void MapRealtime(this IEndpointRouteBuilder app) =>
        app.MapHub<RealtimeHub>(RealtimeHub.Path, options => options.Transports = HttpTransportType.WebSockets);
}
