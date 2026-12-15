-- ============================================================
-- 104 – Daily Task Log › optional Client (Enquiry Client) on a task + list filter. Idempotent; no data changed.
-- ============================================================
IF COL_LENGTH('dbo.DailyTaskLog', 'EnquiryClientId') IS NULL
    ALTER TABLE dbo.DailyTaskLog ADD EnquiryClientId INT NULL;
GO
IF OBJECT_ID('dbo.EnquiryClient', 'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_DailyTaskLog_EnquiryClient')
    ALTER TABLE dbo.DailyTaskLog
        ADD CONSTRAINT FK_DailyTaskLog_EnquiryClient FOREIGN KEY (EnquiryClientId) REFERENCES dbo.EnquiryClient(Id);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DailyTaskLog_EnquiryClientId' AND object_id = OBJECT_ID('dbo.DailyTaskLog'))
    CREATE INDEX IX_DailyTaskLog_EnquiryClientId ON dbo.DailyTaskLog(EnquiryClientId) WHERE EnquiryClientId IS NOT NULL;
GO
