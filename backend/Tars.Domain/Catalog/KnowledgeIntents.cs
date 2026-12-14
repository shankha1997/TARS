namespace Tars.Domain.Catalog;

public static class KnowledgeIntents
{
    public const string HowTo = "how_to";
    public const string Information = "information";
    public const string ExecuteAction = "execute_action";
    public const string DocumentRequest = "document_request";
    public const string ActionStatus = "action_status";
    public const string Clarify = "clarify";

    public static readonly string[] All = [HowTo, Information, ExecuteAction, DocumentRequest, ActionStatus, Clarify];
}
