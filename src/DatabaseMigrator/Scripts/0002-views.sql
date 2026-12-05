-- The only objects that Data API builder can read. They leave out contact details.
-- Both schemas belong to dbo, so the views can read the tables without granting access to them.
CREATE SCHEMA reporting AUTHORIZATION dbo;
GO

CREATE VIEW reporting.Customers
AS
SELECT CustomerId, CONCAT(GivenName, N' ', FamilyName) AS Name, FamilyName, Town, JoinedOn
FROM dbo.Customers;
GO

CREATE VIEW reporting.Orders
AS
SELECT o.OrderId, o.CustomerId, CONCAT(c.GivenName, N' ', c.FamilyName) AS CustomerName, p.Name AS Bike,
    o.Station, o.StartsOn, o.Duration, o.Price, o.Status
FROM dbo.Orders AS o
JOIN dbo.Customers AS c ON c.CustomerId = o.CustomerId
JOIN dbo.Products AS p ON p.ProductId = o.ProductId;
GO

CREATE VIEW reporting.Tickets
AS
SELECT t.TicketId, t.CustomerId, CONCAT(c.GivenName, N' ', c.FamilyName) AS CustomerName, t.OpenedOn, t.Status,
    t.Category, t.Subject
FROM dbo.Tickets AS t
JOIN dbo.Customers AS c ON c.CustomerId = t.CustomerId;
GO

CREATE VIEW reporting.TicketSummary
AS
SELECT Status, COUNT(*) AS Tickets
FROM dbo.Tickets
GROUP BY Status;
GO
