CREATE DATABASE Fixture;
GO
USE Fixture;
GO
CREATE TABLE dbo.Clientes (Id int PRIMARY KEY, Zona int NULL, Vendedor int NOT NULL, Privado int NOT NULL);
INSERT dbo.Clientes VALUES (0, 3, 0, 9), (1, 1, 7, 3), (2, NULL, 7, 8), (3, 3, 8, 4), (4, 1, 8, 2);
CREATE TABLE dbo.Movimientos (
    Id int PRIMARY KEY, Cliente int NOT NULL REFERENCES dbo.Clientes,
    Fecha date NOT NULL, Tipo varchar(10) NOT NULL, Moneda char(3) NOT NULL, Importe decimal(12,2) NOT NULL
);
INSERT dbo.Movimientos VALUES
    (1, 1, '20260916', 'Factura', 'ARS', 120),
    (2, 2, '20260917', 'Factura', 'USD', 14),
    (3, 1, '20261215', 'Remito', 'ARS', 120),
    (4, 3, '20261216', 'Factura', 'ARS', 80);
CREATE TABLE dbo.Lineas (Movimiento int REFERENCES dbo.Movimientos, Renglon int, PRIMARY KEY (Movimiento, Renglon));
INSERT dbo.Lineas VALUES (1,1), (1,2), (2,1), (3,1), (4,1);
GO
CREATE VIEW dbo.ClientesPublicados AS SELECT Id, Zona, Vendedor FROM dbo.Clientes;
GO
CREATE LOGIN FixtureReader WITH PASSWORD = '$(ReaderPassword)';
CREATE USER FixtureReader FOR LOGIN FixtureReader;
GRANT SELECT ON dbo.ClientesPublicados TO FixtureReader;
GO
IF (SELECT COUNT(*) FROM dbo.Movimientos WHERE Tipo='Factura' AND Moneda='ARS') <> 2
    THROW 50001, 'Invalid invoice control', 1;
IF (SELECT COUNT(DISTINCT Moneda) FROM dbo.Movimientos WHERE Tipo='Factura') <> 2
    THROW 50002, 'Invalid currency control', 1;
IF (SELECT COUNT(*) FROM dbo.Movimientos WHERE Tipo='Factura' AND Fecha < DATEADD(day,-90,CAST('20261216' AS date))) <> 1
    THROW 50003, 'Invalid date control', 1;
IF (SELECT COUNT(*) FROM dbo.Movimientos m JOIN dbo.Lineas l ON m.Id=l.Movimiento WHERE Tipo='Factura') <> 4
    THROW 50004, 'Invalid join control', 1;
SELECT COUNT(*), COUNT(CASE WHEN Zona=3 THEN 1 END), COUNT(CASE WHEN Vendedor=15 THEN 1 END),
       COUNT(CASE WHEN Vendedor=0 THEN 1 END) FROM dbo.Clientes;
EXECUTE AS USER = 'FixtureReader';
IF ISNULL(HAS_PERMS_BY_NAME('dbo.Clientes','OBJECT','SELECT','Privado','COLUMN'),1) <> 0
    OR ISNULL(HAS_PERMS_BY_NAME('dbo.Clientes','OBJECT','UPDATE'),1) <> 0
    OR ISNULL(HAS_PERMS_BY_NAME('dbo.Movimientos','OBJECT','SELECT'),1) <> 0
    THROW 50005, 'Unexpected privilege', 1;
REVERT;
GO
