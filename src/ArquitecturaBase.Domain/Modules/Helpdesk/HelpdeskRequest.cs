using System.Globalization;
using System.Text;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>Qué cuenta el pedido: en Jira, un problema va como «Error» y una mejora como «Tarea».</summary>
public enum HelpdeskRequestType
{
    Problem,
    Improvement,
}

/// <summary>Por dónde llegó el pedido: la pantalla de la app o el chat de WhatsApp.</summary>
public enum HelpdeskRequestOrigin
{
    App,
    WhatsApp,
}

/// <summary>El estado del envío a Jira, no el del ticket: «Enviando», «Recibido» y «No se pudo enviar».</summary>
public enum HelpdeskRequestState
{
    Sending,
    Received,
    Failed,
}

/// <summary>
/// La categoría del estado del ticket en Jira («Por hacer», «En curso» y «Listo»): con el pedido recibido, da lo que ve la
/// persona («Recibido», «En curso» o «Resuelto»). Cambiar los estados del proyecto en Jira no la cambia.
/// </summary>
public enum HelpdeskTicketStatus
{
    ToDo,
    InProgress,
    Done,
    Deleted,
}

/// <summary>
/// Un pedido al soporte de la app (ADR 0036). La fila es su propia cola de envío: el worker la reserva con dueño y
/// vencimiento, crea el ticket fuera de la transacción y confirma el resultado. Después de un alta incierta, el intento
/// siguiente espera la búsqueda de Jira (<see cref="SearchDelay"/>) y busca antes de crear. Los fallos esperan cada vez más,
/// hasta una hora, y desde el <see cref="FailedFromAttempt"/>.º el pedido se ve «No se pudo enviar», sin dejar de reintentarse.
/// La fecha de envío es <see cref="CreatedAtUtc"/>, que completa el interceptor.
/// </summary>
public sealed class HelpdeskRequest : Entity, IAuditable
{
    public const int MaxTitleLength = 120;
    public const int MaxDescriptionLength = 4000;
    public const int MaxSearchTextLength = MaxTitleLength + 1 + MaxDescriptionLength;
    public const int MinSearchTermLength = 3;
    public const int MaxSearchTerms = 8;
    public const int MaxAttachments = 5;
    public const int MaxAttachmentBytes = 5 * 1024 * 1024;
    public const int MaxRequesterNameLength = AccountRules.DisplayNameMaxLength;
    public const int MaxRequesterEmailLength = Email.MaxLength;
    public const int MaxScreenNameLength = 120;
    public const int MaxScreenPathLength = 512;
    public const int MaxTraceIdLength = 64;
    public const int MaxAppVersionLength = 64;
    public const int MaxTicketKeyLength = 32;
    public const int FailedFromAttempt = 5;

    /// <summary>Lo que tarda la búsqueda de Jira en ver un ticket recién creado.</summary>
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromHours(1);

    public const string VideoKeyPrefix = "helpdesk/videos/";

    /// <summary>Lo que se acepta como captura, detectado por los bytes, nunca por el nombre ni el tipo declarado.</summary>
    public static IReadOnlyList<string> AttachmentContentTypes { get; } = ["image/png", "image/jpeg"];

    /// <summary>Lo que se acepta como video (MP4, MOV o WebM), detectado por los bytes en el alta.</summary>
    public static IReadOnlyList<string> VideoContentTypes { get; } = ["video/mp4", "video/quicktime", "video/webm"];

    /// <summary>La clave en el Storage de un video por subir: lleva el id de quien pide para que nadie reclame uno ajeno.</summary>
    public static string VideoKeyFor(Guid requesterUserId, Guid videoId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requesterUserId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(videoId, Guid.Empty);
        return $"{VideoKeyPrefix}{requesterUserId:D}/{videoId:D}";
    }

    private readonly List<HelpdeskRequestAttachment> attachments = [];
    private readonly List<HelpdeskSupportComment> supportComments = [];
    private readonly List<HelpdeskRequestFollower> followers = [];

    private HelpdeskRequest() { }

