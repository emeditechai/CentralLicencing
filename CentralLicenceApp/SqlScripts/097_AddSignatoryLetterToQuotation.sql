-- ============================================================
-- 097 – Quotation › link to an Authorized Signatory Letter (optional, no client signing). Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.Quotation', 'AuthorizedSignatoryLetterId') IS NULL
    ALTER TABLE dbo.Quotation ADD AuthorizedSignatoryLetterId INT NULL;
GO

IF OBJECT_ID('dbo.AuthorizedSignatoryLetter', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Quotation_AuthorizedSignatoryLetter')
    ALTER TABLE dbo.Quotation
        ADD CONSTRAINT FK_Quotation_AuthorizedSignatoryLetter FOREIGN KEY (AuthorizedSignatoryLetterId) REFERENCES dbo.AuthorizedSignatoryLetter(Id);
GO
