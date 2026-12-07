# ADR 0038: los workers esperan un aviso de PostgreSQL, no preguntan

## Estado

**Aceptada**, 2026-12-06, por decisión explícita del titular: «no podemos tener workers que estén escuchando POR LAS DUDAS»
y, ante la propuesta, «sí, hacé las 2». Sale de [AB-271](https://ezequielellena0003.atlassian.net/browse/AB-271) y rige con
[AB-288](https://ezequielellena0003.atlassian.net/browse/AB-288), por los cortes de su
[plan](../plans/2026-11-27-produccion-por-cliente.md#los-workers-esperan-un-aviso-av-2026-12-06).

Cambia cómo espera cada worker y nada más. Siguen vigentes:
- la cola en la base, cifrada y dentro de la transacción del caso de uso ([ADR 0015](0015-colas-transaccionales-cifradas.md));
- la reserva y la confirmación antes de llamar al proveedor;
- la robustez sólo para lo que sale del sistema ([ADR 0018](0018-robustez-proporcional-al-efecto.md)).

## Contexto

Lo que sale del sistema (WhatsApp, correo, Jira, ARCA, la IA) se guarda en la base y lo manda un worker. Eso está bien. Lo
que está mal es cómo se entera el worker de que tiene trabajo:
- **Preguntan sin parar.** Unos diez preguntan a la base cada 1 o 2 segundos:
  - el correo y el acceso por WhatsApp, cada medio segundo;
  - los carriles del asistente, cada 1 s, aun después de hacer un trabajo;
  - la salida de WhatsApp, los Flows, las publicaciones y las acciones de formularios, cada 2 s;
  - la relectura de documentos, cada 5 s;
  - los comprobantes de ARCA, cada 2 s.
- **Los que tienen aviso repasan igual.** La entrada de WhatsApp y Soporte se despiertan con un aviso en memoria, pero
  repasan la base cada 30 s porque un aviso en memoria se pierde con un reinicio. Cada publicación reinicia la app.

Lo medido el 2026-12-06 en Azure:
- **Log:** las preguntas vacías escribían unos 0,33 GB por día en cada instalación con WhatsApp, unos USD 28 por mes cada una.
- **Procesador:** sin gente, la Api usa unos 0,05 núcleos y recibe unos 20 KB/s, así que se cobra como activa las 24 horas.
  Azure da la tarifa quieta con menos de 0,01 núcleos y 1.000 B/s; son unos USD 27 por mes más por instalación.
- **Demora:** las esperas entre workers retrasan cada respuesta. El 2026-10-21, con la IA simulada, un texto recibido
  tardaba 6,56 s en salir ([medición](../features/whatsapp.md#espera-del-asistente-y-avisos-locales--2026-10-21)).

## Decisión

1. **Un worker no pregunta.** Duerme hasta que pasa una de estas cosas:
   - **Llega el aviso de PostgreSQL** (`NOTIFY`). Sale en la misma transacción que deja el trabajo, y PostgreSQL lo entrega
     sólo si esa transacción confirma.
   - **Llega la hora de lo programado:** un reintento, la próxima consulta a Meta o una reserva que vence. Esa hora la lee
     de la base al terminar cada vuelta.
2. **Revisa la base sólo al arrancar y cuando se reconecta la conexión que escucha.** PostgreSQL no guarda avisos para
   quien no estaba escuchando. No hay repasos periódicos «por si se perdió un aviso».
3. **Una sola conexión por copia de la app escucha** (`LISTEN`) y despierta al worker de cada tipo de trabajo. El aviso
   lleva sólo el nombre del trabajo, nunca datos.
4. **Las limpiezas que corren cada 15 minutos o más** (retención, vencimientos) siguen con su reloj: no preguntan por
   trabajo nuevo.

## Consecuencias

- **Sin trabajo, la app no consulta la base.** El log queda con la actividad real, y la Api puede pasar a la tarifa quieta.
  Eso se mide en Azure al terminar.
- **Lo que se guarda para mandar sale al instante**, sin esperar la vuelta de un worker. La latencia se mide con la prueba
  del 2026-10-21, antes y después.
- **Toda escritura que deja trabajo pendiente avisa en su transacción,** también la que lo devuelve a la cola o lo
  reprograma. La forma de lograr que ningún camino se olvide la fija el primer corte, con su test.
- **La conexión que escucha va directa a PostgreSQL.** Un PgBouncer en modo transacción no admite `LISTEN`; hoy la
  conexión de Azure va al 5432, sin él. Para saber que la conexión sigue viva alcanza con un latido de la conexión, sin
  consultar trabajo.
- **Con varias copias, todas escuchan;** la reserva sigue decidiendo quién toma cada trabajo.
- **Un test de arquitectura impide** un bucle de worker con espera fija. El parche que bajó el log por configuración
  (AB-271) se saca al terminar.

## Alternativas descartadas

- **Seguir preguntando, con intervalos más largos o con espera creciente:** demora los mensajes y sigue despertando la
  app.
- **Aviso en memoria con repaso periódico**, como Soporte y la entrada de WhatsApp: el repaso es justamente preguntar «por
  las dudas».
- **Azure Service Bus, colas de Storage con Functions o KEDA, RabbitMQ:**
  - son otro servicio para levantar y pagar en cada instalación;
  - igual hace falta la cola en la base para no perder un mensaje ni mandarlo sin el guardado;
  - el disparador de colas de Functions y KEDA también consultan periódicamente por dentro.
- **Hangfire o Quartz:** también consultan la base periódicamente.
