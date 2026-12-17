/*
  SalesDemo: sample analytics database for the NL-to-SQL assistant (fictional data).
  Creates ~400 customers, 24 products and ~6,000 orders over the last 24 months (relative to today),
  plus a least-privilege login (db_datareader only) used by the API.

  Run:  sqlcmd -S localhost -U sa -P "<sa password>" -C -i 01-create-salesdemo.sql
*/
SET NOCOUNT ON;
GO

IF DB_ID('SalesDemo') IS NULL
    CREATE DATABASE SalesDemo;
GO

USE SalesDemo;
GO

DROP TABLE IF EXISTS dbo.OrderItems, dbo.Orders, dbo.Products, dbo.Categories, dbo.Customers, dbo.Regions;
GO

CREATE TABLE dbo.Regions
(
    RegionId  int          NOT NULL PRIMARY KEY,
    Name      nvarchar(50) NOT NULL,
    Country   nvarchar(50) NOT NULL
);

CREATE TABLE dbo.Categories
(
    CategoryId int          NOT NULL PRIMARY KEY,
    Name       nvarchar(50) NOT NULL
);

CREATE TABLE dbo.Products
(
    ProductId  int            NOT NULL PRIMARY KEY,
    Name       nvarchar(100)  NOT NULL,
    CategoryId int            NOT NULL REFERENCES dbo.Categories (CategoryId),
    ListPrice  decimal(10, 2) NOT NULL,
    UnitCost   decimal(10, 2) NOT NULL
);

CREATE TABLE dbo.Customers
(
    CustomerId  int           NOT NULL PRIMARY KEY,
    Name        nvarchar(100) NOT NULL,
    Segment     nvarchar(20)  NOT NULL,   -- Consumer, SMB, Enterprise
    RegionId    int           NOT NULL REFERENCES dbo.Regions (RegionId),
    CreatedDate date          NOT NULL
);

CREATE TABLE dbo.Orders
(
    OrderId    int          NOT NULL PRIMARY KEY,
    CustomerId int          NOT NULL REFERENCES dbo.Customers (CustomerId),
    OrderDate  date         NOT NULL,
    Status     nvarchar(20) NOT NULL,   -- Completed, Cancelled, Returned
    Channel    nvarchar(20) NOT NULL    -- Online, Store, Partner
);

CREATE TABLE dbo.OrderItems
(
    OrderItemId int            NOT NULL IDENTITY PRIMARY KEY,
    OrderId     int            NOT NULL REFERENCES dbo.Orders (OrderId),
    ProductId   int            NOT NULL REFERENCES dbo.Products (ProductId),
    Quantity    int            NOT NULL,
    UnitPrice   decimal(10, 2) NOT NULL,
    Discount    decimal(4, 2)  NOT NULL DEFAULT (0)
);

CREATE INDEX IX_Orders_OrderDate ON dbo.Orders (OrderDate) INCLUDE (CustomerId, Status);
CREATE INDEX IX_OrderItems_OrderId ON dbo.OrderItems (OrderId) INCLUDE (ProductId, Quantity, UnitPrice, Discount);
GO

INSERT dbo.Regions (RegionId, Name, Country) VALUES
    (1, N'North America East', N'United States'),
    (2, N'North America West', N'United States'),
    (3, N'Western Europe', N'Germany'),
    (4, N'United Kingdom', N'United Kingdom'),
    (5, N'India', N'India'),
    (6, N'Asia Pacific', N'Singapore');

INSERT dbo.Categories (CategoryId, Name) VALUES
    (1, N'Laptops'), (2, N'Monitors'), (3, N'Audio'), (4, N'Accessories'), (5, N'Networking'), (6, N'Software');

INSERT dbo.Products (ProductId, Name, CategoryId, ListPrice, UnitCost) VALUES
    (1,  N'Contoso Book 14',            1, 1149.00, 820.00),
    (2,  N'Contoso Book 16 Pro',        1, 1899.00, 1310.00),
    (3,  N'Contoso Air 13',             1,  899.00, 640.00),
    (4,  N'Fabrikam Workstation 17',    1, 2499.00, 1820.00),
    (5,  N'UltraView 27 4K',            2,  329.00, 210.00),
    (6,  N'UltraView 32 Curved',        2,  449.00, 300.00),
    (7,  N'PortaScreen 15',             2,  189.00, 120.00),
    (8,  N'StudioWide 34',              2,  699.00, 470.00),
    (9,  N'QuietPods ANC',              3,  199.00, 95.00),
    (10, N'Studio Headphones X',        3,  249.00, 130.00),
    (11, N'Desk Speaker Duo',           3,  129.00, 70.00),
    (12, N'Conference Mic Pro',         3,  159.00, 85.00),
    (13, N'USB-C Dock 12-in-1',         4,  189.00, 90.00),
    (14, N'Mechanical Keyboard TKL',    4,  119.00, 55.00),
    (15, N'Ergo Mouse',                 4,   49.00, 18.00),
    (16, N'HD Webcam 1080p',            4,   89.00, 38.00),
    (17, N'Mesh Router AX3000',         5,  279.00, 160.00),
    (18, N'8-Port Gigabit Switch',      5,   79.00, 35.00),
    (19, N'Wi-Fi 7 Access Point',       5,  349.00, 210.00),
    (20, N'Cat6 Cable 3m (10-pack)',    5,   39.00, 12.00),
    (21, N'Office Suite Business (1y)', 6,  149.00, 30.00),
    (22, N'Endpoint Security (1y)',     6,   69.00, 12.00),
    (23, N'Cloud Backup 1TB (1y)',      6,   99.00, 25.00),
    (24, N'Design Studio License',      6,  399.00, 60.00);
