using System.Globalization;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Api.RateLimiting;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ArquitecturaBase.Api.Controllers;

/// <summary>
/// Canal único de avisos en vivo por SSE de la sesión autenticada (ADR 0043).
/// Transporta únicamente <c>{ type, id }</c> después de cada commit; nunca payloads de negocio ni datos personales.
/// </summary>
[ApiController]
[Route("api/live-notices")]
[Tags("LiveNotices")]
[Authorize]
[LongLivedStream]
[ProducesProblem(StatusCodes.Status404NotFound)]
[ProducesProblem(StatusCodes.Status429TooManyRequests)]
public sealed class LiveNoticesController(
    ILiveNoticeService liveNotices,
    IHostApplicationLifetime hostLifetime) : ControllerBase
{
    private const string LastEventIdHeader = "Last-Event-ID";
    private const string EmptyJson = "{}";
    private const string ReplacedJson = "{\"reason\":\"connection-limit\"}";

    [HttpGet]
    [ProducesResponseType<LiveNoticeResponse>(StatusCodes.Status200OK, "text/event-stream")]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        // M14: a tab that reconnects says where it was, so it catches up on what it missed instead of reading every screen again.
        var opened = await liveNotices.OpenAsync(LiveNoticeResumePoint.Parse(Request.Headers[LastEventIdHeader].ToString()), cancellationToken);
        if (opened.IsFailure)
        {
            return opened.ToActionResult(this);
        }

        var stream = opened.Value;
        var sse = TypedResults.ServerSentEvents(
            FormatFramesAsync(stream, hostLifetime.ApplicationStopping, HttpContext.RequestAborted));

        return new SseStreamActionResult(stream, sse);
    }

    private static async IAsyncEnumerable<SseItem<string>> FormatFramesAsync(
        LiveNoticeStreamResponse stream,
        CancellationToken applicationStopping,
        [EnumeratorCancellation] CancellationToken requestAborted)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestAborted, applicationStopping);

        await foreach (var frame in stream.Frames.WithCancellation(linked.Token))
        {
            yield return ToSseItem(frame);
        }
    }

    private static SseItem<string> ToSseItem(LiveNoticeFrame frame) => frame.Kind switch
    {
        LiveNoticeFrameKind.Ready => new SseItem<string>(
            JsonSerializer.Serialize(new ReadyPayload(1, frame.Epoch?.ToString("N"), frame.Resumed, frame.EventId ?? 0), JsonSerializerOptions.Web),
            "ready")
        {
            ReconnectionInterval = frame.ReconnectionInterval,
        },
        LiveNoticeFrameKind.Notice => new SseItem<string>(
            JsonSerializer.Serialize(frame.Notice!, JsonSerializerOptions.Web),
            "notice")
        {
            EventId = frame.EventId?.ToString(CultureInfo.InvariantCulture),
        },
        LiveNoticeFrameKind.Ping => new SseItem<string>(EmptyJson, "ping"),
        LiveNoticeFrameKind.Resync => new SseItem<string>(EmptyJson, "resync"),
        LiveNoticeFrameKind.Replaced => new SseItem<string>(ReplacedJson, "replaced"),
        _ => new SseItem<string>(EmptyJson, "ping"),
    };

    // M14: the epoch and the last id published when the stream opened are where the tab resumes on its next reconnection.
    private sealed record ReadyPayload(int V, string? Epoch, bool Resumed, long Last);

    private sealed class SseStreamActionResult(LiveNoticeStreamResponse stream, IResult inner) : IActionResult
    {
        public async Task ExecuteResultAsync(ActionContext context)
        {
            await using (stream)
            {
                context.HttpContext.Response.Headers.CacheControl = "no-cache, no-store";
                context.HttpContext.Response.Headers["X-Accel-Buffering"] = "no";
                await inner.ExecuteAsync(context.HttpContext);
            }
        }
    }
}
