-- ============================================================
-- 091 – Administration › Authorized Signatory Letter Master
-- Table + menu (Administrator only: View / Create / Edit / Delete). Idempotent.
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'AuthorizedSignatoryLetter')
BEGIN
    CREATE TABLE dbo.AuthorizedSignatoryLetter
    (
        Id            INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        LetterName    NVARCHAR(200)  NOT NULL,
        LetterContent NVARCHAR(MAX)  NOT NULL,
        IsActive      BIT            NOT NULL CONSTRAINT DF_AuthorizedSignatoryLetter_IsActive DEFAULT(1),
        CreatedBy     INT            NULL,
        CreatedAt     DATETIME       NOT NULL CONSTRAINT DF_AuthorizedSignatoryLetter_CreatedAt DEFAULT(GETDATE()),
        UpdatedBy     INT            NULL,
        UpdatedAt     DATETIME       NULL,
        CONSTRAINT UQ_AuthorizedSignatoryLetter_LetterName UNIQUE (LetterName)
    );
END
GO

IF OBJECT_ID('MenuMaster') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'AuthorizedSignatoryLetter')
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE MenuName = N'Administration' AND ParentId IS NULL)
BEGIN
    DECLARE @Adm INT = (SELECT TOP 1 Id FROM MenuMaster WHERE MenuName = N'Administration' AND ParentId IS NULL);
    DECLARE @Sort INT = ISNULL((SELECT MAX(SortOrder) FROM MenuMaster WHERE ParentId = @Adm), 0) + 1;
    INSERT INTO MenuMaster (ParentId, MenuName, MenuType, ControllerName, ActionName, IconClass, SortOrder, IsActive)
        VALUES (@Adm, N'Authorized Signatory Letter Master', N'Link', N'AuthorizedSignatoryLetter', N'Index', N'bi bi-file-earmark-person', @Sort, 1);
    DECLARE @M INT = SCOPE_IDENTITY();

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @M, Id FROM PermissionMaster WHERE PermissionKey IN (N'View', N'Create', N'Edit', N'Delete', N'Print');

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @M, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName = N'Administrator' AND p.PermissionKey IN (N'View', N'Create', N'Edit', N'Delete', N'Print');
END
GO
