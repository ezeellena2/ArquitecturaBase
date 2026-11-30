using System.Globalization;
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

/// <summary>El estado del envío a Jira, no el del ticket: «Enviando», «Recibido» y «No se pudo enviar».</summary>
public enum HelpdeskRequestState
{
    Sending,
    Received,
    Failed,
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
    public const int MaxAttachments = 5;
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

    private readonly List<HelpdeskRequestAttachment> attachments = [];

    private HelpdeskRequest() { }

    public HelpdeskRequestType Type { get; private set; }
    public string Title { get; private set; } = "";
    public string Description { get; private set; } = "";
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
        DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(requesterUserId, Guid.Empty);
        ArgumentNullException.ThrowIfNull(requesterName);
        ArgumentNullException.ThrowIfNull(requesterEmail);
        ArgumentNullException.ThrowIfNull(screenName);
        ArgumentNullException.ThrowIfNull(screenPath);
        ArgumentNullException.ThrowIfNull(appVersion);
        ArgumentNullException.ThrowIfNull(attachmentFileIds);

        if (!Enum.IsDefined(type)) return HelpdeskRequestErrors.TypeInvalid;

        var trimmedTitle = title?.Trim() ?? "";
        if (trimmedTitle.Length == 0) return HelpdeskRequestErrors.TitleRequired;
        if (trimmedTitle.Length > MaxTitleLength) return HelpdeskRequestErrors.TitleTooLong;

        var trimmedDescription = description?.Trim() ?? "";
        if (trimmedDescription.Length == 0) return HelpdeskRequestErrors.DescriptionRequired;
        if (trimmedDescription.Length > MaxDescriptionLength) return HelpdeskRequestErrors.DescriptionTooLong;

        if (attachmentFileIds.Count > MaxAttachments) return HelpdeskRequestErrors.TooManyAttachments;

        var request = new HelpdeskRequest
        {
            Type = type,
            Title = trimmedTitle,
            Description = trimmedDescription,
            RequesterUserId = requesterUserId,
            RequesterName = requesterName,
            RequesterEmail = requesterEmail,
            ScreenName = screenName,
            ScreenPath = screenPath,
            LastTraceId = lastTraceId,
            AppVersion = appVersion,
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
    /// dueño lo deja afuera; la propia se renueva y una vencida se toma.
    /// </summary>
    public Result Reserve(Guid owner, DateTime untilUtc, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(owner, Guid.Empty);
        if (LeaseOwner is { } current && current != owner && LeaseExpiresAtUtc > nowUtc) return HelpdeskRequestErrors.Reserved;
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
    /// de Jira vea lo recién creado.
    /// </summary>
    public void RecordUncertain(DateTime nowUtc)
    {
        LastAttemptUncertain = true;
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

    // 1 min, 2, 4… hasta una hora; el exponente se acota antes de doblar para no desbordar.
    private static TimeSpan RetryDelay(int attempts)
    {
        var doublings = Math.Min(attempts - 1, 10);
        var delay = FirstRetryDelay * (1 << doublings);
        return delay < MaxRetryDelay ? delay : MaxRetryDelay;
    }

    // La clave de Jira es el proyecto, un guion y el número: SOP-132.
    private static int? TicketNumberOf(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxTicketKeyLength) return null;
        var dash = key.LastIndexOf('-');
        if (dash <= 0 || dash == key.Length - 1) return null;
        var digits = key.AsSpan(dash + 1);
        foreach (var digit in digits)
        {
            if (!char.IsAsciiDigit(digit)) return null;
        }

        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private void ReleaseLease()
    {
        LeaseOwner = null;
        LeaseExpiresAtUtc = null;
    }
}
