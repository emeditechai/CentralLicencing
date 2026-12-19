-- ============================================================
-- 112 – Business Unit › Support Calls & Visits › Support Tasks
--       Tasks given to support users (client, visit / call, priority, mapped tickets and tasks).
--       Every new visit or call is logged against such a task.
--       Also gives "Ticket Admin" the same access to the module as "Administrator".
-- Needs 111. Idempotent: safe to run more than once.
-- ============================================================

IF OBJECT_ID('dbo.SupportTask', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportTask
    (
        Id                INT            NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportTask PRIMARY KEY,
        TaskNo            AS ('ST-' + CASE WHEN Id < 100000 THEN RIGHT('0000' + CONVERT(VARCHAR(10), Id), 5) ELSE CONVERT(VARCHAR(10), Id) END),
        EnquiryClientId   INT            NOT NULL CONSTRAINT FK_SupportTask_Client   REFERENCES dbo.EnquiryClient(Id),
        CallType          VARCHAR(10)    NOT NULL CONSTRAINT CK_SupportTask_Type     CHECK (CallType IN ('Visit', 'Phone')),
        PriorityId        INT            NOT NULL CONSTRAINT FK_SupportTask_Priority REFERENCES dbo.TicketPriorityMaster(Id),
        AssignedToUserId  INT            NOT NULL CONSTRAINT FK_SupportTask_User     REFERENCES dbo.UserMaster(Id),
        Title             NVARCHAR(200)  NOT NULL,
        Instructions      NVARCHAR(2000) NULL,
        DueDate           DATE           NULL,
        Status            VARCHAR(12)    NOT NULL CONSTRAINT DF_SupportTask_Status DEFAULT ('Assigned')
                                                  CONSTRAINT CK_SupportTask_Status CHECK (Status IN ('Assigned', 'InProgress', 'Completed', 'Cancelled')),
        SeenAt            DATETIME       NULL,            -- NULL: the assigned user has not opened it yet
        CompletedAt       DATETIME       NULL,
        CancelReason      NVARCHAR(400)  NULL,
        CreatedByUserId   INT            NOT NULL,
        CreatedAt         DATETIME       NOT NULL CONSTRAINT DF_SupportTask_At DEFAULT (GETDATE()),
        UpdatedByUserId   INT            NULL,
        UpdatedAt         DATETIME       NULL
    );
    CREATE INDEX IX_SupportTask_User   ON dbo.SupportTask(AssignedToUserId, Status);
    CREATE INDEX IX_SupportTask_Client ON dbo.SupportTask(EnquiryClientId, Status);
END
GO

-- Help desk tickets and daily tasks the support user may read. Deleting one removes only the link.
IF OBJECT_ID('dbo.SupportTaskTicket', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportTaskTicket
    (
        SupportTaskId  INT NOT NULL CONSTRAINT FK_SupportTaskTicket_Task   REFERENCES dbo.SupportTask(Id),
        TicketId       INT NOT NULL CONSTRAINT FK_SupportTaskTicket_Ticket REFERENCES dbo.HelpDeskTicket(Id) ON DELETE CASCADE,
        CONSTRAINT PK_SupportTaskTicket PRIMARY KEY (SupportTaskId, TicketId)
    );
    CREATE INDEX IX_SupportTaskTicket_Ticket ON dbo.SupportTaskTicket(TicketId);
END
GO

IF OBJECT_ID('dbo.SupportTaskDailyTask', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportTaskDailyTask
    (
        SupportTaskId  INT NOT NULL CONSTRAINT FK_SupportTaskDailyTask_Support REFERENCES dbo.SupportTask(Id),
        TaskId         INT NOT NULL CONSTRAINT FK_SupportTaskDailyTask_Task    REFERENCES dbo.DailyTaskLog(Id) ON DELETE CASCADE,
        CONSTRAINT PK_SupportTaskDailyTask PRIMARY KEY (SupportTaskId, TaskId)
    );
    CREATE INDEX IX_SupportTaskDailyTask_Task ON dbo.SupportTaskDailyTask(TaskId);
END
GO

IF OBJECT_ID('dbo.SupportTaskHistory', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportTaskHistory
    (
        Id             INT           NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportTaskHistory PRIMARY KEY,
        SupportTaskId  INT           NOT NULL CONSTRAINT FK_SupportTaskHistory_Task REFERENCES dbo.SupportTask(Id),
        Action         NVARCHAR(50)  NOT NULL,
        Remarks        NVARCHAR(500) NULL,
        ByUserId       INT           NOT NULL,
        At             DATETIME      NOT NULL CONSTRAINT DF_SupportTaskHistory_At DEFAULT (GETDATE())
    );
    CREATE INDEX IX_SupportTaskHistory_Task ON dbo.SupportTaskHistory(SupportTaskId, Id);
END
GO

-- The task a visit / call was logged for. NULL only for entries logged before tasks existed.
IF COL_LENGTH('dbo.SupportCall', 'SupportTaskId') IS NULL
    ALTER TABLE dbo.SupportCall ADD
        SupportTaskId  INT NULL CONSTRAINT FK_SupportCall_Task REFERENCES dbo.SupportTask(Id),
        CompletesTask  BIT NOT NULL CONSTRAINT DF_SupportCall_Completes DEFAULT (0);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SupportCall_Task' AND object_id = OBJECT_ID('dbo.SupportCall'))
    CREATE INDEX IX_SupportCall_Task ON dbo.SupportCall(SupportTaskId) INCLUDE (Status, IsDeleted, CompletesTask);
GO

-- ── Menu "Support Tasks", and Ticket Admin like Administrator. Only once, so later changes in the permission pages stay. ──
IF NOT EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'SupportTask')
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'SupportCall' AND ActionName = N'Index')
BEGIN
    DECLARE @Group INT = (SELECT TOP 1 ParentId FROM MenuMaster WHERE ControllerName = N'SupportCall' AND ActionName = N'Index');
    DECLARE @Bu INT = (SELECT ParentId FROM MenuMaster WHERE Id = @Group);

    UPDATE MenuMaster SET SortOrder = SortOrder + 1 WHERE ParentId = @Group AND SortOrder >= 1;
    INSERT INTO MenuMaster (ParentId, MenuName, MenuType, ControllerName, ActionName, IconClass, SortOrder, IsActive)
        VALUES (@Group, N'Support Tasks', N'Link', N'SupportTask', N'Index', N'bi bi-clipboard-check', 1, 1);
    DECLARE @Menu INT = SCOPE_IDENTITY();

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @Menu, Id FROM PermissionMaster WHERE PermissionKey IN (N'View', N'Create', N'Edit');
    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @Menu, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE (r.RoleName = N'Administrator' AND p.PermissionKey IN (N'View', N'Create', N'Edit'))
           OR (r.RoleName = N'Support' AND p.PermissionKey = N'View');

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT ta.Id, x.MenuId, x.PermissionId
        FROM RoleMaster ta
        CROSS JOIN (SELECT z.MenuId, z.PermissionId FROM RolePermissionMap z
                    JOIN RoleMaster ad ON ad.Id = z.RoleId AND ad.RoleName = N'Administrator'
                    JOIN MenuMaster m ON m.Id = z.MenuId AND (m.Id = @Group OR m.ParentId = @Group)
                    UNION
                    SELECT @Bu, Id FROM PermissionMaster WHERE PermissionKey = N'View' AND @Bu IS NOT NULL) x
        WHERE ta.RoleName = N'Ticket Admin'
          AND NOT EXISTS (SELECT 1 FROM RolePermissionMap e WHERE e.RoleId = ta.Id AND e.MenuId = x.MenuId AND e.PermissionId = x.PermissionId);
END
GO
