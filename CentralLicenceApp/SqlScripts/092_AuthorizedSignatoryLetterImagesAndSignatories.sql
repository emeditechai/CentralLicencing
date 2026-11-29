-- ============================================================
-- 092 – Authorized Signatory Letter: letter head / footer images
--       and up to 4 signatories per letter. Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.AuthorizedSignatoryLetter', 'LetterHeadPath') IS NULL
    ALTER TABLE dbo.AuthorizedSignatoryLetter ADD LetterHeadPath NVARCHAR(500) NULL;
GO

IF COL_LENGTH('dbo.AuthorizedSignatoryLetter', 'FooterPath') IS NULL
    ALTER TABLE dbo.AuthorizedSignatoryLetter ADD FooterPath NVARCHAR(500) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'AuthorizedSignatoryLetterSignatories')
BEGIN
    CREATE TABLE dbo.AuthorizedSignatoryLetterSignatories
    (
        Id        INT NOT NULL IDENTITY(1,1),
        LetterId  INT NOT NULL,
        UserId    INT NOT NULL,
        SortOrder INT NOT NULL CONSTRAINT DF_ASLS_SortOrder DEFAULT(0),
        CONSTRAINT PK_AuthorizedSignatoryLetterSignatories PRIMARY KEY (Id),
        CONSTRAINT FK_ASLS_Letter FOREIGN KEY (LetterId) REFERENCES dbo.AuthorizedSignatoryLetter(Id) ON DELETE CASCADE,
        CONSTRAINT FK_ASLS_User   FOREIGN KEY (UserId)   REFERENCES dbo.UserMaster(Id),
        CONSTRAINT UQ_ASLS_Letter_User UNIQUE (LetterId, UserId)
    );
END
GO

-- Print permission for the menu (Print action = A4 print preview), granted to Administrator.
IF OBJECT_ID('MenuMaster') IS NOT NULL
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'AuthorizedSignatoryLetter')
BEGIN
    DECLARE @M INT = (SELECT TOP 1 Id FROM MenuMaster WHERE ControllerName = N'AuthorizedSignatoryLetter');

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @M, p.Id FROM PermissionMaster p
        WHERE p.PermissionKey = N'Print'
          AND NOT EXISTS (SELECT 1 FROM MenuPermissionMap x WHERE x.MenuId = @M AND x.PermissionId = p.Id);

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @M, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName = N'Administrator' AND p.PermissionKey = N'Print'
          AND NOT EXISTS (SELECT 1 FROM RolePermissionMap x WHERE x.RoleId = r.Id AND x.MenuId = @M AND x.PermissionId = p.Id);
END
GO
