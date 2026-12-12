using System.Text.Json.Nodes;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// El JSON de cada mensaje, con los nombres exactos de la Graph API (v25.0). Se arma con <see cref="JsonObject"/> para
/// que el código se lea igual que el ejemplo de la documentación de Meta. Los nombres de las plantillas salen de la
/// configuración: Application dice qué mandar y acá se decide con qué plantilla (sección 9 del spec).
/// </summary>
internal static class WhatsAppMessagePayload
{
    /// <summary>El prefijo de los celulares argentinos: el país (54) y el 9 que WhatsApp pone adelante del área.</summary>
    private const string ArgentineMobilePrefix = "+549";

    public static JsonObject Build(WhatsAppOutboundMessage message, WhatsAppOptions settings)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(settings);

        var templates = settings.Templates;

        var payload = new JsonObject
        {
            ["messaging_product"] = "whatsapp",
            ["recipient_type"] = "individual",

            // Con el "+", como recomienda Meta: sin él, un número podría leerse como nacional.
            ["to"] = RecipientOf(message, settings),
        };

        switch (message)
        {
            case WhatsAppFlowMessageResponse flow:
                if (flow.Account.WabaId != settings.WabaId || flow.Account.PhoneNumberId != settings.PhoneNumberId
                    || flow.Account.GraphApiVersion != settings.GraphApiVersion)
                    throw new InvalidOperationException("The verified Flow account does not match the active WhatsApp configuration.");
                if (flow.Template is { } flowTemplate)
                {
                    // Meta takes the start screen from the approved template's bound Flow button. Only its
                    // initial data and the existing correlating session token are supplied with this send.
                    var action = new JsonObject { ["flow_token"] = flow.FlowToken };
                    if (FlowNavigation(flow)["data"] is { } data) action["flow_action_data"] = data.DeepClone();
                    SetButtonTemplate(payload, flowTemplate, "flow", new JsonObject { ["type"] = "action", ["action"] = action });
                    break;
                }
                payload["type"] = "interactive";
                payload["interactive"] = new JsonObject
                {
                    ["type"] = "flow",
                    ["body"] = new JsonObject { ["text"] = flow.Body },
                    ["action"] = new JsonObject
                    {
                        ["name"] = "flow",
                        ["parameters"] = new JsonObject
                        {
                            ["flow_message_version"] = "3",
                            ["flow_id"] = flow.FlowId,
                            ["flow_token"] = flow.FlowToken,
                            ["flow_cta"] = flow.ButtonText,
                            ["flow_action"] = "navigate",
                            ["flow_action_payload"] = FlowNavigation(flow),
                        },
                    },
                };
                // VC1-A (task 29): the Flow of a load names its form in the footer.
                if (flow.Footer is { } footer) ((JsonObject)payload["interactive"]!)["footer"] = new JsonObject { ["text"] = footer };
                break;

            case WhatsAppDocumentMessage document:
                payload["type"] = "document";
                payload["document"] = new JsonObject
                {
                    ["id"] = document.MediaId,
                    ["filename"] = document.Name,
                    ["caption"] = document.Caption,
                };
                break;

            case WhatsAppTextMessage text:
                payload["type"] = "text";
                payload["text"] = new JsonObject { ["body"] = text.Body };
                break;

            case WhatsAppLinkButtonMessage link:
                payload["type"] = "interactive";
                payload["interactive"] = Interactive("cta_url", link.Body, link.Footer, new JsonObject
                {
                    ["name"] = "cta_url",
                    ["parameters"] = new JsonObject { ["display_text"] = link.ButtonText, ["url"] = link.Url },
                });
                break;

            // W1-A: the location request; WhatsApp draws «Enviar ubicación» in the phone's language.
            case WhatsAppLocationRequestMessage location:
                payload["type"] = "interactive";
                payload["interactive"] = new JsonObject
                {
                    ["type"] = "location_request_message",
                    ["body"] = new JsonObject { ["text"] = location.Body },
                    ["action"] = new JsonObject { ["name"] = "send_location" },
                };
                break;

            case WhatsAppReplyButtonsMessage reply:
                payload["type"] = "interactive";
                payload["interactive"] = Interactive("button", reply.Body, reply.Footer, new JsonObject
                {
                    ["buttons"] = new JsonArray([.. reply.Buttons.Select(ReplyButton)]),
                });
                break;

            // Task 9 of the documents: a list of up to ten options behind a button, in one section titled like the button (Meta's guide
            // asks for the title), each row with its description when it has one.
            case WhatsAppListMessage list:
                payload["type"] = "interactive";
                payload["interactive"] = Interactive("list", list.Body, null, new JsonObject
                {
                    ["button"] = list.Button,
                    ["sections"] = new JsonArray(new JsonObject
                    {
                        ["title"] = list.Button,
                        ["rows"] = new JsonArray([.. list.Rows.Select(row => (JsonNode)(row.Description is { } description
                            ? new JsonObject { ["id"] = row.Id, ["title"] = row.Title, ["description"] = description }
                            : new JsonObject { ["id"] = row.Id, ["title"] = row.Title }))]),
                    }),
                });
                break;

            case WhatsAppLoginCodeMessage loginCode:
                payload["type"] = "template";
                payload["template"] = new JsonObject
                {
                    ["name"] = templates.LoginCode,
                    ["language"] = new JsonObject { ["code"] = loginCode.LanguageCode },

                    // Meta cambia el botón "Copiar código" a tipo url al crear la plantilla: el código va en el cuerpo
                    // y otra vez en el botón, o Meta rechaza el mensaje.
                    ["components"] = new JsonArray(
                        new JsonObject { ["type"] = "body", ["parameters"] = TextParameter(loginCode.Code) },
                        new JsonObject
                        {
                            ["type"] = "button",
                            ["sub_type"] = "url",
                            ["index"] = "0",
                            ["parameters"] = TextParameter(loginCode.Code),
                        }),
                };
                break;

            case WhatsAppInvitationMessage invitation:
                payload["type"] = "template";
                payload["template"] = new JsonObject
                {
                    ["name"] = templates.Invitation,
                    ["language"] = new JsonObject { ["code"] = invitation.LanguageCode },

                    // {{1}} es el nombre de la persona y {{2}} el del sistema, en ese orden. El botón de respuesta rápida
                    // «Quiero entrar» lleva el payload que vuelve en el webhook cuando la persona lo toca: con él, el bot
                    // sabe que es la invitación (fila 7 de la sección 8 del spec del ingreso con WhatsApp).
                    ["components"] = new JsonArray(
                        new JsonObject
                        {
                            ["type"] = "body",
                            ["parameters"] = new JsonArray(TextParameterOf(invitation.Name), TextParameterOf(invitation.AppName)),
                        },
                        new JsonObject
                        {
                            ["type"] = "button",
                            ["sub_type"] = "quick_reply",
                            ["index"] = "0",
                            ["parameters"] = new JsonArray(new JsonObject { ["type"] = "payload", ["payload"] = invitation.ReplyPayload }),
                        }),
                };
                break;

            case WhatsAppResumeTemplateMessage resume:
                SetButtonTemplate(payload, resume.Template, "quick_reply",
                    new JsonObject { ["type"] = "payload", ["payload"] = resume.ReplyPayload });
                break;

            default:
                throw new ArgumentException($"There is no WhatsApp payload for {message.GetType().Name}.", nameof(message));
        }

