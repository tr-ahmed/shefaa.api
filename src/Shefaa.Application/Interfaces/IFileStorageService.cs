namespace Shefaa.Application.Interfaces;

/// <summary>
/// Abstraction for storing and retrieving uploaded files (Local disk, S3/R2, Azure Blob, etc.).
/// </summary>
public interface IFileStorageService
{
    string ProviderName { get; }
    Task<string> SaveAsync(Stream stream, string fileName, string contentType, CancellationToken ct = default);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct = default);
    Task DeleteAsync(string storageKey, CancellationToken ct = default);
}
