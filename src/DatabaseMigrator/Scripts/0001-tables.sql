-- Base tables. Only the migration login and the owner can read them.

CREATE TABLE dbo.Customers
(
    CustomerId int NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
    GivenName nvarchar(50) NOT NULL,
    FamilyName nvarchar(50) NOT NULL,
    Email nvarchar(200) NOT NULL,
    Phone nvarchar(30) NOT NULL,
    Town nvarchar(50) NOT NULL,
    JoinedOn date NOT NULL
);

CREATE TABLE dbo.Products
(
    ProductId int NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    Name nvarchar(50) NOT NULL CONSTRAINT UQ_Products_Name UNIQUE,
    TwoHourPrice decimal(8, 2) NOT NULL,
    DayPrice decimal(8, 2) NOT NULL,
    WeekPrice decimal(8, 2) NOT NULL,
    Deposit decimal(8, 2) NOT NULL
);

CREATE TABLE dbo.Orders
(
    OrderId int NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
    CustomerId int NOT NULL CONSTRAINT FK_Orders_Customers REFERENCES dbo.Customers (CustomerId),
    ProductId int NOT NULL CONSTRAINT FK_Orders_Products REFERENCES dbo.Products (ProductId),
    Station nvarchar(50) NOT NULL,
    StartsOn date NOT NULL,
    Duration nvarchar(20) NOT NULL CONSTRAINT CK_Orders_Duration CHECK (Duration IN (N'2 hours', N'Full day', N'Week')),
    Price decimal(8, 2) NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT CK_Orders_Status CHECK (Status IN (N'Completed', N'Cancelled'))
);

CREATE INDEX IX_Orders_CustomerId ON dbo.Orders (CustomerId);

CREATE TABLE dbo.Tickets
(
    TicketId int NOT NULL CONSTRAINT PK_Tickets PRIMARY KEY,
    CustomerId int NOT NULL CONSTRAINT FK_Tickets_Customers REFERENCES dbo.Customers (CustomerId),
    OpenedOn date NOT NULL,
    Status nvarchar(20) NOT NULL CONSTRAINT CK_Tickets_Status CHECK (Status IN (N'Open', N'Waiting', N'Closed')),
    Category nvarchar(30) NOT NULL,
    Subject nvarchar(300) NOT NULL
);

CREATE INDEX IX_Tickets_Status ON dbo.Tickets (Status);
