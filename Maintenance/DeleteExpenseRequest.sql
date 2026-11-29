/* ============================================================================
   Safe delete of ONE expense request (and its lines, attachments, history)
   ----------------------------------------------------------------------------
   HOW TO USE
     1. Run as-is (@Execute = 0): PREVIEW only. Shows exactly what would be
        deleted and the receipt files involved. Nothing is changed.
     2. Check the preview, then set @Execute = 1 and run again to delete.

   SAFETY
     - Matches exactly one request by RequestNumber, or stops.
     - Stops if the request has reached reimbursement/settlement, unless
       @AllowFinanceStages = 1 (money may already have moved).
     - Stops if any other table (now or added later) references the request
       through a foreign key that is not the known child tables.
     - Before deleting, copies every row (as JSON) into dbo.ExpenseRequestDeleteBackup.
     - Single transaction with XACT_ABORT: all or nothing; counts verified
       before commit.
     - Receipt files on disk are NOT deleted; their paths are listed so you
       can remove them from wwwroot by hand once you are sure.
   ========================================================================== */

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @RequestNumber       NVARCHAR(30) = N'EXP-20261128-0006';
DECLARE @Execute             BIT = 0;   -- 0 = preview only, 1 = delete
DECLARE @AllowFinanceStages  BIT = 0;   -- 1 = allow delete after reimbursement started / settled

------------------------------------------------------------------------------
-- 1. Find the request (exactly one)
------------------------------------------------------------------------------
DECLARE @Matches INT = (SELECT COUNT(*) FROM dbo.ExpenseRequest WHERE RequestNumber = @RequestNumber);
IF @Matches <> 1
BEGIN
    RAISERROR(N'Expected exactly 1 expense request "%s" but found %d. Nothing deleted.', 16, 1, @RequestNumber, @Matches);
    RETURN;
END

DECLARE @Id INT, @Status NVARCHAR(30), @ReimbStarted DATETIME, @SettledAt DATETIME;
SELECT @Id = Id, @Status = Status, @ReimbStarted = ReimbursementStartedAt, @SettledAt = SettledAt
FROM dbo.ExpenseRequest WHERE RequestNumber = @RequestNumber;

------------------------------------------------------------------------------
-- 2. Guards
------------------------------------------------------------------------------
IF @AllowFinanceStages = 0 AND (@ReimbStarted IS NOT NULL OR @SettledAt IS NOT NULL)
BEGIN
    RAISERROR(N'Request %s (status "%s") has reimbursement/settlement recorded. Set @AllowFinanceStages = 1 only if you are sure. Nothing deleted.', 16, 1, @RequestNumber, @Status);
    RETURN;
END

-- Any foreign key pointing at ExpenseRequest / ExpenseRequestLine other than the known children?
DECLARE @UnknownRefs NVARCHAR(2000) = (
    SELECT STRING_AGG(OBJECT_NAME(fk.parent_object_id) + N'.' + fk.name, N', ')
    FROM sys.foreign_keys fk
    WHERE fk.referenced_object_id IN (OBJECT_ID(N'dbo.ExpenseRequest'), OBJECT_ID(N'dbo.ExpenseRequestLine'))
      AND OBJECT_NAME(fk.parent_object_id) NOT IN (N'ExpenseRequestLine', N'ExpenseRequestLineAttachment', N'ExpenseRequestApprovalHistory'));
IF @UnknownRefs IS NOT NULL
BEGIN
    RAISERROR(N'Other tables reference expense requests (%s). Review them before deleting. Nothing deleted.', 16, 1, @UnknownRefs);
    RETURN;
END

------------------------------------------------------------------------------
-- 3. Preview
------------------------------------------------------------------------------
DECLARE @Lines INT       = (SELECT COUNT(*) FROM dbo.ExpenseRequestLine WHERE RequestId = @Id);
DECLARE @Attachments INT = (SELECT COUNT(*) FROM dbo.ExpenseRequestLineAttachment a
                            INNER JOIN dbo.ExpenseRequestLine l ON l.Id = a.RequestLineId WHERE l.RequestId = @Id);
DECLARE @History INT     = (SELECT COUNT(*) FROM dbo.ExpenseRequestApprovalHistory WHERE RequestId = @Id);

SELECT N'Request to delete' AS [Section], r.Id, r.RequestNumber, r.Status, r.PurposeOfTravel, r.TotalAmount, r.ItemCount,
       ISNULL(u.FullName, u.Username) AS Employee, r.CreatedAt, r.SubmittedAt, r.ApprovedAt, r.ReimbursementStartedAt, r.SettledAt,
       @Lines AS LinesToDelete, @Attachments AS AttachmentsToDelete, @History AS HistoryRowsToDelete
