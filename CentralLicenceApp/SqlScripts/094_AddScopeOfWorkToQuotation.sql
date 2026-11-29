-- ============================================================
-- 094 – Quotation › link to a Client Scope of Work Agreement (optional). Idempotent.
-- The agreement must belong to the quotation's client (checked in the app).
-- ============================================================

IF COL_LENGTH('dbo.Quotation', 'ScopeOfWorkId') IS NULL
    ALTER TABLE dbo.Quotation ADD ScopeOfWorkId INT NULL;
GO

IF OBJECT_ID('dbo.ClientScopeOfWork', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Quotation_ClientScopeOfWork')
    ALTER TABLE dbo.Quotation
        ADD CONSTRAINT FK_Quotation_ClientScopeOfWork FOREIGN KEY (ScopeOfWorkId) REFERENCES dbo.ClientScopeOfWork(Id);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Quotation_ScopeOfWorkId' AND object_id = OBJECT_ID('dbo.Quotation'))
    CREATE INDEX IX_Quotation_ScopeOfWorkId ON dbo.Quotation(ScopeOfWorkId) WHERE ScopeOfWorkId IS NOT NULL;
GO