    public HelpdeskRequestType Type { get; private set; }
    public HelpdeskRequestOrigin Origin { get; private set; } = HelpdeskRequestOrigin.App;
    public Guid? ProposalId { get; private set; }
    public string Title { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string SearchText { get; private set; } = "";
    public Guid RequesterUserId { get; private set; }

    /// <summary>El nombre y el correo de la cuenta al crear: lo que vio el diálogo y lo que llega a Jira.</summary>
    public string RequesterName { get; private set; } = "";
    public string RequesterEmail { get; private set; } = "";
    public string ScreenName { get; private set; } = "";
    public string ScreenPath { get; private set; } = "";
    public string? LastTraceId { get; private set; }
    public string AppVersion { get; private set; } = "";
    public HelpdeskRequestState State { get; private set; }

    /// <summary>La clave del ticket (<c>SOP-132</c>) y su número, para ordenar SOP-99 antes que SOP-100.</summary>
    public string? TicketKey { get; private set; }
    public int? TicketNumber { get; private set; }

    /// <summary>Los intentos fallidos o inciertos.</summary>
    public int Attempts { get; private set; }

    /// <summary>Cuándo le toca el próximo intento; nulo una vez recibido.</summary>
    public DateTime? NextAttemptAtUtc { get; private set; }

    /// <summary>El último intento pudo haber creado el ticket: el siguiente lo busca antes de crear otro.</summary>
    public bool LastAttemptUncertain { get; private set; }
    public Guid? LeaseOwner { get; private set; }
    public DateTime? LeaseExpiresAtUtc { get; private set; }

    /// <summary>Las capturas, que EF agrega y lee con el pedido.</summary>
    public IReadOnlyCollection<HelpdeskRequestAttachment> Attachments => attachments;

    /// <summary>El video opcional subido al Storage antes del alta, confirmado como <c>StoredFile</c> con el pedido.</summary>
    public Guid? VideoFileId { get; private set; }

    /// <summary>La categoría del estado del ticket en Jira según la última consulta; nula hasta la primera.</summary>
    public HelpdeskTicketStatus? TicketStatus { get; private set; }

    /// <summary>Cuándo se cerró el ticket en Jira (<c>statuscategorychangedate</c> en «Listo», o el momento en que se vio eliminado); nula si sigue abierto o se reabrió.</summary>
    public DateTime? ClosedAtUtc { get; private set; }

    /// <summary>
    /// Cuándo llegó lo último nuevo para quien pidió (un comentario del soporte, o un estado que cambia lo que ve); nula si
    /// no hay nada nuevo desde que lo abrió.
    /// </summary>
    public DateTime? NewsAtUtc { get; private set; }

    /// <summary>Los comentarios del soporte para la persona, como estaban en Jira en la última consulta.</summary>
    public IReadOnlyCollection<HelpdeskSupportComment> SupportComments => supportComments;

    /// <summary>Quienes se sumaron al pedido con «A mí también me pasa» (fase 4).</summary>
    public IReadOnlyCollection<HelpdeskRequestFollower> Followers => followers;

    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    public static Result<HelpdeskRequest> Create(
        HelpdeskRequestType type,
        string title,
        string description,
        Guid requesterUserId,
        string requesterName,
        string requesterEmail,
        string screenName,
        string screenPath,
        string? lastTraceId,
        string appVersion,
        IReadOnlyList<Guid> attachmentFileIds,
        DateTime nowUtc,
        Guid? videoFileId = null) =>
        CreateCore(
            type,
            title,
            description,
            requesterUserId,
            requesterName,
            requesterEmail,
            HelpdeskRequestOrigin.App,
            proposalId: null,
            screenName,
            screenPath,
            lastTraceId,
            appVersion,
            attachmentFileIds,
            nowUtc,
            videoFileId);

    public static Result<HelpdeskRequest> CreateFromChannel(
        HelpdeskRequestType type,
        string title,
        string description,
        Guid requesterUserId,
        string requesterName,
        string requesterEmail,
        HelpdeskRequestOrigin origin,
        Guid proposalId,
        string appVersion,
        IReadOnlyList<Guid> attachmentFileIds,
        DateTime nowUtc)
    {
        if (!Enum.IsDefined(origin) || origin == HelpdeskRequestOrigin.App) return HelpdeskRequestErrors.OriginInvalid;
        if (proposalId == Guid.Empty) return HelpdeskRequestErrors.ProposalInvalid;

        return CreateCore(
            type,
            title,
            description,
            requesterUserId,
            requesterName,
            requesterEmail,
            origin,
            proposalId,
            screenName: "",
            screenPath: "",
            lastTraceId: null,
            appVersion,
            attachmentFileIds,
            nowUtc,
            videoFileId: null);
    }

    private static Result<HelpdeskRequest> CreateCore(
        HelpdeskRequestType type,
        string title,
        string description,
        Guid requesterUserId,
        string requesterName,
        string requesterEmail,
        HelpdeskRequestOrigin origin,
        Guid? proposalId,
        string screenName,
        string screenPath,
        string? lastTraceId,
        string appVersion,
        IReadOnlyList<Guid> attachmentFileIds,
        DateTime nowUtc,
        Guid? videoFileId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requesterUserId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(requesterName);
        ArgumentNullException.ThrowIfNull(requesterEmail);
        ArgumentNullException.ThrowIfNull(screenName);
        ArgumentNullException.ThrowIfNull(screenPath);
        ArgumentNullException.ThrowIfNull(appVersion);
        ArgumentNullException.ThrowIfNull(attachmentFileIds);

        // Lo que pone el servidor (la cuenta y la versión de la Api) no se pasa de largo: si pasa, es un bug.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(requesterName.Length, MaxRequesterNameLength, nameof(requesterName));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(requesterEmail.Length, MaxRequesterEmailLength, nameof(requesterEmail));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(appVersion.Length, MaxAppVersionLength, nameof(appVersion));

        if (!Enum.IsDefined(type)) return HelpdeskRequestErrors.TypeInvalid;

        var trimmedTitle = title?.Trim() ?? "";
        if (trimmedTitle.Length == 0) return HelpdeskRequestErrors.TitleRequired;
        if (trimmedTitle.Length > MaxTitleLength) return HelpdeskRequestErrors.TitleTooLong;
        if (!IsTitleText(trimmedTitle)) return HelpdeskRequestErrors.TitleInvalid;

        var trimmedDescription = description?.Trim() ?? "";
        if (trimmedDescription.Length == 0) return HelpdeskRequestErrors.DescriptionRequired;
        if (trimmedDescription.Length > MaxDescriptionLength) return HelpdeskRequestErrors.DescriptionTooLong;
        if (!StorableText.IsStorable(trimmedDescription)) return HelpdeskRequestErrors.DescriptionInvalid;

        // Lo que manda la pantalla da un error de validación, no un 500 de la base.
        if (!Fits(screenName, MaxScreenNameLength) || !Fits(screenPath, MaxScreenPathLength)) return HelpdeskRequestErrors.ScreenInvalid;
        if (lastTraceId is not null && !Fits(lastTraceId, MaxTraceIdLength)) return HelpdeskRequestErrors.TraceIdInvalid;

        if (attachmentFileIds.Count > MaxAttachments) return HelpdeskRequestErrors.TooManyAttachments;
        if (attachmentFileIds.Distinct().Count() != attachmentFileIds.Count) return HelpdeskRequestErrors.AttachmentRepeated;
        if (videoFileId is { } videoId)
        {
            ArgumentOutOfRangeException.ThrowIfEqual(videoId, Guid.Empty, nameof(videoFileId));
            if (attachmentFileIds.Contains(videoId)) return HelpdeskRequestErrors.AttachmentRepeated;
        }

        var request = new HelpdeskRequest
        {
            Type = type,
            Origin = origin,
            ProposalId = proposalId,
            Title = trimmedTitle,
            Description = trimmedDescription,
            SearchText = BuildSearchText(trimmedTitle, trimmedDescription),
            RequesterUserId = requesterUserId,
            RequesterName = requesterName,
            RequesterEmail = requesterEmail,
            ScreenName = screenName,
            ScreenPath = screenPath,
            LastTraceId = lastTraceId,
            AppVersion = appVersion,
            VideoFileId = videoFileId,
            State = HelpdeskRequestState.Sending,
            NextAttemptAtUtc = nowUtc,
        };
        for (var position = 0; position < attachmentFileIds.Count; position++)
        {
            request.attachments.Add(HelpdeskRequestAttachment.Create(request.Id, attachmentFileIds[position], position));
        }

        return request;
    }

    /// <summary>
    /// Toma el pedido hasta <paramref name="untilUtc"/> si le toca un intento y nadie más lo tiene: una reserva vigente de otro
    /// dueño lo deja afuera y la propia se renueva. Una reserva vencida, propia o de otro, es un intento que quedó a medias
    /// (ADR 0018): sin clave del ticket se registra como un alta incierta (<see cref="RecordUncertain"/>), porque el host pudo
    /// crearlo antes de caerse; con clave, como un fallo (<see cref="RecordFailure"/>). En los dos casos no se toma y devuelve
    /// <see cref="HelpdeskRequestErrors.NotDue"/>: la reserva siguiente, pasada la espera, lo toma y busca antes de crear.
    /// Como cambia el pedido aunque devuelva un error, quien reserva guarda con <c>CommitPolicy.OnAnyResult</c>.
    /// </summary>
    public Result Reserve(Guid owner, DateTime untilUtc, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(owner, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(untilUtc, nowUtc);
        if (LeaseOwner is { } current && current != owner && LeaseExpiresAtUtc > nowUtc) return HelpdeskRequestErrors.Reserved;
        if (LeaseOwner is not null && LeaseExpiresAtUtc <= nowUtc)
        {
            if (TicketKey is null) RecordUncertain(nowUtc);
            else RecordFailure(nowUtc);
            return HelpdeskRequestErrors.NotDue;
        }

        if (NextAttemptAtUtc is not { } next || next > nowUtc) return HelpdeskRequestErrors.NotDue;

        LeaseOwner = owner;
        LeaseExpiresAtUtc = untilUtc;
        return Result.Success();
    }

    /// <summary>Si la reserva sigue siendo de <paramref name="owner"/>: sólo así se confirma un resultado.</summary>
    public bool IsReservedBy(Guid owner, DateTime nowUtc) => LeaseOwner == owner && LeaseExpiresAtUtc > nowUtc;

    /// <summary>Guarda la clave del ticket y su número una sola vez; la misma clave otra vez no cambia nada.</summary>
    public Result RecordTicket(string key)
    {
        if (TicketKey is not null)
        {
            return string.Equals(TicketKey, key, StringComparison.Ordinal) ? Result.Success() : HelpdeskRequestErrors.TicketAlreadyRecorded;
        }

        if (TicketNumberOf(key) is not { } number) return HelpdeskRequestErrors.TicketKeyInvalid;

        TicketKey = key;
        TicketNumber = number;
        LastAttemptUncertain = false;
        return Result.Success();
    }

    /// <summary>
    /// El alta no respondió con certeza: cuenta como un intento fallido y el siguiente espera, por lo menos, a que la búsqueda
    /// de Jira vea lo recién creado. Con la clave ya guardada no hay nada que buscar: no se marca incierto.
    /// </summary>
    public void RecordUncertain(DateTime nowUtc)
    {
        if (TicketKey is null) LastAttemptUncertain = true;
        Fail(nowUtc, SearchDelay);
    }

    /// <summary>
    /// Un intento fallido: espera creciente y «No se pudo enviar» desde el <see cref="FailedFromAttempt"/>.º, con la próxima
    /// vuelta programada. No borra un alta incierta: hasta saber si hay ticket, se sigue buscando antes de crear.
    /// </summary>
    public void RecordFailure(DateTime nowUtc) => Fail(nowUtc, TimeSpan.Zero);

    /// <summary>El ticket y todas sus capturas están en Jira.</summary>
    public Result MarkReceived()
    {
        if (TicketKey is null) return HelpdeskRequestErrors.TicketMissing;

        State = HelpdeskRequestState.Received;
        NextAttemptAtUtc = null;
        LastAttemptUncertain = false;
        ReleaseLease();
        return Result.Success();
    }

    /// <summary>
    /// Aplica lo que trajo la consulta a Jira (ADR 0036, enmienda): la categoría del estado del ticket y los comentarios con
    /// <c>#cliente</c> como están ahora. Un comentario nuevo o editado, o un estado que cambia lo que ve la persona (sin
    /// estado es «Por hacer»), es lo nuevo; un comentario que ya no está en Jira se borra.
    /// </summary>
    public void SyncTicket(HelpdeskTicketStatus status, IReadOnlyList<HelpdeskSupportCommentContent> comments, DateTime nowUtc,
        DateTime? statusCategoryChangedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(comments);
        if (!Enum.IsDefined(status) || status == HelpdeskTicketStatus.Deleted)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown live ticket status.");
        }

        var news = (TicketStatus ?? HelpdeskTicketStatus.ToDo) != status;
        TicketStatus = status;
        ClosedAtUtc = status == HelpdeskTicketStatus.Done ? statusCategoryChangedAtUtc ?? ClosedAtUtc ?? nowUtc : null;

        var current = comments.DistinctBy(comment => comment.JiraCommentId, StringComparer.Ordinal)
            .ToDictionary(comment => comment.JiraCommentId, StringComparer.Ordinal);
        supportComments.RemoveAll(comment => !current.ContainsKey(comment.JiraCommentId));
        foreach (var content in current.Values)
        {
            var stored = supportComments.Find(comment => string.Equals(comment.JiraCommentId, content.JiraCommentId, StringComparison.Ordinal));
            if (stored is null)
            {
                supportComments.Add(HelpdeskSupportComment.Create(Id, content));
                news = true;
            }
            else if (stored.Edit(content.Text))
            {
                news = true;
            }
        }

        if (news) MarkNews(nowUtc);
    }

    /// <summary>El ticket ya no existe en Jira (o la cuenta ya no lo ve): queda eliminado con la fecha de cierre de ese momento.</summary>
    public void MarkDeletedInJira(DateTime nowUtc)
    {
        if (TicketKey is null) throw new InvalidOperationException("A request without a ticket cannot be marked deleted in Jira.");
        if (TicketStatus == HelpdeskTicketStatus.Deleted) return;

        TicketStatus = HelpdeskTicketStatus.Deleted;
        ClosedAtUtc ??= nowUtc;
        MarkNews(nowUtc);
    }

    /// <summary>Si está abierto en la instalación: recibido en Jira, con clave de ticket y sin estar resuelto ni eliminado.</summary>
    public bool IsOpen => IsOpenState(State, TicketKey, TicketStatus);

    /// <summary>La misma condición sobre una proyección del lector, sin cargar el agregado entero.</summary>
    public static bool IsOpenState(HelpdeskRequestState state, string? ticketKey, HelpdeskTicketStatus? ticketStatus) =>
        state == HelpdeskRequestState.Received
        && ticketKey is not null
        && ticketStatus is null or HelpdeskTicketStatus.ToDo or HelpdeskTicketStatus.InProgress;

    /// <summary>Si <paramref name="userId"/> se sumó al pedido con «A mí también me pasa».</summary>
    public bool IsFollowedBy(Guid userId) => userId != Guid.Empty && followers.Any(follower => follower.UserId == userId);

    /// <summary>
    /// Suma a <paramref name="userId"/> como seguidor del pedido abierto y crea la adhesión (<see cref="HelpdeskReplyKind.MeToo"/>)
    /// que viaja a Jira por la cola de respuestas. No se suma quien pidió, ni a un pedido cerrado o sin ticket, ni dos veces.
    /// </summary>
    public Result<HelpdeskReply> Join(
        Guid userId,
        string authorName,
        string authorEmail,
        string screenName,
        string screenPath,
        string? lastTraceId,
        string appVersion,
        string? text,
        DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(userId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(authorName);
        ArgumentNullException.ThrowIfNull(authorEmail);
        ArgumentNullException.ThrowIfNull(screenName);
        ArgumentNullException.ThrowIfNull(screenPath);
        ArgumentNullException.ThrowIfNull(appVersion);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(authorName.Length, MaxRequesterNameLength, nameof(authorName));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(authorEmail.Length, MaxRequesterEmailLength, nameof(authorEmail));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(appVersion.Length, MaxAppVersionLength, nameof(appVersion));

        if (userId == RequesterUserId) return HelpdeskRequestErrors.JoinOwn;
        if (!IsOpen || TicketKey is null) return HelpdeskRequestErrors.JoinNotOpen;
        if (IsFollowedBy(userId)) return HelpdeskRequestErrors.AlreadyJoined;

        if (!Fits(screenName, MaxScreenNameLength) || !Fits(screenPath, MaxScreenPathLength)) return HelpdeskRequestErrors.ScreenInvalid;
        if (lastTraceId is not null && !Fits(lastTraceId, MaxTraceIdLength)) return HelpdeskRequestErrors.TraceIdInvalid;

        var reply = HelpdeskReply.CreateMeToo(
            this,
            userId,
            authorName,
            authorEmail,
            screenName,
            screenPath,
            lastTraceId,
            appVersion,
            text,
            nowUtc);
        if (reply.IsFailure) return reply.Error;

        followers.Add(HelpdeskRequestFollower.Create(Id, userId));
        return reply;
    }

    /// <summary>Si está cerrado en Jira («Resuelto» o «Eliminado en Jira»): condición para borrarlo a mano o en el barrido.</summary>
    public bool IsClosed =>
        State == HelpdeskRequestState.Received && TicketStatus is HelpdeskTicketStatus.Done or HelpdeskTicketStatus.Deleted;

    /// <summary>Si <paramref name="userId"/> puede borrar el pedido: primero quién (dueño o <c>helpdesk.delete</c>, si no 404) y después si está cerrado (si no, 409).</summary>
    public Result EnsureCanDelete(Guid userId, bool canDeleteCompanyRequests)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(userId, Guid.Empty);
        if (userId != RequesterUserId && !canDeleteCompanyRequests) return HelpdeskRequestErrors.NotFound;
        return IsClosed ? Result.Success() : HelpdeskRequestErrors.NotClosed;
    }

    /// <summary>Si es un problema «Resuelto» que todavía espera «¿Se arregló?» (JT62): sin respuesta desde el cierre y dentro del plazo.</summary>
    public bool IsAwaitingConfirmation(DateTime nowUtc, int confirmationDays, bool answeredSinceClosure) =>
        Type == HelpdeskRequestType.Problem
        && State == HelpdeskRequestState.Received
        && TicketStatus == HelpdeskTicketStatus.Done
        && !answeredSinceClosure
        && ClosedAtUtc is { } closedAtUtc
        && closedAtUtc.AddDays(confirmationDays) > nowUtc;

    /// <summary>Si está cerrado, venció su plazo de retención (JT37) y no espera «¿Se arregló?» (JT62).</summary>
    public bool IsExpiredClosed(DateTime nowUtc, int retentionDays, int confirmationDays, bool answeredSinceClosure) =>
        IsClosed
        && ClosedAtUtc is { } closedAtUtc
        && closedAtUtc.AddDays(retentionDays) <= nowUtc
        && !IsAwaitingConfirmation(nowUtc, confirmationDays, answeredSinceClosure);

    /// <summary>Quien pidió abrió el pedido: lo nuevo deja de serlo.</summary>
    public void MarkSeen() => NewsAtUtc = null;

    /// <summary>Un seguidor abrió el pedido: borra lo nuevo sólo para él.</summary>
    public void MarkSeenBy(Guid userId) => followers.Find(follower => follower.UserId == userId)?.MarkSeen();

    /// <summary>
    /// Las palabras del texto normalizado para buscar pedidos parecidos en Postgres (<c>simple</c>): de al menos
    /// <see cref="MinSearchTermLength"/> caracteres, sólo letras y dígitos ASCII, sin repetir y hasta <see cref="MaxSearchTerms"/>.
    /// </summary>
    public static IReadOnlyList<string> SearchTermsOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];

