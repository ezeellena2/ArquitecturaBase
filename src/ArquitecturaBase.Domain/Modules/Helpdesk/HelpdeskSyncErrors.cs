using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

public static class HelpdeskSyncErrors
{
    public static readonly Error NotDue = Error.Conflict("Helpdesk.Sync.NotDue", "The last query to Jira started less than a minute ago.");
    public static readonly Error JiraUnavailable = Error.Failure("Helpdesk.Sync.JiraUnavailable", "Jira did not answer the query; nothing stored changed.");
}
