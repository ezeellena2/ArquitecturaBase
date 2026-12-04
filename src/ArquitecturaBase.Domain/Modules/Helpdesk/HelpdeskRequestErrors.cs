using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

public static class HelpdeskRequestErrors
{
    public static readonly Error TypeInvalid = Error.Validation("Helpdesk.Request.TypeInvalid", "The request type is not a problem or an improvement.");
    public static readonly Error TitleRequired = Error.Validation("Helpdesk.Request.TitleRequired", "The request title is required.");
    public static readonly Error SimilarTitleTooShort = Error.Validation("Helpdesk.Request.SimilarTitleTooShort", $"The title to search similar requests must have at least {HelpdeskRequest.MinSearchTermLength} characters.");
    public static readonly Error TitleTooLong = Error.Validation("Helpdesk.Request.TitleTooLong", $"The request title exceeds {HelpdeskRequest.MaxTitleLength} characters.");
    public static readonly Error DescriptionRequired = Error.Validation("Helpdesk.Request.DescriptionRequired", "The request description is required.");
    public static readonly Error DescriptionTooLong = Error.Validation("Helpdesk.Request.DescriptionTooLong", $"The request description exceeds {HelpdeskRequest.MaxDescriptionLength} characters.");
    public static readonly Error TitleInvalid = Error.Validation("Helpdesk.Request.TitleInvalid", "The request title has characters that cannot be stored.");
    public static readonly Error DescriptionInvalid = Error.Validation("Helpdesk.Request.DescriptionInvalid", "The request description has characters that cannot be stored.");
    public static readonly Error TooManyAttachments = Error.Validation("Helpdesk.Request.TooManyAttachments", $"The request has more than {HelpdeskRequest.MaxAttachments} screenshots.");
    public static readonly Error AttachmentsUnavailable = Error.Validation("Helpdesk.Request.AttachmentsUnavailable", "The installation has no private storage for screenshots.");
    public static readonly Error VideoStorageUnavailable = Error.Conflict("Helpdesk.Request.VideoStorageUnavailable", "The installation has no private storage for videos.");
    public static readonly Error VideoUnavailable = Error.Validation("Helpdesk.Request.VideoUnavailable", "The installation has no private storage for videos.");
    public static readonly Error VideoKeyInvalid = Error.Validation("Helpdesk.Request.VideoKeyInvalid", "The video key is malformed or does not belong to the requester.");
    public static readonly Error VideoMissing = Error.Validation("Helpdesk.Request.VideoMissing", "The uploaded video was not found in private storage.");
    public static readonly Error VideoTooLarge = Error.Validation("Helpdesk.Request.VideoTooLarge", "The uploaded video is empty or exceeds the configured maximum size.");
    public static readonly Error VideoTypeInvalid = Error.Validation("Helpdesk.Request.VideoTypeInvalid", "The uploaded object is not an MP4, MOV or WebM video.");
    public static readonly Error AttachmentTooLarge = Error.Validation("Helpdesk.Request.AttachmentTooLarge", $"A screenshot is empty or exceeds {HelpdeskRequest.MaxAttachmentBytes} bytes.");
    public static readonly Error AttachmentTypeInvalid = Error.Validation("Helpdesk.Request.AttachmentTypeInvalid", "A screenshot is not a PNG or JPG image.");
    public static readonly Error AttachmentRepeated = Error.Validation("Helpdesk.Request.AttachmentRepeated", "The request has the same screenshot twice.");
    public static readonly Error ScreenInvalid = Error.Validation("Helpdesk.Request.ScreenInvalid", "The screen name or path of the request is too long or cannot be stored.");
    public static readonly Error TraceIdInvalid = Error.Validation("Helpdesk.Request.TraceIdInvalid", "The last error id of the request is too long or cannot be stored.");
    public static readonly Error StateInvalid = Error.Validation("Helpdesk.Request.StateInvalid", "The request state is not sending, received, inProgress, resolved, failed or deleted.");
    public static readonly Error ScopeInvalid = Error.Validation("Helpdesk.Request.ScopeInvalid", "The list scope is not mine or all.");
    public static readonly Error NotFound = Error.NotFound("Helpdesk.Request.NotFound", "The request does not exist or the account cannot see it.");
    public static readonly Error ReadAllForbidden = Error.Forbidden("Helpdesk.Request.ReadAllForbidden", "The account cannot list the requests of everyone.");
    public static readonly Error Reserved = Error.Conflict("Helpdesk.Request.Reserved", "Another host holds the request.");
    public static readonly Error NotDue = Error.Conflict("Helpdesk.Request.NotDue", "The request has no attempt due.");
    public static readonly Error TicketKeyInvalid = Error.Validation("Helpdesk.Request.TicketKeyInvalid", "The ticket key is not a project key and a number.");
    public static readonly Error TicketAlreadyRecorded = Error.Conflict("Helpdesk.Request.TicketAlreadyRecorded", "The request already has another ticket.");
    public static readonly Error TicketMissing = Error.Conflict("Helpdesk.Request.TicketMissing", "The request has no ticket yet.");
    public static readonly Error NotClosed = Error.Conflict("Helpdesk.Request.NotClosed", "The request can only be deleted once its ticket is closed in Jira.");
    public static readonly Error JoinOwn = Error.Conflict("Helpdesk.Request.JoinOwn", "The requester cannot join their own request.");
    public static readonly Error JoinNotOpen = Error.Conflict("Helpdesk.Request.JoinNotOpen", "The request is no longer open.");
    public static readonly Error AlreadyJoined = Error.Conflict("Helpdesk.Request.AlreadyJoined", "The account already follows this request.");
    public static readonly Error OriginInvalid = Error.Validation("Helpdesk.Request.OriginInvalid", "The channel origin of the request is invalid.");
    public static readonly Error ProposalInvalid = Error.Validation("Helpdesk.Request.ProposalInvalid", "The proposal id of the channel request is required.");
}
