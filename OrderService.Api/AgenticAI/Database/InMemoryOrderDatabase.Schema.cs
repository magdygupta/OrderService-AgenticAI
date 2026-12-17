namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase
{
    private void InitializeSchemaAndSeedData()
    {
        var outlookEmail = "supervisor@outlook.com";
        var gmailEmail = "officer@gmail.com";
        var outlookHash = _passwordHasher.HashPassword(outlookEmail, "Work@1234");
        var gmailHash = _passwordHasher.HashPassword(gmailEmail, "Work@1234");

        using var cmd = _keepAliveConnection.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS Suppliers ( -- @expose: Vendor master data including supplier names, contacts, countries, and quality ratings
                SupplierId INTEGER PRIMARY KEY,
                Name TEXT NOT NULL,              -- @pii:words Registered vendor/supplier name
                ContactEmail TEXT NOT NULL,      -- @pii:email Vendor account manager email
                Country TEXT NOT NULL,           -- Country where supplier is headquartered
                Rating REAL NOT NULL             -- Vendor quality score from 1.0 to 5.0
            );

            CREATE TABLE IF NOT EXISTS Products ( -- @expose: Product catalog with unit prices, categories, fragility flags, and supplier links
                ProductId INTEGER PRIMARY KEY,
                Name TEXT NOT NULL,             -- Product display title (non-PII catalog item)
                SkuCode TEXT NOT NULL,          -- @pii:partial(3,0) Internal supplier SKU identifier
                Category TEXT NOT NULL,         -- Product line: 'Electronics', 'Homeware', or 'Industrial'
                UnitPrice REAL NOT NULL,        -- Base list price in USD before discount
                IsFragile INTEGER NOT NULL,     -- 1 = fragile item requiring special handling, 0 = standard
                SupplierId INTEGER NOT NULL,    -- Foreign key referencing Suppliers(SupplierId)
                FOREIGN KEY (SupplierId) REFERENCES Suppliers(SupplierId)
            );

            CREATE TABLE IF NOT EXISTS Customers ( -- @expose: Customer profiles with contact details, cities, and loyalty tiers
                CustomerId INTEGER PRIMARY KEY,
                FullName TEXT NOT NULL,          -- @pii:words Customer full name
                Email TEXT NOT NULL,             -- @pii:email Customer email address
                Phone TEXT NOT NULL,             -- @pii:partial(0,4) Customer mobile number
                City TEXT NOT NULL,              -- @pii:partial(2,0) Customer city
                Tier TEXT NOT NULL,              -- Loyalty tier: 'Standard', 'Gold', or 'VIP'
                IsFlagged INTEGER NOT NULL DEFAULT 0 -- 1 = fraud/risk watch flag, 0 = normal
            );

            CREATE TABLE IF NOT EXISTS Orders ( -- @expose: Customer order headers with order dates, shipping addresses, and fulfillment statuses
                OrderId TEXT PRIMARY KEY,       -- Unique order code formatted as 'ORD-XXXX'
                CustomerId INTEGER NOT NULL,    -- Foreign key referencing Customers(CustomerId)
                OrderDate TEXT NOT NULL,        -- ISO-8601 order date (YYYY-MM-DD)
                ShippingAddress TEXT NOT NULL,  -- @pii:redact(ADDRESS) Street delivery address
                Status TEXT NOT NULL,           -- Status: 'Processing', 'Shipped', 'Delivered', 'Delayed', or 'Refunded'
                FOREIGN KEY (CustomerId) REFERENCES Customers(CustomerId)
            );

            CREATE TABLE IF NOT EXISTS OrderItems ( -- @expose: Order line items linking Orders and Products with quantities and discounts
                OrderItemId INTEGER PRIMARY KEY,
                OrderId TEXT NOT NULL,          -- Foreign key referencing Orders(OrderId)
                ProductId INTEGER NOT NULL,     -- Foreign key referencing Products(ProductId)
                Quantity INTEGER NOT NULL,      -- Number of units purchased
                DiscountPercent REAL NOT NULL,  -- Discount percentage (0 to 100); net = UnitPrice * Quantity * (1 - DiscountPercent / 100.0)
                GiftNote TEXT,                  -- @pii:redact(NOTE) Optional personal gift message
                FOREIGN KEY (OrderId) REFERENCES Orders(OrderId),
                FOREIGN KEY (ProductId) REFERENCES Products(ProductId)
            );

            CREATE TABLE IF NOT EXISTS Tenants ( -- @expose: Commercial and residential property tenants with lease dates and annual rent breakdown
                TenantId TEXT PRIMARY KEY,          -- Unique tenant identifier (e.g., 5-106-11-2)
                TenantName TEXT NOT NULL,           -- Legal name of the tenant company or individual
                EmailId TEXT,                       -- @pii:email Primary contact email address of the tenant
                LeaseStart TEXT NOT NULL,           -- Lease commencement date (YYYY-MM-DD)
                LeaseEnd TEXT,                      -- Lease expiration date (YYYY-MM-DD); NULL if open-ended
                IndexationDate TEXT,                -- Next scheduled rent indexation date (YYYY-MM-DD)
                AnnualRent REAL NOT NULL,           -- Base annual rent amount in DKK
                CommonCost REAL NOT NULL,           -- Annual common area maintenance contribution in DKK
                Heating REAL NOT NULL               -- Annual advance heating contribution in DKK; total_annual = AnnualRent + CommonCost + Heating
            );

            CREATE TABLE IF NOT EXISTS TenantDocumentDetails ( -- @expose: Metadata and file locations for tenant lease contracts, indexation notices, and rent invoices
                DocumentId TEXT PRIMARY KEY,        -- Unique document identifier (e.g., DOC-0001)
                TenantId TEXT NOT NULL,             -- Foreign key referencing Tenants(TenantId)
                DocumentName TEXT NOT NULL,         -- Human-readable display title of the document
                DocumentType TEXT NOT NULL,         -- Category of document: LeaseContract, Indexation, or RentInvoice
                FtpPath TEXT NOT NULL,              -- Storage directory path where the document file resides
                DocumentUniqueName TEXT NOT NULL,   -- Exact PDF filename on disk or FTP
                Period TEXT NOT NULL,               -- Effective date or billing period of the document (YYYY-MM-DD)
                FOREIGN KEY (TenantId) REFERENCES Tenants(TenantId)
            );

            -- Internal Governance, Identity & Audit Tables (No @expose marker -> completely hidden from AI SQL tools)
            CREATE TABLE IF NOT EXISTS Users (
                UserId INTEGER PRIMARY KEY AUTOINCREMENT,
                Email TEXT NOT NULL UNIQUE,
                FullName TEXT NOT NULL,
                PasswordHash TEXT NOT NULL,
                IsActive INTEGER NOT NULL DEFAULT 1
            );

            CREATE TABLE IF NOT EXISTS UserRoles (
                Email TEXT PRIMARY KEY,
                Role TEXT NOT NULL,
                DailyApprovalLimit REAL NOT NULL,
                IsActive INTEGER NOT NULL DEFAULT 1
            );

            CREATE TABLE IF NOT EXISTS PolicyRules (
                RuleCode TEXT PRIMARY KEY,
                TargetToolName TEXT NOT NULL,
                Priority INTEGER NOT NULL,
                ConditionExpression TEXT NOT NULL,
                Outcome TEXT NOT NULL,
                ApproverRole TEXT NOT NULL,
                PolicySummary TEXT NOT NULL,
                IsActive INTEGER NOT NULL DEFAULT 1
            );

            CREATE TABLE IF NOT EXISTS AuditLogs (
                LogId INTEGER PRIMARY KEY AUTOINCREMENT,
                TimestampUtc TEXT NOT NULL,
                OperatorEmail TEXT NOT NULL,
                OperatorRole TEXT NOT NULL,
                EventType TEXT NOT NULL,
                TargetEntity TEXT NOT NULL,
                Outcome TEXT NOT NULL,
                Details TEXT NOT NULL
            );

            INSERT OR IGNORE INTO Users (Email, FullName, PasswordHash, IsActive) VALUES
                (@outlookEmail, 'Mangal Deep Gupta (Supervisor)', @outlookHash, 1),
                (@gmailEmail, 'Mangal Deep Gupta (Compliance)', @gmailHash, 1);

            INSERT OR IGNORE INTO UserRoles (Email, Role, DailyApprovalLimit, IsActive) VALUES
                (@outlookEmail, 'Supervisor', 1000.00, 1),
                (@gmailEmail, 'ComplianceOfficer', 5000.00, 1);

            INSERT OR IGNORE INTO Suppliers VALUES
                (1, 'Nordic Glassworks', 'ops@nordicglass.se', 'Sweden', 4.8),
                (2, 'Bharat Electronics Mfg', 'accounts@bharatelec.in', 'India', 4.5),
                (3, 'Kyoto Precision Optics', 'support@kyotooptics.jp', 'Japan', 4.9);

            INSERT OR IGNORE INTO Products VALUES
                (101, 'Crystal Decanter Set', 'NGW-DEC-101', 'Homeware', 450.00, 1, 1),
                (102, '4K OLED Studio Monitor', 'KPO-MON-102', 'Electronics', 899.00, 1, 3),
                (103, 'Mechanical Keyboard Pro', 'BEM-KEY-103', 'Electronics', 149.99, 0, 2),
                (104, 'Borosilicate Lab Flask Kit', 'NGW-LAB-104', 'Industrial', 320.00, 1, 1),
                (105, 'USB-C Docking Station', 'BEM-DOC-105', 'Electronics', 180.00, 0, 2);

            INSERT OR IGNORE INTO Customers VALUES
                (1, 'Aarav Sharma', 'aarav.sharma@example.com', '+91-9811001122', 'Noida', 'Gold', 0),
                (2, 'Priya Verma', 'priya.verma@example.com', '+91-9822003344', 'Delhi', 'VIP', 0),
                (3, 'Rohan Mehta', 'rohan.mehta@example.com', '+91-9833005566', 'Mumbai', 'Standard', 0),
                (4, 'Ananya Iyer', 'ananya.iyer@example.com', '+91-9844007788', 'Delhi', 'VIP', 1);

            INSERT OR IGNORE INTO Orders VALUES
                ('ORD-1001', 1, '2026-12-08', 'B-42 Sector 62, Noida', 'Delivered'),
                ('ORD-1002', 2, '2026-12-10', '14 Jor Bagh, New Delhi', 'Delayed'),
                ('ORD-1003', 3, '2026-12-13', '702 Marine Drive, Mumbai', 'Processing'),
                ('ORD-1004', 4, '2026-12-05', '88 Hauz Khas Enclave, New Delhi', 'Delivered'),
                ('ORD-1005', 2, '2026-11-28', '14 Jor Bagh, New Delhi', 'Delivered');

            INSERT OR IGNORE INTO OrderItems VALUES
                (1, 'ORD-1001', 103, 1, 0.0, NULL),
                (2, 'ORD-1002', 102, 1, 0.0, 'Handle with extreme care - Priya'),
                (3, 'ORD-1002', 101, 2, 10.0, 'Anniversary gift for Verma family'),
                (4, 'ORD-1003', 105, 1, 5.0, NULL),
                (5, 'ORD-1004', 104, 3, 0.0, 'Lab delivery to Dr. Iyer'),
                (6, 'ORD-1004', 103, 2, 0.0, NULL),
                (7, 'ORD-1005', 101, 1, 0.0, NULL);
                           

            INSERT OR IGNORE INTO Tenants (
                TenantId, TenantName, EmailId, LeaseStart, LeaseEnd, IndexationDate, AnnualRent, CommonCost, Heating
            ) VALUES
                ('5-106-11-2',  'Tenant 1',     'contact@example.com',                                    '2015-03-15', NULL, '2027-04-01',  633627.65,  99174.00, 42770.00),
                ('5-107-609-6', 'Tenant 2',  'contact1@example.com',                                '2025-06-25', NULL, '2027-01-01',  116565.00,      0.00,   400.00),
                ('5-108-302-8', 'Tenant 3',             'contact2@example.com',                                 '2024-01-01', NULL, '2027-01-01',  106800.00,      0.00,     0.00),
                ('5-302-G02-2', 'Tenant 4',          'contact3@example.com', '2025-09-01', NULL, '2027-01-01', 1216524.49, 120046.24, 59006.00);

            INSERT OR IGNORE INTO TenantDocumentDetails (
                DocumentId, TenantId, DocumentName, DocumentType, FtpPath, DocumentUniqueName, Period
            ) VALUES
                -- Tenant 5-106-11-2 (SOS ejendomme 3 ApS)
                ('DOC-0001', '5-106-11-2',  'Lease Contract (2015)',       'LeaseContract', 'd://documents/lease/5-106-11-2/',  '20130521112716318.pdf',                                    '2015-03-15'),
                ('DOC-0002', '5-106-11-2',  'Indexation Notice Apr 2026',  'Indexation',    'd://documents/lease/5-106-11-2/',  '5-106-11-2_Indexation_4_2026.pdf',                         '2026-04-01'),
                ('DOC-0003', '5-106-11-2',  'Rent Invoice Apr 2026',       'RentInvoice',   'd://documents/lease/5-106-11-2/',  '69b8886819575b4f92fd632c_Invoice_5-106-11-2_Apr_2026.pdf', '2026-04-01'),
                ('DOC-0004', '5-106-11-2',  'Rent Invoice Jul 2026',       'RentInvoice',   'd://documents/lease/5-106-11-2/',  '6a3467196334298e6a7bb44f_Invoice_5-106-11-2_Jul_2026.pdf', '2026-07-01'),
                ('DOC-0005', '5-106-11-2',  'Rent Invoice Oct 2026',       'RentInvoice',   'd://documents/lease/5-106-11-2/',  '6ab1a5df326e2ed05be77216_Invoice_5-106-11-2_Oct_2026.pdf', '2026-10-01'),

                -- Tenant 5-107-609-6 (Konstantinos Kalodimos)
                ('DOC-0006', '5-107-609-6', 'Lease Contract (2025)',       'LeaseContract', 'd://documents/lease/5-107-609-6/', '5-107-609-6_Lease_2025-06-25085518.pdf',                   '2025-06-25'),
                ('DOC-0007', '5-107-609-6', 'Indexation Notice Jan 2026',  'Indexation',    'd://documents/lease/5-107-609-6/', '5-107-609-6_Indexation_1_2026.pdf',                        '2026-01-01'),
                ('DOC-0008', '5-107-609-6', 'Rent Invoice Jan 2026',       'RentInvoice',   'd://documents/lease/5-107-609-6/', 'Invoice_5-107-609-6_Jan_2026.pdf',                         '2026-01-01'),
                ('DOC-0009', '5-107-609-6', 'Rent Invoice Feb 2026',       'RentInvoice',   'd://documents/lease/5-107-609-6/', 'Invoice_5-107-609-6_Feb_2026.pdf',                         '2026-02-01'),
                ('DOC-0010', '5-107-609-6', 'Rent Invoice Mar 2026',       'RentInvoice', 'd://documents/lease/5-107-609-6/', 'Invoice_5-107-609-6_Mar_2026.pdf', '2026-03-01'),

                -- Tenant 5-108-302-8 (Ines Soares)
                ('DOC-0011', '5-108-302-8', 'Lease Contract (2024)',       'LeaseContract', 'd://documents/lease/5-108-302-8/', '5-108-302-8.pdf',                                          '2024-01-01'),
                ('DOC-0012', '5-108-302-8', 'Indexation Notice Jan 2026',  'Indexation',    'd://documents/lease/5-108-302-8/', '5-108-302-8_Indexation_1_2026.pdf',                        '2026-01-01'),
                ('DOC-0013', '5-108-302-8', 'Rent Invoice Jan 2026',       'RentInvoice',   'd://documents/lease/5-108-302-8/', 'Invoice_5-108-302-8_Jan_2026.pdf',                         '2026-01-01'),
                ('DOC-0014', '5-108-302-8', 'Rent Invoice Feb 2026',       'RentInvoice',   'd://documents/lease/5-108-302-8/', 'Invoice_5-108-302-8_Feb_2026.pdf',                         '2026-02-01'),
                ('DOC-0015', '5-108-302-8', 'Rent Invoice Mar 2026',       'RentInvoice',   'd://documents/lease/5-108-302-8/', 'Invoice_5-108-302-8_Mar_2026.pdf',                         '2026-03-01'),

                -- Tenant 5-302-G02-2 (Drømmeland A/S)
                ('DOC-0016', '5-302-G02-2', 'Lease Contract (2025)',       'LeaseContract', 'd://documents/lease/5-302-G02-2/', '5-302-G02-2_leasecontract20250626034323094400.pdf',         '2025-09-01'),
                ('DOC-0017', '5-302-G02-2', 'Indexation Notice Jan 2026',  'Indexation',    'd://documents/lease/5-302-G02-2/', '5-302-G02-2_Indexation_Letter.pdf',                        '2026-01-01'),
                ('DOC-0018', '5-302-G02-2', 'Rent Invoice Apr 2026',       'RentInvoice',   'd://documents/lease/5-302-G02-2/', '69b8892519575b4f92fd63b6_Invoice_5-302-G02-2_Apr_2026.pdf','2026-04-01'),
                ('DOC-0019', '5-302-G02-2', 'Rent Invoice Jul 2026',       'RentInvoice',   'd://documents/lease/5-302-G02-2/', '6a34677e6334298e6a7bb4b8_Invoice_5-302-G02-2_Jul_2026.pdf','2026-07-01'),
                ('DOC-0020', '5-302-G02-2', 'Rent Invoice Oct 2026',      'RentInvoice', 'd://documents/lease/5-302-G02-2/', '6ab1a650326e2ed05be7727c_Invoice_5-302-G02-2_Oct_2026.pdf', '2026-10-01');

            INSERT OR IGNORE INTO PolicyRules VALUES
                ('POL-001', 'execute_refund', 1, 'Order.Status == "Refunded"', 'AutoBlock', 'System', 'Order has already been refunded.', 1),
                ('POL-002', 'execute_refund', 2, 'Args.amount > Order.CalculatedTotal', 'AutoBlock', 'System', 'Requested refund exceeds original paid order total.', 1),
                ('POL-003', 'execute_refund', 3, 'Customer.IsAccountFlagged == true', 'RequireApproval', 'FraudTeam', 'Customer account is flagged for risk review; Fraud Team approval required.', 1),
                ('POL-004', 'execute_refund', 4, 'Args.amount > 5000', 'AutoBlock', 'ComplianceOfficer', 'Single-order refunds exceeding $5,000 are blocked from automated processing.', 1),
                ('POL-005', 'execute_refund', 5, 'Order.HasFragileItems == true && Args.amount > 250', 'RequireApproval', 'Supervisor', 'Orders with fragile items over $250 require Supervisor inspection sign-off.', 1),
                ('POL-006', 'execute_refund', 6, 'Customer.Tier == "Standard" && Args.amount > 100', 'RequireApproval', 'Supervisor', 'Standard-tier refunds exceeding $100 require Supervisor approval.', 1),
                ('POL-007', 'execute_refund', 7, 'Customer.Tier == "VIP" && Order.Categories contains "Electronics" && Args.amount > 1000', 'RequireApproval', 'FinanceDirector', 'VIP Electronics refunds over $1,000 require Finance Director sign-off.', 1);
            """;

        cmd.Parameters.AddWithValue("@outlookEmail", outlookEmail);
        cmd.Parameters.AddWithValue("@outlookHash", outlookHash);
        cmd.Parameters.AddWithValue("@gmailEmail", gmailEmail);
        cmd.Parameters.AddWithValue("@gmailHash", gmailHash);
        cmd.ExecuteNonQuery();
    }
}
