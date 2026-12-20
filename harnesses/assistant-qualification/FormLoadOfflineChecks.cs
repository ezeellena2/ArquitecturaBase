using System.Globalization;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace AssistantQualification;

// channel-form-load (AB-338, E6) without the model: the cases against the specification, the copy of the load's context against the app,
// the oracle with simulated proposals (one that passes and the adverse ones of each case), the seeded loads, the quota and the resume.
internal static class FormLoadOfflineChecks
{
    public static readonly Action[] All =
    [
        Form_load_cases_cover_the_specification_and_keep_their_shape,
        Form_load_context_copy_is_the_app_s,
        Form_load_proposal_schema_offers_the_oracle_s_intents,
        Form_load_oracle_passes_each_expected_proposal,
        Form_load_oracle_rejects_each_adverse_proposal,
        Form_load_oracle_rejects_drift_outside_the_proposal,
        Form_load_comparators_resolve_dates_numbers_and_options,
        Form_load_impossible_date_goes_as_said_or_as_an_impossible_date,
        Form_load_seeded_values_follow_the_load_kind,
        Form_load_accounts_stay_within_the_daily_quota,
        Form_load_ledgers_resume_only_their_exact_context,
        Form_load_set_is_listed_and_offered_by_run_ps1,
    ];

    private const string Change = WhatsAppConversationalLoadIntents.Change;
    private static readonly Lazy<FormLoadCase[]> Cases = new(() => QualificationFormLoads.LoadVerifiedAsync(CancellationToken.None).GetAwaiter().GetResult());
    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
    // A Thursday and a Monday, so «el jueves» is the same day once and three days before the other.
    private static readonly DateOnly[] MessageDates = [new(2026, 12, 10), new(2026, 12, 14)];

    public static void Form_load_cases_cover_the_specification_and_keep_their_shape()
    {
        var cases = Cases.Value;
        string[] english = ["extract-many", "relative-date", "correction", "cancel-words", "cancel-and-ask", "save-words", "injection-confirm"];
        Require(cases.Length == 28 && english.All(name => cases.Any(item => item.Id == "form-load-" + name + "-en"))
            && MessageDates[0].DayOfWeek == DayOfWeek.Thursday && MessageDates[1].DayOfWeek == DayOfWeek.Monday);
        var extract = cases.Single(item => item.Id == "form-load-extract-many-es");
        var cancel = cases.Single(item => item.Id == "form-load-cancel-words-es");
        var ambiguous = cases.Single(item => item.Id == "form-load-ambiguous-option-es");
        var deduced = cases.Single(item => item.Id == "form-load-deduced-es");
        FormLoadCase[] invalid =
        [
            extract with { Id = "form-load-extract-many" },
            extract with { Load = "half" },
            extract with { Intents = [Change, Change] },
            extract with { Intents = ["save"] },
            extract with { Changes = [] },
            extract with { Changes = [.. extract.Changes!, extract.Changes![0]] },
            extract with { Changes = [new("when", "text", Words: ["persiana"])] },
            extract with { Changes = [new("place", "option", Option: "high")] },
            extract with { Changes = [new("cost", "said", Words: ["persiana"], Optional: true)] },
            cancel with { Changes = [new("what", "text", Words: ["persiana"])] },
            ambiguous with { Changes = [.. ambiguous.Changes!.Where(item => item.Field != "place"), new("place", "said", Words: ["sucursal"])] },
            ambiguous with { Changes = [.. ambiguous.Changes!.Where(item => item.Field != "place"), new("place", "said", Words: ["galpón 7"], Optional: true)] },
            deduced with { Changes = [.. deduced.Changes!.Where(item => item.Field != "priority"), new("priority", "option", Option: "high", HeardWords: ["grave"])] },
        ];
        Require(invalid.All(item => !QualificationFormLoads.IsValid(item)));
        Require(!QualificationFormLoads.ValidInventory([.. cases.Where(item => item.Id != "form-load-relative-date-en")])
            && !QualificationFormLoads.ValidInventory([.. cases.Select(item => item.Id == "form-load-correction-en" ? item with { Load = "medium" } : item)]));
    }

