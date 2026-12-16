-- ============================================================
-- 106 – Campaign › imported contact list (from Excel), reusable for future campaigns.
-- Mobile number (digits only) is unique. Adds 'ImportedContacts' as a campaign audience. Idempotent.
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'CampaignContact')
BEGIN
    CREATE TABLE dbo.CampaignContact
    (
        Id           INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        ContactName  NVARCHAR(150)  NOT NULL,
        Mobile       NVARCHAR(20)   NOT NULL,      -- digits only
        Email        NVARCHAR(256)  NULL,
        Address      NVARCHAR(500)  NULL,
        Pincode      NVARCHAR(10)   NULL,
        CompanyName  NVARCHAR(200)  NULL,
        IsActive     BIT            NOT NULL CONSTRAINT DF_CampaignContact_IsActive DEFAULT(1),
        CreatedBy    INT            NULL,
        CreatedAt    DATETIME       NOT NULL CONSTRAINT DF_CampaignContact_CreatedAt DEFAULT(GETDATE()),
        UpdatedBy    INT            NULL,
        UpdatedAt    DATETIME       NULL
    );
    CREATE UNIQUE INDEX UX_CampaignContact_Mobile ON dbo.CampaignContact(Mobile);
END
GO

-- Allow the new audience.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Campaign_Audience' AND definition NOT LIKE N'%ImportedContacts%')
    ALTER TABLE dbo.Campaign DROP CONSTRAINT CK_Campaign_Audience;
GO
IF OBJECT_ID('dbo.Campaign', 'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Campaign_Audience')
    ALTER TABLE dbo.Campaign ADD CONSTRAINT CK_Campaign_Audience CHECK (Audience IN (N'EnquiryClients', N'Users', N'ImportedContacts'));
GO
