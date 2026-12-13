-- ============================================================
-- 102 – Licences › Central Company: edit API URL / Web URL (central only) and Valid From / Valid To
-- (application CompanyMaster first, then central). Adds Edit permission for Administrator and an audit log.
-- Idempotent; no existing data is changed.
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'CentralCompanyChangeLog')
BEGIN
    CREATE TABLE dbo.CentralCompanyChangeLog
    (
        Id             BIGINT         NOT NULL IDENTITY(1,1) PRIMARY KEY,
        CentralCompanyId INT          NOT NULL,
        CompanyCode    NVARCHAR(50)   NULL,
        FieldName      NVARCHAR(50)   NOT NULL,     -- ApiUrl | WebUrl | ValidFrom | ValidTo
        OldValue       NVARCHAR(500)  NULL,
        NewValue       NVARCHAR(500)  NULL,
        AppliedTo      NVARCHAR(50)   NOT NULL,     -- Central | Application+Central
        ChangedBy      NVARCHAR(256)  NULL,
        ChangedAt      DATETIME       NOT NULL CONSTRAINT DF_CentralCompanyChangeLog_ChangedAt DEFAULT(GETDATE())
    );
    CREATE INDEX IX_CentralCompanyChangeLog_Company ON dbo.CentralCompanyChangeLog(CentralCompanyId, ChangedAt DESC);
END
GO

IF OBJECT_ID('MenuMaster') IS NOT NULL
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'CentralCompany')
BEGIN
    DECLARE @M INT = (SELECT TOP 1 Id FROM MenuMaster WHERE ControllerName = N'CentralCompany');

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @M, p.Id FROM PermissionMaster p
        WHERE p.PermissionKey = N'Edit'
          AND NOT EXISTS (SELECT 1 FROM MenuPermissionMap x WHERE x.MenuId = @M AND x.PermissionId = p.Id);

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @M, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName = N'Administrator' AND p.PermissionKey = N'Edit'
          AND NOT EXISTS (SELECT 1 FROM RolePermissionMap x WHERE x.RoleId = r.Id AND x.MenuId = @M AND x.PermissionId = p.Id);
END
GO