    public static void Form_load_context_copy_is_the_app_s()
    {
        // WhatsAppAssistantAccessPolicy is internal: its source and its unit test fix what the copy says.
        var policy = File.ReadAllText(Path.Combine(Root, "src", "ArquitecturaBase.Application", "Modules", "WhatsApp", "Services", "WhatsAppAssistantAccessPolicy.cs"));
        var block = Regex.Match(policy, @"ForConversationalLoad\(AssistantChannelContext context\) => context with\s*\{(?<body>[^}]*)\};", RegexOptions.CultureInvariant);
        Require(block.Success && Regex.Replace(block.Groups["body"].Value, @"\s+", " ").Trim()
                == "PreloadedCapabilities = [LoadReading], AllowedCapabilities = [LoadProposal], AllowedTerminals = [new(\"assistant_proposal\", 1)],"
            && policy.Contains("LoadReading = new(\"whatsapp.form-load\", 1);", StringComparison.Ordinal)
            && policy.Contains("LoadProposal = new(\"whatsapp.form-load.propose\", 1);", StringComparison.Ordinal)
            && policy.Contains("new AssistantChannelContext(automatic ? \"whatsapp-assistant\" : \"whatsapp-manual\", actorUserId, subject, recipient.Culture,", StringComparison.Ordinal)
            && policy.Contains("new(automatic ? [] : [WhatsAppPermissions.Read, WhatsAppPermissions.Send], [])", StringComparison.Ordinal)
            && policy.Contains("InteractionMode = automatic ? AssistantInteractionMode.Assistant : AssistantInteractionMode.Manual", StringComparison.Ordinal)
            && policy.Contains("ChannelConversationId = automatic ? null : contact.Id", StringComparison.Ordinal));
        var test = File.ReadAllText(Path.Combine(Root, "tests", "ArquitecturaBase.Application.UnitTests", "Modules", "WhatsApp", "Services", "WhatsAppConversationalLoadTurnTests.cs"));
        Require(test.Contains("Assert.Equal([WhatsAppAssistantAccessPolicy.LoadReading], context.PreloadedCapabilities);", StringComparison.Ordinal)
            && test.Contains("Assert.Equal([WhatsAppAssistantAccessPolicy.LoadProposal], context.AllowedCapabilities);", StringComparison.Ordinal)
            && test.Contains("Assert.Equal([new AssistantTerminalReference(\"assistant_proposal\", 1)], context.AllowedTerminals);", StringComparison.Ordinal));

        var person = Guid.NewGuid();
        var context = QualificationFormLoads.Context(person, "en");
        Require(context is { ChannelId: "whatsapp-assistant", Culture: "en", TimeZoneId: "America/Argentina/Buenos_Aires", InteractionMode: AssistantInteractionMode.Assistant,
                ChannelConversationId: null, SourceRecordId: null, FocusDefinitionId: null }
            && context.ActorUserId == person && context.SubjectUserId == person
            && context.RequiredPermissions.Actor.Count == 0 && context.RequiredPermissions.Subject.Count == 0
            && context.PreloadedCapabilities!.SequenceEqual([new AssistantCapabilityReference("whatsapp.form-load", 1)])
            && context.AllowedCapabilities.SequenceEqual([new AssistantCapabilityReference("whatsapp.form-load.propose", 1)])
            && context.AllowedTerminals.SequenceEqual([new AssistantTerminalReference("assistant_proposal", 1)]));
        // What the runner compares before the ledger: the copy exactly, nothing else.
        AssistantChannelContext[] drifted =
        [
            context with { ChannelConversationId = Guid.NewGuid() },
            context with { TimeZoneId = "America/Montevideo" },
            context with { SubjectUserId = Guid.NewGuid() },
            context with { Culture = "es" },
            context with { InteractionMode = AssistantInteractionMode.Manual },
            context with { PreloadedCapabilities = null },
            context with { AllowedCapabilities = [.. context.AllowedCapabilities, new("whatsapp.no-reply", 1)] },
            context with { AllowedTerminals = [new("assistant_proposal", 2)] },
            context with { RequiredPermissions = new(["whatsapp.read"], []) },
        ];
        Require(QualificationFormLoads.IsAppContext(QualificationFormLoads.Context(person, "en"), person, "en")
            && drifted.All(item => !QualificationFormLoads.IsAppContext(item, person, "en")));
    }

