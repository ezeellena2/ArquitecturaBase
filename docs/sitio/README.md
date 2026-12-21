# Sitio Mintlify

El sitio está en esta carpeta y organiza el manual, el desarrollo, el despliegue, las reglas y las decisiones. Las fuentes canónicas siguen en el repositorio; actualizá las páginas del sitio junto con ellas cuando cambie el comportamiento. Los enlaces a GitHub apuntan a `main`, por lo que reflejan lo publicado en esa rama.

Para previsualizar desde esta carpeta, instalá la CLI oficial `mint` y ejecutá `mint dev`. Antes de publicar, ejecutá `mint validate` y `mint broken-links`. Consultá la [guía oficial de la CLI](https://mintlify.com/docs/cli) para instalación y requisitos.

Para publicarlo, conectá el repositorio en Mintlify y configurá `docs/sitio` como directorio de documentación. La conexión y la publicación requieren que los cambios estén disponibles en el repositorio remoto; este sitio no se publica por crear estos archivos.

## Capturas del manual

Las imágenes de `imagenes/` son copias sin editar de pruebas visuales del repositorio hermano `ArquitecturaBaseFront`. La mayoría proviene de las referencias en `src/test/visual/screenshots/`. La prueba monta rutas y componentes reales del front con respuestas simuladas y datos ficticios: no acredita una operación contra el backend ni una instalación de producción. Cada página lo indica y explica que las opciones pueden variar por versión, permisos y módulos. Para actualizar una imagen, regenerá y revisá la escena visual correspondiente en el repositorio del front, verificá que no contenga secretos ni datos reales y copiá la referencia con el mismo nombre; contrastá también el texto de la página con la interfaz y las reglas vigentes.

Las capturas `approvals-*` y `form-entry-*` se obtienen de las evidencias `test-results/` de las escenas de aprobación y carga del front, no de referencias versionadas. Regenerá las escenas correspondientes, inspeccioná cada salida y copiá sus archivos antes de actualizar el manual.

La captura `whatsapp-resume-template-es-320.png` se obtiene de la evidencia `test-results/visual/` de `chatForms.spec.ts`: el contacto y el mensaje son simulados, y la escena usa una plantilla en inglés con la interfaz en español.

La captura `registro-escena.jpg` muestra la ruta real `/registro` desde la entrada visual del front, con métodos y respuestas simulados. Para rehacerla, abrí esa escena con el registro habilitado, esperá los métodos de acceso y capturá la pantalla sin datos personales.

Las capturas `forms-editor-*`, `forms-publication-confirm-*`, `form-overview-active-*`, `rules-g1-*` y `forms-chat-send-*` provienen de las evidencias de `forms.spec.ts`, `formOverview.spec.ts`, `formRules.spec.ts` y `chatForms.spec.ts`. Inspeccioná las imágenes regeneradas antes de copiarlas: los estados y el idioma del destinatario son parte de cada escena simulada.

Las capturas `cw10-correction-*` y `cw11-dialog-*` provienen de la evidencia de `formAmendments.spec.ts`: representan corrección y anulación simuladas. Revisá sus textos y efectos contra las reglas vigentes antes de actualizar la guía.

Las capturas `cc1-editor-*` y `cc1-publish-only-*` provienen de la evidencia `test-results/` de `formConversation.spec.ts` (CC1-A); las `whatsapp-load-*` son referencias de `whatsapp-load.spec.ts`. La `assistant-agent-limits-conversation-*` es la referencia de `assistantAgent.spec.ts` con el tope de una carga (CC9-A). Muestran la carga conversacional en escenas de prueba con datos ficticios, como aclara cada pie de la página que las usa. El mensaje de guardado de `whatsapp-load-saved-*` es un texto simulado de la primera etapa (`chatLoadFixtures.ts`): regenerar la escena no lo cambia, así que la leyenda lo aclara.

Las capturas `form-entry-keep-saved-*` y `forms-publication-blocked-*` proceden de las evidencias de carga y publicación del front. Muestran el aviso de una respuesta simulada y una comprobación bloqueada, respectivamente; ninguna prueba un envío externo.
