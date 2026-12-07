# Channels: dobles exclusivos de pruebas
- StubStructuredFormChannel comprueba identificadores duplicados/vacíos del consumidor; no ejecuta compilación ni simula disponibilidad.
- Sólo BCL, contratos de Application y Result. Ninguna implementación de prueba va en src.
- El compilador real se verifica en Modules/WhatsApp, sin conexión a un proveedor.

RecordingAssistantOperationCompletionSignal conserva sólo identificadores ficticios (canal, pedido y conversación) y permite observar el estado al avisar, dentro de la UoW del cierre; no conoce motores ni módulos.

StubAssistantProposalLookup entrega la propuesta configurada sólo a su dueño, pedido e Id; lo demás es Unavailable, como un turno vencido. `OnRead` corre mientras se lee, como otro toque que guarda entretanto.
