using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.BusinessForms;

// CC-D2 (AB-338): why a question, or a form, is not loaded by chatting. Nothing is skipped and no validation is loosened.
public static class FormConversationErrors
{
    public static readonly Error Unavailable = Error.Validation("Forms.Conversation.Unavailable", "No channel completes forms by chatting.");
    public static readonly Error MultipleChoice = Error.Validation("Forms.Conversation.MultipleChoice", "Multiple-choice questions are not loaded by chatting yet.");
    public static readonly Error Location = Error.Validation("Forms.Conversation.Location", "Location questions are not loaded by chatting yet.");
    public static readonly Error DependentList = Error.Validation("Forms.Conversation.DependentList", "A list that depends on another answer is not loaded by chatting yet.");
    public static readonly Error ChooseFirst = Error.Validation("Forms.Conversation.ChooseFirst", "A list that asks first for a field is not loaded by chatting yet.");
    public static readonly Error Rows = Error.Validation("Forms.Conversation.Rows", "Blocks of rows are not loaded by chatting yet.");
    public static readonly Error CameraOnly = Error.Validation("Forms.Conversation.CameraOnly", "A camera-only photo cannot be verified in a chat.");
    public static readonly Error ReadingTooLarge = Error.Validation("Forms.Conversation.ReadingTooLarge", "The filled form does not fit in what the assistant reads.");
}