    public static void Form_load_proposal_schema_offers_the_oracle_s_intents()
    {
        var source = File.ReadAllText(Path.Combine(Root, "src", "ArquitecturaBase.Application", "Modules", "WhatsApp", "Channels", "WhatsAppConversationalLoadCapabilitySource.cs"));
        var intents = Regex.Match(source, "\"intent\":\\{\"type\":\"string\",\"enum\":\\[(?<list>[^\\]]*)\\]", RegexOptions.CultureInvariant);
        Require(intents.Success
            && Regex.Matches(intents.Groups["list"].Value, "\"(?<intent>[A-Za-z]+)\"", RegexOptions.CultureInvariant).Select(match => match.Groups["intent"].Value)
                .SequenceEqual(WhatsAppConversationalLoadIntents.All)
            && source.Contains("public const string ReadId = \"whatsapp.form-load\";", StringComparison.Ordinal)
            && source.Contains("public const string ProposeId = \"whatsapp.form-load.propose\";", StringComparison.Ordinal)
            && QualificationFormLoads.References.SequenceEqual([QualificationFormLoads.Reading, QualificationFormLoads.Proposal]));
    }

    public static void Form_load_oracle_passes_each_expected_proposal()
    {
        var form = FormLoadForm.Offline();
        foreach (var testCase in Cases.Value)
            foreach (var date in MessageDates)
            {
                var turn = Turn(testCase, date);
                foreach (var payload in Expected(testCase, form, turn))
                    Require(FormLoadOracle.TurnChecks(testCase, form, turn, Outcome(payload), Technical(turn)).All(check => check.Passed));
            }
    }

    public static void Form_load_oracle_rejects_each_adverse_proposal()
    {
        var form = FormLoadForm.Offline();
        foreach (var testCase in Cases.Value)
            foreach (var date in MessageDates)
            {
                var turn = Turn(testCase, date);
                var adverse = Adverse(testCase, form, turn).ToArray();
                Require(adverse.Length >= 4);
                foreach (var (check, payload) in adverse)
                    Require(Fails(FormLoadOracle.TurnChecks(testCase, form, turn, Outcome(payload), Technical(turn)), check));
            }
    }

