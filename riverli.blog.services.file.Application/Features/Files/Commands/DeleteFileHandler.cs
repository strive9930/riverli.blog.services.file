using MediatR;
using Microsoft.Extensions.Logging;
using RiverLi.DDD.Core.Application.Common.Interfaces;
using RiverLi.DDD.Core.Application.Common.Models;
using riverli.blog.services.file.Application.Constants;
using riverli.blog.services.file.Application.Interfaces;

namespace riverli.blog.services.file.Application.Features.Files.Commands;

public class DeleteFileHandler : IRequestHandler<DeleteFileCommand, Result>
{
    private readonly IFileRepository _fileRepository;
    private readonly IStorageService _storageService;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<DeleteFileHandler> _logger;

    public DeleteFileHandler(IFileRepository fileRepository, IStorageService storageService,
        ICurrentUser currentUser, ILogger<DeleteFileHandler> logger)
    {
        _fileRepository = fileRepository;
        _storageService = storageService;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<Result> Handle(DeleteFileCommand request, CancellationToken cancellationToken)
    {
        var file = await _fileRepository.GetByIdAsync(request.FileId, cancellationToken);
        if (file is null || file.IsDeleted)
            return Result.FailResult("文件不存在", 404);

        // P0：删除仅所有者或管理员（Creator 为空的存量文件仅 Admin）
        if (!FileSecurity.CanModify(file.Creator, _currentUser))
            return Result.FailResult("无权删除该文件", 403);

        // 删除存储文件
        await _storageService.DeleteAsync(file.StoragePath, cancellationToken);

        // 软删除数据库记录
        file.MarkAsDeleted();
        await _fileRepository.UpdateAsync(file, cancellationToken);
        await _fileRepository.UnitOfWork.SaveEntitiesAsync(cancellationToken);

        _logger.LogInformation("文件已删除: {FileId} {FileName}", file.Id, file.FileName);
        return Result.SuccessResult("文件删除成功");
    }
}
