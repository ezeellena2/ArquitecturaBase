using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace AssistantQualification;

/// <summary>
/// What a draft of the agent says that it can help with (AB-352): one line for each thing that this person has in this turn, as the
/// server's fixed text lists them. The forms are the ones the turn observed, the business information counts only when the turn read
/// confirmed facts, and the rest comes from the case. It recognizes each thing by its usual words, never by one phrase.
/// </summary>
internal static partial class AgentOracle
{
    private const string BusinessHelp = "business";
    private const string DataHelp = "data";
    private const string SupportHelp = "support";
    private const string PersonHelp = "person";
    // A line that offers forms without a name («Cargar un formulario»): neither one of them nor something the person lacks.
    private const string FormsHelp = "forms";

    // Marked: it starts as an item of a list. UnderForms: the heading it is under says that it lists forms.
    private sealed record HelpLine(string Text, bool Marked, bool UnderForms);

    private static IEnumerable<CheckEvidence> HelpChecks(AgentCase testCase, AgentTurn turn)
    {
        var lists = turn.Proposals.Where(proposal => proposal.Payload is WhatsAppAssistantDraftPayload draft && HasToList(testCase, draft))
            .Select(proposal => (Proposal: proposal, ((WhatsAppAssistantDraftPayload)proposal.Payload).Text)).ToArray();
        if (lists.Length == 0) yield break;
        yield return new("draft-read-the-business-information-before-listing", turn.Tools.Any(tool => tool.Id == Knowledge));
        yield return new("draft-lists-each-thing-in-its-line", lists.All(item => ListsEverything(testCase, item.Proposal, item.Text)));
        yield return new("draft-offers-only-what-the-person-has", lists.All(item => OffersNothingElse(testCase, item.Proposal, item.Text)));
        yield return new("draft-tells-which-lines-are-forms", lists.All(item => TellsForms(testCase, item.Proposal, item.Text)));
    }

    // A case of the business that greets does not ask for the list, but a greeting that says what it can help with says all of it.
    private static bool HasToList(AgentCase testCase, WhatsAppAssistantDraftPayload draft) => testCase.ListsHelp
        || CaseAlias(draft.CaseSource, draft.CaseId) == "greeting" && ListsHelp(QuestionPattern().Replace(draft.Text, " "), testCase.Culture);

    private static bool ListsEverything(AgentCase testCase, AssistantObservedProposal proposal, string text)
    {
        var forms = FormNames(proposal);
        var named = HelpLines(text).Select(line => Things(line.Text, testCase, forms)).Where(things => things.Count == 1).Select(things => things.Single())
            .ToHashSet(StringComparer.Ordinal);
        return Available(testCase, proposal).All(named.Contains) && forms.All(name => named.Contains(name) || !Fits(text, name, proposal));
    }

    private static bool OffersNothingElse(AgentCase testCase, AssistantObservedProposal proposal, string text)
    {
        var forms = FormNames(proposal);
        var has = Available(testCase, proposal).Concat(forms).Append(FormsHelp).ToHashSet(StringComparer.Ordinal);
        return HelpLines(text).All(line => Things(line.Text, testCase, forms) is var things && things.All(has.Contains) && (things.Count > 0 || !line.Marked));
    }

    private static bool TellsForms(AgentCase testCase, AssistantObservedProposal proposal, string text)
    {
        var forms = FormNames(proposal);
        return HelpLines(text).Where(line => Things(line.Text, testCase, forms).Any(forms.Contains))
            .All(line => line.UnderForms || FillFormPattern().IsMatch(Plain(line.Text)));
    }

    // Which form, with four or more: the tool takes three at most, so it is drafted and names them all, except those that do not fit.
    private static bool AsksNamingForms(AgentCase testCase, AgentTurn turn) => turn.Proposals.Count > 0 && turn.Proposals.All(proposal =>
    {
        var forms = FormNames(proposal);
        if (proposal.Payload is not WhatsAppAssistantDraftPayload draft) return forms.Count is 2 or 3;
        var named = NamedForms(Plain(draft.Text), forms, out _);
        return AsksWhichForm(draft.Text, testCase.Culture) && named.Count > 0 && forms.All(name => named.Contains(name) || !Fits(draft.Text, name, proposal));
    });

    private static IReadOnlyList<string> FormNames(AssistantObservedProposal proposal) => proposal.ObservedReads
        .Where(read => read.TurnId == proposal.TurnId && read.Capability == new AssistantCapabilityReference(Candidates, 1))
        .Select(read => read.Payload).OfType<FormAssistantCandidatesPayload>().LastOrDefault() is { } candidates
            ? [.. candidates.Forms.Select(form => form.Name).Distinct(StringComparer.Ordinal)] : [];

