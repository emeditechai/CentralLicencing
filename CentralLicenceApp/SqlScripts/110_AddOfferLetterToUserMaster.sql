-- ============================================================
-- 110 – User Master: optional link to the person's offer / appointment letter (script 108).
-- A letter belongs to one user at most. Deleting an unsent letter clears the link. Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.UserMaster', 'OfferLetterId') IS NULL
    ALTER TABLE dbo.UserMaster ADD OfferLetterId INT NULL;
GO

IF OBJECT_ID('dbo.OfferLetter') IS NOT NULL AND OBJECT_ID('dbo.FK_UserMaster_OfferLetter') IS NULL
    ALTER TABLE dbo.UserMaster
        ADD CONSTRAINT FK_UserMaster_OfferLetter FOREIGN KEY (OfferLetterId) REFERENCES dbo.OfferLetter(Id) ON DELETE SET NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_UserMaster_OfferLetterId' AND object_id = OBJECT_ID('dbo.UserMaster'))
    CREATE UNIQUE INDEX UX_UserMaster_OfferLetterId ON dbo.UserMaster(OfferLetterId) WHERE OfferLetterId IS NOT NULL;
GO
