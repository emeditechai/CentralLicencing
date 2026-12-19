-- ============================================================
-- 111 – Business Unit › Support Calls & Visits
--       "Support" role, clients assigned to support users, pay setup per user,
--       visit / phone call log (tickets, tasks, travel allowance, bills, approval) and the menu.
-- Needs UserMaster, EnquiryClient, HelpDeskTicket and DailyTaskLog. Idempotent: safe to run more than once.
-- ============================================================

-- Role: only on the first run, so renaming or removing it later is respected.
IF OBJECT_ID('dbo.SupportCall', 'U') IS NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.RoleMaster WHERE RoleName = N'Support')
    INSERT INTO dbo.RoleMaster (RoleName, Description, IsActive)
        VALUES (N'Support', N'Sees only the clients assigned to them and logs their own visits and phone calls', 1);
GO

-- Which clients a user looks after. Ended rows are kept as history.
IF OBJECT_ID('dbo.SupportClientAssignment', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportClientAssignment
    (
        Id                INT       NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportClientAssignment PRIMARY KEY,
        UserId            INT       NOT NULL CONSTRAINT FK_SupportClientAssignment_User   REFERENCES dbo.UserMaster(Id) ON DELETE CASCADE,
        EnquiryClientId   INT       NOT NULL CONSTRAINT FK_SupportClientAssignment_Client REFERENCES dbo.EnquiryClient(Id),
        AssignedByUserId  INT       NULL,
        AssignedAt        DATETIME  NOT NULL CONSTRAINT DF_SupportClientAssignment_At DEFAULT (GETDATE()),
        EndedByUserId     INT       NULL,
        EndedAt           DATETIME  NULL
    );
    CREATE UNIQUE INDEX UX_SupportClientAssignment_Current ON dbo.SupportClientAssignment(UserId, EnquiryClientId) WHERE EndedAt IS NULL;
    CREATE INDEX IX_SupportClientAssignment_Client ON dbo.SupportClientAssignment(EnquiryClientId) INCLUDE (UserId, EndedAt);
END
GO

-- Pay per user and type, valid from a date until the next row of the same type.
IF OBJECT_ID('dbo.SupportPayTerm', 'U') IS NULL
    CREATE TABLE dbo.SupportPayTerm
    (
        Id               INT           NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportPayTerm PRIMARY KEY,
        UserId           INT           NOT NULL CONSTRAINT FK_SupportPayTerm_User REFERENCES dbo.UserMaster(Id) ON DELETE CASCADE,
        CallType         VARCHAR(10)   NOT NULL CONSTRAINT CK_SupportPayTerm_Type  CHECK (CallType IN ('Visit', 'Phone')),
        EffectiveFrom    DATE          NOT NULL,
        PayBasis         VARCHAR(10)   NOT NULL CONSTRAINT CK_SupportPayTerm_Basis CHECK (PayBasis IN ('Hourly', 'PerCall', 'None')),
        BaseHours        DECIMAL(5,2)  NOT NULL CONSTRAINT DF_SupportPayTerm_BaseHours  DEFAULT (0),   -- "first 5 hours"
        BaseAmount       DECIMAL(10,2) NOT NULL CONSTRAINT DF_SupportPayTerm_BaseAmount DEFAULT (0),   -- "... 400 Rs"
        ExtraHourRate    DECIMAL(10,2) NOT NULL CONSTRAINT DF_SupportPayTerm_ExtraRate  DEFAULT (0),   -- "then 50 Rs an hour"
        HoursPer         VARCHAR(10)   NOT NULL CONSTRAINT DF_SupportPayTerm_HoursPer   DEFAULT ('Day')
                                                CONSTRAINT CK_SupportPayTerm_HoursPer   CHECK (HoursPer IN ('Day', 'Call')),
        ShortRule        VARCHAR(10)   NOT NULL CONSTRAINT DF_SupportPayTerm_ShortRule  DEFAULT ('Full')
                                                CONSTRAINT CK_SupportPayTerm_ShortRule  CHECK (ShortRule IN ('Full', 'Share')),
        ExtraRule        VARCHAR(10)   NOT NULL CONSTRAINT DF_SupportPayTerm_ExtraRule  DEFAULT ('Minute')
                                                CONSTRAINT CK_SupportPayTerm_ExtraRule  CHECK (ExtraRule IN ('Minute', 'Started', 'Completed')),
        PerCallAmount    DECIMAL(10,2) NOT NULL CONSTRAINT DF_SupportPayTerm_PerCall    DEFAULT (0),
        TravelRatePerKm  DECIMAL(10,2) NULL,                                                            -- visits: own vehicle, per km
        CreatedByUserId  INT           NULL,
        CreatedAt        DATETIME      NOT NULL CONSTRAINT DF_SupportPayTerm_At DEFAULT (GETDATE()),
        UpdatedByUserId  INT           NULL,
        UpdatedAt        DATETIME      NULL,
        CONSTRAINT UQ_SupportPayTerm UNIQUE (UserId, CallType, EffectiveFrom)
    );
GO

-- One visit or phone call.
IF OBJECT_ID('dbo.SupportCall', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportCall
    (
        Id               INT            NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportCall PRIMARY KEY,
        CallNo           AS ('SC-' + CASE WHEN Id < 100000 THEN RIGHT('0000' + CONVERT(VARCHAR(10), Id), 5) ELSE CONVERT(VARCHAR(10), Id) END),
        UserId           INT            NOT NULL CONSTRAINT FK_SupportCall_User   REFERENCES dbo.UserMaster(Id),
        EnquiryClientId  INT            NOT NULL CONSTRAINT FK_SupportCall_Client REFERENCES dbo.EnquiryClient(Id),
        CallType         VARCHAR(10)    NOT NULL CONSTRAINT CK_SupportCall_Type CHECK (CallType IN ('Visit', 'Phone')),
        CallDate         DATE           NOT NULL,        -- the day it started
        StartAt          DATETIME       NOT NULL,
        EndAt            DATETIME       NOT NULL,
        Minutes          INT            NOT NULL,
        ContactName      NVARCHAR(150)  NULL,
        ContactMobile    NVARCHAR(20)   NULL,
        WorkDone         NVARCHAR(2000) NOT NULL,
        PayTermId        INT            NULL CONSTRAINT FK_SupportCall_PayTerm REFERENCES dbo.SupportPayTerm(Id),   -- NULL: pay not set up
        PayAmount        DECIMAL(10,2)  NOT NULL CONSTRAINT DF_SupportCall_Pay DEFAULT (0),
        PayNote          NVARCHAR(300)  NULL,            -- how the amount was worked out
        TravelClaimed    DECIMAL(10,2)  NOT NULL CONSTRAINT DF_SupportCall_Travel DEFAULT (0),
        TravelApproved   DECIMAL(10,2)  NULL,
        Status           VARCHAR(10)    NOT NULL CONSTRAINT DF_SupportCall_Status DEFAULT ('Submitted')
                                                 CONSTRAINT CK_SupportCall_Status CHECK (Status IN ('Submitted', 'Approved', 'Rejected')),
        DecidedByUserId  INT            NULL,
        DecidedAt        DATETIME       NULL,
        DecisionRemarks  NVARCHAR(500)  NULL,
        CreatedByUserId  INT            NOT NULL,
        CreatedAt        DATETIME       NOT NULL CONSTRAINT DF_SupportCall_At DEFAULT (GETDATE()),
        UpdatedByUserId  INT            NULL,
        UpdatedAt        DATETIME       NULL,
        IsDeleted        BIT            NOT NULL CONSTRAINT DF_SupportCall_Deleted DEFAULT (0),
        CONSTRAINT CK_SupportCall_Times CHECK (EndAt > StartAt AND Minutes > 0)
    );
    CREATE INDEX IX_SupportCall_UserDate   ON dbo.SupportCall(UserId, CallDate, CallType) INCLUDE (Status, IsDeleted);
    CREATE INDEX IX_SupportCall_ClientDate ON dbo.SupportCall(EnquiryClientId, CallDate);
END
GO

-- A call can be linked to any number of tickets and tasks. Deleting a task removes only the link.
IF OBJECT_ID('dbo.SupportCallTicket', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportCallTicket
    (
        SupportCallId  INT NOT NULL CONSTRAINT FK_SupportCallTicket_Call   REFERENCES dbo.SupportCall(Id),
        TicketId       INT NOT NULL CONSTRAINT FK_SupportCallTicket_Ticket REFERENCES dbo.HelpDeskTicket(Id) ON DELETE CASCADE,
        CONSTRAINT PK_SupportCallTicket PRIMARY KEY (SupportCallId, TicketId)
    );
    CREATE INDEX IX_SupportCallTicket_Ticket ON dbo.SupportCallTicket(TicketId);
END
GO

IF OBJECT_ID('dbo.SupportCallTask', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportCallTask
    (
        SupportCallId  INT NOT NULL CONSTRAINT FK_SupportCallTask_Call REFERENCES dbo.SupportCall(Id),
        TaskId         INT NOT NULL CONSTRAINT FK_SupportCallTask_Task REFERENCES dbo.DailyTaskLog(Id) ON DELETE CASCADE,
        CONSTRAINT PK_SupportCallTask PRIMARY KEY (SupportCallId, TaskId)
    );
    CREATE INDEX IX_SupportCallTask_Task ON dbo.SupportCallTask(TaskId);
END
GO

-- Travel allowance claimed for a visit, one row per trip.
IF OBJECT_ID('dbo.SupportCallTravel', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportCallTravel
    (
        Id             INT           NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportCallTravel PRIMARY KEY,
        SupportCallId  INT           NOT NULL CONSTRAINT FK_SupportCallTravel_Call REFERENCES dbo.SupportCall(Id),
        SortOrder      INT           NOT NULL,
        FromPlace      NVARCHAR(150) NOT NULL,
        ToPlace        NVARCHAR(150) NOT NULL,
        TravelMode     NVARCHAR(30)  NOT NULL,
        DistanceKm     DECIMAL(8,2)  NULL,
        RatePerKm      DECIMAL(10,2) NULL,               -- set when paid by distance (own vehicle)
        Amount         DECIMAL(10,2) NOT NULL
    );
    CREATE INDEX IX_SupportCallTravel_Call ON dbo.SupportCallTravel(SupportCallId, SortOrder);
END
GO

-- Travel bills. The files are kept outside wwwroot and open only through the app.
IF OBJECT_ID('dbo.SupportCallFile', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportCallFile
    (
        Id               INT           NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportCallFile PRIMARY KEY,
        SupportCallId    INT           NOT NULL CONSTRAINT FK_SupportCallFile_Call REFERENCES dbo.SupportCall(Id),
        OriginalName     NVARCHAR(260) NOT NULL,
        StoredName       VARCHAR(60)   NOT NULL,
        FileSize         BIGINT        NOT NULL,
        UploadedByUserId INT           NOT NULL,
        UploadedAt       DATETIME      NOT NULL CONSTRAINT DF_SupportCallFile_At DEFAULT (GETDATE())
    );
    CREATE INDEX IX_SupportCallFile_Call ON dbo.SupportCallFile(SupportCallId);
END
GO

IF OBJECT_ID('dbo.SupportCallHistory', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SupportCallHistory
    (
        Id             INT           NOT NULL IDENTITY(1,1) CONSTRAINT PK_SupportCallHistory PRIMARY KEY,
        SupportCallId  INT           NOT NULL CONSTRAINT FK_SupportCallHistory_Call REFERENCES dbo.SupportCall(Id),
        Action         NVARCHAR(50)  NOT NULL,
        Remarks        NVARCHAR(500) NULL,
        ByUserId       INT           NOT NULL,
        At             DATETIME      NOT NULL CONSTRAINT DF_SupportCallHistory_At DEFAULT (GETDATE())
    );
    CREATE INDEX IX_SupportCallHistory_Call ON dbo.SupportCallHistory(SupportCallId, Id);
END
GO

-- ── Menu: Business Unit › Support Calls & Visits ──
IF OBJECT_ID('MenuMaster') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'SupportCall')
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL)
BEGIN
    DECLARE @Bu INT = (SELECT TOP 1 Id FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL);
    DECLARE @Sort INT = ISNULL((SELECT MAX(SortOrder) FROM MenuMaster WHERE ParentId = @Bu), 0) + 1;
    INSERT INTO MenuMaster (ParentId, MenuName, MenuType, ControllerName, ActionName, IconClass, SortOrder, IsActive)
        VALUES (@Bu, N'Support Calls & Visits', N'Collapsible', NULL, NULL, N'bi bi-telephone-outbound', @Sort, 1);
    DECLARE @Group INT = SCOPE_IDENTITY();

    INSERT INTO MenuMaster (ParentId, MenuName, MenuType, ControllerName, ActionName, IconClass, SortOrder, IsActive) VALUES
        (@Group, N'My Clients',        N'Link', N'SupportCall',       N'MyClients', N'bi bi-building',     0, 1),
        (@Group, N'Call & Visit Log',  N'Link', N'SupportCall',       N'Index',     N'bi bi-journal-text', 1, 1),
        (@Group, N'Client Assignment', N'Link', N'SupportAssignment', N'Index',     N'bi bi-person-check', 2, 1),
        (@Group, N'Pay Setup',         N'Link', N'SupportPay',        N'Index',     N'bi bi-cash-coin',    3, 1);

    DECLARE @Allowed TABLE (ControllerName NVARCHAR(100), ActionName NVARCHAR(100), PermissionKey NVARCHAR(50), ForSupport BIT, ForAdmin BIT);
    INSERT INTO @Allowed VALUES
        (N'SupportCall', N'MyClients', N'View', 1, 0),
        (N'SupportCall', N'Index', N'View', 1, 1), (N'SupportCall', N'Index', N'Create', 1, 1), (N'SupportCall', N'Index', N'Edit', 1, 1),
        (N'SupportCall', N'Index', N'Delete', 1, 1), (N'SupportCall', N'Index', N'Approve', 0, 1), (N'SupportCall', N'Index', N'Reject', 0, 1),
        (N'SupportAssignment', N'Index', N'View', 0, 1), (N'SupportAssignment', N'Index', N'Edit', 0, 1),
        (N'SupportPay', N'Index', N'View', 0, 1), (N'SupportPay', N'Index', N'Edit', 0, 1);

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @Group, Id FROM PermissionMaster WHERE PermissionKey = N'View'
        UNION ALL
        SELECT m.Id, p.Id FROM @Allowed a
        JOIN MenuMaster m ON m.ParentId = @Group AND m.ControllerName = a.ControllerName AND m.ActionName = a.ActionName
        JOIN PermissionMaster p ON p.PermissionKey = a.PermissionKey;

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @Group, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName IN (N'Administrator', N'Support') AND p.PermissionKey = N'View'
        UNION ALL
        SELECT r.Id, m.Id, p.Id FROM @Allowed a
        JOIN RoleMaster r ON (r.RoleName = N'Administrator' AND a.ForAdmin = 1) OR (r.RoleName = N'Support' AND a.ForSupport = 1)
        JOIN MenuMaster m ON m.ParentId = @Group AND m.ControllerName = a.ControllerName AND m.ActionName = a.ActionName
        JOIN PermissionMaster p ON p.PermissionKey = a.PermissionKey;

    -- Support reaches the group through Business Unit.
    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @Bu, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName = N'Support' AND p.PermissionKey = N'View'
          AND NOT EXISTS (SELECT 1 FROM RolePermissionMap x WHERE x.RoleId = r.Id AND x.MenuId = @Bu AND x.PermissionId = p.Id);
END
GO
