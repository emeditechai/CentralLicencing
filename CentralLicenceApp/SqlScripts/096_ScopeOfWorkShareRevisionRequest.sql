-- ============================================================
-- 096 – Client Scope of Work: client can send the agreement back for revision
-- (instead of signing). Adds the request fields and the 'RevisionRequested' status. Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.ScopeOfWorkShare', 'RevisionRequestedAt') IS NULL
    ALTER TABLE dbo.ScopeOfWorkShare ADD RevisionRequestedAt DATETIME NULL;
GO
IF COL_LENGTH('dbo.ScopeOfWorkShare', 'RevisionRequestedBy') IS NULL
    ALTER TABLE dbo.ScopeOfWorkShare ADD RevisionRequestedBy NVARCHAR(200) NULL;
GO
IF COL_LENGTH('dbo.ScopeOfWorkShare', 'RevisionComments') IS NULL
    ALTER TABLE dbo.ScopeOfWorkShare ADD RevisionComments NVARCHAR(2000) NULL;
GO

-- Allow the new status.
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE name = N'CK_SOWShare_Status' AND definition NOT LIKE N'%RevisionRequested%')
    ALTER TABLE dbo.ScopeOfWorkShare DROP CONSTRAINT CK_SOWShare_Status;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_SOWShare_Status')
    ALTER TABLE dbo.ScopeOfWorkShare ADD CONSTRAINT CK_SOWShare_Status
        CHECK (Status IN (N'Sent', N'Viewed', N'Signed', N'Revoked', N'RevisionRequested'));
GO
