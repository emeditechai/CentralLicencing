-- ============================================================
-- 093 – Business Unit › Client Scope of Work Agreement
-- Tables + menu (Administrator, Staff, Finance: View / Create / Edit / Delete / Print,
-- same roles as Quotations). Idempotent.
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'ClientScopeOfWork')
BEGIN
    CREATE TABLE dbo.ClientScopeOfWork
    (
        Id                      INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        AgreementName           NVARCHAR(200)  NOT NULL,
        PartyId                 INT            NOT NULL,
        ImplementationStartDate DATE           NULL,
        ImplementationEndDate   DATE           NULL,
        GoLiveDate              DATE           NULL,
        AgreementContent        NVARCHAR(MAX)  NOT NULL,
        HeaderImagePath         NVARCHAR(500)  NULL,
        FooterImagePath         NVARCHAR(500)  NULL,
        IsActive                BIT            NOT NULL CONSTRAINT DF_ClientScopeOfWork_IsActive DEFAULT(1),
        CreatedBy               INT            NULL,
        CreatedAt               DATETIME       NOT NULL CONSTRAINT DF_ClientScopeOfWork_CreatedAt DEFAULT(GETDATE()),
        UpdatedBy               INT            NULL,
        UpdatedAt               DATETIME       NULL,
        CONSTRAINT FK_ClientScopeOfWork_Party FOREIGN KEY (PartyId) REFERENCES dbo.PartyMaster(Id),
        CONSTRAINT CK_ClientScopeOfWork_Dates CHECK (ImplementationEndDate IS NULL OR ImplementationStartDate IS NULL OR ImplementationEndDate >= ImplementationStartDate)
    );
    CREATE INDEX IX_ClientScopeOfWork_PartyId ON dbo.ClientScopeOfWork(PartyId);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'ClientScopeOfWorkSignatories')
BEGIN
    CREATE TABLE dbo.ClientScopeOfWorkSignatories
    (
        Id               INT NOT NULL IDENTITY(1,1),
        ScopeOfWorkId    INT NOT NULL,
        UserId           INT NOT NULL,
        SortOrder        INT NOT NULL CONSTRAINT DF_CSOWS_SortOrder DEFAULT(0),
        CONSTRAINT PK_ClientScopeOfWorkSignatories PRIMARY KEY (Id),
        CONSTRAINT FK_CSOWS_ScopeOfWork FOREIGN KEY (ScopeOfWorkId) REFERENCES dbo.ClientScopeOfWork(Id) ON DELETE CASCADE,
        CONSTRAINT FK_CSOWS_User        FOREIGN KEY (UserId)        REFERENCES dbo.UserMaster(Id),
        CONSTRAINT UQ_CSOWS_Scope_User UNIQUE (ScopeOfWorkId, UserId)
    );
END
GO

IF OBJECT_ID('MenuMaster') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'ClientScopeOfWork')
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL)
BEGIN
    DECLARE @Bu INT = (SELECT TOP 1 Id FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL);
    DECLARE @Sort INT = ISNULL((SELECT MAX(SortOrder) FROM MenuMaster WHERE ParentId = @Bu), 0) + 1;
    INSERT INTO MenuMaster (ParentId, MenuName, MenuType, ControllerName, ActionName, IconClass, SortOrder, IsActive)
        VALUES (@Bu, N'Client Scope of Work Agreement', N'Link', N'ClientScopeOfWork', N'Index', N'bi bi-file-earmark-ruled', @Sort, 1);
    DECLARE @M INT = SCOPE_IDENTITY();

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @M, Id FROM PermissionMaster WHERE PermissionKey IN (N'View', N'Create', N'Edit', N'Delete', N'Print');

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @M, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName IN (N'Administrator', N'Staff', N'Finance')
          AND p.PermissionKey IN (N'View', N'Create', N'Edit', N'Delete', N'Print');
END
GO
