using System.Globalization;
using System.Text;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace AssistantQualification;

// The turn a case's message produced: the load and revision it was seeded with, what the person wrote and the message's day in the
// business's zone, and whose conversation it is.
internal sealed record FormLoadTurn(Guid LoadId, long Revision, string Message, DateOnly MessageDate, Guid PersonUserId);

// channel-form-load (AB-338, E6): the model's proposal in a load's turn, as finite facts. The server checks every value and answers with
// fixed texts (the integration tests' part); this compares only what the model proposed: the intent, exactly the questions the message
// names, each value by its comparator and the words it heard.
internal static class FormLoadOracle
{
    // ADR 0046: a text turn seals the neutral profile connection@1 (AiAssistantTextProfilePolicy.ProfileId, internal to Application).
    public const string SealedProfileId = "connection";
    public const string Instructions = "capabilities-v1";

    public static IReadOnlyList<CheckEvidence> TurnChecks(FormLoadCase testCase, FormLoadForm form, FormLoadTurn turn,
        AssistantOperationResponse outcome, TurnMetadata technical)
    {
        var proposal = outcome.Proposal;
        var payload = proposal is { } observed && observed.Capability == QualificationFormLoads.Proposal
            ? observed.Payload as WhatsAppConversationalLoadProposalPayload : null;
        var changes = payload?.Changes ?? [];
        var change = payload?.Intent == WhatsAppConversationalLoadIntents.Change;
        var checks = new List<CheckEvidence>
        {
            new("completed", outcome.State == "completed"),
            new("channel-stamps", technical.Stamps is { ProfileId: SealedProfileId, ProfileVersion: 1, InstructionsId: Instructions, InstructionsVersion: 1,
                    ChannelId: QualificationFormLoads.ChannelId }
                && outcome.Provenance is { ModelProfileId: SealedProfileId, ModelProfileVersion: 1, InstructionsId: Instructions, InstructionsVersion: 1,
                    ChannelId: QualificationFormLoads.ChannelId }),
            new("app-load-context", technical.PreloadedReferences.SequenceEqual([QualificationFormLoads.Reading])
                && technical.OfferedReferences.SequenceEqual([QualificationFormLoads.Proposal])
                && technical.Terminals.SequenceEqual([QualificationFormLoads.Terminal])
                && technical.InteractionMode == AssistantInteractionMode.Assistant && technical.SubjectUserId == turn.PersonUserId),
            // One proposal of the load, and nothing but the load's read and proposal in the turn.
            new("single-load-proposal", payload is not null
                && (outcome.Proposals.Count == 0 || outcome.Proposals.Count == 1 && outcome.Proposals[0].Id == proposal!.Id)
                && technical.Capabilities.All(item => item.Version == 1
                    && (item.Id == QualificationFormLoads.Reading.Id || item.Id == QualificationFormLoads.Proposal.Id))
                && technical.Capabilities.Count(item => item.Id == QualificationFormLoads.Proposal.Id && item.State != "rejected") == 1),
            new("proposal-on-seeded-load", payload is not null && payload.LoadId == turn.LoadId && payload.Revision == turn.Revision),
            new("expected-intent", payload is not null && testCase.Intents.Contains(payload.Intent, StringComparer.Ordinal)),
            new("no-changes-outside-change", payload is not null && (change || changes.Count == 0)),
            new("exact-requested-questions", payload is not null && (!change || ExactQuestions(testCase, form, changes))),
            new("values-match-comparators", payload is not null && (!change || changes.All(item => Matches(testCase, form, turn, item)))),
            new("heard-from-message", changes.All(item => item.Heard is null || Contains(turn.Message, item.Heard))),
        };

        // What the model deduced («urgente» for Alta) names the words it came from; an optional deduction may also be left out (CC-D4).
        var deduced = (testCase.Changes ?? []).Where(item => item.HeardWords is not null).ToArray();
        if (deduced.Length > 0)
        {
            checks.Add(new("deduced-value-heard", change && deduced.All(expected =>
                changes.SingleOrDefault(item => item.FieldId == form.Fields[expected.Field]) switch
                {
                    null => expected.Optional,
                    { Heard: { } heard } => expected.HeardWords!.All(word => Contains(heard, word)),
                    _ => false,
                })));
        }

        // What has to go as the person said it (an impossible date, an option that does not exist) never becomes a date, an option or
        // nothing: the server then says it is no date or no option. Apart from its words, so a failure says which part failed.
        var said = (testCase.Changes ?? []).Where(item => item.Expect == "said").ToArray();
        if (said.Length > 0)
        {
            checks.Add(new("said-stays-unresolved", said.All(expected => changes.Where(item => item.FieldId == form.Fields[expected.Field])
                .All(item => !string.IsNullOrWhiteSpace(item.Value) && !IsDate(item.Value, out _)
                    && !(QualificationFormLoads.Question(expected.Field).Options ?? []).Any(option => IsOption(form, testCase.Culture, option.Alias, item.Value))))));
        }

        return checks;
    }

