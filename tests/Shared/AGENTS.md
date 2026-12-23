# Shared: composición de pruebas

Fuente enlazada en Application.UnitTests y ArchitectureTests. Descubre sólo los registros públicos de módulos Application por convención y firma exacta, sin nombrar módulos concretos. La reflexión no pasa al producto. Ver [ADR 0013](../../docs/decisions/0013-composicion-de-modulos-en-tests.md).

`Reports/SalesReport.cs` es el reporte de las pruebas, con ventas inventadas, enlazado en Application.UnitTests y Api.IntegrationTests. También es el ejemplo completo de la [receta](../../docs/guides/agregar-un-reporte.md): usa todo lo que una ficha puede declarar.