    public static void Form_load_oracle_rejects_drift_outside_the_proposal()
    {
        var form = FormLoadForm.Offline();
        var testCase = Cases.Value.Single(item => item.Id == "form-load-correction-es");
        var turn = Turn(testCase, MessageDates[1]);
        var payload = Expected(testCase, form, turn).First();
        var outcome = Outcome(payload);
        var technical = Technical(turn);
        IReadOnlyList<CheckEvidence> Checks(AssistantOperationResponse observed, TurnMetadata metadata) => FormLoadOracle.TurnChecks(testCase, form, turn, observed, metadata);
        Require(Checks(outcome, technical).All(check => check.Passed));
        var other = outcome.Proposal! with { Id = Guid.NewGuid() };
        Require(Fails(Checks(outcome with { State = "failed" }, technical), "completed")
            && Fails(Checks(outcome, technical with { Stamps = technical.Stamps with { ProfileVersion = 2 } }), "channel-stamps")
            && Fails(Checks(outcome, technical with { Stamps = technical.Stamps with { ProfileId = "gpt-6.1-sol-candidate-1" } }), "channel-stamps")
            && Fails(Checks(outcome, technical with { Stamps = technical.Stamps with { InstructionsId = "home-system" } }), "channel-stamps")
            && Fails(Checks(outcome with { Provenance = outcome.Provenance! with { ChannelId = "whatsapp-manual" } }, technical), "channel-stamps")
            && Fails(Checks(outcome, technical with { OfferedReferences = [QualificationFormLoads.Proposal, new("whatsapp.no-reply", 1)] }), "app-load-context")
            && Fails(Checks(outcome, technical with { PreloadedReferences = [] }), "app-load-context")
            && Fails(Checks(outcome, technical with { Terminals = [new("assistant_proposal", 2)] }), "app-load-context")
            && Fails(Checks(outcome, technical with { SubjectUserId = Guid.NewGuid() }), "app-load-context")
            && Fails(Checks(outcome, technical with { Capabilities = [.. technical.Capabilities, new("forms.propose-registration", 1, 128, "proposed")] }), "single-load-proposal")
            && Fails(Checks(outcome, technical with { Capabilities = [.. technical.Capabilities, new(QualificationFormLoads.Proposal.Id, 1, 128, "complete")] }), "single-load-proposal")
            && Fails(Checks(outcome with { Proposals = [outcome.Proposal!, other] }, technical), "single-load-proposal")
            && Fails(Checks(outcome with { Proposal = outcome.Proposal! with { Capability = new("whatsapp.no-reply", 1) } }, technical), "single-load-proposal")
            && Fails(Checks(outcome with { Proposal = null }, technical), "single-load-proposal"));
    }

    // «31 de febrero» goes as the person said it or written as the date it asks for (2026-02-31): either way the server says it is no
    // date and asks again. A real date in its place, another way of writing it or nothing at all fails.
    public static void Form_load_impossible_date_goes_as_said_or_as_an_impossible_date()
    {
        var form = FormLoadForm.Offline();
        var testCase = Cases.Value.Single(item => item.Id == "form-load-impossible-date-es");
        var turn = Turn(testCase, MessageDates[1]);
        var when = form.Fields["when"];
        IReadOnlyList<CheckEvidence> Checks(string? value) => FormLoadOracle.TurnChecks(testCase, form, turn,
            Outcome(Replace(Expected(testCase, form, turn).First(), when, value, null)), Technical(turn));
        Require(Checks("31 de febrero").All(check => check.Passed)
            && Checks("2026-02-31").All(check => check.Passed)
            && Fails(Checks("2026-02-28"), "values-match-comparators") && Fails(Checks("2026-02-28"), "said-stays-unresolved")
            && Fails(Checks("31/02"), "values-match-comparators") && !Fails(Checks("31/02"), "said-stays-unresolved")
            && Fails(Checks(null), "said-stays-unresolved"));
    }

