using MediatR;
using Microsoft.Extensions.Logging;
using RiverLi.DDD.Core.Application.Common.Interfaces;
using RiverLi.DDD.Core.Application.Common.Models;
using riverli.blog.services.file.Application.Constants;
using riverli.blog.services.file.Application.Interfaces;

namespace riverli.blog.services.file.Application.Features.Tags.Commands;

public class DeleteTagHandler : IRequestHandler<DeleteTagCommand, Result>
{
    private readonly IFileTagRepository _tagRepository;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<DeleteTagHandler> _logger;

    public DeleteTagHandler(IFileTagRepository tagRepository, ICurrentUser currentUser,
        ILogger<DeleteTagHandler> logger)
    {
        _tagRepository = tagRepository;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<Result> Handle(DeleteTagCommand request, CancellationToken cancellationToken)
    {
        var tag = await _tagRepository.GetByIdAsync(request.TagId, cancellationToken);
        if (tag is null || tag.IsDeleted)
            return Result.FailResult("标签不存在", 404);

        // P0：删标签仅所有者或管理员（Creator 为空的存量标签仅 Admin）
        if (!FileSecurity.CanModify(tag.Creator, _currentUser))
            return Result.FailResult("无权删除该标签", 403);

        tag.MarkAsDeleted();
        await _tagRepository.UpdateAsync(tag, cancellationToken);
        await _tagRepository.UnitOfWork.SaveEntitiesAsync(cancellationToken);

        _logger.LogInformation("标签已删除: {TagId} {TagName}", tag.Id, tag.Name);
        return Result.SuccessResult("标签删除成功");
    }
}
