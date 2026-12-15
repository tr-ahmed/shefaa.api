using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shefaa.Application.DTOs.Messaging;
using Shefaa.Application.Interfaces;

namespace Shefaa.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class MessagesController : ControllerBase
{
    private readonly IMessageService _messages;

    public MessagesController(IMessageService messages) => _messages = messages;

    [HttpGet("appointment/{appointmentId:int}")]
    public async Task<IActionResult> GetByAppointment(int appointmentId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == null) return Unauthorized();
        var result = await _messages.GetByAppointmentAsync(appointmentId, userId, ct);
        if (!result.Success)
            return result.Errors.Contains("FORBIDDEN") ? Forbid() : NotFound(result);
        return Ok(result.Data);
    }

    [HttpPost]
    public async Task<IActionResult> Send([FromBody] SendMessageRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == null) return Unauthorized();
        var result = await _messages.SendAsync(request, userId, ct);
        if (!result.Success)
            return result.Errors.Contains("FORBIDDEN") ? Forbid() : BadRequest(result);
        return Ok(result);
    }

    [HttpPost("appointment/{appointmentId:int}/read")]
    public async Task<IActionResult> MarkRead(int appointmentId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == null) return Unauthorized();
        var result = await _messages.MarkAppointmentMessagesReadAsync(appointmentId, userId, ct);
        return Ok(result);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (userId == null) return Unauthorized();
        var count = await _messages.GetUnreadCountAsync(userId, ct);
        return Ok(new { unreadCount = count });
    }
}
