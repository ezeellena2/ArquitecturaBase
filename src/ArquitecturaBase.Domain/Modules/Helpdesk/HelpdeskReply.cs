using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>Qué clase de mensaje de la empresa viaja por la cola de respuestas: una respuesta común o una adhesión («A mí también me pasa»).</summary>
public enum HelpdeskReplyKind
{
    Reply,
    MeToo,
}

/// <summary>El estado del envío de una respuesta a Jira: «Enviando», enviada y «No se pudo enviar».</summary>
public enum HelpdeskReplyState
{
    Sending,
    Sent,
    Failed,
}

/// <summary>
/// La respuesta de quien pidió o sigue un pedido, o una adhesión con «A mí también me pasa» (ADR 0036, enmiendas de fases 2 y 4).
/// Se escribe sólo con el ticket creado, se guarda en la base y la manda el worker del envío como un comentario del ticket, con la
/// cola del pedido: la reserva con dueño y vencimiento, el efecto fuera de la transacción y la confirmación. El comentario lleva
/// <see cref="CommentMarker"/>: después de un alta incierta, el intento siguiente lo busca antes de comentar otra vez. Los fallos
/// esperan como los del pedido, y desde el <see cref="HelpdeskRequest.FailedFromAttempt"/>.º la respuesta se ve «No se pudo enviar»,
/// sin dejar de reintentarse.
/// </summary>
public sealed class HelpdeskReply : Entity, IAuditable
{
    /// <summary>Lo mismo que la descripción del pedido.</summary>
    public const int MaxTextLength = HelpdeskRequest.MaxDescriptionLength;

    private HelpdeskReply() { }

    public Guid RequestId { get; private set; }
    public HelpdeskReplyKind Kind { get; private set; } = HelpdeskReplyKind.Reply;

    /// <summary>El ticket del pedido y quién escribió el mensaje al crearlo: lo que necesita el comentario.</summary>
    public string TicketKey { get; private set; } = "";
    public Guid AuthorUserId { get; private set; }
    public string AuthorName { get; private set; } = "";
    public string? AuthorEmail { get; private set; }
    public string? ScreenName { get; private set; }
    public string? ScreenPath { get; private set; }
    public string? LastTraceId { get; private set; }
    public string? AppVersion { get; private set; }
    public string Text { get; private set; } = "";
    public HelpdeskReplyState State { get; private set; }

    /// <summary>El id del comentario en Jira, una vez enviada.</summary>
    public string? CommentId { get; private set; }

    /// <summary>Los intentos fallidos o inciertos.</summary>
    public int Attempts { get; private set; }

    /// <summary>Cuándo le toca el próximo intento; nulo una vez enviada.</summary>
    public DateTime? NextAttemptAtUtc { get; private set; }

    /// <summary>El último intento pudo haber comentado: el siguiente busca la marca antes de comentar otra vez.</summary>
    public bool LastAttemptUncertain { get; private set; }
    public Guid? LeaseOwner { get; private set; }
    public DateTime? LeaseExpiresAtUtc { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    /// <summary>La marca del comentario en Jira, con la que se lo busca antes de reintentar.</summary>
    public string CommentMarker => MarkerOf(Id);

    public static string MarkerOf(Guid replyId) => $"respuesta-{replyId:D}";

    /// <summary>La respuesta al pedido, recortada: obligatoria, guardable y hasta <see cref="MaxTextLength"/> caracteres.</summary>
    public static Result<HelpdeskReply> Create(HelpdeskRequest request, Guid authorUserId, string authorName, string? text, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfEqual(authorUserId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(authorName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(authorName.Length, HelpdeskRequest.MaxRequesterNameLength, nameof(authorName));
        if (request.TicketKey is null) return HelpdeskReplyErrors.TicketMissing;

        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0) return HelpdeskReplyErrors.TextRequired;
        if (trimmed.Length > MaxTextLength) return HelpdeskReplyErrors.TextTooLong;
        if (!StorableText.IsStorable(trimmed)) return HelpdeskReplyErrors.TextInvalid;

        return new HelpdeskReply
        {
            RequestId = request.Id,
            Kind = HelpdeskReplyKind.Reply,
            TicketKey = request.TicketKey,
            AuthorUserId = authorUserId,
            AuthorName = authorName,
            Text = trimmed,
            State = HelpdeskReplyState.Sending,
            NextAttemptAtUtc = nowUtc,
        };
    }

    internal static Result<HelpdeskReply> CreateMeToo(
        HelpdeskRequest request,
        Guid authorUserId,
        string authorName,
        string authorEmail,
        string screenName,
        string screenPath,
        string? lastTraceId,
        string appVersion,
        string? text,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TicketKey is null) return HelpdeskReplyErrors.TicketMissing;

        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length > MaxTextLength) return HelpdeskReplyErrors.TextTooLong;
        if (trimmed.Length > 0 && !StorableText.IsStorable(trimmed)) return HelpdeskReplyErrors.TextInvalid;

        return new HelpdeskReply
        {
            RequestId = request.Id,
            Kind = HelpdeskReplyKind.MeToo,
            TicketKey = request.TicketKey,
            AuthorUserId = authorUserId,
            AuthorName = authorName,
            AuthorEmail = authorEmail,
            ScreenName = screenName,
            ScreenPath = screenPath,
            LastTraceId = lastTraceId,
            AppVersion = appVersion,
            Text = trimmed,
            State = HelpdeskReplyState.Sending,
            NextAttemptAtUtc = nowUtc,
        };
    }

