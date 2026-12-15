using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Shefaa.Api.Hubs;

/// <summary>
/// Real-time hub for live notifications, appointment chat messages, and clinic queue updates.
/// </summary>
[Authorize]
public class NotificationHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrEmpty(userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId}");
        }
        await base.OnConnectedAsync();
    }

    public async Task JoinClinicQueue(int clinicId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"clinic-queue:{clinicId}");
    }

    public async Task LeaveClinicQueue(int clinicId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"clinic-queue:{clinicId}");
    }
}
