# Traspaso 20 · 06 · Las preguntas para el usuario

Las preguntas que suma este traspaso. Siguen la numeración del 19, desde la 90, y van en la tanda del 15 que dice cada una.
Ninguna de antes cambia.

**Cómo hacerlas.** Como las del 16 al 19: de a una, al llegar a su tanda, con las opciones y la recomendada primero. Lo de
ArquitecturaBase es lo más reciente que eligió el usuario: es la recomendada, salvo que tu modelo lo impida, y en ese caso
decí por qué. Lo que decida va como decisión nueva, con el número que siga a la última de tu hoja de ruta (hoy, la 259).
Las que hablan de Azure o de GitHub, verificalas en su documentación antes de decidir: cambian el costo.

## Tanda 1 · Plataforma y diseño

90. **El pase de los clientes de ArquitecturaBase.** Hoy cada empresa cliente tiene su instalación en Azure, y el plan de
    acá dice que pasan al multitenant, con sus datos, cuando esté listo ([01](01-despliegue-en-azure.md) §4).
    - a) Una etapa propia, después de la E10 y de los módulos que usan los clientes (formularios, WhatsApp y la IA). Cada
      instalación entra como una organización, con sus usuarios, sus datos, su número de WhatsApp, su marca y su
      configuración, y la instalación de Azure se da de baja después de comprobarlo. Recomendada: es lo que anotó el
      usuario al decidir la producción por cliente.
    - b) Sin pasar datos: cada cliente empieza de cero, con lo que exporte de su instalación.
91. **Los encabezados reenviados en Container Apps.** Acá, `ForwardedHeaders:TrustAll=true`, porque las IP internas del
    ingress cambian y Kestrel no se alcanza por fuera de él. Tu runbook prohíbe `TrustAll` y pide `KnownProxies` o
    `KnownNetworks`.
    - a) `TrustAll` sólo en Container Apps, escrito como excepción de tu regla, porque el ingress es el único camino a
      Kestrel. Recomendada: es lo que anduvo en Azure. Tu regla cuida que todas las organizaciones no compartan la cuota de
      una sola dirección, y eso sigue igual si el único que escribe el encabezado es el ingress.
    - b) El entorno de Container Apps en una red virtual propia y su subred en `KnownNetworks`. Cumple tu regla tal cual,
      con el costo y la configuración de esa red.
92. **Redis.** Acá, Redis 8.6 en una Container App interna del mismo entorno: sin puerto en Internet, con contraseña,
    256 MB, `noeviction`, sin persistencia y sin TLS dentro del entorno. Tu P3 es Redis Cloud Essentials pago, con TLS, y tu
    runbook exige TLS con validación de certificado.
    - a) Una Container App interna, como acá, con una excepción a TLS porque el tráfico no sale del entorno. Recomendada: es
      lo que eligió el usuario para ArquitecturaBase, el mismo servidor que en local y sin un proveedor más.
    - b) Seguir con P3.
94. **El consumo.** Acá, Configuración › Consumo de cada instalación, con la IA estimada con los precios que carga su
    administrador y WhatsApp según Meta ([01](01-despliegue-en-azure.md) §6). En tu modelo, una organización mira el suyo y
    la plataforma, el de todas.
    - a) El consumo de cada organización en su Configuración, más una vista de la plataforma con todas las organizaciones del
      mes. Los precios de un modelo los carga quien paga la clave: la plataforma para la suya, la organización para una
      propia. Recomendada: es la misma pantalla, en tu modelo de organizaciones y plataforma. Va con la 80 del 18 (el día de
      los cupos): el mes se cuenta como se decida ahí.
    - b) Sólo la vista de la plataforma.
95. **El bot de desarrollo en el multitenant** ([02](02-bot-de-desarrollo.md)).
    - a) Esperar los dos pilotos de acá (la fecha del visor de fotos y una tarea del back con datos o permisos) y recién ahí
      armarlo en tu repo, con KAN y el diseño del ADR 0035. Recomendada: el primer piloto llegó al freno 3 el 29/11 y
      dejó cinco arreglos; falta el del back. Los pilotos dicen el costo, el tiempo y lo que falta, y el bot gasta de la
      misma suscripción que los chats.
    - b) Armarlo ya, en paralelo con los pilotos.
    - c) No usarlo allá y seguir con las etapas desde los chats.
96. **Los repos privados y GitHub.** Acá los repos son públicos: los minutos de Actions no se cobran, y la regla de `main`
    con aprobación y una marca obligatoria, como el environment con revisor, están disponibles. Tus repos son privados en
    GitHub Free (P7).
    - a) Decidirlo con números: medir en los pilotos de acá cuántos minutos gastan la suite y un ticket del bot, y
      compararlo con un plan pago de GitHub. Hasta entonces, la promoción manual de tu E10, sin ambientes protegidos.
      Recomendada: el primer piloto dio un dato, unos 60 minutos de Linux y 103 de Windows (74 de una subtarea del
      front antes del arreglo de velocidad), y falta el del back.
    - b) Pasar ya a un plan pago de GitHub.
    - c) Hacer públicos los repos, como acá. Cambia P7.
97. **La marca de cada organización** ([03](03-apariencia-y-marca.md)).
    - a) Sí. El logo, el ícono, el acento, la letra y las piezas son datos de cada organización:
      - en la app privada, la de la organización de la sesión;
      - en las páginas públicas, la del subdominio;
      - en las pantallas de la plataforma y donde no hay organización, la de tu `tema.md`.

      Recomendada: es lo que eligió el usuario para cada empresa, sin código por cliente.
    - b) Sólo la marca de la plataforma, hasta que una organización la pida.
98. **Qué se personaliza**, si en la 97 elige la a).
    - a) Las piezas de ME10 llevadas a tus tokens de `tema.md`: cada una «Automático», con el valor del tema, o «Propio»,
      con sus pares de contraste. Recomendada: es lo que eligió el usuario el 28/11 («lo más personalizable posible»).
    - b) Sólo los colores básicos (la marca, el menú, los encabezados y las filas) y el logo.

## Tanda 5 · Fuera del bloque: WhatsApp, ARCA e integraciones

93. **Una o dos apps de Meta.** Acá hay una sola app: su webhook va a dev, el número de prueba tiene un webhook propio hacia
    el túnel de la PC y cada número de un cliente, uno hacia su instalación (`override_callback_uri`). El usuario lo eligió
    el 27/11: «nada de una segunda app». Tu P8 pide dos apps, una de desarrollo y otra de producción, y tu E11 el alta
    embebida para que cada organización conecte su número.
    - a) Una sola app, con un webhook propio por número: el de la plataforma y los de las organizaciones, a producción; el
      de prueba, a desarrollo. Recomendada: es lo más reciente que eligió el usuario, y no hay dos apps con sus permisos y
      su revisión. Verificá en la documentación de Meta si el alta embebida pide una app aparte para probar antes de la
      revisión.
    - b) Dos apps, como dice P8.
99. **Soporte en el multitenant** ([04](04-soporte-y-jira.md)). JT8 ya dice que rige igual, por organización.
    - a) El mismo proyecto de soporte que las instalaciones de ArquitecturaBase, con la etiqueta de la organización en lugar
      de la del cliente. La conexión es de la plataforma, y la Api muestra a cada organización sólo sus pedidos, con RLS.
      Recomendada: un solo lugar para todo el soporte, como pidió el usuario.
    - b) Un proyecto de soporte aparte para el multitenant.

La 93 y la 99 van en la tanda 5 aunque su número quede en el medio: la numeración sigue el orden en que aparecen en el 01 al
04.
