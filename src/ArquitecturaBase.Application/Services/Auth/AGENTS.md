# Auth: casos de uso de acceso

Coordina ingreso, registro explícito, acceso externo y códigos. Los helpers reparten política de cuenta, emisión, verificación y auditoría.

## Lectura obligatoria

Antes de tocar esto, leé [`docs/features/identidad.md`](../../../../docs/features/identidad.md).
El enlace de ingreso se retiró el 2026-11-16 (B4, `identidad.md`): no se emite ni se canjea. Acá se emite y se verifica cualquier código (`LoginCodeIssuer`, `LoginCodeVerifier`, `DestinationCodeVerifier`), pero solo se piden los del correo: los pedidos por un número y su tope diario son del módulo (`Modules/WhatsApp/Services/WhatsAppCodeIssuer`) y siguen además [`docs/features/whatsapp.md`](../../../../docs/features/whatsapp.md).

## Al modificar

- El canal WhatsApp usa códigos explícitos; el procesamiento entrante del módulo no invoca identidad ni emite enlaces.

- Conservá la intención de ingreso/registro y comprobá la política vigente al verificar, no solo al ofrecer un método.
- Un retorno delegado requiere una cuenta ya confirmada. Ni el primer administrador ni el registro abierto permiten crearla desde ese ingreso.
- Consumos, intentos y auditoría que deben persistir incluso al fallar requieren `OnAnyResult`; emisión y verificación se serializan con sus locks.
- Los helpers no abren límites. Los efectos de sesión que exigen datos confirmados van después del commit.
- Antes de reutilizar un emisor/verificador, revisá propósito, destino, plazo, reenvío y anonimato de la respuesta.
- La retención de los datos del ingreso (N16) es de `IdentityRetentionService`: un lote o un tramo de la poda de OpenIddict por transacción, con el lock de la retención primero y sin esperar (la copia que lo encuentra tomado termina su corrida). Borra con el seguimiento de EF, sin `ExecuteDelete`; sólo OpenIddict borra con su propio `DELETE … LIMIT`. Los plazos están en `IdentityRetentionPolicy` e identidad.md. Una tabla nueva con datos personales se suma a `PersonalDataRetentionTests`, con quién la purga o por qué se conserva.
- Un código o una invitación por correo pasa antes por `EmailQuotaGuard` (N7): los topes diarios por dirección, por cuenta, por administrador y el de todos, contados en la base; en el de todos, los códigos frenan antes de la reserva de las invitaciones. El de la dirección cuenta también lo que se emite y no sale, así no depende del destino. El de todos cuenta sólo lo que sale, y en `InviteOnly`, con un único lugar libre, dice si un correo tiene cuenta: es un costo aceptado ([identidad](../../../../docs/features/identidad.md)), no un modelo para un tope nuevo.

## Verificación y ejemplos

- [Pruebas de coordinación](../../../../tests/ArquitecturaBase.Application.UnitTests/Services/Auth).
- [Flujos HTTP y seguridad](../../../../tests/ArquitecturaBase.Api.IntegrationTests/Auth).
