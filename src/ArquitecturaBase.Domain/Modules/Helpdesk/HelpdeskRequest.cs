using System.Globalization;
using System.Numerics;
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

/// <summary>
/// Por dónde llegó el pedido: la pantalla de la app o el chat de WhatsApp, los dos de una persona, o una falla que la app anotó
/// como error (fase 6, JT64), sin persona.
/// </summary>
public enum HelpdeskRequestOrigin
{
    App,
    WhatsApp,
    System,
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

    public const int AttachmentHeaderBytes = 8;
    public const int MaxRequesterNameLength = AccountRules.DisplayNameMaxLength;
    public const int MaxRequesterEmailLength = Email.MaxLength;
    public const int MaxScreenNameLength = 120;
    public const int MaxScreenPathLength = 512;
    public const int MaxTraceIdLength = 64;
    public const int MaxAppVersionLength = 64;
    public const int MaxTicketKeyLength = 32;
    public const int FailedFromAttempt = 5;

    /// <summary>La huella de una falla (fase 6): la arma el servidor, una por falla distinta.</summary>
    public const int MaxFailureFingerprintLength = 64;

    /// <summary>Hasta dónde se corta el lugar y el tipo de una falla en la descripción de un pedido «Sistema».</summary>
    public const int MaxFailureTextLength = 512;

    /// <summary>
    /// El tope técnico de pedidos «Sistema» nuevos por día UTC en cada instalación (JT64): una falla en cascada no llena el tablero, y lo
    /// demás queda en los logs. Lo controla quien los crea, contando en la base los de ese día.
    /// </summary>
    public const int MaxNewSystemRequestsPerDay = 20;

    /// <summary>Los topes técnicos de la clasificación (fase 5): las opciones de cada lista que se guardan y sus largos.</summary>
    public const int MaxClassificationOptions = 50;
    public const int MaxClassificationOptionIdLength = 32;
    public const int MaxClassificationOptionNameLength = 255;
    public const int MaxClassificationOptionDescriptionLength = 300;
    public const int MaxClassificationReasonLength = 200;

    /// <summary>Lo que tarda la búsqueda de Jira en ver un ticket recién creado.</summary>
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMinutes(1);

    /// <summary>Cada cuánto vuelve a mirar el envío la clasificación pedida a la IA, mientras el ticket la espera (fase 5).</summary>
    public static readonly TimeSpan ClassificationRecheckDelay = TimeSpan.FromSeconds(3);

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

    /// <summary>Quien pidió; nulo sólo en un pedido «Sistema», que no es de nadie.</summary>
    public Guid? RequesterUserId { get; private set; }

    /// <summary>La huella de la falla de un pedido «Sistema» (una por falla distinta); nula en los de una persona.</summary>
    public string? FailureFingerprint { get; private set; }

    /// <summary>Cuántas veces pasó la falla de un pedido «Sistema» mientras siguió abierto; 0 en los de una persona.</summary>
    public int FailureOccurrences { get; private set; }

    /// <summary>
    /// La última vez que quien pidió contestó «¿Se arregló?» (fase 6, JT62); nula si nunca. Una anterior a la resolución vigente
    /// (<see cref="ClosedAtUtc"/>) no cuenta: si el soporte lo vuelve a resolver, la pregunta vuelve.
    /// </summary>
    public DateTime? ConfirmedAtUtc { get; private set; }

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

    /// <summary>
    /// Cuándo se cerró el ticket en Jira (<c>statuscategorychangedate</c> en «Listo», o el momento en que se vio eliminado); nula si
    /// sigue abierto o se reabrió. Con el ticket «Listo» es la resolución, desde la que corren el plazo de «¿Se arregló?» (JT62) y el
    /// del borrado de cerrados (JT37).
    /// </summary>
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

    /// <summary>En qué va la clasificación con IA (fase 5); sin decidir en los pedidos anteriores a ella.</summary>
    public HelpdeskClassificationState ClassificationState { get; private set; }

    /// <summary>La operación del motor de IA que clasifica el pedido y cuándo se pidió; nulas hasta pedirla.</summary>
    public Guid? ClassificationOperationId { get; private set; }
    public DateTime? ClassificationRequestedAtUtc { get; private set; }