    /// <summary>
    /// Toma la respuesta hasta <paramref name="untilUtc"/> si le toca y nadie más la tiene, como el pedido. Una reserva
    /// vencida es un intento a medias que pudo haber comentado: se registra como incierto, no se toma y devuelve
    /// <see cref="HelpdeskReplyErrors.NotDue"/>; por eso quien reserva guarda con <c>CommitPolicy.OnAnyResult</c>.
    /// </summary>
    public Result Reserve(Guid owner, DateTime untilUtc, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(owner, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(untilUtc, nowUtc);
        if (State == HelpdeskReplyState.Sent) return HelpdeskReplyErrors.NotDue;
        if (LeaseOwner is { } current && current != owner && LeaseExpiresAtUtc > nowUtc) return HelpdeskReplyErrors.Reserved;
        if (LeaseOwner is not null && LeaseExpiresAtUtc <= nowUtc)
        {
            RecordUncertain(nowUtc);
            return HelpdeskReplyErrors.NotDue;
        }

        if (NextAttemptAtUtc is not { } next || next > nowUtc) return HelpdeskReplyErrors.NotDue;

        LeaseOwner = owner;
        LeaseExpiresAtUtc = untilUtc;
        return Result.Success();
    }

    /// <summary>Si la reserva sigue siendo de <paramref name="owner"/>: sólo así se confirma un fallo.</summary>
    public bool IsReservedBy(Guid owner, DateTime nowUtc) => LeaseOwner == owner && LeaseExpiresAtUtc > nowUtc;

    /// <summary>El comentario no se creó con certeza: cuenta un intento y el siguiente busca la marca antes de comentar.</summary>
    public void RecordUncertain(DateTime nowUtc)
    {
        LastAttemptUncertain = true;
        Fail(nowUtc);
    }

    /// <summary>Un intento fallido; no borra un alta incierta, que se sigue buscando hasta encontrar o crear el comentario.</summary>
    public void RecordFailure(DateTime nowUtc) => Fail(nowUtc);

    /// <summary>
    /// El comentario está en Jira: guarda su id una sola vez y suelta la reserva. Es un hecho, así que vale aunque la reserva
    /// ya no sea propia; el mismo id otra vez no cambia nada.
    /// </summary>
    public Result MarkSent(string commentId)
    {
        if (CommentId is not null)
        {
            return string.Equals(CommentId, commentId, StringComparison.Ordinal) ? Result.Success() : HelpdeskReplyErrors.CommentAlreadyRecorded;
        }

        if (string.IsNullOrWhiteSpace(commentId) || commentId.Length > HelpdeskSupportComment.MaxJiraCommentIdLength)
        {
            return HelpdeskReplyErrors.CommentIdInvalid;
        }

        CommentId = commentId;
        State = HelpdeskReplyState.Sent;
        NextAttemptAtUtc = null;
        LastAttemptUncertain = false;
        ReleaseLease();
        return Result.Success();
    }

    public override string ToString() =>
        $"HelpdeskReply {{ Id = {Id}, RequestId = {RequestId}, State = {State}, Attempts = {Attempts}, CommentId = {CommentId}, Text = [REDACTED] }}";

    private void Fail(DateTime nowUtc)
    {
        Attempts = checked(Attempts + 1);
        NextAttemptAtUtc = nowUtc.Add(HelpdeskRequest.RetryDelay(Attempts));
        if (Attempts >= HelpdeskRequest.FailedFromAttempt) State = HelpdeskReplyState.Failed;
        ReleaseLease();
    }

    private void ReleaseLease()
    {
        LeaseOwner = null;
        LeaseExpiresAtUtc = null;
    }
}
