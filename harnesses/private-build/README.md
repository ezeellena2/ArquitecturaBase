# Armado privado: la aplicación con el código de una empresa

Lo exclusivo de una empresa vive en un repositorio privado ([ADR 0048](../../docs/decisions/0048-codigo-propio-de-cada-empresa.md)).
Esta herramienta arma la aplicación en una **copia aparte** y le suma ese código, para compilarla, probarla y levantarla. Los tres
repositorios quedan como estaban. Las dos copias no tienen remoto: desde ahí no se puede subir nada.

```text
ArquitecturaBase       un commit ┐
ArquitecturaBaseFront  un commit ├─► copia aparte ─► compilar, probar, levantar
repositorio privado    un commit ┘
```

La aplicación pública no la necesita: compila, se prueba y se publica como siempre.

## El repositorio privado

Un manifiesto y una carpeta por empresa:

```json
{
  "base": { "backend": "<commit>", "frontend": "<commit>", "run": 51390769047 },
  "modules": [{ "id": "Lighthouse", "folder": "NorthCompany", "installations": ["north"] }]
}
```

- `base` son los dos commits públicos que probó una misma corrida verde de `main`. Los escribe `--pin`.
- `id` nombra el módulo en el código, en las rutas y en los errores. No dice qué empresa es, lleva sólo letras y no se cambia.
- `installations` son las que lo pueden prender, con el nombre corto de `provision-azure.sh`.

| Carpeta de la empresa | Adónde va en la copia |
|---|---|
| `backend/Domain`, `Application`, `Infrastructure` y `Api` | `src/ArquitecturaBase.<Capa>/Modules/<Id>` |
| `tests/Domain.UnitTests`, `Application.UnitTests`, `Api.IntegrationTests` y `ArchitectureTests` | `tests/ArquitecturaBase.<Proyecto>/Modules/<Id>` |
| `frontend`, con sus pruebas, letras e imágenes | `src/modules/<Id>` del front |

Sólo viajan `.cs` y `.resx`, `.json` en las pruebas, y en `frontend` el código, los estilos, las letras y las imágenes. Documentos,
configuración, planillas y credenciales quedan afuera, y la herramienta los nombra.

De las pantallas propias se arma una, la portada pública: `frontend/Landing.tsx`, que reemplaza a la de la plantilla en `/`. Cada instalación
tiene una como máximo, y un módulo puede ser sólo eso. Las pantallas con permiso todavía no
([AB-380](https://ezequielellena0003.atlassian.net/browse/AB-380)): un reporte usa la de la plantilla
([guía](../../docs/guides/agregar-un-reporte.md)).

[`sample/`](sample/) tiene dos empresas inventadas: un módulo con todo (ruta, permiso, reporte, textos, trabajo por reloj y aviso) y otro
que es sólo un reporte. Son el ejemplo para empezar y el ensayo de la herramienta.

## Comandos

Desde cualquier carpeta, con el manifiesto del repositorio privado:

```bash
node harnesses/private-build/run.mjs --manifest <manifiesto> --pin 51390769047
```

```bash
node harnesses/private-build/run.mjs --manifest <manifiesto> --test
```

```bash
node harnesses/private-build/run.mjs --manifest <manifiesto> --start north
```

| Opción | Qué hace |
|---|---|
| `--pin <corrida>` | Escribe en el manifiesto los commits que probó esa corrida de `deploy.yml` en `main`. Rechaza una que no terminó en verde. |
| (ninguna) | Arma la copia con esos commits. Los tres tienen que estar guardados y los públicos, en `main`. |
| `--draft` | Un borrador: usa el commit actual de los dos públicos y lo que hay en la carpeta privada, aunque falte guardarlo. Sirve para programar; el registro lo dice y no se publica. |
| `--test` | Compila y corre las reglas de arquitectura, la paridad de textos, el aislamiento entre instalaciones y las pruebas de cada módulo. Si alguno trae portada, también compila y prueba el front. |
| `--start <instalación>` | Levanta Aspire y el SPA de la copia como esa instalación, con sus módulos prendidos y sus propios datos. Se apaga con `aspire stop`. |
| `--output <carpeta>` | Dónde va la copia. Si no se dice, en la carpeta temporal del sistema. Nunca adentro de un repositorio. |

Volver a armar en la misma carpeta trae sólo lo que cambió, así que la segunda compilación es corta. Lo que se edita en la copia se
pierde: se edita en el repositorio privado. Compilar y probar es pesado: con varias sesiones va por el [carril](../carril/README.md).

## Qué queda registrado

`.private-build/record.json`, en la copia: los tres commits y la corrida, las versiones de las herramientas, los módulos con la huella de
cada archivo y sus instalaciones, la última migración, una huella de todo el conjunto y el resultado de las pruebas. Con lo mismo se vuelve a
armar lo mismo. No sale de la copia: nombra módulos e instalaciones.

## Al modificar

- `node --test harnesses/private-build/tests/*.test.mjs`: con repositorios temporales, sin compilar.
- El ensayo entero compila y corre las dos empresas inventadas:
  `node harnesses/private-build/run.mjs --manifest harnesses/private-build/sample/build.json --draft --test`.
- La aplicación recibe los módulos por un solo lugar, `Program.PrivateModules.cs`, que en público está vacío. La herramienta agrega la otra
  parte de esa clase desde el manifiesto. No se busca nada por carpeta ni por ensamblado.
- Nada de acá nombra a una empresa ni a su sistema.