GO

;WITH Numbers AS
(
    SELECT TOP (400) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
),
FirstNames AS (SELECT * FROM (VALUES (0,N'Asha'),(1,N'Daniel'),(2,N'Mei'),(3,N'Ravi'),(4,N'Sofia'),(5,N'Liam'),(6,N'Priya'),(7,N'Noah'),(8,N'Anika'),(9,N'Lucas')) AS f(i, Name)),
LastNames  AS (SELECT * FROM (VALUES (0,N'Kulkarni'),(1,N'Moore'),(2,N'Chen'),(3,N'Patel'),(4,N'Garcia'),(5,N'Schmidt'),(6,N'Iyer'),(7,N'Brown'),(8,N'Tanaka'),(9,N'Rossi'),(10,N'Nair')) AS l(i, Name))
INSERT dbo.Customers (CustomerId, Name, Segment, RegionId, CreatedDate)
SELECT  n.n,
        CASE WHEN n.n % 3 = 0 THEN l.Name + N' ' + CASE n.n % 4 WHEN 0 THEN N'Holdings' WHEN 1 THEN N'Labs' WHEN 2 THEN N'Systems' ELSE N'Group' END
             ELSE f.Name + N' ' + l.Name END,
        CASE WHEN n.n % 10 < 6 THEN N'Consumer' WHEN n.n % 10 < 9 THEN N'SMB' ELSE N'Enterprise' END,
        1 + (n.n * 7) % 6,
        DATEADD(DAY, -((n.n * 37) % 760), CAST(GETDATE() AS date))
FROM Numbers AS n
JOIN FirstNames AS f ON f.i = n.n % 10
JOIN LastNames  AS l ON l.i = (n.n / 10) % 11;
GO

-- Orders: more recent months get more orders (growth), with a Q4 seasonal bump.
;WITH Numbers AS
(
    SELECT TOP (6000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
),
Raw AS
(
    SELECT n,
           (CHECKSUM(n * 7919 + 17) & 2147483647) % 400 + 1 AS CustomerId,
           -- sqrt skews offsets toward recent dates (business growth)
           CAST(729 - FLOOR(SQRT((CHECKSUM(n * 104729 + 3) & 2147483647) % 532900)) AS int) AS DayOffset,
           (CHECKSUM(n * 31 + 5) & 2147483647) % 100 AS StatusRoll
    FROM Numbers
)
INSERT dbo.Orders (OrderId, CustomerId, OrderDate, Status, Channel)
SELECT n,
       CustomerId,
       DATEADD(DAY, -DayOffset, CAST(GETDATE() AS date)),
       CASE WHEN StatusRoll < 90 THEN N'Completed' WHEN StatusRoll < 96 THEN N'Returned' ELSE N'Cancelled' END,
       CASE n % 5 WHEN 0 THEN N'Store' WHEN 1 THEN N'Partner' ELSE N'Online' END
FROM Raw;

-- Extra Q4 orders (seasonality): duplicate a slice of orders into November/December dates.
;WITH Numbers AS
(
    SELECT TOP (900) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
    FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
)
INSERT dbo.Orders (OrderId, CustomerId, OrderDate, Status, Channel)
SELECT 6000 + n,
       (CHECKSUM(n * 613 + 1) & 2147483647) % 400 + 1,
       d.OrderDate,
       N'Completed',
       N'Online'
FROM Numbers
CROSS APPLY (SELECT DATEFROMPARTS(YEAR(GETDATE()) - (n % 2) - CASE WHEN MONTH(GETDATE()) < 11 THEN 1 ELSE 0 END,
                                  11 + (n % 2), 1 + (n % 28)) AS OrderDate) AS d
WHERE d.OrderDate <= CAST(GETDATE() AS date);
GO

;WITH Lines AS (SELECT k FROM (VALUES (1),(2),(3),(4)) AS v(k))
INSERT dbo.OrderItems (OrderId, ProductId, Quantity, UnitPrice, Discount)
SELECT o.OrderId,
       p.ProductId,
       1 + (o.OrderId + l.k) % 3 + CASE WHEN c.Segment = N'Enterprise' THEN 4 WHEN c.Segment = N'SMB' THEN 1 ELSE 0 END,
       p.ListPrice,
       CASE WHEN (o.OrderId + l.k) % 10 = 0 THEN 0.10 WHEN c.Segment = N'Enterprise' THEN 0.05 ELSE 0 END
FROM dbo.Orders AS o
JOIN dbo.Customers AS c ON c.CustomerId = o.CustomerId
JOIN Lines AS l ON l.k <= 1 + o.OrderId % 4
JOIN dbo.Products AS p ON p.ProductId = 1 + (CHECKSUM(o.OrderId * 31 + l.k * 17) & 2147483647) % 24;
GO

-- Least-privilege login for the API: read-only, no EXECUTE.
USE master;
GO
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'nl2sql_reader')
    CREATE LOGIN nl2sql_reader WITH PASSWORD = N'ReadOnly!2026', CHECK_POLICY = OFF;
GO
USE SalesDemo;
GO
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'nl2sql_reader')
    CREATE USER nl2sql_reader FOR LOGIN nl2sql_reader;
ALTER ROLE db_datareader ADD MEMBER nl2sql_reader;
DENY EXECUTE TO nl2sql_reader;
GO

SELECT (SELECT COUNT(*) FROM dbo.Customers) AS Customers,
       (SELECT COUNT(*) FROM dbo.Orders) AS Orders,
       (SELECT COUNT(*) FROM dbo.OrderItems) AS OrderItems;
GO