        return payload;
    }

    private static JsonObject FlowNavigation(WhatsAppFlowMessageResponse flow) =>
        WhatsAppFlowNavigation.Build(flow.StartScreen, flow.Catalogs, flow.InitialValues, flow.Texts, flow.Flags);

    private static void SetButtonTemplate(JsonObject payload, WhatsAppApprovedChatTemplate template, string kind, JsonObject parameter)
    {
        payload["type"] = "template";
        payload["template"] = new JsonObject
        {
            ["name"] = template.Name,
            ["language"] = new JsonObject { ["code"] = template.Language },
            ["components"] = new JsonArray(new JsonObject
            {
                ["type"] = "button",
                ["sub_type"] = kind,
                ["index"] = "0",
                ["parameters"] = new JsonArray(parameter),
            }),
        };
    }

    private static JsonObject Interactive(string type, string body, string? footer, JsonObject action)
    {
        var interactive = new JsonObject
        {
            ["type"] = type,
            ["body"] = new JsonObject { ["text"] = body },
            ["action"] = action,
        };

        if (footer is not null)
        {
            interactive["footer"] = new JsonObject { ["text"] = footer };
        }

        return interactive;
    }

    private static JsonNode ReplyButton(WhatsAppReplyButton button) => new JsonObject
    {
        ["type"] = "reply",
        ["reply"] = new JsonObject { ["id"] = button.Id, ["title"] = button.Title },
    };

    private static JsonArray TextParameter(string text) => new(TextParameterOf(text));

    private static JsonObject TextParameterOf(string text) => new() { ["type"] = "text", ["text"] = text };

    /// <summary>
    /// El número al que se manda. Con la adaptación del número de prueba
    /// (<see cref="WhatsAppOptions.SendArgentineMobilesWithoutNine"/>), un celular argentino va sin el 9:
    /// "+5493411234567" queda "+543411234567".
    /// </summary>
    private static string RecipientOf(WhatsAppOutboundMessage message, WhatsAppOptions settings)
    {
        var number = message.To.Value;

        return settings.SendArgentineMobilesWithoutNine && number.StartsWith(ArgentineMobilePrefix, StringComparison.Ordinal)
            ? "+54" + number[ArgentineMobilePrefix.Length..]
            : number;
    }
}
