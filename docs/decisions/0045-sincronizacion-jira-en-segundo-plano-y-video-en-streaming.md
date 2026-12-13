# 0045. Sincronización de Jira en segundo plano y video en streaming

- Estado: Aceptada, 2026-12-09.
- Enmienda las fases 2 y 3 del [ADR 0036](0036-soporte-como-modulo-opcional.md) y aplica el
  [ADR 0039](0039-mensajeria-con-wolverine-y-jobs-con-hangfire.md) al refresco de Jira.
  Conserva los avisos en vivo del [ADR 0043](0043-avisos-en-vivo-por-sse-sin-sondeo-de-pantallas.md).

## Contexto

Al consultar Soporte, la petición HTTP esperaba la búsqueda de Jira y la lectura de comentarios, y el alta podía esperar
hasta cinco segundos que terminara el envío. Para reproducir un video privado con Bearer, el navegador descargaba todo
el archivo antes de mostrarlo.

## Decisión

- El refresco solicita una ronda acotada en la cola durable y secuencial `helpdesk-sync` de Wolverine, con una ventana
  mínima de un minuto para consultar Jira. El job `helpdesk-jira-sync` solicita la misma ronda cada dos minutos cuando
  quedan pedidos abiertos o sin confirmar con actividad en el último día, y si no, una vez por hora (enmienda del
  2026-12-13, M1 de la revisión integral: en reposo el job consultaba Jira 720 veces por día). Las escrituras que cambian el estado, los comentarios o el borrado de un
  pedido desde Jira avanzan la revisión en el mismo commit. El cliente recibe la revisión y el estado de la ronda,
  y las invalidaciones se coordinan con los avisos en vivo. Una lectura de estado puntual cubre la espera inicial.
- El alta responde 202 al confirmar el pedido, sus archivos y el aviso durable de envío. Las capturas se leen de
  streams acotados y se copian al almacenamiento privado.
- El inicio de reproducción exige Bearer y acceso al video. Emite una cookie HttpOnly firmada con Data Protection
  (`Helpdesk.VideoPlayback.v1`), SameSite=Strict, de diez minutos y con la ruta exacta del archivo. Cada lectura
  con la cookie vuelve a comprobar la cuenta activa, el permiso y el acceso al pedido. El navegador reproduce el
  archivo privado del mismo origen con rangos HTTP 206. La descarga manual conserva su autorización Bearer.
