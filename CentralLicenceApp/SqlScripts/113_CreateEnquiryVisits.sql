-- ============================================================
-- 113 – Client Enquiry › physical visits to the client
--       Who was met, purpose, outcome and notes; a visit can complete a follow-up and plan the next one.
-- Needs 086. Idempotent: safe to run more than once.
-- ============================================================

IF OBJECT_ID('dbo.EnquiryVisitLog', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.EnquiryVisitLog
    (
        Id               INT            NOT NULL IDENTITY(1,1) CONSTRAINT PK_EnquiryVisitLog PRIMARY KEY,
        EnquiryId        INT            NOT NULL CONSTRAINT FK_EnquiryVisitLog_Enquiry REFERENCES dbo.Enquiry(Id) ON DELETE CASCADE,
        FollowUpId       INT            NULL,                -- the follow-up this visit completed
        VisitedAt        DATETIME       NOT NULL,            -- when the visit started
        DurationMinutes  INT            NOT NULL CONSTRAINT CK_EnquiryVisitLog_Duration CHECK (DurationMinutes BETWEEN 1 AND 720),
        Location         NVARCHAR(300)  NULL,
        Purpose          NVARCHAR(50)   NOT NULL,
        Outcome          NVARCHAR(50)   NOT NULL,
        MetClient        BIT            NOT NULL,            -- 0 when the client was not available
        OthersMet        NVARCHAR(300)  NULL,                -- people met who are not saved as contacts
        Notes            NVARCHAR(2000) NOT NULL,
        VisitedByUserId  INT            NOT NULL CONSTRAINT FK_EnquiryVisitLog_User REFERENCES dbo.UserMaster(Id),
        CreatedAt        DATETIME       NOT NULL CONSTRAINT DF_EnquiryVisitLog_At DEFAULT (GETDATE())
    );
    CREATE INDEX IX_EnquiryVisitLog_Enquiry ON dbo.EnquiryVisitLog(EnquiryId, VisitedAt DESC);
    CREATE INDEX IX_EnquiryVisitLog_User ON dbo.EnquiryVisitLog(VisitedByUserId, VisitedAt);
END
GO

-- The client's contacts who were met.
IF OBJECT_ID('dbo.EnquiryVisitContact', 'U') IS NULL
    CREATE TABLE dbo.EnquiryVisitContact
    (
        VisitId    INT NOT NULL CONSTRAINT FK_EnquiryVisitContact_Visit REFERENCES dbo.EnquiryVisitLog(Id) ON DELETE CASCADE,
        ContactId  INT NOT NULL CONSTRAINT FK_EnquiryVisitContact_Contact REFERENCES dbo.EnquiryClientContact(Id),
        CONSTRAINT PK_EnquiryVisitContact PRIMARY KEY (VisitId, ContactId)
    );
GO
