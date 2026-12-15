using Shefaa.Application.Common;
using Shefaa.Application.DTOs.Audit;

namespace Shefaa.Application.Interfaces;

public interface IAuditLogService
{
    Task LogAsync(string action, string entityName, string? entityId = null, string? details = null, string? userId = null, string? userEmail = null, string? userRole = null, CancellationToken ct = default);
    Task<PagedResult<AuditLogDto>> GetPagedAsync(int page, int pageSize, string? entityName = null, string? action = null, string? search = null, DateTime? fromDate = null, DateTime? toDate = null, CancellationToken ct = default);
}
