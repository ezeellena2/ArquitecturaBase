# Avisos al titular por Telegram

Estado: **cerrado sin hacer el 2026-12-26 (AB-121), por decisión del titular.** Cada instalación ya manda un correo ante varios
errores seguidos, y en 30 días saltó dos veces. Queda sin aviso una caída mientras nadie usa la app: controlarla cada cinco
minutos desde dos regiones cuesta unos USD 10 por mes por instalación (precio público de Azure, 26/12/2026). Para que suene en
el celular alcanza con sumar la app de Azure a ese aviso, sin programar.

Lo que sigue es el plan del 2026-11-29. El titular pidió enterarse en el celular de los fallos de la app y de lo
que convenga mirar, sin pagar por mensaje como en WhatsApp. La Bot API de Telegram es gratis, no tiene plantillas ni
aprobación y llega al instante. Ticket: [AB-121](https://ezequielellena0003.atlassian.net/browse/AB-121).

Hoy cada instalación tiene, con `ALERT_EMAIL`, un action group que manda un **correo** ante más de cinco 5xx en cinco
minutos y ante el presupuesto al 80 % ([`provision-azure.sh`](../deploy/provision-azure.sh),
[logs, trazas y alertas](../guides/despliegue.md#logs-trazas-y-alertas)). Nada avisa si la Api no responde, si un
despliegue falla o si algo del negocio se rompe sin dar un 500.

## Cómo queda

```mermaid
flowchart LR
    subgraph Azure["Cada instalación en Azure"]
        M[Alertas de Azure Monitor<br/>5xx, sin respuesta, reinicios, presupuesto] --> AG[Action group]
        AG --> LA[Logic App: arma el texto]
        API[Api: IOperatorAlerts] --> W[Worker de avisos<br/>agrupa y limita]
    end
    GH[GitHub Actions<br/>deploy, producción, bot] --> TG
    LA --> TG[Bot de Telegram]
    W --> TG
    AG -.sigue.-> MAIL[Correo del titular]
    TG --> CH[Grupo «Alertas AB»]
```

Son dos capas porque hay fallos que la app no puede avisar sola: si la Api está caída, no manda nada.

1. **Capa 1, la infraestructura avisa.** Azure Monitor y GitHub Actions mandan a Telegram sin pasar por la Api.
2. **Capa 2, la app avisa lo que sólo ella sabe.** Un puerto del núcleo que usan el núcleo y los módulos.

## Decisiones

Lo que el plan fija, con la opción más simple que cumple las reglas del proyecto:

| # | Decisión | Por qué |
|---|---|---|
| TG1 | Un solo bot del titular y un solo grupo, «Alertas AB», para todas las instalaciones. Cada mensaje empieza con la instalación (`dev`, `acme`…) | Un lugar para mirar todo; separar por cliente es crear otro grupo y cambiar un secreto |
| TG2 | Sólo saliente: el bot no recibe comandos ni tiene webhook | No hay nada que exponer ni proteger; los comandos (`/estado`) quedan para después |
| TG3 | El token y el chat los fija el despliegue: secretos de la Container App y de GitHub (`TELEGRAM_BOT_TOKEN`, `TELEGRAM_CHAT_ID`), user-secrets en local. Sin ellos, todo queda apagado sin error | Los avisos son del proveedor, no de la empresa: el admin de un cliente no los redirige, como la conexión del soporte en Jira ([ADR 0036](../decisions/0036-soporte-como-modulo-opcional.md)) |
| TG4 | El correo del action group sigue; Telegram se suma | Si Telegram falla o el token vence, el correo sigue llegando |
| TG5 | Las alertas de Azure pasan por una Logic App de consumo que lee el esquema común y manda `sendMessage`, con el token como parámetro seguro. Avisa al dispararse y al resolverse | Azure Monitor no habla con Telegram, y el token no puede ir en la URL de un webhook visible; la Logic App cuesta centavos por mes y no es código |
| TG6 | En la app, el envío es de mejor esfuerzo: una cola en memoria acotada y un worker; si Telegram no responde, un log y se descarta. Sin cola durable | Es un aviso al titular, no un efecto del negocio ([ADR 0018](../decisions/0018-robustez-proporcional-al-efecto.md)); la capa 1 cubre lo grave |
| TG7 | Agrupado por tipo: el primero de una ventana sale; los siguientes se cuentan en Redis (`INCR` con vencimiento) y el próximo que sale dice «y 12 más desde el último aviso». Ventana de 15 minutos por defecto | Un pico de 500 no llena el chat, y sobrevive a un reinicio |
| TG8 | Qué tipos se avisan, la ventana y los umbrales (gasto de IA del día, días antes del vencimiento del certificado de ARCA) van en Configuración del admin, con revisión y 409, y valores por defecto | Nada de topes fijos en el código ([reglas en Configuración](2026-11-22-reglas-a-configuracion.md)) |
| TG9 | El mensaje lleva la instalación, el tipo, un resumen en español, el `traceId` si hay, el conteo agrupado y un enlace a la pantalla o al log. Nunca teléfonos, correos, nombres, tokens, códigos ni enlaces de ingreso | Telegram está fuera del sistema: valen las mismas reglas que en los logs |
| TG10 | Texto plano, sin Markdown de Telegram | Evita escapar caracteres y que un dato rompa el mensaje |

## Qué se avisa

**Capa 1 (Azure y GitHub):**

| Aviso | Origen |
|---|---|
| Errores 5xx de la Api o del ingress | la alerta `api-5xx` que ya existe |
| La Api no responde (`/health`) | prueba de disponibilidad estándar de Application Insights, cada 5 minutos desde dos regiones |
| La Container App se reinicia seguido | alerta de métrica sobre `RestartCount` |
| Presupuesto al 80 % real o al 100 % pronosticado | el presupuesto que ya existe, con el action group en `contactGroups` |
| Falla `deploy.yml` (dev) o `deploy-production.yml` (un cliente) | paso `if: failure()` |
| Se publicó en un cliente | paso al final de `deploy-production.yml` |
| El bot de desarrollo espera una aprobación (freno 1) o falló un paso | pasos en `bot-planificar.yml`, `bot-programar.yml` y `bot-seguimiento.yml` |

**Capa 2 (la app), con el tipo que se prende o apaga en Configuración:**

| Tipo | Cuándo |
|---|---|
| `core.unhandled` | `GlobalExceptionHandler` responde un 500; se agrupa por tipo de excepción y plantilla de ruta, sin la consulta |
| `core.background` | un trabajo en segundo plano agota sus reintentos o se detiene (correo incluido) |
| `whatsapp.send-failed` | Meta rechaza un envío o lo marca `Failed`, con el código de Meta |
| `whatsapp.flow-lost` | una respuesta de Flow que no llega (el recibo 131052, O49) |
| `whatsapp.token` | el token de Meta vence o deja de valer |
| `arca.certificate` | el certificado de ARCA vence dentro del umbral (aviso diario) o ya venció |
| `arca.run-failed` | una corrida del robot o un pedido a un web service falla después de sus reintentos |
| `ai.provider` | el proveedor de IA falla seguido (varias veces en la ventana) |
| `ai.daily-cost` | el gasto estimado del día supera el umbral, con los precios de Consumo (PR13) |

El núcleo no nombra los módulos: cada módulo usa el puerto del núcleo y declara sus tipos. Quitar un módulo quita sus
tipos.

## Dónde va cada pieza

| Pieza | Carpeta |
|---|---|
| Puerto `IOperatorAlerts` y su modelo (`OperatorAlert`: tipo, resumen, `traceId`, enlace) | `Application/Interfaces/Integrations/Alerts/` |
| Servicio que aplica la configuración y el agrupado; versión apagada | `Application/Services/Alerts/` |
| Configuración de los avisos | `Application/Configuration/` y la de cada módulo |
| Adaptador de Telegram, cola y worker | `Infrastructure/Alerts/` |
| Logic App, action group, disponibilidad y reinicios | `docs/deploy/provision-azure.sh` |
| Paso de GitHub Actions | `.github/actions/telegram/action.yml`, usado por cada workflow |
| Pantalla Configuración › Avisos | front, **con tablero antes** |

## Tareas

| # | Tarea | Quién |
|---|---|---|
| T1 | Crear el bot con @BotFather, el grupo «Alertas AB» con el bot adentro, y pasar el token y el `chat_id` como secretos (GitHub y user-secrets) | titular |
| T2 | Acción `telegram` de GitHub y sus pasos en los cinco workflows. Probado con una falla forzada en una rama | agente |
| T3 | `provision-azure.sh`: Application Insights (también destino de OpenTelemetry, que hoy falta), la prueba de disponibilidad, la alerta de reinicios, la Logic App, el action group con email y Logic App, y el presupuesto con `contactGroups`. Probado en dev disparando la alerta | agente |
| T4 | Puerto, servicio, agrupado en Redis, adaptador, cola, worker y configuración en el backend, con TDD (agrupado, apagado sin secretos, texto sin datos personales) y un remitente falso en `TestFeatures/` | agente |
| T5 | `core.unhandled` y `core.background` | agente |
| T6 | Los tipos de WhatsApp, ARCA e IA, cada uno en su módulo | agente |
| T7 | Tablero de Configuración › Avisos y, elegido, la pantalla | agente y titular |
| T8 | Documentación: [despliegue](../guides/despliegue.md#logs-trazas-y-alertas), la receta de un cliente nuevo y la regla del área | agente |
| T9 | Prueba a mano: un mensaje real de cada capa en dev | titular |

T2 y T3 salen primero y cubren «se cayó todo»; T4 a T6 van por cortes, un área por vez.