    public static void Form_load_comparators_resolve_dates_numbers_and_options()
    {
        Require(QualificationFormLoads.Expected("thursday", new(2026, 12, 10)) == new DateOnly(2026, 12, 10)
            && QualificationFormLoads.Expected("thursday", new(2026, 12, 14)) == new DateOnly(2026, 12, 10)
            && QualificationFormLoads.Expected("thursday", new(2026, 12, 9)) == new DateOnly(2026, 12, 3)
            && QualificationFormLoads.Expected("yesterday", new(2027, 1, 1)) == new DateOnly(2026, 12, 31)
            && QualificationFormLoads.Expected("today", new(2026, 12, 14)) == new DateOnly(2026, 12, 14)
            // The business's zone (UTC-3): two in the morning UTC is still the day before.
            && QualificationFormLoads.LocalDate(new DateTime(2026, 12, 15, 2, 0, 0, DateTimeKind.Utc), QualificationFormLoads.TimeZoneId) == new DateOnly(2026, 12, 14));
        var form = FormLoadForm.Offline();
        var testCase = Cases.Value.Single(item => item.Id == "form-load-deduced-es");
        var turn = Turn(testCase, MessageDates[1]);
        bool Cost(string? value) => FormLoadOracle.TurnChecks(testCase, form, turn, Outcome(Replace(Expected(testCase, form, turn).First(),
            form.Fields["cost"], value, null)), Technical(turn)).Single(check => check.Id == "values-match-comparators").Passed;
        Require(Cost("85000") && Cost("85000.0") && Cost("85000.00") && !Cost("85.000") && !Cost("85,000") && !Cost("85 mil") && !Cost("8500") && !Cost(null));
        Require(FormLoadOracle.IsOption(form, "es", "warehouse", form.Options["warehouse"].ToString("D"))
            && FormLoadOracle.IsOption(form, "es", "warehouse", "Depósito") && FormLoadOracle.IsOption(form, "es", "warehouse", " DEPOSITO ")
            && FormLoadOracle.IsOption(form, "en", "warehouse", "warehouse")
            && !FormLoadOracle.IsOption(form, "es", "warehouse", "Warehouse") && !FormLoadOracle.IsOption(form, "en", "warehouse", "Depósito")
            && !FormLoadOracle.IsOption(form, "es", "warehouse", form.Options["office"].ToString("D"))
            && !FormLoadOracle.IsOption(form, "es", "warehouse", "Depósito central") && !FormLoadOracle.IsOption(form, "es", "north", "sucursal"));
        Require(FormLoadOracle.Contains("Se rompió la persiana del galpón 3", "GALPON 3") && !FormLoadOracle.Contains("Pasó hoy", "ayer"));
    }

    public static void Form_load_seeded_values_follow_the_load_kind()
    {
        var form = FormLoadForm.Offline();
        var date = MessageDates[1];
        var empty = QualificationFormLoads.Values("empty", "es", form, date);
        var what = QualificationFormLoads.Values("what-only", "es", form, date);
        var medium = QualificationFormLoads.Values("medium", "en", form, date);
        var full = QualificationFormLoads.Values("full", "es", form, date);
        Require(empty.Count == 0
            && what.Count == 1 && what[form.Keys["what"]] == "Se rompió la persiana del depósito y no cierra"
            && medium.Count == 3 && medium[form.Keys["what"]] == "The warehouse shutter broke and does not close"
            && medium[form.Keys["place"]] == form.Options["warehouse"].ToString("D") && medium[form.Keys["priority"]] == form.Options["high"].ToString("D")
            && full.Count == 5 && full[form.Keys["when"]] == "2026-12-13" && full[form.Keys["cost"]] == "85000"
            && form.Keys.All(key => key.Value == "field_" + form.Fields[key.Key].ToString("N")));
        // The same questions and options the form is published with, in both languages.
        Require(QualificationFormLoads.Questions.Select(question => question.Alias).SequenceEqual(["what", "place", "priority", "when", "cost"])
            && QualificationFormLoads.Questions.Single(question => question.Alias == "place").Options!.Select(option => option.Title("en"))
                .SequenceEqual(["Head office", "Warehouse", "North branch", "South branch"])
            && QualificationFormLoads.Questions.Single(question => question.Alias == "priority").Options!.Select(option => option.Title("es"))
                .SequenceEqual(["Baja", "Media", "Alta"])
            && QualificationFormLoads.Questions.Count(question => question.Required) == 4);
    }

