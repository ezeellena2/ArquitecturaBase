using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

public static class HelpdeskReplyErrors
{
    public static readonly Error TextRequired = Error.Validation("Helpdesk.Reply.TextRequired", "The reply text is required.");
    public static readonly Error TextTooLong = Error.Validation("Helpdesk.Reply.TextTooLong", $"The reply text exceeds {HelpdeskReply.MaxTextLength} characters.");
    public static readonly Error TextInvalid = Error.Validation("Helpdesk.Reply.TextInvalid", "The reply text has characters that cannot be stored.");
    public static readonly Error TicketMissing = Error.Conflict("Helpdesk.Reply.TicketMissing", "The request has no ticket to reply to yet.");
    public static readonly Error TicketDeleted = Error.Conflict("Helpdesk.Reply.TicketDeleted", "The ticket of this request is no longer in Jira.");
    public static readonly Error Reserved = Error.Conflict("Helpdesk.Reply.Reserved", "Another host holds the reply.");
    public static readonly Error NotDue = Error.Conflict("Helpdesk.Reply.NotDue", "The reply has no attempt due.");
    public static readonly Error CommentIdInvalid = Error.Validation("Helpdesk.Reply.CommentIdInvalid", "The Jira comment id is empty or too long.");
    public static readonly Error CommentAlreadyRecorded = Error.Conflict("Helpdesk.Reply.CommentAlreadyRecorded", "The reply already has another comment.");
}
