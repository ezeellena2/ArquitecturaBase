# Configurar ARCA

Cómo dejar lista una instalación para el módulo ARCA y conectarla con el certificado de la empresa o por delegación en
la CUIT de la plataforma. La regla del área está en [ARCA](../features/arca.md) y las decisiones, en los ADR
[0023](../decisions/0023-arca-como-modulo-opcional.md) y [0027](../decisions/0027-delegacion-guiada-arca.md). Los pasos
dentro de ARCA los hace cada uno en el portal con su clave fiscal en los dos recorridos manuales.
El [robot opcional](#conectar-con-el-robot) tiene otro tratamiento y queda fuera de las pruebas de homologación.

Para la primera prueba con CUIT personal seguí la [guía de homologación](../plans/2026-12-18-arca-homologacion.md).
En [WSASS](https://www.arca.gob.ar/ws/WSASS/html/crearcertificado.html) el titular del certificado siempre
es la persona humana que inició sesión. El pedido debe llevar esa misma CUIT. Si se prueba con una sociedad,
su CUIT va en [la autorización como representada](https://www.arca.gob.ar/ws/WSASS/html/crearautorizacion.html).

## El anillo de claves

El módulo cifra la clave privada del certificado y el ticket de acceso con un anillo externo propio, del mismo diseño que
el de IA. La Api no arranca sin él, aunque todavía no haya ningún certificado. Con la facturación, tampoco arranca sin el
almacén privado (`FileStorage`): ahí va el PDF fiscal de cada comprobante.

| Clave | Valor |
| --- | --- |
| `Arca:SecretProtection:InstallationId` | Un ID propio, no vacío, de hasta 100 caracteres. Se conserva en una restauración |
| `Arca:SecretProtection:ActiveKeyId` | El identificador de una clave del anillo |
| `Arca:SecretProtection:Keys:<keyId>` | 32 bytes aleatorios en base64; el keyId lleva letras, dígitos o guiones, de 1 a 32 caracteres |

En **una instalación local nueva**, desde la raíz del backend y con PowerShell 7:

```powershell
$arcaBytes = [Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
dotnet user-secrets set "Arca:SecretProtection:InstallationId" ([Guid]::NewGuid().ToString()) --project src/ArquitecturaBase.Api
dotnet user-secrets set "Arca:SecretProtection:ActiveKeyId" "local-v1" --project src/ArquitecturaBase.Api
dotnet user-secrets set "Arca:SecretProtection:Keys:local-v1" ([Convert]::ToBase64String($arcaBytes)) --project src/ArquitecturaBase.Api
[Security.Cryptography.CryptographicOperations]::ZeroMemory($arcaBytes)
Remove-Variable arcaBytes
```

- **Con datos:** no hay que correr esto sobre una instalación que ya tiene una conexión. Si cambian el ID o la clave, la
  clave privada y los tickets guardados quedan ilegibles, y hay que generar un certificado nuevo y repetir el alta en ARCA.
- **Fuera de Development:** el anillo va en variables protegidas (`Arca__SecretProtection__InstallationId`,
  `Arca__SecretProtection__ActiveKeyId`, `Arca__SecretProtection__Keys__<keyId>`) o en un gestor de secretos. Nunca va en
  appsettings ni en Git.
- **Respaldo:** se respalda junto con la base, aparte de ella. Rotar agrega una clave nueva y cambia `ActiveKeyId`; las
  claves anteriores se conservan mientras haya datos o backups cifrados con ellas.

### Rotar el anillo

1. Generá otra clave con **otro keyId**; nunca cambies los bytes de un keyId que ya existe.
2. Sumala al anillo de todas las copias, con la anterior todavía activa, y reinicialas: el anillo se valida y se carga al
   arrancar, sin recargarse en caliente.
3. Cambiá `ActiveKeyId` en todas y reinicialas. Lo que se cifra desde ahí usa la clave nueva: la clave privada de un pedido
   de certificado nuevo y los tickets, que duran 12 horas.
4. Rotar no recifra ([ADR 0023](../decisions/0023-arca-como-modulo-opcional.md)). La clave privada del certificado vigente sigue
   con la clave que estaba activa cuando se generó su pedido, hasta el próximo certificado, que puede tardar años. Antes de
   retirar una clave, mirá cuál usa cada certificado. El id va en claro, en el segundo campo del valor cifrado:

   ```sql
   SELECT "Role", split_part("ProtectedPrivateKey", '.', 2) AS key_id FROM "ArcaCertificates";
   ```

   Si retirás una clave que todavía usa un certificado, la emisión se frena hasta subir otro y repetir el alta en ARCA.
5. Conservá las claves anteriores mientras las use un certificado o un backup retenido, y al menos 12 horas después de
   cambiar `ActiveKeyId`: sin ellas, los tickets guardados no se leen y la cola espera como si ARCA no respondiera.

## Direcciones y plazos

La sección `Arca` de `appsettings.json` trae las direcciones de cada ambiente, el emisor de sus certificados y la ventana
en la que ARCA no da otro ticket. La Api las valida al arrancar: solo HTTPS, con emisor y ventana. Cada servicio se nombra
por su código del WSAA (`wsfe`, `ws_sr_constancia_inscripcion`), y cada familia suma los suyos.

`Arca:RateLimiting` fija los pedidos por minuto de cada operador: `ReadPermitLimit` (120), `WritePermitLimit` (20) y
`RemotePermitLimit` (6), que cubre lo que llama a ARCA: subir el certificado, probar y consultar los puntos de venta.

`Arca:Registry:LookupsPerMinute` (6) fija cuántas CUIT distintas consulta cada persona por minuto en el padrón de un tercero:
«Completar con ARCA» y el cliente escrito por su CUIT en la «Factura», que se piden desde formularios. Repetir una CUIT no
cuenta y la emisión de fondo no tiene cupo. Lo que respondió el padrón queda diez minutos en Redis.

Los límites de pedidos y el cupo del padrón son de cada copia, en memoria. Con tres copias detrás del balanceador, un operador puede hacer el
triple de pedidos y consultar el triple de CUIT por minuto, y cada despliegue los vuelve a cero. Son lecturas, sin efecto
legal ni costo: se dimensionan por copia, dividiendo el total que se quiere por la cantidad de copias, como en la
[guía de IA](configurar-ia.md).

`Arca:Invoicing:Worker` gobierna la cola de emisión ([ADR 0028](../decisions/0028-emision-de-comprobantes-arca.md)):
`ProcessInBackground` (prendido), `PollInterval` (2 s), `Lease` (3 minutos, la reserva de una secuencia) y `BatchSize` (20
secuencias por vuelta). Después de una vuelta que pidió un CAE o guardó un PDF, la siguiente sale sin esperar `PollInterval`.
En los tests de integración va apagado y cada prueba procesa la cola a mano.

`Arca:CertificateNotice` gobierna el aviso de vencimiento del certificado (RC7-B): `RunInBackground` (prendido) e `Interval`
(cada hora, de un minuto a un día). Los días del aviso no van acá: se eligen en la pantalla. En los tests de integración va
apagado y cada prueba corre una vuelta.

Cada reserva tiene que cubrir lo que cuida, y la Api no arranca si no lo cubre:

| Reserva | Tiene que cubrir | De fábrica |
| --- | --- | --- |
| `Arca:TicketLease` | más que dos `Arca:RequestTimeout`: el pedido al WSAA con margen | 60 s contra 2 × 20 s |
| `Arca:Invoicing:Worker:Lease` | una vuelta que concilia: `Arca:TicketLease` más cinco `Arca:RequestTimeout` (el ticket, dos consultas, el último autorizado y el CAE) | 3 minutos contra 2 minutos y 40 segundos |
| `Arca:Robot:Lease`, con el robot prendido | al menos cuatro `Arca:Robot:StepTimeout`; un paso más largo lo cubre el latido, que renueva la reserva cada `StepTimeout` mientras corre (H20) | 3 minutos contra 4 × 45 s, justo |

Si la reserva de la cola vence antes, no se emite dos veces, porque cada paso exige la suya, pero lo que respondió ARCA no se
guarda y se recupera conciliando. Si se sube un plazo, se sube también la reserva.

Los emisores (`IssuerCommonName`: «Computadores Test» en homologación y «Computadores» en producción) sirven para saber
de qué ambiente es un certificado. Falta confirmarlos con certificados reales en la homologación.

## La plataforma, para el modo delegación

Si las empresas van a delegar sus servicios en la CUIT de quien despliega la instalación, esa CUIT y el nombre que muestra
la guía son configuración: `Arca:Platform:Cuit` y `Arca:Platform:Name`, las dos o ninguna. No son secretos; van en
`appsettings.{Ambiente}.json` o en variables de entorno (`Arca__Platform__Cuit`, `Arca__Platform__Name`). La Api valida al
arrancar que la CUIT tenga su dígito verificador y que el nombre no pase de 100 caracteres. Sin ellas, el modo delegación
no se ofrece.

## Conectar la instalación

Con `arca.manage`, en Administración → Configuración → ARCA:

1. **Datos.** «Conectar con ARCA» abre el alta. Se cargan la CUIT de la empresa, el ambiente, el alias y los servicios
   que usa. El alias es el nombre con el que se crea el certificado en ARCA: de 3 a 30 minúsculas, dígitos o guiones,
   empezando con una letra. «Generar el pedido» crea la clave privada en el servidor y el pedido de certificado (`.csr`);
   no llama a ARCA.
2. **Pedido.** Se descarga el `.csr`. Es un dato público: no contiene la clave.
3. **En ARCA**, con la clave fiscal:
   - **Homologación con CUIT propia de persona humana:** en [WSASS](https://wsass-homo.afip.gob.ar/wsass/portal/main.aspx) (el servicio «WSASS -
     Autogestión Certificados Homologación»), «Nuevo certificado» con el alias y el contenido del `.csr`; el certificado
     que devuelve se guarda como `.crt`. Después, «Crear autorización a servicio» para cada servicio elegido (`wsfe`,
     `ws_sr_constancia_inscripcion`), con ese alias y la CUIT representada.
   - **Producción:** en «Administración de certificados digitales», se agrega el alias con el `.csr` y se descarga el
     certificado. En «Administrador de relaciones de clave fiscal», una relación nueva para cada servicio elegido, con el
     alias como representante.
4. **Certificado.** Se sube el `.crt`. La app comprueba que corresponda a la clave que generó, que sea de la CUIT y del
   ambiente de la conexión y que no esté vencido; si pasa, prueba sola cada servicio elegido.
5. **Punto de venta**, si se eligió Facturación: la lista trae los puntos de venta de web service de la CUIT. En homologación,
   si la lista está vacía, detené el alta y revisá el entorno y la respuesta con soporte. En producción, si no hay,
   se crea uno de web service en ARCA («Administración de puntos de venta y domicilios») y se vuelve a buscar. Conviene
   uno propio, que no use otro sistema: si lo comparte, ARCA tiene comprobantes que la app no conoce y cada factura pide una
   decisión antes de numerarse. «Activar la conexión» lo guarda y activa la conexión.

Se puede salir y volver en cualquier paso: lo hecho queda guardado. Una conexión es de un solo ambiente: pasar a
producción es desconectar y empezar de nuevo, con otro certificado y otro punto de venta.

## Conectar por delegación

La empresa no genera un certificado propio: delega sus servicios en la CUIT de la plataforma, que firma con un certificado
suyo generado en esta instalación. Hacen falta dos personas con dos claves fiscales: alguien de la empresa y alguien de la
plataforma. La pantalla sigue el diseño DG1-A y DG2-A del [front](../../../ArquitecturaBaseFront/docs/design/arca-delegacion.md). Los pasos en ARCA, confirmados el
2026-11-09 con sus guías oficiales ([delegar un web service](https://www.arca.gob.ar/ws/WSAA/ADMINREL.DelegarWS.pdf),
[delegar y aceptar](https://www.afip.gob.ar/guias/paso-a-paso/Como-delego-servicios-para-que-utilicen-en-mi-nombre-como-se-acepta-delegacion.pdf),
los manuales del [WSAA](https://www.afip.gob.ar/ws/WSAA/WSAAmanualDev.pdf) y de
[WSASS](https://www.arca.gob.ar/ws/WSASS/WSASS_manual.pdf)), son estos.

1. **Datos.** «Cómo se conecta: Delegación en <plataforma>», la CUIT de la empresa, el ambiente, el alias y los servicios.
   El alias es el del certificado de la plataforma para esta instalación: conviene uno propio por instalación, porque ARCA
   asigna las delegaciones por alias. «Generar el pedido» arma el `.csr` con la CUIT de la plataforma.
2. **El certificado de la plataforma,** con la clave fiscal de la plataforma:
   - **Producción:** en «Administración de certificados digitales», agregar el alias con el pedido y descargar el
     certificado. En «Administrador de Relaciones de Clave Fiscal», a nombre de la plataforma, una «Nueva Relación» con
     «Constancia de inscripción» y el alias como representante: la plataforma consulta el padrón con su propia CUIT.
   - **Homologación:** sólo en una instalación de pruebas donde la CUIT configurada de plataforma sea la de la persona
     que usa WSASS. En WSASS, «Nuevo certificado» con el alias y el pedido, y «Crear autorización a servicio» para
     `ws_sr_constancia_inscripcion` con la CUIT de la plataforma como representada.

   Se sube el `.crt`: la app comprueba que sea de la CUIT de la plataforma, del ambiente y de la clave que generó.
3. **La delegación.**
   - **Producción, la empresa** (clave fiscal nivel 3): en «Administrador de Relaciones de Clave Fiscal», «Nueva
     Relación», elegir ARCA › WebServices › «Facturacion Electronica» y, en «Representante», cargar la CUIT de la
     plataforma («CUIT/CUIL/CDI Usuario»). Al confirmar, ARCA emite el F.3283/E.
   - **Producción, la empresa:** en «Administración de puntos de ventas y domicilios» › «A/B/M de puntos de ventas»,
     agregar uno de web service: «Factura Electronica - Monotributo - Web Service» si es monotributista, o «RECE para
     aplicativo y Web Service» si es responsable inscripto (los nombres pueden variar; ARCA sólo exige que sea de tipo
     RECE).
   - **Producción, la plataforma:** en el servicio «Aceptación de Designación», aceptar la delegación de la empresa.
     Después, en «Administrador de Relaciones de Clave Fiscal», representando a la empresa, una «Nueva Relación» con
     «Facturacion Electronica» y el alias de esta instalación como representante.
   - **Homologación, sólo la plataforma:** en WSASS, «Crear autorización a servicio» con el alias, la CUIT de la empresa
     como «CUIT representado» y el servicio `wsfe`. La empresa no hace nada.
4. **Verificar la delegación.** Corre la prueba: Facturación responde cuando el ticket de la plataforma incluye a la
   empresa. Si el ticket guardado se pidió antes de que llegara la delegación, la app pide otro una vez.
5. **Punto de venta,** como en el modo 1.

Para revocarla, la empresa va a «Administrador de Relaciones de Clave Fiscal» › «Consultar» › «Representantes del
Usuario» › «Revocar». ARCA no dice qué pasa con un ticket vigente: lo esperable es que el siguiente ya no traiga a la
empresa, y la primera prueba con un ticket nuevo deja la conexión en «Requiere atención». Tampoco documenta un tope de
empresas representadas ni que una relación venza, y un mismo alias sirve para todos los web services.

## Conectar con el robot

Con el robot prendido en la instalación, el alta ofrece también «Delegación automática»: el cliente pone una sola vez su
clave fiscal y el robot hace los pasos de los dos lados, incluido el certificado de la plataforma. Cómo prenderlo, la
imagen con Chromium y qué hacer cuando se rompe están en [correr y mantener el robot](robot-arca.md).

## Renovar el certificado

Desde los días de «Aviso de vencimiento» (30 por defecto, en la zona «Certificado»), la pantalla avisa en amarillo y
quienes administran la conexión reciben un correo, uno por certificado; vencido, en rojo, y la conexión pasa a «Requiere
atención». «Renovar», en la zona «Certificado», pide el alias del certificado nuevo y genera otro pedido mientras el actual
sigue andando. En ARCA se repiten los pasos del alta con ese pedido, incluida la autorización de los servicios si el alias
es otro. Al subir el certificado nuevo, la app lo prueba y, si sale bien, reemplaza al anterior. «Cancelar la renovación»
descarta el pedido pendiente.

## Desconectar

«Desconectar» borra la clave privada, los certificados, los tickets de acceso y los datos de cada familia. Para volver a
conectar hay que generar un certificado nuevo. El certificado viejo sigue existiendo en ARCA hasta que se lo revoque allá.

## Lo que informa la prueba

| Mensaje | Qué hacer |
| --- | --- |
| «Falta autorizar el servicio para el alias «…»» | Crear la autorización (homologación) o la relación (producción) de ese servicio para el alias, y probar de nuevo |
| «La hora del servidor no coincide con la de ARCA» | Sincronizar el reloj del servidor (NTP) |
| «ARCA no acepta otro pedido hasta las …» | ARCA ya dio un ticket para ese certificado y servicio que la app no tiene: otro sistema con el mismo certificado, o un ticket perdido. Esperar hasta esa hora (`TicketRetryWindow`: 2 minutos en producción, 10 en homologación) |
| «ARCA no respondió» o «ARCA rechazó la consulta» | Probar de nuevo en unos minutos |
| Un servicio «sin delegar» (`NotDelegated`, en delegación) | El ticket de la plataforma no incluye a la empresa: falta que la empresa lo delegue, o se revocó. Hacer el paso 3 y verificar de nuevo |
| Un servicio «sin autorizar» en delegación | El alias todavía no tiene el servicio: falta que la plataforma acepte la delegación y la asigne al alias |
| El certificado no corresponde, es de otra CUIT, del otro ambiente o venció | Generar un pedido nuevo en la app y repetir los pasos en ARCA con ese pedido |
| «ARCA no devolvió puntos de venta de web service para esta CUIT.» | Crear un punto de venta de web service en ARCA y «Volver a buscar» |