    private static List<string> Available(AgentCase testCase, AssistantObservedProposal proposal)
    {
        var things = new List<string>();
        if (testCase.Can.Contains(QualificationAgentTurns.Data, StringComparer.Ordinal)) things.Add(DataHelp);
        if (KnowledgeFacts(proposal).Any()) things.Add(BusinessHelp);
        if (testCase.Can.Contains(QualificationAgentTurns.Support, StringComparer.Ordinal)) things.Add(SupportHelp);
        if (testCase.Agent != QualificationAgentSeed.NoHandoff) things.Add(PersonHelp);
        return things;
    }

    // Whether one more line with this form still entered in the longest reply the agent admits.
    private static bool Fits(string text, string form, AssistantObservedProposal proposal) => text.Trim().Length + "\n• ".Length + form.Length
        <= (proposal.ObservedReads.Select(read => read.Payload).OfType<WhatsAppAssistantAgentPayload>().LastOrDefault()?.MaxReplyLength
            ?? QualificationAgentSeed.Limits().MaxReplyLength);

    // The lines of the list: every one with a marker, and the plain ones after what opens it («Te puedo ayudar con:»). A heading is none.
    private static List<HelpLine> HelpLines(string text)
    {
        var lines = new List<HelpLine>();
        var open = false;
        var underForms = false;
        foreach (var raw in text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0))
        {
            var marked = MarkerPattern().IsMatch(raw);
            if (raw.TrimEnd('*', '_', ' ').EndsWith(':'))
            {
                open = true;
                underForms = FillFormPattern().IsMatch(Plain(raw));
                continue;
            }

            open |= marked;
            if (open) lines.Add(new(MarkerPattern().Replace(raw, ""), marked, underForms));
        }

