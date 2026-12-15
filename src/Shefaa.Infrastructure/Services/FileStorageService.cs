using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shefaa.Application.Interfaces;

namespace Shefaa.Infrastructure.Services;

public class StorageSettings
{
    /// <summary>"Local" (default) or "S3" (works with AWS S3, Cloudflare R2, MinIO, DigitalOcean Spaces).</summary>
    public string Provider { get; set; } = "Local";

    /// <summary>Base directory for local storage (relative to ContentRootPath if not rooted).</summary>
    public string LocalPath { get; set; } = Path.Combine("App_Data", "uploads", "attachments");

    // S3-compatible cloud settings
    public string? Endpoint { get; set; }
    public string? Bucket { get; set; }
    public string? Region { get; set; } = "us-east-1";
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
}

public class LocalFileStorageService : IFileStorageService
{
    private readonly IWebHostEnvironment _env;
    private readonly StorageSettings _settings;
    private readonly ILogger<LocalFileStorageService> _logger;

    public string ProviderName => "Local";

    public LocalFileStorageService(
        IWebHostEnvironment env,
        IOptions<StorageSettings> settings,
        ILogger<LocalFileStorageService> logger)
    {
        _env = env;
        _settings = settings.Value;
        _logger = logger;
    }

    private string GetRoot()
    {
        var configured = string.IsNullOrWhiteSpace(_settings.LocalPath)
            ? Path.Combine("App_Data", "uploads", "attachments")
            : _settings.LocalPath;
        return Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(_env.ContentRootPath, configured);
    }

    public async Task<string> SaveAsync(Stream stream, string fileName, string contentType, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var storageKey = $"{Guid.NewGuid():N}{ext}";
        var root = GetRoot();
        Directory.CreateDirectory(root);
        var fullPath = Path.Combine(root, storageKey);

        await using var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);
        await stream.CopyToAsync(fs, ct);
        return storageKey;
    }

    public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct = default)
    {
        var safeFileName = Path.GetFileName(storageKey);
        if (string.IsNullOrWhiteSpace(safeFileName)) return Task.FromResult<Stream?>(null);

        var privatePath = Path.Combine(GetRoot(), safeFileName);
        if (File.Exists(privatePath))
            return Task.FromResult<Stream?>(new FileStream(privatePath, FileMode.Open, FileAccess.Read, FileShare.Read));

        // Backward-compatibility fallback for legacy files under wwwroot
        var legacyPath = Path.Combine(_env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot"), "uploads", "attachments", safeFileName);
        if (File.Exists(legacyPath))
            return Task.FromResult<Stream?>(new FileStream(legacyPath, FileMode.Open, FileAccess.Read, FileShare.Read));

        return Task.FromResult<Stream?>(null);
    }

    public Task DeleteAsync(string storageKey, CancellationToken ct = default)
    {
        var safeFileName = Path.GetFileName(storageKey);
        if (string.IsNullOrWhiteSpace(safeFileName)) return Task.CompletedTask;

        try
        {
            var privatePath = Path.Combine(GetRoot(), safeFileName);
            if (File.Exists(privatePath)) File.Delete(privatePath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete local file {Key}", safeFileName);
        }
        return Task.CompletedTask;
    }
}

/// <summary>
/// Lightweight S3-compatible (AWS S3 / Cloudflare R2 / MinIO) storage client using AWS Signature V4 over HttpClient,
/// requiring zero external SDK packages.
/// </summary>
public class S3FileStorageService : IFileStorageService
{
    private readonly StorageSettings _settings;
    private readonly HttpClient _http;
    private readonly ILogger<S3FileStorageService> _logger;

    public string ProviderName => "S3";

    public S3FileStorageService(IOptions<StorageSettings> settings, HttpClient http, ILogger<S3FileStorageService> logger)
    {
        _settings = settings.Value;
        _http = http;
        _logger = logger;
    }

    private Uri BuildObjectUri(string key)
    {
        var endpoint = (_settings.Endpoint ?? throw new InvalidOperationException("Storage:Endpoint is required for S3 provider.")).TrimEnd('/');
        var bucket = _settings.Bucket ?? throw new InvalidOperationException("Storage:Bucket is required for S3 provider.");
        return new Uri($"{endpoint}/{bucket}/{Uri.EscapeDataString(key)}");
    }

    public async Task<string> SaveAsync(Stream stream, string fileName, string contentType, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var key = $"attachments/{Guid.NewGuid():N}{ext}";

        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        var payload = ms.ToArray();

        var uri = BuildObjectUri(key);
        using var req = new HttpRequestMessage(HttpMethod.Put, uri)
        {
            Content = new ByteArrayContent(payload)
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        SignRequest(req, payload);

        var res = await _http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        return key;
    }

    public async Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct = default)
    {
        var uri = BuildObjectUri(storageKey);
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        SignRequest(req, Array.Empty<byte>());

        var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) return null;

        var ms = new MemoryStream();
        await res.Content.CopyToAsync(ms, ct);
        ms.Position = 0;
        return ms;
    }

    public async Task DeleteAsync(string storageKey, CancellationToken ct = default)
    {
        try
        {
            var uri = BuildObjectUri(storageKey);
            using var req = new HttpRequestMessage(HttpMethod.Delete, uri);
            SignRequest(req, Array.Empty<byte>());
            await _http.SendAsync(req, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete S3 object {Key}", storageKey);
        }
    }

    private void SignRequest(HttpRequestMessage request, byte[] payload)
    {
        var accessKey = _settings.AccessKey ?? string.Empty;
        var secretKey = _settings.SecretKey ?? string.Empty;
        var region = string.IsNullOrWhiteSpace(_settings.Region) ? "us-east-1" : _settings.Region;
        var now = DateTime.UtcNow;
        var amzDate = now.ToString("yyyyMMddTHHmmssZ");
        var dateStamp = now.ToString("yyyyMMdd");
        var payloadHash = Hex(SHA256.HashData(payload));

        request.Headers.Host = request.RequestUri!.Authority;
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);

        var canonicalHeaders = $"host:{request.RequestUri.Authority}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalRequest = $"{request.Method.Method}\n{request.RequestUri.AbsolutePath}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var credentialScope = $"{dateStamp}/{region}/s3/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest)))}";

        var kDate = Hmac(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStamp);
        var kRegion = Hmac(kDate, region);
        var kService = Hmac(kRegion, "s3");
        var kSigning = Hmac(kService, "aws4_request");
        var signature = Hex(Hmac(kSigning, stringToSign));

        request.Headers.TryAddWithoutValidation(
            "Authorization",
            $"AWS4-HMAC-SHA256 Credential={accessKey}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}");
    }

    private static byte[] Hmac(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}