FROM dbo.ExpenseRequest r
LEFT JOIN dbo.UserMaster u ON u.Id = r.EmployeeId
WHERE r.Id = @Id;

SELECT N'Lines' AS [Section], Id, ItemType, Title, ExpenseDate, CurrencyCode, Amount, PayableAmountInr
FROM dbo.ExpenseRequestLine WHERE RequestId = @Id ORDER BY Id;

-- Files on disk (under wwwroot) that become orphaned; delete manually afterwards if wanted.
SELECT DISTINCT N'Receipt file (not deleted by this script)' AS [Section], FilePath
FROM (
    SELECT a.FilePath FROM dbo.ExpenseRequestLineAttachment a
    INNER JOIN dbo.ExpenseRequestLine l ON l.Id = a.RequestLineId WHERE l.RequestId = @Id
    UNION
    SELECT ReceiptPath FROM dbo.ExpenseRequestLine WHERE RequestId = @Id AND NULLIF(LTRIM(RTRIM(ReceiptPath)), N'') IS NOT NULL
) f;

IF @Execute = 0
BEGIN
    PRINT N'PREVIEW ONLY - nothing was deleted. Set @Execute = 1 to delete ' + @RequestNumber + N'.';
    RETURN;
END

------------------------------------------------------------------------------
-- 4. Backup + delete (one transaction)
------------------------------------------------------------------------------
IF OBJECT_ID(N'dbo.ExpenseRequestDeleteBackup', N'U') IS NULL
    CREATE TABLE dbo.ExpenseRequestDeleteBackup
    (
        Id            INT IDENTITY(1,1) PRIMARY KEY,
        RequestNumber NVARCHAR(30)  NOT NULL,
        TableName     SYSNAME       NOT NULL,
        RowsJson      NVARCHAR(MAX) NULL,
        DeletedAt     DATETIME      NOT NULL DEFAULT(GETDATE()),
        DeletedBy     SYSNAME       NOT NULL DEFAULT(SUSER_SNAME())
    );

BEGIN TRY
    BEGIN TRANSACTION;

    -- Lock the request so nothing changes it while we work.
    SELECT @Status = Status FROM dbo.ExpenseRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;

    INSERT INTO dbo.ExpenseRequestDeleteBackup (RequestNumber, TableName, RowsJson)
    SELECT @RequestNumber, N'ExpenseRequest',
           (SELECT * FROM dbo.ExpenseRequest WHERE Id = @Id FOR JSON PATH, INCLUDE_NULL_VALUES)
    UNION ALL
    SELECT @RequestNumber, N'ExpenseRequestLine',
           (SELECT * FROM dbo.ExpenseRequestLine WHERE RequestId = @Id FOR JSON PATH, INCLUDE_NULL_VALUES)
    UNION ALL
    SELECT @RequestNumber, N'ExpenseRequestLineAttachment',
           (SELECT a.* FROM dbo.ExpenseRequestLineAttachment a
            INNER JOIN dbo.ExpenseRequestLine l ON l.Id = a.RequestLineId
            WHERE l.RequestId = @Id FOR JSON PATH, INCLUDE_NULL_VALUES)
    UNION ALL
    SELECT @RequestNumber, N'ExpenseRequestApprovalHistory',
           (SELECT * FROM dbo.ExpenseRequestApprovalHistory WHERE RequestId = @Id FOR JSON PATH, INCLUDE_NULL_VALUES);

    -- Children first (explicit, does not rely on cascade settings).
    DELETE a FROM dbo.ExpenseRequestLineAttachment a
    INNER JOIN dbo.ExpenseRequestLine l ON l.Id = a.RequestLineId
    WHERE l.RequestId = @Id;
    IF @@ROWCOUNT <> @Attachments THROW 50001, N'Attachment count changed during delete. Rolled back.', 1;

    DELETE FROM dbo.ExpenseRequestApprovalHistory WHERE RequestId = @Id;
    IF @@ROWCOUNT <> @History THROW 50002, N'History count changed during delete. Rolled back.', 1;

    DELETE FROM dbo.ExpenseRequestLine WHERE RequestId = @Id;
    IF @@ROWCOUNT <> @Lines THROW 50003, N'Line count changed during delete. Rolled back.', 1;

    DELETE FROM dbo.ExpenseRequest WHERE Id = @Id AND RequestNumber = @RequestNumber;
    IF @@ROWCOUNT <> 1 THROW 50004, N'Request row was not deleted exactly once. Rolled back.', 1;

    COMMIT TRANSACTION;

    SELECT N'Deleted' AS Result, @RequestNumber AS RequestNumber, 1 AS Requests, @Lines AS Lines,
           @Attachments AS Attachments, @History AS HistoryRows,
           N'Backup in dbo.ExpenseRequestDeleteBackup' AS [BackupLocation];
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
