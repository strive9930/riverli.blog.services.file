using MediatR;
using RiverLi.DDD.Core.Application.Common.Interfaces;
using RiverLi.DDD.Core.Application.Common.Models;
using riverli.blog.services.file.Application.Constants;
using riverli.blog.services.file.Application.DTOs;
using riverli.blog.services.file.Application.Interfaces;

namespace riverli.blog.services.file.Application.Features.Files.Queries;

public class GetFileHandler : IRequestHandler<GetFileQuery, Result<FileDto>>
{
    private readonly IFileRepository _fileRepository;
    private readonly ICurrentUser _currentUser;

    public GetFileHandler(IFileRepository fileRepository, ICurrentUser currentUser)
    {
        _fileRepository = fileRepository;
        _currentUser = currentUser;
    }

    public async Task<Result<FileDto>> Handle(GetFileQuery request, CancellationToken cancellationToken)
    {
        var file = await _fileRepository.GetByIdAsync(request.FileId, cancellationToken);
        // P0：私有文件非所有者/管理员一律 404（不泄露存在性）；公开文件已登录用户可读
        if (file is null || file.IsDeleted || !FileSecurity.CanRead(file.IsPublic, file.Creator, _currentUser))
            return Result<FileDto>.FailResult("文件不存在", 404);

        var dto = MapToDto(file);
        return Result<FileDto>.SuccessResult(dto);
    }

    private static FileDto MapToDto(Domain.Entities.FileItem file)
    {
        return new FileDto
        {
            Id = file.Id,
            FileName = file.FileName,
            StoredName = file.StoredName,
            Extension = file.Extension,
            ContentType = file.ContentType,
            FileSize = file.FileSize,
            Url = file.Url,
            ThumbnailUrl = file.ThumbnailUrl,
            DirectoryId = file.DirectoryId,
            DirectoryName = file.Directory?.Name,
            Width = file.Width,
            Height = file.Height,
            IsPublic = file.IsPublic,
            DownloadCount = file.DownloadCount,
            Description = file.Description,
            Tags = file.Tags.Select(t => new FileTagDto
            {
                Id = t.Id,
                Name = t.Name,
                Color = t.Color,
                CreateTime = t.CreateTime
            }).ToList(),
            CreateTime = file.CreateTime,
            Creator = file.Creator,
            UpdateTime = file.UpdateTime
        };
    }
}
