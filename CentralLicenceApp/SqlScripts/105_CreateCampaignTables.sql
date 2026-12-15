-- ============================================================
-- 105 – Business Unit › Campaign: templates, campaigns (send now / scheduled, Email / WhatsApp / Both),
-- per-recipient delivery log, and opt-outs. Menu: Administrator (View/Create/Edit/Delete). Idempotent.
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'CampaignTemplate')
BEGIN
    CREATE TABLE dbo.CampaignTemplate
    (
        Id         INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        Name       NVARCHAR(150)  NOT NULL,
        Subject    NVARCHAR(200)  NULL,
        BodyHtml   NVARCHAR(MAX)  NOT NULL,
        ImagePath  NVARCHAR(500)  NULL,
        IsActive   BIT            NOT NULL CONSTRAINT DF_CampaignTemplate_IsActive DEFAULT(1),
        CreatedBy  INT            NULL,
        CreatedAt  DATETIME       NOT NULL CONSTRAINT DF_CampaignTemplate_CreatedAt DEFAULT(GETDATE()),
        UpdatedBy  INT            NULL,
        UpdatedAt  DATETIME       NULL,
        CONSTRAINT UQ_CampaignTemplate_Name UNIQUE (Name)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'Campaign')
BEGIN
    CREATE TABLE dbo.Campaign
    (
        Id              INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        Name            NVARCHAR(150)  NOT NULL,
        TemplateId      INT            NULL,
        Subject         NVARCHAR(200)  NULL,
        BodyHtml        NVARCHAR(MAX)  NOT NULL,           -- frozen when submitted
        ImagePath       NVARCHAR(500)  NULL,               -- own copy of the image
        Channel         NVARCHAR(20)   NOT NULL,           -- Email | WhatsApp | Both
        Audience        NVARCHAR(20)   NOT NULL,           -- EnquiryClients | Users
        SelectionMode   NVARCHAR(20)   NOT NULL,           -- All | Selected
        Status          NVARCHAR(20)   NOT NULL,           -- Queued | Scheduled | Sending | Sent | Failed | Cancelled
        ScheduledAt     DATETIME       NULL,
        StartedAt       DATETIME       NULL,
        CompletedAt     DATETIME       NULL,
        BaseUrl         NVARCHAR(300)  NULL,               -- app address for unsubscribe links (no request in the background sender)
        TotalRecipients INT            NOT NULL CONSTRAINT DF_Campaign_Total DEFAULT(0),
        CreatedBy       INT            NULL,
        CreatedByName   NVARCHAR(200)  NULL,
        CreatedAt       DATETIME       NOT NULL CONSTRAINT DF_Campaign_CreatedAt DEFAULT(GETDATE()),
        CancelledBy     INT            NULL,
        CancelledAt     DATETIME       NULL,
        CONSTRAINT FK_Campaign_Template FOREIGN KEY (TemplateId) REFERENCES dbo.CampaignTemplate(Id),
        CONSTRAINT CK_Campaign_Channel CHECK (Channel IN (N'Email', N'WhatsApp', N'Both')),
        CONSTRAINT CK_Campaign_Audience CHECK (Audience IN (N'EnquiryClients', N'Users')),
        CONSTRAINT CK_Campaign_Status CHECK (Status IN (N'Queued', N'Scheduled', N'Sending', N'Sent', N'Failed', N'Cancelled'))
    );
    CREATE INDEX IX_Campaign_Due ON dbo.Campaign(Status, ScheduledAt);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'CampaignRecipient')
BEGIN
    CREATE TABLE dbo.CampaignRecipient
    (
        Id             BIGINT         NOT NULL IDENTITY(1,1) PRIMARY KEY,
        CampaignId     INT            NOT NULL,
        RecipientType  NVARCHAR(20)   NOT NULL,           -- EnquiryContact | User
        RefId          INT            NOT NULL,
        Name           NVARCHAR(200)  NULL,
        Company        NVARCHAR(200)  NULL,
        Email          NVARCHAR(256)  NULL,
        Mobile         NVARCHAR(30)   NULL,
        EmailStatus    NVARCHAR(20)   NOT NULL,           -- Pending | Sent | Failed | Skipped | NotApplicable
        WhatsAppStatus NVARCHAR(20)   NOT NULL,
        Error          NVARCHAR(1000) NULL,
        SentAt         DATETIME       NULL,
        CONSTRAINT FK_CampaignRecipient_Campaign FOREIGN KEY (CampaignId) REFERENCES dbo.Campaign(Id) ON DELETE CASCADE
    );
    CREATE INDEX IX_CampaignRecipient_Campaign ON dbo.CampaignRecipient(CampaignId);
END
GO

-- People who unsubscribed (per channel); never sent to again.
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'CampaignOptOut')
BEGIN
    CREATE TABLE dbo.CampaignOptOut
    (
        Id        INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        Channel   NVARCHAR(20)   NOT NULL,                -- Email | WhatsApp
        Address   NVARCHAR(256)  NOT NULL,                -- lower-case email, or mobile digits
        CampaignId INT           NULL,
        CreatedAt DATETIME       NOT NULL CONSTRAINT DF_CampaignOptOut_CreatedAt DEFAULT(GETDATE()),
        CONSTRAINT UQ_CampaignOptOut UNIQUE (Channel, Address)
    );
END
GO

IF OBJECT_ID('MenuMaster') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'Campaign')
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL)
BEGIN
    DECLARE @Bu INT = (SELECT TOP 1 Id FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL);
    DECLARE @Sort INT = ISNULL((SELECT MAX(SortOrder) FROM MenuMaster WHERE ParentId = @Bu), 0) + 1;
    INSERT INTO MenuMaster (ParentId, MenuName, MenuType, ControllerName, ActionName, IconClass, SortOrder, IsActive)
        VALUES (@Bu, N'Campaign', N'Link', N'Campaign', N'Index', N'bi bi-megaphone', @Sort, 1);
    DECLARE @M INT = SCOPE_IDENTITY();

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @M, Id FROM PermissionMaster WHERE PermissionKey IN (N'View', N'Create', N'Edit', N'Delete');

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @M, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName = N'Administrator' AND p.PermissionKey IN (N'View', N'Create', N'Edit', N'Delete');
END
GO
