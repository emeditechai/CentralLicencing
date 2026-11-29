-- ============================================================
-- 095 – Client Scope of Work: secure client link, OTP verification and e-signature.
-- One row per link sent to a client. The agreement text is frozen (snapshot + SHA-256)
-- at send time, so the client signs exactly what was sent. Idempotent.
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'ScopeOfWorkShare')
BEGIN
    CREATE TABLE dbo.ScopeOfWorkShare
    (
        Id                  INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        ScopeOfWorkId       INT            NOT NULL,
        QuotationId         INT            NULL,
        -- Link: only the SHA-256 of the token is stored; the token itself is only in the link.
        TokenHash           CHAR(64)       NOT NULL,
        Status              NVARCHAR(20)   NOT NULL CONSTRAINT DF_SOWShare_Status DEFAULT(N'Sent'),  -- Sent | Viewed | Signed | Revoked
        RecipientName       NVARCHAR(200)  NULL,
        RecipientEmail      NVARCHAR(256)  NULL,
        RecipientMobile     NVARCHAR(30)   NULL,
        SentViaEmail        BIT            NOT NULL CONSTRAINT DF_SOWShare_SentViaEmail DEFAULT(0),
        SentViaWhatsApp     BIT            NOT NULL CONSTRAINT DF_SOWShare_SentViaWhatsApp DEFAULT(0),
        SentBy              INT            NULL,
        SentAt              DATETIME       NOT NULL CONSTRAINT DF_SOWShare_SentAt DEFAULT(GETDATE()),
        ExpiresAt           DATETIME       NOT NULL,
        -- Frozen copy of what the client is asked to sign
        SnapshotName        NVARCHAR(200)  NOT NULL,
        SnapshotContent     NVARCHAR(MAX)  NOT NULL,
        SnapshotStartDate   DATE           NULL,
        SnapshotEndDate     DATE           NULL,
        SnapshotGoLiveDate  DATE           NULL,
        ContentHash         CHAR(64)       NOT NULL,
        -- OTP (hash only)
        OtpHash             CHAR(64)       NULL,
        OtpExpiresAt        DATETIME       NULL,
        OtpAttempts         INT            NOT NULL CONSTRAINT DF_SOWShare_OtpAttempts DEFAULT(0),
        OtpLastSentAt       DATETIME       NULL,
        OtpSendCountDay     INT            NOT NULL CONSTRAINT DF_SOWShare_OtpSendCountDay DEFAULT(0),
        OtpSendDay          DATE           NULL,
        FirstViewedAt       DATETIME       NULL,
        VerifiedAt          DATETIME       NULL,
        -- Signature
        SignedAt            DATETIME       NULL,
        SignerName          NVARCHAR(200)  NULL,
        SignerDesignation   NVARCHAR(200)  NULL,
        SignatureMethod     NVARCHAR(20)   NULL,   -- Upload | Typed
        SignatureFile       NVARCHAR(260)  NULL,   -- file name under PdfStore/ScopeOfWorkSignatures (not web-accessible)
        SignerIp            NVARCHAR(64)   NULL,
        SignerUserAgent     NVARCHAR(512)  NULL,
        SignedPdfFile       NVARCHAR(260)  NULL,   -- file name under PdfStore/ScopeOfWork
        RevokedAt           DATETIME       NULL,
        RevokedBy           INT            NULL,
        CONSTRAINT FK_SOWShare_ScopeOfWork FOREIGN KEY (ScopeOfWorkId) REFERENCES dbo.ClientScopeOfWork(Id),
        CONSTRAINT FK_SOWShare_Quotation   FOREIGN KEY (QuotationId)   REFERENCES dbo.Quotation(Id),
        CONSTRAINT CK_SOWShare_Status CHECK (Status IN (N'Sent', N'Viewed', N'Signed', N'Revoked'))
    );
    CREATE UNIQUE INDEX UX_SOWShare_TokenHash ON dbo.ScopeOfWorkShare(TokenHash);
    CREATE INDEX IX_SOWShare_ScopeOfWork ON dbo.ScopeOfWorkShare(ScopeOfWorkId, SentAt DESC);
END
GO
