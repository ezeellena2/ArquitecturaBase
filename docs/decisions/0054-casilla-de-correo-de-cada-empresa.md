# ADR 0054: La casilla de correo de cada empresa se conecta desde Configuración

## Estado

**Propuesta**, 2026-12-22. Sale del diseño de [filtrar, exportar y enviar](../specs/2026-12-22-filtrar-exportar-y-enviar-design.md#el-correo-de-cada-empresa).
No se programa hasta que el titular la acepte.

## Contexto

La aplicación ya manda correos, con cola cifrada, adjuntos, reintentos y plantillas. La cuenta que los manda está en variables del
despliegue (`Email:Smtp`). Cambiar una contraseña pide entrar a Azure y reiniciar la Api, y la empresa no lo puede hacer sola.

De esa misma cuenta salen los códigos para entrar. Si se la cambia mal, nadie entra, tampoco quien la tiene que corregir.

Microsoft apaga el envío con usuario y contraseña desde fines de enero de 2027, así que una casilla de Microsoft 365 necesita otra
forma de conectarse.

## Decisión

1. **Dos cuentas.** La de la instalación, en variables, manda los códigos para entrar, las invitaciones y los avisos técnicos. La de la
   empresa, conectada desde Configuración › Correo, manda lo que hace la gente: reportes, copias a clientes y envíos programados.
2. **Se conecta como la IA** ([ADR 0046](0046-proveedor-y-modelo-elegidos-por-cada-instalacion.md)): proveedor elegido en la pantalla,
   credencial cifrada con el anillo externo ([ADR 0014](0014-credenciales-de-ia-fuera-de-la-base.md)) y atada a su destino, revisión con
   409 y «Probar» voluntario. El permiso es `settings.manage`.
3. **Tres proveedores:** Google con contraseña de aplicación, Microsoft 365 con permiso por su API de correo, y otro servidor SMTP. Cada
   uno es una implementación de `IEmailSender`. Uno nuevo es otra implementación.
4. **Cada mensaje dice de qué cuenta es.** Quien lo encola lo declara. No se adivina por el contenido.
5. **Sin casilla conectada no se rompe nada.** Lo que hoy sale de la cuenta de la instalación sigue saliendo de ahí, y «Enviar» ofrece
   abrirlo en el correo de la persona.

## Consecuencias

- Los códigos para entrar no dependen de nada que se cambie en una pantalla, y tienen su propio cupo.
- Hay dos cuentas para vigilar. El estado de la empresa se ve en su pantalla y no degrada `/health`, que mira la de la instalación.
- La cola guarda de qué cuenta es cada correo. Si la casilla cambia con correos en espera, salen por la nueva.
- Microsoft pide registrar una aplicación y, según la organización, la aprobación de su administrador.
- Mientras no exista la pantalla, la casilla de una empresa sigue en variables, como hoy.

## Alternativas descartadas

- **Una sola cuenta, configurable desde la app.** Una contraseña mal cargada deja a todos afuera.
- **Una sola cuenta y, si falla, la de la instalación.** Hay que detectar la falla mientras los códigos esperan, y esconde el problema.
- **La contraseña también para Microsoft.** Deja de andar en los próximos meses.
- **Que cada persona conecte su propio correo.** Son muchas credenciales, y en Gmail pide una evaluación de seguridad.