    /// <summary>Los componentes y las prioridades de Jira que se le dieron a la IA; nulas si no se pidió.</summary>
    public HelpdeskClassificationOptions? ClassificationOptions { get; private set; }

    /// <summary>Lo que eligió la IA: el componente y la prioridad, cada uno con su id y su nombre o vacío, y el motivo.</summary>
    public string? ClassificationComponentId { get; private set; }
    public string? ClassificationComponentName { get; private set; }
    public string? ClassificationPriorityId { get; private set; }
    public string? ClassificationPriorityName { get; private set; }
    public string? ClassificationReason { get; private set; }

    /// <summary>Por qué el ticket sale sin clasificar; nulo en los otros estados.</summary>
    public HelpdeskUnclassifiedReason? UnclassifiedReason { get; private set; }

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
        if (!Enum.IsDefined(origin) || origin is HelpdeskRequestOrigin.App or HelpdeskRequestOrigin.System)
        {
            return HelpdeskRequestErrors.OriginInvalid;
        }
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

    /// <summary>
    /// Un pedido «Sistema» (fase 6, JT64): el «Problema» que la app crea sola por una falla que anotó como error, sin persona ni
    /// pantalla, con la huella de la falla y una ocurrencia. El título es «Falla en ‹dónde›: ‹el nombre corto del tipo›», cortado al
    /// largo del título, y la descripción tiene un renglón para «Dónde», «Falla» (el tipo completo), «Código» (si hay) y «Versión».
    /// Nunca recibe el texto de la excepción ni su pila, que pueden traer datos de personas: con el código se la busca en los logs.
    /// No se clasifica (<see cref="HelpdeskUnclassifiedReason.NoRequester"/>): la IA clasifica en nombre de quien pidió. Todo lo
    /// pone el servidor: una huella, un lugar o un tipo vacíos, o una huella o una versión largas, son un bug y lanzan; el lugar y el
    /// tipo se dejan en una línea guardable y se cortan, y un código largo o de más de una línea es un error de validación.
    /// </summary>
    public static Result<HelpdeskRequest> CreateSystem(
        string fingerprint,
        string place,
        string failureType,
        string? traceId,
        string appVersion,
        DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(fingerprint.Length, MaxFailureFingerprintLength, nameof(fingerprint));
        if (!IsTitleText(fingerprint)) throw new ArgumentException("The failure fingerprint must be storable text in one line.", nameof(fingerprint));
        ArgumentException.ThrowIfNullOrWhiteSpace(place);
        ArgumentException.ThrowIfNullOrWhiteSpace(failureType);
        ArgumentNullException.ThrowIfNull(appVersion);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(appVersion.Length, MaxAppVersionLength, nameof(appVersion));

        if (traceId is not null && (!Fits(traceId, MaxTraceIdLength) || !IsTitleText(traceId))) return HelpdeskRequestErrors.TraceIdInvalid;

        var where = OneLine(place, MaxFailureTextLength);
        var failure = OneLine(failureType, MaxFailureTextLength);
        var title = StorableText.Truncate($"Falla en {where}: {ShortTypeName(failure)}", MaxTitleLength).TrimEnd();
        string[] lines = traceId is null
            ? [$"Dónde: {where}", $"Falla: {failure}", $"Versión: {appVersion}"]
            : [$"Dónde: {where}", $"Falla: {failure}", $"Código: {traceId}", $"Versión: {appVersion}"];
        var description = string.Join('\n', lines);

        return new HelpdeskRequest
        {
            Type = HelpdeskRequestType.Problem,
            Origin = HelpdeskRequestOrigin.System,
            Title = title,
            Description = description,
            SearchText = BuildSearchText(title, description),
            RequesterUserId = null,
            LastTraceId = traceId,
            AppVersion = appVersion,
            FailureFingerprint = fingerprint,
            FailureOccurrences = 1,
            ClassificationState = HelpdeskClassificationState.Unclassified,
            UnclassifiedReason = HelpdeskUnclassifiedReason.NoRequester,
            State = HelpdeskRequestState.Sending,
            NextAttemptAtUtc = nowUtc,
        };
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
    public Result Reserve(Guid owner, DateTime untilUtc, DateTime nowUtc, bool classificationCompleted = false)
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

        var classifiedNow = classificationCompleted && TicketKey is null && ClassificationState == HelpdeskClassificationState.Requested;
        if (!classifiedNow && (NextAttemptAtUtc is not { } next || next > nowUtc)) return HelpdeskRequestErrors.NotDue;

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
    /// Pide la clasificación a la IA antes de crear el ticket (fase 5): guarda el id de la operación, cuándo se pidió y las
    /// opciones que se le dan. Vienen de Jira: se guardan hasta <see cref="MaxClassificationOptions"/> de cada lista, con el
    /// nombre y la descripción limpios y cortados a sus topes; una sin id o sin nombre, o con un id largo, es un bug y lanza.
    /// No se pide dos veces, ni con el ticket ya creado, ni sin componentes ni prioridades.
    /// </summary>
    public Result RequestClassification(Guid operationId, HelpdeskClassificationOptions options, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(operationId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(options);

        if (TicketKey is not null) return HelpdeskRequestErrors.ClassificationAfterTicket;
        if (ClassificationState != HelpdeskClassificationState.Undecided) return HelpdeskRequestErrors.ClassificationAlreadyRequested;

        var components = StorableOptions(options.Components);
        var priorities = StorableOptions(options.Priorities);
        if (components.Count == 0 && priorities.Count == 0) return HelpdeskRequestErrors.ClassificationOptionsMissing;

        ClassificationState = HelpdeskClassificationState.Requested;
        ClassificationOperationId = operationId;
        ClassificationRequestedAtUtc = nowUtc;
        ClassificationOptions = new HelpdeskClassificationOptions(components, priorities);
        return Result.Success();
    }

    /// <summary>
    /// Guarda la propuesta de la IA: el componente y la prioridad, cada uno o ninguno, sólo entre las opciones guardadas y
    /// con el nombre que tienen ahí, y el motivo, obligatorio y de hasta <see cref="MaxClassificationReasonLength"/>
    /// caracteres. Sólo con la clasificación pedida y sin ticket; una propuesta inválida la deja esperando.
    /// </summary>
    public Result Classify(string? componentId, string? priorityId, string? reason)
    {
        if (TicketKey is not null) return HelpdeskRequestErrors.ClassificationAfterTicket;
        if (ClassificationState != HelpdeskClassificationState.Requested || ClassificationOptions is not { } options)
        {
            return HelpdeskRequestErrors.ClassificationNotRequested;
        }

        var component = componentId is null ? null : OptionOf(options.Components, componentId);
        var priority = priorityId is null ? null : OptionOf(options.Priorities, priorityId);
        if ((componentId is not null && component is null) || (priorityId is not null && priority is null))
        {
            return HelpdeskRequestErrors.ClassificationOptionInvalid;
        }

        var trimmedReason = reason?.Trim() ?? "";
        if (trimmedReason.Length is 0 or > MaxClassificationReasonLength || !StorableText.IsStorable(trimmedReason))
        {
            return HelpdeskRequestErrors.ClassificationReasonInvalid;
        }

        ClassificationState = HelpdeskClassificationState.Classified;
        ClassificationComponentId = component?.Id;
        ClassificationComponentName = component?.Name;
        ClassificationPriorityId = priority?.Id;
        ClassificationPriorityName = priority?.Name;
        ClassificationReason = trimmedReason;
        return Result.Success();
    }

    /// <summary>
    /// El ticket sale sin clasificar, con su motivo, que dice en qué paso se cortó: sin IA, sin opciones o con su lectura
    /// rechazada, antes de pedirla; la IA no pudo, no contestó a tiempo o las opciones no entran en lo que lee, con la
    /// clasificación pedida; Jira no aceptó los campos, con la clasificación elegida, que se descarta. Conserva la operación y
    /// las opciones. Sin ticket, como las otras.
    /// </summary>
    public Result MarkUnclassified(HelpdeskUnclassifiedReason reason)
    {
        var expected = reason switch
        {
            HelpdeskUnclassifiedReason.NoAssistant or HelpdeskUnclassifiedReason.NoOptions or HelpdeskUnclassifiedReason.OptionsUnavailable
                => HelpdeskClassificationState.Undecided,
            HelpdeskUnclassifiedReason.AssistantFailed or HelpdeskUnclassifiedReason.TimedOut or HelpdeskUnclassifiedReason.OptionsTooLong
                => HelpdeskClassificationState.Requested,
            HelpdeskUnclassifiedReason.JiraRejected => HelpdeskClassificationState.Classified,
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown unclassified reason."),
        };

        if (TicketKey is not null) return HelpdeskRequestErrors.ClassificationAfterTicket;
        if (ClassificationState != expected)
        {
            return expected switch
            {
                HelpdeskClassificationState.Undecided => HelpdeskRequestErrors.ClassificationAlreadyRequested,
                HelpdeskClassificationState.Requested => HelpdeskRequestErrors.ClassificationNotRequested,
                _ => HelpdeskRequestErrors.ClassificationNotChosen,
            };
        }

        ClassificationState = HelpdeskClassificationState.Unclassified;
        UnclassifiedReason = reason;
        ClassificationComponentId = null;
        ClassificationComponentName = null;
        ClassificationPriorityId = null;
        ClassificationPriorityName = null;
        ClassificationReason = null;
        return Result.Success();
    }

    /// <summary>
    /// La clasificación pedida sigue sin terminar: el envío suelta la reserva sin contar un intento, porque nada falló, y vuelve a
    /// mirarla en <see cref="ClassificationRecheckDelay"/>. Mientras, el worker sigue con los demás pedidos. Sólo sin ticket.
    /// </summary>
    public Result AwaitClassification(DateTime nowUtc)
    {
        if (TicketKey is not null) return HelpdeskRequestErrors.ClassificationAfterTicket;
        if (ClassificationState != HelpdeskClassificationState.Requested) return HelpdeskRequestErrors.ClassificationNotRequested;

        NextAttemptAtUtc = nowUtc.Add(ClassificationRecheckDelay);
        ReleaseLease();
        return Result.Success();
    }

    /// <summary>
    /// Jira no aceptó el componente o la prioridad que eligió la IA (cambió la pantalla de alta): el pedido queda sin clasificar
    /// (<see cref="HelpdeskUnclassifiedReason.JiraRejected"/>) y el alta se repite enseguida sin ellos. No cuenta un intento: el
    /// rechazo es cierto, no hay ticket y repetirla no duplica.
    /// </summary>
    public Result RecordClassificationRejected(DateTime nowUtc)
    {
        var unclassified = MarkUnclassified(HelpdeskUnclassifiedReason.JiraRejected);
        if (unclassified.IsFailure) return unclassified;

        NextAttemptAtUtc = nowUtc;
        ReleaseLease();
        return Result.Success();
    }

    /// <summary>
    /// Aplica lo que trajo la consulta a Jira (ADR 0036, enmienda): la categoría del estado del ticket y los comentarios con
    /// <c>#cliente</c> como están ahora. Un comentario nuevo o editado, o un estado que cambia lo que ve la persona (sin
    /// estado es «Por hacer»), es lo nuevo; un comentario que ya no está en Jira se borra.
    /// </summary>
    public bool SyncTicket(HelpdeskTicketStatus status, IReadOnlyList<HelpdeskSupportCommentContent> comments, DateTime nowUtc,
        DateTime? statusCategoryChangedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(comments);
        if (!Enum.IsDefined(status) || status == HelpdeskTicketStatus.Deleted)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown live ticket status.");
        }

        var news = (TicketStatus ?? HelpdeskTicketStatus.ToDo) != status;
        var previousStatus = TicketStatus;
        var previousClosedAtUtc = ClosedAtUtc;
        TicketStatus = status;
        ClosedAtUtc = status == HelpdeskTicketStatus.Done ? statusCategoryChangedAtUtc ?? ClosedAtUtc ?? nowUtc : null;

        var current = comments.DistinctBy(comment => comment.JiraCommentId, StringComparer.Ordinal)
            .ToDictionary(comment => comment.JiraCommentId, StringComparer.Ordinal);
        var removed = supportComments.RemoveAll(comment => !current.ContainsKey(comment.JiraCommentId));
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
        return news || removed > 0 || previousStatus != TicketStatus || previousClosedAtUtc != ClosedAtUtc;
    }

    /// <summary>El ticket ya no existe en Jira (o la cuenta ya no lo ve): queda eliminado con la fecha de cierre de ese momento.</summary>
    public bool MarkDeletedInJira(DateTime nowUtc)
    {
        if (TicketKey is null) throw new InvalidOperationException("A request without a ticket cannot be marked deleted in Jira.");
        if (TicketStatus == HelpdeskTicketStatus.Deleted && State == HelpdeskRequestState.Received) return false;

        State = HelpdeskRequestState.Received;
        TicketStatus = HelpdeskTicketStatus.Deleted;
        ClosedAtUtc ??= nowUtc;
        NextAttemptAtUtc = null;
        LastAttemptUncertain = false;
        ReleaseLease();
        MarkNews(nowUtc);
        return true;
    }

    /// <summary>Hasta un minuto después de la anterior, abrir el pedido no vuelve a preguntarle a Jira por su ticket (AB-257).</summary>
    public static readonly TimeSpan TicketCheckInterval = TimeSpan.FromMinutes(1);

    /// <summary>La última vez que se le preguntó a Jira por el ticket al abrir el pedido.</summary>
    public DateTime? TicketCheckedAtUtc { get; private set; }

    /// <summary>Toma la consulta puntual del ticket si pasó un minuto desde la anterior; si no, no cambia nada.</summary>
    public bool StartTicketCheck(DateTime nowUtc)
    {
        if (TicketCheckedAtUtc is { } last && nowUtc < last + TicketCheckInterval) return false;

        TicketCheckedAtUtc = nowUtc;
        return true;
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
    public Result EnsureCanDelete(Guid userId, bool canDeleteCompanyRequests, bool hasUnsentReplies = false)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(userId, Guid.Empty);
        if (userId != RequesterUserId && !canDeleteCompanyRequests) return HelpdeskRequestErrors.NotFound;
        if (!IsClosed) return HelpdeskRequestErrors.NotClosed;
        if (TicketStatus != HelpdeskTicketStatus.Deleted && hasUnsentReplies) return HelpdeskRequestErrors.ReplyPending;
        return Result.Success();
    }

    /// <summary>
    /// Si es un problema «Resuelto» de una persona que todavía espera «¿Se arregló?» (JT62): recibido, con el ticket «Listo» y su
    /// resolución (<c>ClosedAtUtc</c>), sin una confirmación desde esa resolución y antes de que pasen <paramref name="confirmationDays"/>,
    /// el plazo de la configuración del módulo. Otra respuesta no la contesta: sólo <see cref="Confirm"/>.
    /// </summary>
    public bool IsAwaitingConfirmation(DateTime nowUtc, int confirmationDays) =>
        IsAwaitingConfirmationState(Origin, Type, State, TicketStatus, ClosedAtUtc, ConfirmedAtUtc, confirmationDays, nowUtc);

    /// <summary>La misma condición sobre una proyección del lector, sin cargar el agregado entero (el detalle, para <c>canConfirm</c>).</summary>
    public static bool IsAwaitingConfirmationState(HelpdeskRequestOrigin origin, HelpdeskRequestType type, HelpdeskRequestState state,
        HelpdeskTicketStatus? ticketStatus, DateTime? closedAtUtc, DateTime? confirmedAtUtc, int confirmationDays, DateTime nowUtc) =>
        origin != HelpdeskRequestOrigin.System
        && type == HelpdeskRequestType.Problem
        && state == HelpdeskRequestState.Received
        && ticketStatus == HelpdeskTicketStatus.Done
        && closedAtUtc is { } resolvedAtUtc
        && nowUtc < resolvedAtUtc.AddDays(confirmationDays)
        && (confirmedAtUtc is null || confirmedAtUtc < resolvedAtUtc);

    /// <summary>Si está cerrado, venció su plazo de retención (JT37) y no espera «¿Se arregló?» (JT62).</summary>
    public bool IsExpiredClosed(DateTime nowUtc, int retentionDays, int confirmationDays) =>
        IsClosed
        && ClosedAtUtc is { } closedAtUtc
        && closedAtUtc.AddDays(retentionDays) <= nowUtc
        && !IsAwaitingConfirmation(nowUtc, confirmationDays);

    /// <summary>
    /// Si a <paramref name="userId"/> se le pregunta «¿Se arregló?» (fase 6, JT62): sólo a quien pidió el problema (quien lo sigue no
    /// confirma) mientras <see cref="IsAwaitingConfirmation"/>.
    /// </summary>
    public bool CanConfirm(Guid userId, int confirmationDays, DateTime nowUtc) =>
        userId != Guid.Empty
        && RequesterUserId == userId
        && IsAwaitingConfirmation(nowUtc, confirmationDays);

    /// <summary>
    /// Contesta «¿Se arregló?»: con <paramref name="fixed"/>, «Se arregló.» (<see cref="HelpdeskReplyKind.Fixed"/>); si no, «Sigue
    /// pasando.» con lo que sigue pasando (<see cref="HelpdeskReplyKind.StillHappening"/>, que reabre el ticket), obligatorio y que
    /// entra en la respuesta contando el prefijo. Es un mensaje de quien pidió que viaja por la cola de respuestas, y la pregunta se
    /// va hasta que el soporte lo vuelva a resolver. Si no corresponde, <see cref="HelpdeskRequestErrors.ConfirmationNotDue"/>.
    /// </summary>
    public Result<HelpdeskReply> Confirm(Guid userId, bool @fixed, string? text, int confirmationDays, DateTime nowUtc)
    {
        if (!CanConfirm(userId, confirmationDays, nowUtc)) return HelpdeskRequestErrors.ConfirmationNotDue;

        var reply = HelpdeskReply.CreateConfirmation(this, userId, RequesterName, @fixed, text, nowUtc);
        if (reply.IsFailure) return reply.Error;

        ConfirmedAtUtc = nowUtc;
        return reply;
    }

    /// <summary>El envío movió el ticket a «Por hacer» («Sigue pasando» o «Volvió a pasar»): ya no está resuelto.</summary>
    public void MarkReopened()
    {
        TicketStatus = HelpdeskTicketStatus.ToDo;
        ClosedAtUtc = null;
    }

    /// <summary>La falla de un pedido «Sistema» volvió a pasar mientras sigue abierto: sólo se cuenta.</summary>
    public void RecordOccurrence()
    {
        EnsureSystem();
        FailureOccurrences = checked(FailureOccurrences + 1);
    }

    /// <summary>
    /// La falla de un pedido «Sistema» volvió a pasar. Con el ticket «Listo», devuelve el mensaje que lo reabre, sin autor
    /// (<see cref="HelpdeskReplyKind.Recurred"/>, «Volvió a pasar. Código: ‹traceId›»), como «Sigue pasando»; si no, sólo la cuenta
    /// (<see cref="RecordOccurrence"/>) y no devuelve nada.
    /// </summary>
    public HelpdeskReply? Recur(string? traceId, DateTime nowUtc)
    {
        EnsureSystem();
        if (traceId is not null && (!Fits(traceId, MaxTraceIdLength) || !IsTitleText(traceId)))
        {
            throw new ArgumentException("The failure code must be storable text in one line within its length.", nameof(traceId));
        }

        if (TicketStatus == HelpdeskTicketStatus.Done) return HelpdeskReply.CreateRecurred(this, traceId, nowUtc);

        RecordOccurrence();
        return null;
    }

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

    /// <summary>Cuántos bytes del principio lee el alta: alcanzan para la caja <c>ftyp</c> y para la cabecera EBML con su DocType.</summary>
    public const int VideoHeaderBytes = 64;

    // Las marcas principales de ftyp que son video MP4 (ISO base, MP4, AVC, M4V, DASH y 3GPP). Un HEIC (heic, mif1…) o un M4A
    // también empiezan con ftyp, y no son video.
    private static readonly string[] Mp4Brands = ["isom", "iso2", "iso3", "iso4", "iso5", "iso6", "mp41", "mp42", "avc1", "M4V ", "dash", "3gp4", "3gp5", "3gp6"];

    /// <summary>
    /// El tipo de un video por sus primeros bytes: MP4 o MOV por la marca principal de su caja <c>ftyp</c> (en el byte 8), o WebM por
    /// el DocType de su cabecera EBML; null si no es ninguno.
    /// </summary>
    public static string? VideoContentTypeOf(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])) return IsWebm(header) ? "video/webm" : null;
        if (header.Length < 12 || !header.Slice(4, 4).SequenceEqual("ftyp"u8)) return null;

        var brand = Encoding.ASCII.GetString(header.Slice(8, 4));
        return brand == "qt  " ? "video/quicktime" : Mp4Brands.Contains(brand, StringComparer.Ordinal) ? "video/mp4" : null;
    }

    // The EBML header: its size and, inside, the DocType element (0x4282), "webm" in a WebM and "matroska" in any other Matroska.
    private static bool IsWebm(ReadOnlySpan<byte> header)
    {
        var position = 4;
        if (!TryReadEbmlNumber(header, ref position, 8, keepMarker: false, out var size)) return false;

        var end = (int)Math.Min(header.Length, position + size);
        while (position < end)
        {
            if (!TryReadEbmlNumber(header, ref position, 4, keepMarker: true, out var id)
                || !TryReadEbmlNumber(header, ref position, 8, keepMarker: false, out var length)
                || length > end - position)
            {
                return false;
            }

            if (id == 0x4282) return header.Slice(position, (int)length).SequenceEqual("webm"u8);
            position += (int)length;
        }

        return false;
    }

    // An EBML variable-length number: its length is the leading zeros of the first byte plus one. An id keeps that marker bit; a size
    // does not.
    private static bool TryReadEbmlNumber(ReadOnlySpan<byte> data, ref int position, int maxLength, bool keepMarker, out long value)
    {
        value = 0;
        if (position >= data.Length || data[position] == 0) return false;

        var length = BitOperations.LeadingZeroCount((uint)data[position]) - 23;
        if (length > maxLength || position + length > data.Length) return false;

        value = keepMarker ? data[position] : data[position] & (0xFF >> length);
        for (var index = 1; index < length; index++) value = (value << 8) | data[position + index];
        position += length;
        return true;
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

    private void EnsureSystem()
    {
        if (Origin != HelpdeskRequestOrigin.System) throw new InvalidOperationException("Only a system request counts failure occurrences.");
    }

    // El lugar y el tipo de una falla, en una sola línea guardable: sin caracteres de control, recortados y cortados.
    private static string OneLine(string text, int maxLength)
    {
        var builder = new StringBuilder(StorableText.Sanitize(text));
        for (var index = 0; index < builder.Length; index++)
        {
            if (char.IsControl(builder[index])) builder[index] = ' ';
        }

        return StorableText.Truncate(builder.ToString().Trim(), maxLength).TrimEnd();
    }

    // El nombre corto del tipo: sin el espacio de nombres, la clase que lo contiene ni los argumentos genéricos.
    private static string ShortTypeName(string failureType)
    {
        var arguments = failureType.IndexOf('[', StringComparison.Ordinal);
        var name = arguments > 0 ? failureType[..arguments] : failureType;
        var shortName = name[(name.LastIndexOfAny(['.', '+']) + 1)..];
        return shortName.Length > 0 ? shortName : name;
    }

    // Vienen de Jira: hasta el tope de cada lista, sin lo que Postgres no guarda y con el nombre y la descripción cortados.
    private static List<HelpdeskClassificationOption> StorableOptions(IReadOnlyList<HelpdeskClassificationOption> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var stored = new List<HelpdeskClassificationOption>(Math.Min(options.Count, MaxClassificationOptions));
        foreach (var option in options.Take(MaxClassificationOptions))
        {
            ArgumentNullException.ThrowIfNull(option, nameof(options));
            ArgumentException.ThrowIfNullOrWhiteSpace(option.Id, nameof(options));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(option.Id.Length, MaxClassificationOptionIdLength, nameof(options));
            ArgumentException.ThrowIfNullOrWhiteSpace(option.Name, nameof(options));
            stored.Add(new HelpdeskClassificationOption(
                option.Id,
                StorableOptionText(option.Name, MaxClassificationOptionNameLength),
                StorableOptionText(option.Description, MaxClassificationOptionDescriptionLength)));
        }

        return stored;
    }

    private static string StorableOptionText(string? text, int maxLength) => StorableText.Truncate(StorableText.Sanitize(text ?? ""), maxLength);

    private static HelpdeskClassificationOption? OptionOf(IReadOnlyList<HelpdeskClassificationOption> options, string id) =>
        options.FirstOrDefault(option => string.Equals(option.Id, id, StringComparison.Ordinal));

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
