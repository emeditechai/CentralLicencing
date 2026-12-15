-- ============================================================
-- 103 – Party Master is created from an Enquiry Client (copy-from), one party per enquiry client (1:1).
-- Existing parties keep EnquiryClientId = NULL (created before this rule). Idempotent; no data changed.
-- ============================================================

IF COL_LENGTH('dbo.PartyMaster', 'EnquiryClientId') IS NULL
    ALTER TABLE dbo.PartyMaster ADD EnquiryClientId INT NULL;
GO

IF OBJECT_ID('dbo.EnquiryClient', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_PartyMaster_EnquiryClient')
    ALTER TABLE dbo.PartyMaster
        ADD CONSTRAINT FK_PartyMaster_EnquiryClient FOREIGN KEY (EnquiryClientId) REFERENCES dbo.EnquiryClient(Id);
GO

-- 1:1 – an enquiry client can be used by only one party.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_PartyMaster_EnquiryClientId' AND object_id = OBJECT_ID('dbo.PartyMaster'))
    CREATE UNIQUE INDEX UX_PartyMaster_EnquiryClientId ON dbo.PartyMaster(EnquiryClientId) WHERE EnquiryClientId IS NOT NULL;
GO
