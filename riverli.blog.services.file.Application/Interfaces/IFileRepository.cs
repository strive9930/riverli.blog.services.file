using RiverLi.DDD.Core.Domain.Repositories;
using riverli.blog.services.file.Domain.Entities;

namespace riverli.blog.services.file.Application.Interfaces;

/// <summary>
/// 文件仓储接口
/// </summary>
public interface IFileRepository
{
    IUnitOfWork UnitOfWork { get; }

    Task<FileItem?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<FileItem?> GetByStoredNameAsync(string storedName, CancellationToken cancellationToken = default);
    // viewerId/viewerIsAdmin 用于可见性过滤：公开文件或所有者本人可见，管理员全可见；
    // 默认（未传 viewer）仅返回公开文件，安全默认。
    Task<(IReadOnlyList<FileItem> Items, int TotalCount)> GetPagedListAsync(
        Guid? directoryId = null, string? keyword = null, string? contentType = null,
        int pageIndex = 1, int pageSize = 20, CancellationToken cancellationToken = default,
        string? viewerId = null, bool viewerIsAdmin = false);
    Task<List<FileItem>> GetByTagIdAsync(Guid tagId, CancellationToken cancellationToken = default,
        string? viewerId = null, bool viewerIsAdmin = false);
    Task<List<FileItem>> GetByDirectoryIdRecursiveAsync(Guid directoryId, CancellationToken cancellationToken = default);

    Task<FileItem> AddAsync(FileItem entity, CancellationToken cancellationToken = default);
    Task<FileItem> UpdateAsync(FileItem entity, CancellationToken cancellationToken = default);
    Task DeleteAsync(FileItem entity, CancellationToken cancellationToken = default);
}