        var normalized = NormalizeSearchText(text);
        var terms = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tokenStart = -1;

        for (var i = 0; i <= normalized.Length; i++)
        {
            var isWordChar = i < normalized.Length && (char.IsAsciiLetterLower(normalized[i]) || char.IsAsciiDigit(normalized[i]));
            if (isWordChar)
            {
                if (tokenStart < 0) tokenStart = i;
                continue;
            }

            if (tokenStart >= 0)
            {
                var length = i - tokenStart;
                if (length >= MinSearchTermLength)
                {
                    var term = normalized.Substring(tokenStart, length);
                    if (seen.Add(term))
                    {
                        terms.Add(term);
                        if (terms.Count == MaxSearchTerms) break;
                    }
                }

                tokenStart = -1;
            }
        }

        return terms;
    }

    /// <summary>El tipo de una captura por su firma (PNG o JPG), o null si no es una de las dos.</summary>
    public static string? AttachmentContentTypeOf(ReadOnlySpan<byte> content) =>
        content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : null;

    /// <summary>Lee quién es el dueño de una clave de video bien formada (<c>helpdesk/videos/&lt;userId&gt;/&lt;videoId&gt;</c>).</summary>
    public static bool TryParseVideoKey(string? key, out Guid requesterUserId)
    {
        requesterUserId = Guid.Empty;
        if (key is null || !key.StartsWith(VideoKeyPrefix, StringComparison.Ordinal)) return false;
        var rest = key.AsSpan(VideoKeyPrefix.Length);
        var slash = rest.IndexOf('/');
        if (slash <= 0 || slash == rest.Length - 1 || rest[(slash + 1)..].IndexOf('/') >= 0) return false;
        return Guid.TryParseExact(rest[..slash], "D", out requesterUserId)
            && requesterUserId != Guid.Empty
            && Guid.TryParseExact(rest[(slash + 1)..], "D", out var videoId)
            && videoId != Guid.Empty;
    }

    /// <summary>El tipo de un video por sus primeros bytes (MP4 o MOV con <c>ftyp</c> en el byte 4, o WebM EBML), o null.</summary>
    public static string? VideoContentTypeOf(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])) return "video/webm";
        if (header.Length >= 12 && header.Slice(4, 4).SequenceEqual("ftyp"u8) && header.Slice(8, 4).SequenceEqual("qt  "u8))
        {
            return "video/quicktime";
        }

        return header.Length >= 8 && header.Slice(4, 4).SequenceEqual("ftyp"u8) ? "video/mp4" : null;
    }

    /// <summary>El nombre fijo del <c>StoredFile</c> de un video según su tipo.</summary>
    public static string VideoFileNameOf(string contentType) => contentType switch
    {
        "video/mp4" => "video.mp4",
        "video/quicktime" => "video.mov",
        "video/webm" => "video.webm",
        _ => throw new ArgumentOutOfRangeException(nameof(contentType), contentType, "Unsupported video content type."),
    };

    public override string ToString() =>
        $"HelpdeskRequest {{ Id = {Id}, State = {State}, Attempts = {Attempts}, Ticket = {TicketKey}, Content = [REDACTED] }}";

    private void Fail(DateTime nowUtc, TimeSpan minimumDelay)
    {
        Attempts = checked(Attempts + 1);
        var delay = RetryDelay(Attempts);
        NextAttemptAtUtc = nowUtc.Add(delay > minimumDelay ? delay : minimumDelay);
        if (Attempts >= FailedFromAttempt) State = HelpdeskRequestState.Failed;
        ReleaseLease();
    }

    // 1 min, 2, 4… hasta una hora; el exponente se acota antes de doblar para no desbordar. La comparte la respuesta.
    internal static TimeSpan RetryDelay(int attempts)
    {
        var doublings = Math.Min(attempts - 1, 10);
        var delay = FirstRetryDelay * (1 << doublings);
        return delay < MaxRetryDelay ? delay : MaxRetryDelay;
    }

    // La clave de Jira es el proyecto (una mayúscula y después mayúsculas, dígitos o _), un guion y el número: SOP-132.
    private static int? TicketNumberOf(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxTicketKeyLength || !char.IsAsciiLetterUpper(key[0])) return null;
        var dash = key.IndexOf('-');
        if (dash <= 0 || dash == key.Length - 1) return null;
        foreach (var character in key.AsSpan(1, dash - 1))
        {
            if (!char.IsAsciiLetterUpper(character) && !char.IsAsciiDigit(character) && character != '_') return null;
        }

        var digits = key.AsSpan(dash + 1);
        foreach (var digit in digits)
        {
            if (!char.IsAsciiDigit(digit)) return null;
        }

        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    /// <summary>
    /// El texto de un título: guardable y en una sola línea, sin caracteres de control. Es el resumen del ticket, y Jira
    /// rechaza uno con saltos de línea: el pedido no se enviaría nunca.
    /// </summary>
    public static bool IsTitleText(string title) => StorableText.IsStorable(title) && !title.Any(char.IsControl);

    private static bool Fits(string value, int maxLength) => value.Length <= maxLength && StorableText.IsStorable(value);

    private static string BuildSearchText(string title, string description) =>
        StorableText.Truncate(NormalizeSearchText($"{title} {description}"), MaxSearchTextLength);

    private static string NormalizeSearchText(string text)
    {
        var decomposed = StorableText.Sanitize(text).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var pendingSpace = false;

        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                if (builder.Length > 0) pendingSpace = true;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private void MarkNews(DateTime nowUtc)
    {
        NewsAtUtc = nowUtc;
        foreach (var follower in followers)
        {
            follower.MarkNews(nowUtc);
        }
    }

    private void ReleaseLease()
    {
        LeaseOwner = null;
        LeaseExpiresAtUtc = null;
    }
}
