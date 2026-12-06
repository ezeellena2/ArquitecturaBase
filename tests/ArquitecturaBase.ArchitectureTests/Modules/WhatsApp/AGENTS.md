# WhatsApp: aporte de arquitectura

Leer [WhatsApp](../../../../docs/features/whatsapp.md). Mantener acá las reglas ejecutables propias del módulo y verificar sus límites sin nombrarlo desde las pruebas de otras áreas.

Los métodos públicos de dispatch usan `OperationLog`; el inicio durable del efecto requiere lock, lease y fence vigentes. No relajar límites de capas, módulo ni transacción para acomodar una implementación.

WhatsAppTransactionContribution aporta los Type exactos IWhatsAppAssistantReader, IWhatsAppAssistantAgentReader e IWhatsAppAssistantHistoryReader mediante CapabilityReadPorts, el prefijo del lock del agente, además de sus locks, la excepción de retención existente y sus coordinadores de pasos (ADR 0001), cada uno con su motivo. El lector se retira con la carpeta del módulo; las pruebas de otras áreas consumen el aporte neutral sin nombrarlo. En ReaderOutputExceptions declara los dos modelos neutrales de puertos que sus lectores devuelven tal cual.

ModuleBoundaryTests.WhatsApp verifica los IDs privados de contexto del canal mediante literales IL exactos: sólo WhatsApp puede interpretarlos. Conserva controles de dueño, módulo ajeno y núcleo, y permite capacidades neutrales o textos distintos; ambos IDs deben aparecer en su dueño para evitar un detector vacío.

TemplateConfigurationTests.WhatsApp suma a la clase del núcleo las claves del módulo: la configuración versionada trae WhatsApp apagado, sin el número ni la cuenta de Meta de una instalación (B1).
