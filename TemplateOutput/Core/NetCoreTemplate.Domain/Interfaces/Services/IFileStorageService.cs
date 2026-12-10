namespace NetCoreTemplate.Domain.Interfaces.Services;

public interface IFileStorageService
{
    /// <summary><paramref name="ownerId"/> verilirse dosya adına gömülür; bkz. <see cref="StoredFileName"/>.</summary>
    Task<string> UploadFileAsync(string fileName, string containerName, Stream content, CancellationToken cancellationToken = default, Guid? ownerId = null);
    Task<bool> DeleteFileAsync(string fileUrl, CancellationToken cancellationToken = default);
    Task<bool> FileExistsAsync(string fileUrl, CancellationToken cancellationToken = default);
    Task<string> GetPublicUrlAsync(string fileUrl);
}