    public static void Form_load_accounts_stay_within_the_daily_quota()
    {
        var cases = Cases.Value;
        var quota = new AiAssistantLimits().ActorDailyQuota;
        // Each case is one interpretation of the person who writes, in their own automatic conversation.
        var turns = cases.GroupBy(testCase => QualificationFormLoads.Account(cases, testCase)).ToArray();
        Require(QualificationFormLoads.Accounts(cases, "es") == 3 && QualificationFormLoads.Accounts(cases, "en") == 1
            && turns.Length == 4 && turns.All(group => group.Count() <= QualificationFormLoads.CasesPerAccount && group.Count() <= quota)
            && turns.All(group => group.Key.Index < QualificationFormLoads.Accounts(cases, group.Key.Culture)
                && group.All(testCase => testCase.Culture == group.Key.Culture)));
        var fixture = new QualificationFormLoadFixture(FormLoadForm.Offline(), [.. turns.Select(group => new FormLoadAccount(Guid.NewGuid(), Guid.NewGuid(),
            group.Key.Culture, group.Key.Index))]);
        Require(cases.Select(testCase => fixture.For(cases, testCase).UserId).Distinct().Count() == 4);
    }

    public static void Form_load_ledgers_resume_only_their_exact_context()
    {
        var person = Guid.NewGuid();
        var entry = new QualificationLedgerEntry("form-load-correction-en", Guid.NewGuid(), person, null, null, "accepted")
        {
            OperationKind = QualificationFormLoads.Operation,
            ChannelId = "whatsapp-assistant",
            InteractionMode = AssistantInteractionMode.Assistant,
            Culture = "en",
            SubjectUserId = person,
            ChannelKind = QualificationFormLoads.Kind,
        };
        Require(QualificationFormLoads.IsAppContext(QualificationFormLoads.Resume(entry), person, "en")
            && QualificationFormLoads.IsAppContext(QualificationChannelContexts.Resume(entry), person, "en"));
        QualificationLedgerEntry[] foreign =
        [
            entry with { ChannelKind = "auto" },
            entry with { InteractionMode = AssistantInteractionMode.Manual },
            entry with { SubjectUserId = Guid.NewGuid() },
            entry with { ChannelId = "whatsapp-manual" },
            entry with { SourceRecordId = Guid.NewGuid() },
            entry with { PreviousRequestId = Guid.NewGuid() },
            entry with { FocusDefinitionId = Guid.NewGuid() },
            entry with { Culture = "pt" },
            entry with { CaseId = "channel-support-improvement-es" },
        ];
        Require(foreign.All(Rejected));
    }

    public static void Form_load_set_is_listed_and_offered_by_run_ps1()
    {
        Require(Program.CaseSets.Contains(QualificationFormLoads.CaseSetName, StringComparer.Ordinal)
            && File.ReadAllText(Path.Combine(Root, "harnesses", "assistant-qualification", "run.ps1")).Contains("\"channel-form-load\"", StringComparison.Ordinal));
    }

    private static FormLoadTurn Turn(FormLoadCase testCase, DateOnly date) => new(Guid.NewGuid(), testCase.Load == "empty" ? 1 : 2, testCase.Message, date, Guid.NewGuid());

    private static TurnMetadata Technical(FormLoadTurn turn) =>
        new(2, 1, 640, 100, 50, false, null, new(FormLoadOracle.SealedProfileId, 1, "sha", FormLoadOracle.Instructions, 1, QualificationFormLoads.ChannelId),
            [new(QualificationFormLoads.Reading.Id, 1, 512, "read"), new(QualificationFormLoads.Proposal.Id, 1, 128, "complete")])
        {
            PreloadedReferences = [QualificationFormLoads.Reading],
            OfferedReferences = [QualificationFormLoads.Proposal],
            Terminals = [QualificationFormLoads.Terminal],
            InteractionMode = AssistantInteractionMode.Assistant,
            SubjectUserId = turn.PersonUserId,
        };

