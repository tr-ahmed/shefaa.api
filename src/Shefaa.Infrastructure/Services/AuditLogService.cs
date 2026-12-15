using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Shefaa.Application.Common;
using Shefaa.Application.DTOs.Audit;
using Shefaa.Application.Interfaces;
using Shefaa.Domain.Audit;
using Shefaa.Infrastructure.Persistence;

namespace Shefaa.Infrastructure.Services;

public class AuditLogService : IAuditLogService
{
    private readonly ShefaaDbContext _db;
    private readonly IHttpContextAccessor _http;

    public AuditLogService(ShefaaDbContext db, IHttpContextAccessor http)
    {
        _db = db;
        _http = http;
    }

    public async Task LogAsync(
        string action,
        string entityName,
        string? entityId = null,
        string? details = null,
        string? userId = null,
        string? userEmail = null,
        string? userRole = null,
        CancellationToken ct = default)
    {
        var ctx = _http.HttpContext;
        var principal = ctx?.User;

        var entry = new AuditLog
        {
            UserId = userId ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier),
            UserEmail = userEmail ?? principal?.FindFirstValue(ClaimTypes.Email),
            UserRole = userRole ?? principal?.FindAll(ClaimTypes.Role).Select(c => c.Value).FirstOrDefault(),
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            Details = details,
            IpAddress = ctx?.Connection.RemoteIpAddress?.ToString(),
            CreatedAt = DateTime.UtcNow
        };

        _db.AuditLogs.Add(entry);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<AuditLogDto>> GetPagedAsync(
        int page,
        int pageSize,
        string? entityName = null,
        string? action = null,
        string? search = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.AuditLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(entityName))
            query = query.Where(a => a.EntityName == entityName);
        if (!string.IsNullOrWhiteSpace(action))
            query = query.Where(a => a.Action == action);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(a =>
                (a.UserEmail != null && a.UserEmail.ToLower().Contains(s)) ||
                (a.Details != null && a.Details.ToLower().Contains(s)) ||
                (a.EntityId != null && a.EntityId.ToLower().Contains(s)));
        }
        if (fromDate.HasValue)
            query = query.Where(a => a.CreatedAt >= fromDate.Value);
        if (toDate.HasValue)
            query = query.Where(a => a.CreatedAt <= toDate.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AuditLogDto
            {
                Id = a.Id,
                UserId = a.UserId,
                UserEmail = a.UserEmail,
                UserRole = a.UserRole,
                Action = a.Action,
                EntityName = a.EntityName,
                EntityId = a.EntityId,
                Details = a.Details,
                IpAddress = a.IpAddress,
                CreatedAt = a.CreatedAt
            })
            .ToListAsync(ct);

        return new PagedResult<AuditLogDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize
        };
    }
}
