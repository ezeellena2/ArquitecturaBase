using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Services;

public interface ILiveNoticeService
{
    Task<Result<LiveNoticeStreamResponse>> OpenAsync(LiveNoticeResumePoint? resumeFrom, CancellationToken cancellationToken);
}
