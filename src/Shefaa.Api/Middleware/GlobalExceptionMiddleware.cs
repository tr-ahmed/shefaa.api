using System.Net;
using System.Text.Json;
using Shefaa.Application.Common;

namespace Shefaa.Api.Middleware;

/// <summary>
/// Catches unhandled exceptions and returns a uniform ApiResponse&lt;object&gt;.
/// </summary>
public class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;
    private readonly IWebHostEnvironment _env;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger, IWebHostEnvironment env)
    {
        _next = next;
        _logger = logger;
        _env = env;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
            await HandleAsync(context, ex);
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase
    };

    private async Task HandleAsync(HttpContext context, Exception ex)
    {
        if (context.Response.HasStarted)
        {
            _logger.LogWarning("Response already started; cannot write error response for {Path}", context.Request.Path);
            return;
        }

        var status = ex switch
        {
            KeyNotFoundException => HttpStatusCode.NotFound,
            UnauthorizedAccessException => context.User.Identity?.IsAuthenticated == true
                ? HttpStatusCode.Forbidden
                : HttpStatusCode.Unauthorized,
            ArgumentException => HttpStatusCode.BadRequest,
            InvalidOperationException => HttpStatusCode.BadRequest,
            _ => HttpStatusCode.InternalServerError
        };

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = (int)status;

        var showDetails = _env.IsDevelopment() || context.User.IsInRole("SystemAdmin");
        var response = ApiResponse.Fail(
            status == HttpStatusCode.InternalServerError ? "An unexpected error occurred." : ex.Message,
            showDetails && status == HttpStatusCode.InternalServerError
                ? new[] { ex.GetType().Name, ex.Message, ex.InnerException?.Message ?? string.Empty }
                : Array.Empty<string>()
        );

        await context.Response.WriteAsync(JsonSerializer.Serialize(response, JsonOptions));
    }
}