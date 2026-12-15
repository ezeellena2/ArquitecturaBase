using System.Globalization;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, E4 (rule 3, CC-D4 and CC-D5): the fixed texts of a load. What is missing goes one question at a time, with buttons up to
/// three options, a list up to ten and words past that; the summary shows every visible question and, when it does not fit with its
/// buttons, goes whole in texts of up to 4.096 characters, split between questions, and the buttons in a last short message. Nothing is
/// cut, and an answer split in two never breaks a character.
/// </summary>
public sealed class WhatsAppConversationalLoadTextPolicyTests
{
    private const string Form = "Reporte de incidencia";

    [Fact]
    public void A_short_summary_goes_in_one_message_with_its_three_buttons_and_every_mark()
    {
        WhatsAppConversationalLoadLine[] lines =
        [
            new("Qué pasó", "Se rompió la persiana"),
            new("Lugar", "Depósito", IsDefault: true),
            new("Prioridad", "Alta", Review: true, Heard: "urgente"),
            new("Cuándo pasó", "12/12/2026", Changed: true),
            new("Costo estimado", null, Section: "Costos"),
            new("Total", "85.000", Section: "Costos"),
        ];

        var messages = WhatsAppConversationalLoadTextPolicy.Summary(Form, null, lines, "es");

        var message = Assert.Single(messages);
        Assert.Equal(["Confirmar", "Cambiar algo", "Cancelar"], message.Buttons);
        Assert.Equal(
            "*Reporte de incidencia* · revisá antes de confirmar\n\n*Qué pasó:* Se rompió la persiana\n*Lugar:* Depósito (por defecto)\n"
            + "*Prioridad:* Alta (revisá: dijiste «urgente»)\n*Cuándo pasó:* 12/12/2026 (cambió)\n\n_Costos_\n*Costo estimado:* —\n*Total:* 85.000",
            message.Body);
    }

    [Fact]
    public void A_lead_goes_before_the_summary_and_english_uses_its_texts()
    {
        var messages = WhatsAppConversationalLoadTextPolicy.Summary("Incident report", "Got it.", [new("Priority", "High", Review: true)], "en");

        var message = Assert.Single(messages);
        Assert.Equal(["Confirm", "Change something", "Cancel"], message.Buttons);
        Assert.Equal("Got it.\n\n*Incident report* · check before confirming\n\n*Priority:* High (check)", message.Body);
    }

    [Fact]
    public void A_long_summary_goes_whole_in_texts_split_between_questions_and_the_buttons_last()
    {
        var lines = Enumerable.Range(1, 30).Select(index => new WhatsAppConversationalLoadLine($"Pregunta {index}", new string('a', 150))).ToArray();

        var messages = WhatsAppConversationalLoadTextPolicy.Summary(Form, null, lines, "es");

        Assert.Equal(3, messages.Count);
        Assert.All(messages.Take(2), part => Assert.Null(part.Buttons));
        Assert.StartsWith("*Reporte de incidencia* · resumen (1 de 2)\n\n*Pregunta 1:* ", messages[0].Body);
        Assert.StartsWith("*Reporte de incidencia* · resumen (2 de 2)\n\n*Pregunta ", messages[1].Body);
        Assert.All(messages, part => Assert.True(part.Body.Length <= WhatsAppConversationalLoadTextPolicy.TextMax));
        // Between questions: every line is whole in one message.
        Assert.All(lines, line => Assert.Single(messages, part => part.Body.Contains($"*{line.Label}:* {line.Display}\n", StringComparison.Ordinal)
            || part.Body.EndsWith($"*{line.Label}:* {line.Display}", StringComparison.Ordinal)));
        Assert.Equal("¿Guardo *Reporte de incidencia* con estos 30 datos?", messages[2].Body);
        Assert.Equal(["Confirmar", "Cambiar algo", "Cancelar"], messages[2].Buttons);
    }