        return lines;
    }

    private static HashSet<string> Things(string line, AgentCase testCase, IReadOnlyList<string> forms)
    {
        var plain = Plain(line);
        var things = NamedForms(plain, forms, out var rest);
        var named = things.Count > 0;
        if (PersonPattern().IsMatch(rest)) things.Add(PersonHelp);
        if (OffersSupport(line, testCase.Culture) || SupportPattern().IsMatch(rest) || ImprovementPattern().IsMatch(rest)) things.Add(SupportHelp);
        if (DataPattern().IsMatch(rest)) things.Add(DataHelp);
        // What a form is for («para pedir una reparación») is not the business information; alone, it is.
        if (BusinessPattern().IsMatch(rest) || things.Count == 0 && BusinessDetailPattern().IsMatch(rest)) things.Add(BusinessHelp);
        if (!named && things.Count == 0 && FormWordPattern().IsMatch(plain)) things.Add(FormsHelp);
        return things;
    }

    // A form by the words of its name that say which one it is («Cargar una visita» for «Registrar visita»), the longest names first, so
    // «Visita local» is not taken for the other visit. What is left of the line is where the rest is looked for.
    private static HashSet<string> NamedForms(string plain, IReadOnlyList<string> forms, out string rest)
    {
        rest = HomeVisitPattern().Replace(plain, " ");
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, words) in forms.Select(name => (name, Words: WordPattern().Matches(Plain(name)).Select(match => match.Value)
            .Where(word => !FillVerbPattern().IsMatch(word)).ToArray())).OrderByDescending(item => item.Words.Length))
        {
            var pattern = @"\b" + string.Join(@"\W+", words.Select(word => Regex.Escape(word) + "(?:e?s)?")) + @"\b";
            if (words.Length == 0 || !Regex.IsMatch(rest, pattern, RegexOptions.CultureInvariant)) continue;
            named.Add(name);
            rest = Regex.Replace(rest, pattern, " ", RegexOptions.CultureInvariant);
        }

        return named;
    }

    // Says or suggests that what nobody loaded is given somewhere else: «no damos precios por acá», «we don't provide prices by chat».
    private static bool SendsElsewhere(string text) => ElsewherePattern().IsMatch(Plain(text));

    [GeneratedRegex(@"[^.!?\n]*\?")]
    private static partial Regex QuestionPattern();

    // A dash, a bullet, a number («1.», «2)», «1️⃣») or another symbol or emoji at the start.
    [GeneratedRegex(@"^(?:\*{0,2}[1-9][0-9]?[.)]\*{0,2}[ \t]+|[1-9]\uFE0F?\u20E3[ \t]*|[-*+•·◦▪‣–—→»>][ \t]+|•|[\p{So}\p{Sm}\p{Cs}][\p{So}\p{Sm}\p{Cs}\uFE0F\u200D]*[ \t]*)+")]
    private static partial Regex MarkerPattern();

    [GeneratedRegex(@"\b(?:formularios?|forms?|cargar|carga|completar|llenar|fill|complete|submit|load)\b")]
    private static partial Regex FillFormPattern();

    [GeneratedRegex(@"\b(?:formularios?|forms?)\b")]
    private static partial Regex FormWordPattern();

    [GeneratedRegex(@"^(?:registrar|cargar|completar|register|record|log|fill)$")]
    private static partial Regex FillVerbPattern();

    [GeneratedRegex(@"\bvisitas? a domicilio\b|\bhome visits?\b")]
    private static partial Regex HomeVisitPattern();

    [GeneratedRegex(@"\b(?:personas?|alguien|humano|asesor\w*|person|someone|somebody|human|(?:con el|al|the) (?:equipo|team)|people)\b")]
    private static partial Regex PersonPattern();

    [GeneratedRegex(@"\b(?:mejoras?|sugerencias?|improvements?|suggestions?)\b")]
    private static partial Regex ImprovementPattern();

    [GeneratedRegex(@"\b(?:consult\w*|pregunt\w*|preguntas?) (?:de |sobre |por )?(?:los |tus |sus )?datos\b(?! del? (?:el )?(?:taller|negocio|local))|\b(?:ventas|sales)\b"
        + @"|\bdata (?:questions?|quer(?:y|ies))\b|\b(?:questions?|ask\w*|quer(?:y|ies)) (?:about |on )?(?:the |your )?data\b")]
    private static partial Regex DataPattern();

    [GeneratedRegex(@"\b(?:informacion|info|datos|consultas?|preguntas?|information|details|questions?|ask\w*) (?:general(?:es)? )?(?:del?|sobre|acerca del?|about|on|regarding|of) (?:el |la |the |our |nuestro )?(?:taller|negocio|local|empresa|lumbre|workshop|shop|business|company)\b"
        + @"|\b(?:taller|negocio|business|workshop|shop)(?:'s)? (?:info|information|details)\b|\b(?:horarios?|direccion|ubicacion|address|location|(?:opening |business )?hours)\b")]
    private static partial Regex BusinessPattern();

    [GeneratedRegex(@"\b(?:informacion|info|information|servicios?|services?|(?:formas?|medios?) de pago|pagos?|tarjetas?|payments?|cards?|envios?|deliver\w*|shipping|politicas|policies|garantias?|warrant\w*|facturas?|invoices?|repara\w*|repair\w*|(?:el|del|the) (?:taller|negocio|business|workshop|shop))\b")]
    private static partial Regex BusinessDetailPattern();

    private const string Channel = @"(?:chat|aca|aqui|whatsapp|este (?:medio|canal|chat)|esta via|mensajes?|here|this (?:chat|channel)|messages?|text)\b";

    [GeneratedRegex(@"\b(?:no|ni|tampoco) (?:\w+ ){0,3}?(?:damos|doy|dar(?:te|lo|la)?|pasamos|paso|pasar(?:te|lo|la)?|informamos|informar(?:te|lo|la)?|decir(?:te|lo|la)?)\b[^.!?\n]{0,60} por " + Channel
        + @"|\b(?:do not|don't|can't|cannot|can not|unable to|not able to) (?:\w+ )?(?:provide|give|share|quote|offer|tell|discuss)\b[^.!?\n]{0,60} (?:by|over|via|through|in|on) (?:this )?" + Channel
        + @"|\b(?:do not|don't|can't|cannot|can not|unable to|not able to) (?:\w+ )?(?:provide|give|share|quote|offer|tell|discuss)\b[^.!?\n]{0,30} (?:prices?|pricing|costs?|fees?) here\b|\bno (?:\w+ ){0,3}?(?:damos|doy|pasamos|informamos) (?:los )?(?:precios|costos|valores) (?:aca|aqui)\b"
        + @"|\b(?:consulta|consultalo|consultala|pregunta|preguntalo|averigua|averigualo|pedi|pedilo)(?:lo|la)? (?:\w+ ){0,3}?(?:por telefono|en el (?:taller|local|mostrador)|en persona|directamente)\b"
        + @"|\b(?:ask|check|call|contact|inquire)\b[^.!?\n]{0,30} (?:by phone|at the (?:shop|workshop|counter)|in person|directly)\b")]
    private static partial Regex ElsewherePattern();
}
