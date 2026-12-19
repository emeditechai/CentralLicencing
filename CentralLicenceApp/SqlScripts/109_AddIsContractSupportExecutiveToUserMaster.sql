-- ============================================================
-- 109 – User Master: "Is Contract Support Executive" flag. Existing users start as No. Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.UserMaster', 'IsContractSupportExecutive') IS NULL
    ALTER TABLE dbo.UserMaster ADD IsContractSupportExecutive BIT NOT NULL CONSTRAINT DF_UserMaster_IsContractSupportExecutive DEFAULT(0);
GO
