using MediatR;
using Microsoft.Extensions.Logging;
using RiverLi.Blog.Infrastructure.Shared.Auth;
using RiverLi.DDD.Core.Application.Common.Models;
using riverli.blog.services.file.Application.Constants;
using riverli.blog.services.file.Application.Interfaces;
using riverli.blog.services.file.Domain.Entities;
using RiverLi.DDD.Core.Application.Common.Interfaces;

namespace riverli.blog.services.file.Application.Features.Files.Commands;

/// <summary>
/// 上传文件处理器
/// </summary>
public class UploadFileHandler : IRequestHandler<UploadFileCommand, Result<Guid>>
{
    private readonly IFileRepository _fileRepository;
    private readonly IFileTagRepository _tagRepository;
    private readonly IStorageService _storageService;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<UploadFileHandler> _logger;

    public UploadFileHandler(
        IFileRepository fileRepository,
        IFileTagRepository tagRepository,
        IStorageService storageService,
        ICurrentUser currentUser,
        ILogger<UploadFileHandler> logger)
    {
        _fileRepository = fileRepository;
        _tagRepository = tagRepository;
        _storageService = storageService;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<Result<Guid>> Handle(UploadFileCommand request, CancellationToken cancellationToken)
    {
        var file = request.File;

        if (file is null || file.Length == 0)
            return Result<Guid>.FailResult("请选择要上传的文件", 400);

        // 校验文件大小
        if (file.Length > FileConstants.MaxFileSize)
            return Result<Guid>.FailResult($"文件大小不能超过 {FileConstants.MaxFileSize / 1024 / 1024}MB", 400);

        // P0：扩展名 + MIME 配对白名单（拒绝可执行/脚本/双扩展名/伪装类型）
        if (!FileSecurity.TryValidateUpload(file.FileName, file.ContentType, imageOnly: false, out var uploadError))
            return Result<Guid>.FailResult(uploadError, 400);

        // 确定存储桶；用户指定桶时做白名单字符校验，防桶路径穿越
        string bucket;
        if (!string.IsNullOrWhiteSpace(request.Bucket))
        {
            if (!FileSecurity.IsValidBucket(request.Bucket))
                return Result<Guid>.FailResult("存储桶名称不合法", 400);
            bucket = request.Bucket;
        }
        else
        {
            bucket = DetermineBucket(file.FileName);
        }

        // 上传到存储服务
        await using var stream = file.OpenReadStream();
        var storageResult = await _storageService.UploadAsync(
            file.FileName, file.ContentType, stream, bucket, cancellationToken);

        if (!storageResult.Success)
            return Result<Guid>.FailResult($"文件上传失败: {storageResult.ErrorMessage}", 500);

        // 创建文件实体
        var extension = Path.GetExtension(file.FileName).TrimStart('.').ToLowerInvariant();
        var fileItem = new FileItem
        {
            FileName = file.FileName,
            StoredName = storageResult.StoredName,
            Extension = extension,
            ContentType = file.ContentType,
            FileSize = storageResult.FileSize,
            Bucket = bucket,
            StoragePath = storageResult.StoragePath,
            Url = storageResult.Url,
            ThumbnailUrl = storageResult.ThumbnailUrl,
            DirectoryId = request.DirectoryId,
            Width = storageResult.Width,
            Height = storageResult.Height,
            IsPublic = request.IsPublic,
            Description = request.Description,
            Creator = _currentUser.Id
        };

        // 关联标签
        if (request.TagIds is { Count: > 0 })
        {
            foreach (var tagId in request.TagIds)
            {
                var tag = await _tagRepository.GetByIdAsync(tagId, cancellationToken);
                if (tag is not null)
                    fileItem.AddTag(tag);
            }
        }

        await _fileRepository.AddAsync(fileItem, cancellationToken);
        await _fileRepository.UnitOfWork.SaveEntitiesAsync(cancellationToken);

        _logger.LogInformation("文件上传成功: {FileName}, 大小: {FileSize}, ID: {FileId}",
            file.FileName, storageResult.FileSize, fileItem.Id);

        return Result<Guid>.SuccessResult(fileItem.Id, "文件上传成功");
    }

    private static string DetermineBucket(string fileName)
    {
        var extension = Path.GetExtension(fileName).TrimStart('.');
        return FileSecurity.IsImageExtension(extension)
            ? FileConstants.ImageBucket
            : FileConstants.DefaultBucket;
    }
}
