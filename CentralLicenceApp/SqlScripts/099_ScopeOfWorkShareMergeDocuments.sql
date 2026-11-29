-- ============================================================
-- 099 – Client Scope of Work link can merge more documents into one signing document:
--       [Quotation] → Scope of Work → [Authorized Signatory Letter] → client acceptance.
--       Merged parts are frozen at send time (JSON snapshots). Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.ScopeOfWorkShare', 'IncludeQuotation') IS NULL
    ALTER TABLE dbo.ScopeOfWorkShare ADD IncludeQuotation BIT NOT NULL CONSTRAINT DF_SOWShare_IncludeQuotation DEFAULT(0);
GO
IF COL_LENGTH('dbo.ScopeOfWorkShare', 'IncludeLetter') IS NULL
    ALTER TABLE dbo.ScopeOfWorkShare ADD IncludeLetter BIT NOT NULL CONSTRAINT DF_SOWShare_IncludeLetter DEFAULT(0);
GO
IF COL_LENGTH('dbo.ScopeOfWorkShare', 'QuotationSnapshotJson') IS NULL
    ALTER TABLE dbo.ScopeOfWorkShare ADD QuotationSnapshotJson NVARCHAR(MAX) NULL;
GO
IF COL_LENGTH('dbo.ScopeOfWorkShare', 'LetterSnapshotJson') IS NULL
    ALTER TABLE dbo.ScopeOfWorkShare ADD LetterSnapshotJson NVARCHAR(MAX) NULL;
GO
