-- ============================================================
-- 098 – A Scope of Work belongs to ONE quotation (Authorized Signatory Letters stay reusable).
-- Adds a filtered unique index on Quotation.ScopeOfWorkId, but ONLY when no agreement is
-- already linked to more than one quotation; otherwise it leaves data untouched and prints
-- the duplicates (the app also enforces the rule and flags them for manual fixing). Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.Quotation', 'ScopeOfWorkId') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Quotation_ScopeOfWorkId' AND object_id = OBJECT_ID('dbo.Quotation'))
BEGIN
    IF EXISTS (SELECT ScopeOfWorkId FROM dbo.Quotation WHERE ScopeOfWorkId IS NOT NULL GROUP BY ScopeOfWorkId HAVING COUNT(*) > 1)
    BEGIN
        DECLARE @dups NVARCHAR(2000) = (
            SELECT STRING_AGG(CAST(ScopeOfWorkId AS NVARCHAR(20)), N', ')
            FROM (SELECT ScopeOfWorkId FROM dbo.Quotation WHERE ScopeOfWorkId IS NOT NULL GROUP BY ScopeOfWorkId HAVING COUNT(*) > 1) d);
        PRINT N'098: unique index NOT created – scope of work id(s) linked to more than one quotation: ' + @dups
            + N'. Unlink the extra quotations, then restart the app (or re-run this script).';
    END
    ELSE
    BEGIN
        -- Replaces the plain index from 094.
        IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Quotation_ScopeOfWorkId' AND object_id = OBJECT_ID('dbo.Quotation'))
            DROP INDEX IX_Quotation_ScopeOfWorkId ON dbo.Quotation;
        CREATE UNIQUE INDEX UX_Quotation_ScopeOfWorkId ON dbo.Quotation(ScopeOfWorkId) WHERE ScopeOfWorkId IS NOT NULL;
    END
END
GO