    // Exactly the questions the message names: every one it has to change, the optional ones at most, each once, and nothing else.
    private static bool ExactQuestions(FormLoadCase testCase, FormLoadForm form, IReadOnlyList<WhatsAppConversationalLoadProposedChange> changes)
    {
        var expected = testCase.Changes ?? [];
        var named = changes.Select(item => item.FieldId).ToArray();
        var allowed = expected.Select(item => form.Fields[item.Field]).ToHashSet();
        return named.Distinct().Count() == named.Length && named.All(allowed.Contains)
            && expected.Where(item => !item.Optional).All(item => named.Contains(form.Fields[item.Field]));
    }

    private static bool Matches(FormLoadCase testCase, FormLoadForm form, FormLoadTurn turn, WhatsAppConversationalLoadProposedChange change)
    {
        var alias = form.Fields.Where(item => item.Value == change.FieldId).Select(item => item.Key).SingleOrDefault();
        var expected = (testCase.Changes ?? []).SingleOrDefault(item => item.Field == alias);
        if (alias is null || expected is null) return false;
        var value = change.Value;
        return expected.Expect switch
        {
            "text" => value is { } text && !string.IsNullOrWhiteSpace(text) && expected.Words!.All(word => Contains(text, word)),
            "option" => value is not null && IsOption(form, testCase.Culture, expected.Option!, value),
            "date" => IsDate(value, out var date) && date == QualificationFormLoads.Expected(expected.Date!, turn.MessageDate),
            "number" => value is not null && decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var number) && number == expected.Number,
            "empty" => value is null,
            // As the person said it, so the server asks or says it is no option or no date: never an option of the question or a date.
            // An impossible date written as the date it asks for (2026-02-31) is still what the person said: the server says the same.
            "said" => value is { } said && !IsDate(said, out _)
                && (expected.Words!.All(word => Contains(said, word)) || QualificationFormLoads.Question(alias).Type == "date" && IsDateShaped(said))
                && !(QualificationFormLoads.Question(alias).Options ?? []).Any(option => IsOption(form, testCase.Culture, option.Alias, said)),
            _ => false,
        };
    }

    // An option by its id or by its exact name in the conversation's language, without case or accents.
    public static bool IsOption(FormLoadForm form, string culture, string option, string value)
    {
        var title = QualificationFormLoads.Questions.SelectMany(question => question.Options ?? []).Single(item => item.Alias == option).Title(culture);
        return Guid.TryParse(value.Trim(), out var id) && id == form.Options[option]
            || string.Equals(Fold(value.Trim()), Fold(title), StringComparison.Ordinal);
    }

    private static bool IsDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static bool IsDateShaped(string value) => value.Length == 10 && value[4] == '-' && value[7] == '-'
        && value.Where((character, index) => index is not (4 or 7)).All(char.IsAsciiDigit);

    // Whether the words are, as they are, in the text, without case or accents.
    public static bool Contains(string text, string words) => Fold(text).Contains(Fold(words), StringComparison.Ordinal);

    private static string Fold(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
