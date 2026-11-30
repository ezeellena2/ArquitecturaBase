# Traspaso 20 · 03 · La apariencia y la marca de cada empresa

Los últimos ajustes de la web, del 27 al 29/11. Cada empresa ve el producto con su logo, su ícono, su acento, su letra y,
si quiere, el color de cada pieza de la pantalla. El menú se contrae con unas flechas también con un panel abierto, y dev
quedó con una marca de prueba, cargada como dato.

**Las fuentes**, que mandan sobre este resumen:
- la sección «Marca por empresa (ME)» del plan [producción por cliente](../2026-11-27-produccion-por-cliente.md#marca-por-empresa-me);
- las reglas implementadas en [administración](../../features/administracion.md#marca-por-empresa-me-2026-11-27);
- las pantallas congeladas en [`marca-por-empresa.md`](../../../../ArquitecturaBaseFront/docs/design/marca-por-empresa.md)
  del front.

Los lienzos (Marca por empresa y Apariencia de dev) son privados y pueden cambiar fuera de Git: vale lo registrado en
esos documentos.

**Commits.** Backend:
- `b09fb266` y `dc1b6315`, el plan y ME1-A y ME3-B;
- `af663f7e` y `0af91537`, el logo, el ícono, el acento y la letra;
- `ab8646b1`, los colores por pieza;
- `aa0a1421` a `1c9fd144`, los tableros, lo elegido y la publicación.

Front:
- `3d8b42da` y `59a8fba3`, la marca;
- `26bae55b`, el menú;
- `1676fde7`, los colores por pieza;
- `be7e663b` y `52b8a46b`, NB1-C, sólo en local.

## 1. La decisión de fondo: un solo código

El 27/11 el titular preguntó si convenía una rama por empresa. La recomendación fue que no, por tres razones:
- rompe PR3, que publica en cada cliente la misma imagen probada en dev;
- multiplica los merges;
- deja a los clientes fuera del multitenant.

Eligió **un solo código**: lo de todos va a `main`, y la marca de cada empresa es un dato de su instalación, que carga su
administrador en Configuración › Apariencia. Lo que sólo sirve a una empresa se convierte primero en una capacidad genérica.
Si no se puede, va en un repo aparte que usa la API de su instalación, nunca en una copia de la base.

**Lo que había antes:**
- desde el 1/10, cuatro colores en `SystemSettings` (botones, menú, encabezados y filas alternadas, con la paleta Campo
  `#285A3D`, `#24352B`, `#DFE8D9` y `#F4F6F0`), de los que el front deriva el contraste, el foco y el hover;
- desde el 22/11 (RC6-B), el nombre de la aplicación («Acceso»), el del remitente y la dirección de un logo para los
  correos (`EmailLogoUrl`).

## 2. La marca: logo, ícono, acento y letra (27/11)

Elegidas por el titular: **ME1-A** (el logo arriba del menú) y **ME3-B** (un quinto color). Se descartaron ME1-B (el logo
en la barra superior) y ME3-A (sólo los cuatro colores).

| # | Qué quedó |
| --- | --- |
| ME1-A | El logo va en la banda de arriba del menú principal (la de 36 px, que estaba vacía), a 22 px de alto, como enlace al inicio («<nombre>, ir al inicio»). Con el menú contraído va el ícono |
| ME3-B | «Acento del menú» (`menuAccentColor`) reemplaza al acento que el front derivaba del menú: la barra del ítem activo, el foco y el avatar del menú principal. Ahora pinta además el texto del ítem activo, también contraído. Tiene que dar 4,5:1 contra el color del menú: si no, 400 en `appearance.menuAccentColor`. La columna admite nulo, que significa «el derivado», así que la migración no cambió ninguna instalación; la API responde siempre el color efectivo (`#D3D7D5` con Campo) |
| ME2 | Logo e ícono son **archivos subidos** en la zona «Marca». El logo, PNG o JPG, igual de ancho o más que alto, de hasta 4000 px. El ícono, PNG cuadrado de 64 a 1024 px. Los dos, hasta 1 MB. Se validan por su contenido (`IImageInspector`, con SkiaSharp y sin decodificar píxeles), en el navegador y en el servidor: el nombre y el tipo declarado no cuentan. Si no sirve, 400 en `file` con `Settings.System.LogoInvalid` o `IconInvalid` |
| ME2b | Se guardan al subirlos y al quitarlos, no con «Guardar»: `POST` (multipart, con `file` y `expectedRevision`) y `DELETE ?expectedRevision=` en `api/settings/brand/logo` y `…/icon`, con `settings.manage`, el lock, la revisión con 409 y un commit, como el `PATCH`. Responden `{ revision, version }`, y la pantalla adopta la revisión nueva sin perder el borrador del resto. Es `POST` y no `PUT` para seguir a las demás subidas (en jsdom, además, sólo se observan las subidas XHR `POST`). Quitar pide confirmación |
| ME2c | Los bytes van al almacén privado de la instalación con una clave nueva por subida (`branding/logo/{guid}.png`); `SystemSettings` guarda `LogoFileKey` e `IconFileKey`. Una fuente de retención (`BrandImageRetentionSource`) declara usadas las actuales, y la limpieza de siempre borra las reemplazadas |
| ME2d | `GET api/settings/brand/logo` y `…/icon` son anónimos, porque el ingreso, los correos y la pestaña los muestran sin sesión. Responden con `ETag` y `nosniff`. Con `?v=<versión>` igual a la actual se guardan un año (`immutable`); si no, `no-cache` con 304. Sin imagen, 404 |
| ME2e | El logo subido reemplaza a «Logo de los correos». `EmailLogoUrl` salió del dominio, del contrato y de los textos; los correos toman el logo del origen público. La columna se borra en el despliegue siguiente, con una migración escrita a mano, porque la imagen anterior todavía la lee mientras corre el bundle ([01](01-despliegue-en-azure.md) §3) |
| ME4 | Una sola letra para toda la app, de una lista cerrada (`public-sans`, la inicial, `inter`, `ibm-plex-sans`, `source-sans-3`, `hanken-grotesk` y `nunito-sans`). El front las trae con `@fontsource-variable` (mismo origen, sin Google Fonts) y carga sólo la elegida. Los correos y el PDF siguen con la suya |
| ME5 | La pestaña dice «pantalla · nombre de la aplicación» y usa el ícono subido |
| ME6 | Sin logo, la banda del menú dice el nombre en texto (peso 600), igual que el ingreso, los correos y el PDF. Sin ícono, el menú contraído deja la banda vacía |
| ME7 | `GET api/settings/presentation` (anónimo) suma `brand`: el nombre y las versiones del logo y del ícono. Nunca publica la clave del archivo. El ingreso y el caparazón se pintan antes de la sesión |
| ME8 | No hay permisos nuevos: todo pide `settings.manage`, como Apariencia |

- **La pantalla.** Apariencia queda con tres zonas:
  - «Marca»: el logo y el ícono con su muestra sobre el color del menú, los dos nombres y «Así llega», el correo de un
    código con el logo;
  - «Colores y letra», con «Restaurar los iniciales»;
  - «Vista previa».

  Los estados son: sin logo, subiendo, archivo que no sirve, quitar con confirmación, conflicto o resultado incierto (la
  comparación suma el acento y la letra; el logo y el ícono no entran, porque no son borrador), carga, error y sin permiso.
- **Dónde más aparece:**
  - el menú, contraído o no;
  - el ingreso, la solicitud y la página pública, donde el logo reemplaza a la letra y «Tu organización»;
  - la pestaña;
  - los correos;
  - la letra, en toda la app.

  Sin colores propios, la app conserva su paleta: el texto del ítem activo sigue blanco.
- **Las capturas.** Las escenas visuales de siempre no traen marca, para no rehacer unas 500 capturas. Las escenas `brand-…`
  usan un logo, un acento y una letra genéricos, que dibuja `src/test/visual/server.mjs`.

## 3. Los colores por pieza (ME10, 28/11)

Con la marca del primer cliente cargada, el panel y los filtros quedaban en grises fríos, que salían del azul de su menú, al
lado de sus encabezados crema. Se dibujaron dos opciones, ME9-A (derivar los tonos suaves de los encabezados) y ME9-B (dos
colores más), y el titular no eligió ninguna. Pidió que la apariencia fuera lo más personalizable posible, también los
botones secundarios y «muchas más cosas».

El inventario dio unos 60 colores: 38 salían de los cinco básicos y el resto (avisos, gráficos, el chat de WhatsApp y la
página pública) eran fijos del CSS. Eligió **ME10**.

- **La pantalla.** Debajo de «Colores y letra», la zona «Colores por pieza» tiene 60 piezas en nueve grupos plegables:
  1. menú y panel;
  2. botones y enlaces;
  3. campos y filtros;
  4. tablas;
  5. textos y superficies;
  6. avisos;
  7. gráficos;
  8. chat de WhatsApp;
  9. página pública.

  Cada fila dice la pieza, su color con el código y su origen:
  - «Automático», que sale de los cinco colores, del CSS o de otra pieza;
  - «Propio», puesto a mano, en negrita y con ↺ para volverlo a automático.

  El título de cada grupo cuenta sus propias. Los grupos sin propias quedan plegados, y uno con un error se abre. «Todos en
  automático» vacía la lista, y «Restaurar los iniciales» vuelve sólo los cinco colores y la letra.
- **El contraste.** Cada pieza propia se revisa antes de mandar, con los colores que pinta la app: 4,5:1 para un texto sobre
  su fondo, y 3:1 para el borde de los campos, el foco y los gráficos. Si un fondo propio tapa su texto automático, el error
  va en el fondo; con los dos propios, en el texto. El servidor repite lo que puede revisar sin derivar: un par con otra
  propia, un color básico o la página blanca.
- **El contrato.** `appearance.overrides` es un objeto pieza → `#RRGGBB`, obligatorio en el `PATCH` (vacío: todas
  automáticas) y presente en la lectura y en la presentación. Las piezas son la lista cerrada de `AppearanceRole` (Domain),
  con los pares de contraste de cada una. Una pieza desconocida, un color mal formado o un par que no se lee responden 400
  en `appearance.overrides.<pieza>`. Se guardan en mayúsculas en una columna jsonb (`'{}'` por defecto: la migración
  `AddAppearanceOverrides` no cambió ninguna instalación).
- **En el front,** `appearanceVariables` aplica cada pieza propia sobre su derivado. Una pieza nueva va en los dos lados:
  `AppearanceRole` en Domain, y `appearanceRoles.ts` con `appearanceRoleVariables` en el front. La vista previa suma el panel
  con su renglón elegido, la barra superior, los tres botones y los avisos de éxito, atención y peligro.
- **Probado y publicado:**
  - el 28/11 en dev (corrida 46172429980), probado a mano: piezas propias del panel, el bloqueo por contraste, ↺, «Todos en
    automático» y las flechas del menú;
  - en el primer cliente (corrida 46175527841), con 12 piezas propias cargadas desde el Chrome del titular: el panel y su
    renglón, la línea de la barra, el botón secundario, los filtros, las etiquetas, la fila bajo el mouse, el texto y el
    texto secundario, los títulos, las líneas y las superficies. Los avisos, los gráficos, el chat y la página pública
    quedaron automáticos.

## 4. Contraer el menú (MC3-D, 28/11)

Con un panel abierto, el menú no se podía contraer: había que cerrar el panel, contraer y volver a abrirlo. Se dibujaron
siete opciones y el titular no quiso ninguna:
- un botón propio abajo (MC1-A);
- que el menú se contraiga solo al abrir un panel (MC1-B);
- la hamburguesa en la barra superior (MC2-A);
- flechas en la banda del menú (MC2-B);
- la hamburguesa al lado del logo (MC3-A);
- la flecha del borde más abajo (MC3-B);
- una flecha al pasar el mouse por el borde (MC3-C).

Eligió su propia idea, **MC3-D**:
- tres chevrones «⋘» en el renglón de Inicio, contra el borde derecho del menú, para «Contraer el menú»;
- contraído, «⋙» debajo del ícono de Inicio, para «Expandir el menú».

Se ven con o sin panel abierto y reemplazan a la flecha redonda del borde del menú. La flecha del panel sigue cerrando sólo
el panel, y en el teléfono no cambia nada. En el front es un `IconButton` en `Sidebar.tsx` que llama a `onToggleCollapsed`.

## 5. Una marca de prueba en dev (NB1-C, 29/11)

El titular pidió que dev se pareciera a la marca de otra empresa («colores, íconos, todo»). Se dibujó primero el tablero, y la marca se
cargó como un dato de Apariencia. No se copió su sistema, que usa íconos PNG de 16 px. Entre grafito y lima
(NB1-A), verde de la marca (NB1-B) y clara con línea verde (NB1-C), eligió **NB1-C**:
- logo en color con fondo transparente y la letra Nunito Sans;
- botones y enlaces `#557F10`, que da 4,7:1 con blanco;
- menú `#F3F5EF`, encabezados `#EEF3E2`, filas alternadas `#F7F9F2` y acento `#47700C`;
- seis piezas propias: la línea de la barra, las líneas del menú, las líneas, el borde de los campos (`#87927B`, a 3:1 sobre
  su fondo), el texto del menú y el renglón bajo el mouse.

**Lo que enseñó:** con un menú claro, las líneas y el texto automáticos salen casi invisibles, y estas piezas los fijan. Los
íconos siguen siendo los de línea de la app: no cambian por empresa. No hay nada de esa marca en el código, y la aplicación
se sigue llamando «Acceso».

## 6. Lo que falta

- El logo en el encabezado del PDF de una respuesta (módulo de Formularios).
- La migración a mano que borra la columna `EmailLogoUrl` en el despliegue siguiente.
- Subir a GitHub los dos commits del front con NB1-C.

## Para el multitenant

Cae en la tanda 1: en «Diseño para toda la app» (tus `docs/rules/` y tu `tema.md`) y en el núcleo, donde viven los ajustes
de cada organización.

- **Tu tema es fijo.** `docs/architecture/tema.md` de tu front fija los tokens de la plataforma (`--marca`, el verde
  petróleo, y el marco arena) y reemplaza los colores, la marca y el menú lateral de ArquitecturaBase. Los componentes usan
  sólo esos nombres, nunca el valor. Hoy no hay una apariencia por organización. Tu E21 ya toma el logo de la página
  pública para el PDF, y el color de cada formulario (tu 82).
- **Marca por organización** (la pregunta 97, en [06](06-preguntas.md)). En tu modelo, la marca sería un dato de cada
  organización:
  - en la app privada, la de la organización de la sesión;
  - en las páginas públicas, la del subdominio (tu ADR 0031);
  - en las pantallas de la plataforma y donde no hay organización, la tuya de `tema.md`.

  Una persona de varias organizaciones ve cambiar la marca al cambiar de organización.
- **Las piezas sobre tus tokens** (la pregunta 98). ME10 son roles con nombre y pares de contraste, y eso calza con tus
  tokens: cada pieza sería uno de tus nombres (`--marca`, `--marca-t`, `--marca-tx`, `--cab`, `--lado-activo`, `--foco`…),
  con «Automático» como el valor de `tema.md`. Tu `tema.md` ya pide 3:1 para el borde de un control y 4,5:1 para el
  peligro sobre su fondo, así que las reglas de contraste de acá se suman sin chocar.
- **Las imágenes de la marca.** Acá son anónimas porque las pide el ingreso. Allá, una página pública resuelve la
  organización por su subdominio, nunca por la sesión. El almacén sigue siendo uno solo y sin prefijo por organización (tu
  E10), con la metadata del logo bajo RLS de su organización.
- **Lo que sirve tal cual:**
  - el logo y el ícono como archivos validados por su contenido;
  - guardarlos al subirlos, con revisión y 409;
  - el caché por versión;
  - la letra de una lista cerrada, del mismo origen;
  - las capturas de siempre sin marca y unas pocas escenas con marca;
  - MC3-D, si tu menú lateral se contrae con un panel abierto (decidilo en tus tableros «Criterio»);
  - la lección de NB1-C: con un menú claro, las líneas y el texto automáticos se pierden.