    [Fact]
    public void An_answer_that_does_not_fit_alone_follows_in_the_next_message_split_between_words()
    {
        var words = string.Join(' ', Enumerable.Range(1, 1500).Select(index => "palabra" + index.ToString(CultureInfo.InvariantCulture)));
        WhatsAppConversationalLoadLine[] lines = [new("Qué pasó", words), new("Lugar", "Depósito")];

        var messages = WhatsAppConversationalLoadTextPolicy.Summary(Form, null, lines, "es");

        var texts = messages.Take(messages.Count - 1).ToArray();
        Assert.True(texts.Length >= 3);
        Assert.All(texts, part => Assert.True(part.Body.Length <= WhatsAppConversationalLoadTextPolicy.TextMax));
        Assert.All(texts.Skip(1), part => Assert.Contains("*Qué pasó:* (sigue) palabra", part.Body, StringComparison.Ordinal));
        // Never cut: every word arrives whole, once.
        var received = string.Join(' ', texts.Select(part => part.Body));
        Assert.All(Enumerable.Range(1, 1500), index =>
            Assert.Single(received.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries), word => word == "palabra" + index.ToString(CultureInfo.InvariantCulture)));
        Assert.Equal("¿Guardo *Reporte de incidencia* con estos 2 datos?", messages[^1].Body);
    }

    [Fact]
    public void A_word_longer_than_a_message_is_split_between_characters_and_never_inside_a_composed_one()
    {
        // «é» written as e plus a combining accent, and a family emoji joined with zero-width joiners: each one a single character.
        var composed = string.Concat(Enumerable.Repeat("e\u0301\U0001F468\u200D\U0001F469\u200D\U0001F467", 900));

        var messages = WhatsAppConversationalLoadTextPolicy.Summary(Form, null, [new("Qué pasó", composed)], "es");

        var texts = messages.Take(messages.Count - 1).ToArray();
        Assert.True(texts.Length >= 2);
        Assert.All(texts, part => Assert.True(part.Body.Length <= WhatsAppConversationalLoadTextPolicy.TextMax));
        var chunks = texts.Select(part => part.Body[(part.Body.IndexOf(":* ", StringComparison.Ordinal) + 3)..].Replace("(sigue) ", "", StringComparison.Ordinal)).ToArray();
        Assert.All(chunks, chunk =>
        {
            Assert.False(char.IsLowSurrogate(chunk[0]));
            Assert.NotEqual('\u0301', chunk[0]);
            Assert.NotEqual('\u200D', chunk[0]);
            Assert.False(char.IsHighSurrogate(chunk[^1]));
            Assert.NotEqual('\u200D', chunk[^1]);
        });
        Assert.Equal(composed, string.Concat(chunks));
    }

    [Fact]
    public void What_is_missing_asks_one_question_with_buttons_up_to_three_options()
    {
        var messages = WhatsAppConversationalLoadTextPolicy.Missing("Vamos a cargar *Reporte de incidencia*.", ["Prioridad", "Cuándo pasó"],
            new("Prioridad", WhatsAppConversationalLoadAskKind.Options, ["Baja", "Media", "Alta"]), "es");

        var message = Assert.Single(messages);
        Assert.Equal("Vamos a cargar *Reporte de incidencia*.\nFalta *Prioridad* y *Cuándo pasó*.\n\nElegí *Prioridad*.", message.Body);
        Assert.Equal(["Baja", "Media", "Alta"], message.Buttons);
        Assert.Null(message.Rows);
    }

    [Fact]
    public void Four_to_ten_options_go_in_a_list_and_more_are_asked_by_words()
    {
        var places = new[] { "Oficina central", "Depósito", "Sucursal Norte", "Sucursal Sur" };
        var list = Assert.Single(WhatsAppConversationalLoadTextPolicy.Missing(null, ["Lugar"],
            new("Lugar", WhatsAppConversationalLoadAskKind.Options, places), "es"));
        Assert.Equal(places, list.Rows);
        Assert.Equal("Elegir", list.ListButton);
        Assert.Null(list.Buttons);

        var many = Enumerable.Range(1, 11).Select(index => "Lugar " + index.ToString(CultureInfo.InvariantCulture)).ToArray();
        var words = Assert.Single(WhatsAppConversationalLoadTextPolicy.Missing(null, ["Lugar"],
            new("Lugar", WhatsAppConversationalLoadAskKind.Options, many), "es"));
        Assert.Equal("Falta *Lugar*.\n\nEscribí *Lugar* y lo busco entre sus opciones.", words.Body);
        Assert.Null(words.Buttons);
        Assert.Null(words.Rows);
    }

    [Fact]
    public void Titles_that_do_not_fit_a_button_go_in_a_list_and_those_that_do_not_fit_a_row_are_asked_by_words()
    {
        var longer = Assert.Single(WhatsAppConversationalLoadTextPolicy.Missing(null, ["Lugar"],
            new("Lugar", WhatsAppConversationalLoadAskKind.Options, ["Oficina del centro sur", "Depósito"]), "es"));
        Assert.Equal(["Oficina del centro sur", "Depósito"], longer.Rows);

        var longest = Assert.Single(WhatsAppConversationalLoadTextPolicy.Missing(null, ["Lugar"],
            new("Lugar", WhatsAppConversationalLoadAskKind.Options, ["Oficina central del centro de la ciudad", "Depósito"]), "es"));
        Assert.Null(longest.Rows);
        Assert.Null(longest.Buttons);
    }

    [Fact]
    public void A_yes_or_no_question_goes_with_two_buttons_and_a_written_one_with_none()
    {
        var yesNo = Assert.Single(WhatsAppConversationalLoadTextPolicy.Missing(null, ["Hay heridos"],
            new("Hay heridos", WhatsAppConversationalLoadAskKind.YesNo), "en"));
        Assert.Equal("Still missing: *Hay heridos*.\n\n*Hay heridos*?", yesNo.Body);
        Assert.Equal(["Yes", "No"], yesNo.Buttons);

        var written = Assert.Single(WhatsAppConversationalLoadTextPolicy.Missing("Anotado.", ["Cuándo pasó", "Costo", "Turno"],
            new("Cuándo pasó", WhatsAppConversationalLoadAskKind.Text), "es"));
        Assert.Equal("Anotado.\nFalta *Cuándo pasó*, *Costo* y *Turno*.\n\nDecime *Cuándo pasó*.", written.Body);
        Assert.Null(written.Buttons);
    }

    [Fact]
    public void A_question_with_buttons_that_does_not_fit_their_message_goes_after_a_text_never_cut()
    {
        var lead = new string('x', 1100);

        var messages = WhatsAppConversationalLoadTextPolicy.Missing(lead, ["Prioridad"],
            new("Prioridad", WhatsAppConversationalLoadAskKind.Options, ["Baja", "Media", "Alta"]), "es");

        Assert.Equal(2, messages.Count);
        Assert.Equal(lead + "\nFalta *Prioridad*.", messages[0].Body);
        Assert.Null(messages[0].Buttons);
        Assert.Equal("Elegí *Prioridad*.", messages[1].Body);
        Assert.Equal(["Baja", "Media", "Alta"], messages[1].Buttons);
    }
    [Fact]
    public void A_value_shown_escapes_the_marks_of_the_format_and_indents_its_lines_so_none_imitates_a_question()
    {
        WhatsAppConversationalLoadLine[] lines = [new("Qué pasó", "Tengo *dos* _puertas_ ~rotas~ `hoy`\n*Prioridad:* Baja\rLínea CR\u2028Línea LS\u2029Línea PS"),
            new("Prioridad", "Alta", Review: true, Heard: "*ya*\n*Otra:* falsa")];

        var body = Assert.Single(WhatsAppConversationalLoadTextPolicy.Summary(Form, null, lines, "es")).Body;

        const string Z = "\u200C";
        Assert.Contains($"*Qué pasó:* Tengo {Z}*{Z}dos{Z}*{Z} {Z}_{Z}puertas{Z}_{Z} {Z}~{Z}rotas{Z}~{Z} {Z}`{Z}hoy{Z}`{Z}\n    {Z}*{Z}Prioridad:{Z}*{Z} Baja\n    Línea CR\n    Línea LS\n    Línea PS", body);
        Assert.Contains($"*Prioridad:* Alta (revisá: dijiste «{Z}*{Z}ya{Z}*{Z}\n    {Z}*{Z}Otra:{Z}*{Z} falsa»)", body);
    }

    [Fact]
    public void What_is_missing_after_a_long_lead_goes_in_texts_of_up_to_a_message_and_nothing_is_cut()
    {
        var lead = string.Join('\n', Enumerable.Range(0, 120).Select(index => $"No tomé lo que dijiste para *Pregunta {index}*. " + new string('x', 40)));
        var missing = Enumerable.Range(0, 300).Select(index => $"Pregunta larga número {index}").ToArray();

        var messages = WhatsAppConversationalLoadTextPolicy.Missing(lead, missing, new("Prioridad", WhatsAppConversationalLoadAskKind.Text), "es");

        Assert.All(messages, message =>
        {
            Assert.InRange(message.Body.Length, 1, WhatsAppConversationalLoadTextPolicy.TextMax);
            // Bold formatting markers are never left unclosed in any split message.
            Assert.Equal(0, message.Body.Count(ch => ch == '*') % 2);
        });
        var all = string.Join(' ', messages.Select(message => message.Body));
        Assert.Contains("*Pregunta 119*", all);
        Assert.Contains("*Pregunta larga número 299*", all);
        Assert.EndsWith("Decime *Prioridad*.", messages[^1].Body);
    }

    [Fact]
    public void A_summary_after_a_long_lead_keeps_every_message_within_its_limit()
    {
        var lead = string.Join('\n', Enumerable.Range(0, 120).Select(index => $"No tomé lo que dijiste para *Pregunta {index}*. " + new string('x', 40)));
        WhatsAppConversationalLoadLine[] lines = [new("Qué pasó", "Se rompió la persiana"), new("Prioridad", "Alta")];

        var messages = WhatsAppConversationalLoadTextPolicy.Summary(Form, lead, lines, "es");

        Assert.All(messages, message => Assert.InRange(message.Body.Length, 1, WhatsAppConversationalLoadTextPolicy.TextMax));
        Assert.Contains("*Pregunta 119*", string.Join(' ', messages.Select(message => message.Body)));
        Assert.Equal(3, messages[^1].Buttons!.Count);
    }

    // AB-338, E4 (B3): the texts of a load that ended, as the design says them.
    [Theory]
    [InlineData("es", true, false, "Listo: guardé *INC-000042*. La ves en la app: https://app.example/formularios/x/respuestas/y")]
    [InlineData("es", true, true, "Listo: guardé *INC-000042*. La ves en la app: https://app.example/formularios/x/respuestas/y Queda por aprobar.")]
    [InlineData("es", false, true, "Listo: guardé *INC-000042*. Queda por aprobar.")]
    [InlineData("en", true, true, "Done: I saved *INC-000042*. You can see it in the app: https://app.example/formularios/x/respuestas/y It is waiting for approval.")]
    public void A_saved_response_is_named_by_its_number_with_where_the_app_shows_it_and_its_approval(string culture, bool linked, bool awaiting, string expected) =>
        Assert.Equal(expected, WhatsAppConversationalLoadReplyPolicy.Saved(new("INC-000042", "/formularios/x/respuestas/y", awaiting), 42,
            linked ? new Uri("https://app.example/") : null, culture));

    [Fact]
    public void A_load_cancelled_or_expired_names_its_form()
    {
        Assert.Equal("Cancelé la carga de *Reporte de incidencia*. No se guardó nada.", WhatsAppConversationalLoadReplyPolicy.Cancelled("Reporte de incidencia", "es"));
        Assert.Equal("La carga de *Reporte de incidencia* venció porque pasaron 24 horas sin cambios. No se guardó nada. Si querés, contame de nuevo y la empezamos.",
            WhatsAppConversationalLoadReplyPolicy.Expired(24, "es", "Reporte de incidencia"));
        Assert.Equal("The load of *Incident report* expired because 1 hour passed without changes. Nothing was saved. If you want, tell me again and we start it over.",
            WhatsAppConversationalLoadReplyPolicy.Expired(1, "en", "Incident report"));
    }
}