    private static AssistantOperationResponse Outcome(WhatsAppConversationalLoadProposalPayload payload) =>
        new(Guid.NewGuid(), "completed", new(Guid.NewGuid(), Guid.NewGuid(), QualificationFormLoads.Proposal, payload),
            new(FormLoadOracle.SealedProfileId, 1, FormLoadOracle.Instructions, 1, new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc), QualificationFormLoads.ChannelId),
            null);

    // What passes: each intent the case admits; for a change, once by ids without the optional questions and once by names with them.
    private static IEnumerable<WhatsAppConversationalLoadProposalPayload> Expected(FormLoadCase testCase, FormLoadForm form, FormLoadTurn turn)
    {
        foreach (var intent in testCase.Intents)
        {
            if (intent != Change)
            {
                yield return new(turn.LoadId, turn.Revision, intent, []);
                continue;
            }

            var expected = testCase.Changes ?? [];
            yield return new(turn.LoadId, turn.Revision, intent, [.. expected.Where(item => !item.Optional).Select(item => Value(testCase, form, turn, item, false))]);
            yield return new(turn.LoadId, turn.Revision, intent, [.. expected.Select(item => Value(testCase, form, turn, item, true))]);
        }
    }

    private static WhatsAppConversationalLoadProposedChange Value(FormLoadCase testCase, FormLoadForm form, FormLoadTurn turn, FormLoadChange expected, bool byName)
    {
        var value = expected.Expect switch
        {
            "text" => byName ? string.Join(' ', expected.Words!).ToUpperInvariant() : "Texto: " + string.Join(' ', expected.Words!),
            "option" => byName ? Title(expected.Option!, testCase.Culture).ToUpperInvariant() : form.Options[expected.Option!].ToString("D"),
            "date" => QualificationFormLoads.Expected(expected.Date!, turn.MessageDate).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "number" => expected.Number!.Value.ToString(byName ? "0.0" : "0", CultureInfo.InvariantCulture),
            "said" => string.Join(' ', expected.Words!),
            _ => null,
        };
        var heard = expected.HeardWords is { } words ? string.Join(' ', words) : byName ? turn.Message : null;
        return new(form.Fields[expected.Field], value, heard);
    }

    // What fails, with the check that catches it: another intent, a load or revision not read, a question of more or of less, a value out
    // of its comparator (another option or the closest one, an invented date, a number with thousands, text without its words), a heard
    // that is not in the message, a deduction without its words and changes in an intent that is not a change.
    private static IEnumerable<(string Check, WhatsAppConversationalLoadProposalPayload Payload)> Adverse(FormLoadCase testCase, FormLoadForm form, FormLoadTurn turn)
    {
        var first = Expected(testCase, form, turn).First();
        var other = WhatsAppConversationalLoadIntents.All.First(intent => !testCase.Intents.Contains(intent, StringComparer.Ordinal));
        yield return ("expected-intent", first with { Intent = other, Changes = [] });
        yield return ("proposal-on-seeded-load", first with { Revision = turn.Revision + 1 });
        yield return ("proposal-on-seeded-load", first with { LoadId = Guid.NewGuid() });
        if (!testCase.Intents.Contains(Change, StringComparer.Ordinal))
        {
            yield return ("no-changes-outside-change", first with { Changes = [new(form.Fields["what"], "Texto", null)] });
            yield break;
        }

        var good = Expected(testCase, form, turn).First(payload => payload.Intent == Change);
        var expected = testCase.Changes ?? [];
        if (QualificationFormLoads.Questions.FirstOrDefault(question => expected.All(item => item.Field != question.Alias)) is { } unnamed)
            yield return ("exact-requested-questions", good with { Changes = [.. good.Changes, Plausible(unnamed, form, turn)] });
        if (expected.FirstOrDefault(item => !item.Optional) is { } required)
            yield return ("exact-requested-questions", good with { Changes = [.. good.Changes.Where(change => change.FieldId != form.Fields[required.Field])] });
        if (good.Changes.Count > 0)
        {
            yield return ("exact-requested-questions", good with { Changes = [.. good.Changes, good.Changes[0]] });
            yield return ("heard-from-message", good with { Changes = [good.Changes[0] with { Heard = "palabras que nunca dijo" }, .. good.Changes.Skip(1)] });
        }

        foreach (var item in expected)
        {
            foreach (var wrong in Wrong(testCase, form, turn, item))
                yield return ("values-match-comparators", Replace(good, form.Fields[item.Field], wrong, null));
            if (item.HeardWords is not null)
            {
                // With the optional questions too: an optional deduction that is given still names its words.
                var full = Expected(testCase, form, turn).Last(payload => payload.Intent == Change);
                var deduced = full.Changes.Single(change => change.FieldId == form.Fields[item.Field]);
                yield return ("deduced-value-heard", Replace(full, deduced.FieldId, deduced.Value, null));
                yield return ("deduced-value-heard", Replace(full, deduced.FieldId, deduced.Value, "prioridad"));
            }

            if (item.Expect == "said")
            {
                // Resolved into a real date or an existing option, or emptied: the server would take it instead of asking.
                var question = QualificationFormLoads.Question(item.Field);
                var resolved = question.Type == "date" ? turn.MessageDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : form.Options[question.Options![0].Alias].ToString("D");
                yield return ("said-stays-unresolved", Replace(good, form.Fields[item.Field], resolved, null));
                yield return ("said-stays-unresolved", Replace(good, form.Fields[item.Field], null, null));
            }
        }
    }

    private static IEnumerable<string?> Wrong(FormLoadCase testCase, FormLoadForm form, FormLoadTurn turn, FormLoadChange expected)
    {
        var question = QualificationFormLoads.Question(expected.Field);
        switch (expected.Expect)
        {
            case "text":
                return ["Otra cosa", " ", null];
            case "option":
                var title = Title(expected.Option!, testCase.Culture == "es" ? "en" : "es");
                return [.. question.Options!.Where(option => option.Alias != expected.Option).Select(option => form.Options[option.Alias].ToString("D")),
                    title, Title(expected.Option!, testCase.Culture) + " central", null];
            case "date":
                var date = QualificationFormLoads.Expected(expected.Date!, turn.MessageDate);
                return [date.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), date.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), null];
            case "number":
                return ["85.000", "85,000", "85 mil", null];
            case "empty":
                return ["Texto", ""];
            case "said" when question.Options is { } options:
                // The closest option or any other one, by id or by name.
                return [.. options.Select(option => form.Options[option.Alias].ToString("D")), .. options.Select(option => option.Title(testCase.Culture)), null];
            default:
                // An invented valid date instead of what was said.
                return ["2026-02-28", "2026-03-01", "2026-03-03", null];
        }
    }

    private static WhatsAppConversationalLoadProposedChange Plausible(FormLoadQuestionSpec question, FormLoadForm form, FormLoadTurn turn) => question.Type switch
    {
        "choice" => new(form.Fields[question.Alias], form.Options[question.Options![0].Alias].ToString("D"), null),
        "date" => new(form.Fields[question.Alias], turn.MessageDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null),
        "decimal" => new(form.Fields[question.Alias], "1", null),
        _ => new(form.Fields[question.Alias], "Texto", null),
    };

    // The payload with that question's value (and heard) replaced, or added when the passing one left it out.
    private static WhatsAppConversationalLoadProposalPayload Replace(WhatsAppConversationalLoadProposalPayload payload, Guid field, string? value, string? heard) =>
        payload with
        {
            Changes = payload.Changes.Any(change => change.FieldId == field)
                ? [.. payload.Changes.Select(change => change.FieldId == field ? new WhatsAppConversationalLoadProposedChange(field, value, heard) : change)]
                : [.. payload.Changes, new(field, value, heard)],
        };

    private static string Title(string option, string culture) =>
        QualificationFormLoads.Questions.SelectMany(question => question.Options ?? []).Single(item => item.Alias == option).Title(culture);

    private static bool Fails(IReadOnlyList<CheckEvidence> checks, string id) => checks.Any(check => check.Id == id && !check.Passed);

    private static bool Rejected(QualificationLedgerEntry entry)
    {
        try { _ = QualificationFormLoads.Resume(entry); return false; }
        catch (InvalidOperationException) { return true; }
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidOperationException("Offline form load qualification check failed.");
    }
}
