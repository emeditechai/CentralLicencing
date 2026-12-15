using System.Data;
using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CentralLicenceApp.Repositories
{
    public class DailyTaskLogRepository : IDailyTaskLogRepository
    {
        private readonly string _connectionString;

        public DailyTaskLogRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        private IDbConnection CreateConnection() => new SqlConnection(_connectionString);

        private const string BaseSelectSql = @"
            SELECT t.Id, t.UserId, t.AssignedToUserId, t.TaskDate, t.TaskTypeId, t.TaskCategoryId,
                   t.TaskTitle, t.TaskNumber, t.Description, t.TicketId, t.ProjectModuleId, t.EnquiryClientId,
                   ec.CompanyName AS EnquiryClientName, ec.ClientCode AS EnquiryClientCode,
                   t.TimeSpentMinutes, t.Status, t.PriorityId, t.CreatedAt, t.UpdatedAt,
                   u.FullName AS UserName,
                   au.FullName AS AssignedToUserName,
                   tt.Name AS TaskTypeName,
                   tc.Name AS TaskCategoryName,
                   tk.TicketNumber, tk.Subject AS TicketSubject,
                   pm.Name AS ProjectModuleName,
                   pr.PriorityName, pr.ColorCode AS PriorityColor,
                   ISNULL(tlog.TotalTime, 0) AS TotalTimeSpentMinutes,
                   tlog.LastLogDate,
                   ISNULL(tlog.LogCount, 0) AS TimeLogCount,
                   CAST(ISNULL(commentTag.Tagged, 0) AS BIT) AS IsCurrentUserTagged
            FROM DailyTaskLog t
            INNER JOIN UserMaster u ON u.Id = t.UserId
            LEFT JOIN UserMaster au ON au.Id = t.AssignedToUserId
            INNER JOIN TaskTypeMaster tt ON tt.Id = t.TaskTypeId
            INNER JOIN TaskCategoryMaster tc ON tc.Id = t.TaskCategoryId
            LEFT JOIN HelpDeskTicket tk ON tk.Id = t.TicketId
            LEFT JOIN ProjectModuleMaster pm ON pm.Id = t.ProjectModuleId
            LEFT JOIN EnquiryClient ec ON ec.Id = t.EnquiryClientId
            LEFT JOIN TicketPriorityMaster pr ON pr.Id = t.PriorityId
            OUTER APPLY (
                SELECT SUM(TimeSpentMinutes) AS TotalTime,
                       MAX(LogDate) AS LastLogDate,
                       COUNT(*) AS LogCount
                FROM TaskTimeLog WHERE TaskId = t.Id
            ) tlog
            OUTER APPLY (
                SELECT TOP 1 1 AS Tagged
                FROM TaskComment tc 
                WHERE tc.TaskId = t.Id AND tc.CommentText LIKE '%' + @CurrentUserFullName + '%'
            ) commentTag";

        public async Task<IEnumerable<DailyTaskLog>> GetTasksAsync(int userId, string currentUserFullName, DateTime? from, DateTime? to,
            int? taskTypeId, int? categoryId, string? status, string? search, int? priorityId = null, int? enquiryClientId = null)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();

            var sql = BaseSelectSql + " WHERE (t.UserId = @UserId OR t.AssignedToUserId = @UserId)";
            var p = new DynamicParameters();
            p.Add("UserId", userId);
            p.Add("CurrentUserFullName", currentUserFullName);

            AppendFilters(ref sql, p, from, to, taskTypeId, categoryId, status, search, priorityId, enquiryClientId);
            sql += " ORDER BY ISNULL(tlog.LastLogDate, t.TaskDate) DESC, t.CreatedAt DESC";

            return await conn.QueryAsync<DailyTaskLog>(sql, p);
        }

        public async Task<IEnumerable<DailyTaskLog>> GetAssignedTasksAsync(int userId, string currentUserFullName, DateTime? from, DateTime? to,
            int? taskTypeId, int? categoryId, string? status, string? search, int? priorityId = null, int? enquiryClientId = null)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();

            // Uses user-scoped time log aggregation so agent sees only their own logged time
            var sql = @"
            SELECT t.Id, t.UserId, t.AssignedToUserId, t.TaskDate, t.TaskTypeId, t.TaskCategoryId,
                   t.TaskTitle, t.TaskNumber, t.Description, t.TicketId, t.ProjectModuleId, t.EnquiryClientId,
                   ec.CompanyName AS EnquiryClientName, ec.ClientCode AS EnquiryClientCode,
                   t.TimeSpentMinutes, t.Status, t.PriorityId, t.CreatedAt, t.UpdatedAt,
                   u.FullName AS UserName,
                   au.FullName AS AssignedToUserName,
                   tt.Name AS TaskTypeName,
                   tc.Name AS TaskCategoryName,
                   tk.TicketNumber, tk.Subject AS TicketSubject,
                   pm.Name AS ProjectModuleName,
                   pr.PriorityName, pr.ColorCode AS PriorityColor,
                   ISNULL(tlog.TotalTime, 0) AS TotalTimeSpentMinutes,
                   tlog.LastLogDate,
                   ISNULL(tlog.LogCount, 0) AS TimeLogCount,
                   CAST(ISNULL(commentTag.Tagged, 0) AS BIT) AS IsCurrentUserTagged
            FROM DailyTaskLog t
            INNER JOIN UserMaster u ON u.Id = t.UserId
            LEFT JOIN UserMaster au ON au.Id = t.AssignedToUserId
            INNER JOIN TaskTypeMaster tt ON tt.Id = t.TaskTypeId
            INNER JOIN TaskCategoryMaster tc ON tc.Id = t.TaskCategoryId
            LEFT JOIN HelpDeskTicket tk ON tk.Id = t.TicketId
            LEFT JOIN ProjectModuleMaster pm ON pm.Id = t.ProjectModuleId
            LEFT JOIN EnquiryClient ec ON ec.Id = t.EnquiryClientId
            LEFT JOIN TicketPriorityMaster pr ON pr.Id = t.PriorityId
            OUTER APPLY (
                SELECT SUM(TimeSpentMinutes) AS TotalTime,
                       MAX(LogDate) AS LastLogDate,
                       COUNT(*) AS LogCount
                FROM TaskTimeLog WHERE TaskId = t.Id AND UserId = @UserId
            ) tlog
            OUTER APPLY (
                SELECT TOP 1 1 AS Tagged
                FROM TaskComment tc 
                WHERE tc.TaskId = t.Id AND tc.CommentText LIKE '%' + @CurrentUserFullName + '%'
            ) commentTag
            WHERE t.AssignedToUserId = @UserId";
            var p = new DynamicParameters();
            p.Add("UserId", userId);
            p.Add("CurrentUserFullName", currentUserFullName);

            AppendFilters(ref sql, p, from, to, taskTypeId, categoryId, status, search, priorityId, enquiryClientId);
            sql += " ORDER BY ISNULL(tlog.LastLogDate, t.TaskDate) DESC, t.CreatedAt DESC";

            return await conn.QueryAsync<DailyTaskLog>(sql, p);
        }

        public async Task<IEnumerable<DailyTaskLog>> GetTeamTasksAsync(IEnumerable<int> userIds, string currentUserFullName, DateTime? from, DateTime? to,
            int? taskTypeId, int? categoryId, string? status, int? userFilter, string? search, int? priorityId = null, int? enquiryClientId = null)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();

            var ids = userIds.ToList();
            var sql = BaseSelectSql + " WHERE t.UserId IN @UserIds";
            var p = new DynamicParameters();
            p.Add("UserIds", ids);
            p.Add("CurrentUserFullName", currentUserFullName);

            if (userFilter.HasValue)
            {
                sql += " AND t.UserId = @UserFilter";
                p.Add("UserFilter", userFilter.Value);
            }

            AppendFilters(ref sql, p, from, to, taskTypeId, categoryId, status, search, priorityId, enquiryClientId);
            sql += " ORDER BY ISNULL(tlog.LastLogDate, t.TaskDate) DESC, t.CreatedAt DESC";

            return await conn.QueryAsync<DailyTaskLog>(sql, p);
        }

        public async Task<DailyTaskLog?> GetByIdAsync(int id, string currentUserFullName = "")
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            var sql = BaseSelectSql + " WHERE t.Id = @Id";
            return await conn.QueryFirstOrDefaultAsync<DailyTaskLog>(sql, new { Id = id, CurrentUserFullName = currentUserFullName });
        }

        public async Task<int> CreateAsync(DailyTaskLog task)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            task.TaskNumber = await GenerateTaskNumberAsync(conn);

            const string sql = @"
                INSERT INTO DailyTaskLog (UserId, AssignedToUserId, TaskDate, TaskTypeId, TaskCategoryId, TaskTitle, TaskNumber,
                    Description, TicketId, ProjectModuleId, TimeSpentMinutes, Status, PriorityId, CreatedAt, EnquiryClientId)
                VALUES (@UserId, @AssignedToUserId, @TaskDate, @TaskTypeId, @TaskCategoryId, @TaskTitle, @TaskNumber,
                    @Description, @TicketId, @ProjectModuleId, @TimeSpentMinutes, @Status, @PriorityId, GETDATE(), @EnquiryClientId);
                SELECT CAST(SCOPE_IDENTITY() AS INT);";
            return await conn.ExecuteScalarAsync<int>(sql, new
            {
                task.UserId, task.AssignedToUserId, task.TaskDate, task.TaskTypeId, task.TaskCategoryId,
                task.TaskTitle, task.TaskNumber, task.Description, task.TicketId, task.ProjectModuleId,
                task.TimeSpentMinutes, task.Status, task.PriorityId, task.EnquiryClientId
            });
        }

        public async Task<bool> UpdateAsync(DailyTaskLog task)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            const string sql = @"
                UPDATE DailyTaskLog SET
                    AssignedToUserId = @AssignedToUserId,
                    TaskDate = @TaskDate, TaskTypeId = @TaskTypeId, TaskCategoryId = @TaskCategoryId,
                    TaskTitle = @TaskTitle, Description = @Description, TicketId = @TicketId,
                    ProjectModuleId = @ProjectModuleId, Status = @Status, PriorityId = @PriorityId, EnquiryClientId = @EnquiryClientId, UpdatedAt = GETDATE()
                WHERE Id = @Id";
            return await conn.ExecuteAsync(sql, new
            {
                task.Id, task.AssignedToUserId, task.TaskDate, task.TaskTypeId, task.TaskCategoryId,
                task.TaskTitle, task.Description, task.TicketId, task.ProjectModuleId,
                task.Status, task.PriorityId, task.EnquiryClientId
            }) > 0;
        }

        public async Task<bool> UpdateTaskStatusAsync(int id, string status)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            const string sql = "UPDATE DailyTaskLog SET Status = @Status, UpdatedAt = GETDATE() WHERE Id = @Id";
            return await conn.ExecuteAsync(sql, new { Id = id, Status = status }) > 0;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteAsync("DELETE FROM DailyTaskLog WHERE Id = @Id", new { Id = id }) > 0;
        }

        // ── Time Log CRUD ──

        public async Task<IEnumerable<TaskTimeLog>> GetTimeLogsAsync(int taskId)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QueryAsync<TaskTimeLog>(
                @"SELECT tl.Id, tl.TaskId, tl.UserId, tl.LogDate, tl.TimeSpentMinutes, tl.Remarks, tl.CreatedAt,
                         u.FullName AS UserName
                  FROM TaskTimeLog tl
                  INNER JOIN UserMaster u ON u.Id = tl.UserId
                  WHERE tl.TaskId = @TaskId
                  ORDER BY tl.LogDate DESC, tl.CreatedAt DESC",
                new { TaskId = taskId });
        }

        public async Task<TaskTimeLog?> GetTimeLogByIdAsync(int id)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QuerySingleOrDefaultAsync<TaskTimeLog>(
                @"SELECT tl.Id, tl.TaskId, tl.UserId, tl.LogDate, tl.TimeSpentMinutes, tl.Remarks, tl.CreatedAt,
                         u.FullName AS UserName
                  FROM TaskTimeLog tl
                  INNER JOIN UserMaster u ON u.Id = tl.UserId
                  WHERE tl.Id = @Id",
                new { Id = id });
        }

        public async Task<int> AddTimeLogAsync(TaskTimeLog entry)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteScalarAsync<int>(
                @"INSERT INTO TaskTimeLog (TaskId, UserId, LogDate, TimeSpentMinutes, Remarks, CreatedAt)
                  VALUES (@TaskId, @UserId, @LogDate, @TimeSpentMinutes, @Remarks, GETDATE());
                  SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new { entry.TaskId, entry.UserId, entry.LogDate, entry.TimeSpentMinutes, entry.Remarks });
        }

        public async Task<bool> DeleteTimeLogAsync(int id)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteAsync("DELETE FROM TaskTimeLog WHERE Id = @Id", new { Id = id }) > 0;
        }

        // ── Masters ──

        public async Task<IEnumerable<TaskTypeMaster>> GetTaskTypesAsync()
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QueryAsync<TaskTypeMaster>("SELECT Id, Name, IsActive FROM TaskTypeMaster WHERE IsActive = 1 ORDER BY Name");
        }

        public async Task<IEnumerable<TaskCategoryMaster>> GetTaskCategoriesAsync()
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QueryAsync<TaskCategoryMaster>("SELECT Id, Name, IsActive FROM TaskCategoryMaster WHERE IsActive = 1 ORDER BY Name");
        }

        public async Task<IEnumerable<ProjectModuleMaster>> GetProjectsAsync()
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QueryAsync<ProjectModuleMaster>(
                "SELECT Id, Name, Description, IsActive FROM ProjectModuleMaster WHERE IsActive = 1 ORDER BY Name");
        }

        public async Task<ProjectModuleMaster?> GetProjectByIdAsync(int id)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QuerySingleOrDefaultAsync<ProjectModuleMaster>(
                "SELECT Id, Name, Description, IsActive FROM ProjectModuleMaster WHERE Id = @Id", new { Id = id });
        }

        public async Task<int> CreateProjectAsync(ProjectModuleMaster project)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteScalarAsync<int>(
                @"INSERT INTO ProjectModuleMaster (Name, Description) VALUES (@Name, @Description);
                  SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new { project.Name, project.Description });
        }

        public async Task<bool> UpdateProjectAsync(ProjectModuleMaster project)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteAsync(
                "UPDATE ProjectModuleMaster SET Name = @Name, Description = @Description, IsActive = @IsActive WHERE Id = @Id",
                new { project.Id, project.Name, project.Description, project.IsActive }) > 0;
        }

        // ── Ticket Search ──

        public async Task<IEnumerable<(int Id, string TicketNumber, string Subject)>> SearchTicketsAsync(string term)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            var rows = await conn.QueryAsync<(int Id, string TicketNumber, string Subject)>(
                @"SELECT TOP 15 Id, TicketNumber, Subject
                  FROM HelpDeskTicket
                  WHERE TicketNumber LIKE @Term OR Subject LIKE @Term
                  ORDER BY Id DESC",
                new { Term = $"%{term}%" });
            return rows;
        }

        // ── Assignable Users (Ticket Admin + Ticket Agent) ──

        public async Task<IEnumerable<UserMaster>> GetAssignableUsersAsync()
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QueryAsync<UserMaster>(
                @"SELECT DISTINCT u.Id, u.FullName, u.Username, u.Email, u.IsActive
                  FROM UserMaster u
                  INNER JOIN UserRoleMap ur ON ur.UserId = u.Id
                  INNER JOIN RoleMaster r ON r.Id = ur.RoleId
                  WHERE u.IsActive = 1 AND r.RoleName IN ('Administrator','Ticket Admin','Ticket Agent')
                  ORDER BY u.FullName");
        }

        // ── Summary ──

        public async Task<(int TotalTasks, int TotalMinutes, int DevMinutes, int SupportMinutes,
            int PendingCount, int InProgressCount, int CompletedCount, int CancelledCount)>
            GetSummaryAsync(int userId, DateTime? from, DateTime? to)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            var sql = @"
                SELECT COUNT(*) AS TotalTasks,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS TotalMinutes,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' AND tt.Name = 'Development' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS DevMinutes,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' AND tt.Name = 'Support' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS SupportMinutes,
                       ISNULL(SUM(CASE WHEN t.Status = 'Pending' THEN 1 ELSE 0 END), 0) AS PendingCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'In Progress' THEN 1 ELSE 0 END), 0) AS InProgressCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'Completed' THEN 1 ELSE 0 END), 0) AS CompletedCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'Cancelled' THEN 1 ELSE 0 END), 0) AS CancelledCount
                FROM DailyTaskLog t
                INNER JOIN TaskTypeMaster tt ON tt.Id = t.TaskTypeId
                OUTER APPLY (
                    SELECT SUM(TimeSpentMinutes) AS TotalTime FROM TaskTimeLog WHERE TaskId = t.Id
                ) tlog
                WHERE t.UserId = @UserId";
            var p = new DynamicParameters();
            p.Add("UserId", userId);
            if (from.HasValue) { sql += " AND t.TaskDate >= @From"; p.Add("From", from.Value); }
            if (to.HasValue) { sql += " AND t.TaskDate <= @To"; p.Add("To", to.Value); }

            var row = await conn.QuerySingleAsync<dynamic>(sql, p);
            return ((int)row.TotalTasks, (int)row.TotalMinutes, (int)row.DevMinutes, (int)row.SupportMinutes,
                    (int)row.PendingCount, (int)row.InProgressCount, (int)row.CompletedCount, (int)row.CancelledCount);
        }

        public async Task<(int TotalTasks, int TotalMinutes, int DevMinutes, int SupportMinutes,
            int PendingCount, int InProgressCount, int CompletedCount, int CancelledCount)>
            GetAssignedSummaryAsync(int userId, DateTime? from, DateTime? to)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            var sql = @"
                SELECT COUNT(*) AS TotalTasks,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS TotalMinutes,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' AND tt.Name = 'Development' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS DevMinutes,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' AND tt.Name = 'Support' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS SupportMinutes,
                       ISNULL(SUM(CASE WHEN t.Status = 'Pending' THEN 1 ELSE 0 END), 0) AS PendingCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'In Progress' THEN 1 ELSE 0 END), 0) AS InProgressCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'Completed' THEN 1 ELSE 0 END), 0) AS CompletedCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'Cancelled' THEN 1 ELSE 0 END), 0) AS CancelledCount
                FROM DailyTaskLog t
                INNER JOIN TaskTypeMaster tt ON tt.Id = t.TaskTypeId
                OUTER APPLY (
                    SELECT SUM(TimeSpentMinutes) AS TotalTime FROM TaskTimeLog WHERE TaskId = t.Id AND UserId = @UserId
                ) tlog
                WHERE t.AssignedToUserId = @UserId";
            var p = new DynamicParameters();
            p.Add("UserId", userId);
            if (from.HasValue) { sql += " AND t.TaskDate >= @From"; p.Add("From", from.Value); }
            if (to.HasValue) { sql += " AND t.TaskDate <= @To"; p.Add("To", to.Value); }

            var row = await conn.QuerySingleAsync<dynamic>(sql, p);
            return ((int)row.TotalTasks, (int)row.TotalMinutes, (int)row.DevMinutes, (int)row.SupportMinutes,
                    (int)row.PendingCount, (int)row.InProgressCount, (int)row.CompletedCount, (int)row.CancelledCount);
        }

        public async Task<(int TotalTasks, int TotalMinutes, int DevMinutes, int SupportMinutes,
            int PendingCount, int InProgressCount, int CompletedCount, int CancelledCount)>
            GetTeamSummaryAsync(IEnumerable<int> userIds, DateTime? from, DateTime? to)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            var ids = userIds.ToList();
            var sql = @"
                SELECT COUNT(*) AS TotalTasks,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS TotalMinutes,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' AND tt.Name = 'Development' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS DevMinutes,
                       ISNULL(SUM(CASE WHEN t.Status <> 'Cancelled' AND tt.Name = 'Support' THEN ISNULL(tlog.TotalTime, 0) ELSE 0 END), 0) AS SupportMinutes,
                       ISNULL(SUM(CASE WHEN t.Status = 'Pending' THEN 1 ELSE 0 END), 0) AS PendingCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'In Progress' THEN 1 ELSE 0 END), 0) AS InProgressCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'Completed' THEN 1 ELSE 0 END), 0) AS CompletedCount,
                       ISNULL(SUM(CASE WHEN t.Status = 'Cancelled' THEN 1 ELSE 0 END), 0) AS CancelledCount
                FROM DailyTaskLog t
                INNER JOIN TaskTypeMaster tt ON tt.Id = t.TaskTypeId
                OUTER APPLY (
                    SELECT SUM(TimeSpentMinutes) AS TotalTime FROM TaskTimeLog WHERE TaskId = t.Id
                ) tlog
                WHERE t.UserId IN @UserIds";
            var p = new DynamicParameters();
            p.Add("UserIds", ids);
            if (from.HasValue) { sql += " AND t.TaskDate >= @From"; p.Add("From", from.Value); }
            if (to.HasValue) { sql += " AND t.TaskDate <= @To"; p.Add("To", to.Value); }

            var row = await conn.QuerySingleAsync<dynamic>(sql, p);
            return ((int)row.TotalTasks, (int)row.TotalMinutes, (int)row.DevMinutes, (int)row.SupportMinutes,
                    (int)row.PendingCount, (int)row.InProgressCount, (int)row.CompletedCount, (int)row.CancelledCount);
        }

        // ── Table Bootstrapping ──

        public async Task EnsureTablesAsync()
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();

            var scripts = new[] { "062_CreateDailyTaskLogTables.sql", "081_CreateTaskAttachmentTable.sql", "082_CreateTaskCommentTable.sql", "083_AddTaskNumberToDailyTaskLog.sql", "085_AddPriorityToDailyTaskLog.sql", "087_CreateTaskCommentAttachmentTable.sql", "104_AddEnquiryClientToDailyTaskLog.sql" };
            foreach (var scriptFile in scripts)
            {
                var scriptPath = Helpers.SqlScriptPath.Resolve(scriptFile);
                if (!File.Exists(scriptPath)) continue;
                var sql = await File.ReadAllTextAsync(scriptPath);
                foreach (var batch in sql.Split(new[] { "\nGO\n", "\nGO\r\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!string.IsNullOrWhiteSpace(batch))
                        await conn.ExecuteAsync(batch);
                }
            }
        }

        // ── Attachments ──

        public async Task<IEnumerable<TaskAttachment>> GetAttachmentsAsync(int taskId)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QueryAsync<TaskAttachment>(
                @"SELECT a.Id, a.TaskId, a.FileName, a.OriginalName, a.FilePath, a.FileSize,
                         a.UploadedById, a.CreatedAt,
                         u.FullName AS UploadedByName
                  FROM TaskAttachment a
                  INNER JOIN UserMaster u ON u.Id = a.UploadedById
                  WHERE a.TaskId = @TaskId
                  ORDER BY a.CreatedAt DESC",
                new { TaskId = taskId });
        }

        public async Task<TaskAttachment?> GetAttachmentByIdAsync(int id)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QuerySingleOrDefaultAsync<TaskAttachment>(
                @"SELECT a.Id, a.TaskId, a.FileName, a.OriginalName, a.FilePath, a.FileSize,
                         a.UploadedById, a.CreatedAt,
                         u.FullName AS UploadedByName
                  FROM TaskAttachment a
                  INNER JOIN UserMaster u ON u.Id = a.UploadedById
                  WHERE a.Id = @Id",
                new { Id = id });
        }

        public async Task<int> AddAttachmentAsync(TaskAttachment attachment)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteScalarAsync<int>(
                @"INSERT INTO TaskAttachment (TaskId, FileName, OriginalName, FilePath, FileSize, UploadedById, CreatedAt)
                  VALUES (@TaskId, @FileName, @OriginalName, @FilePath, @FileSize, @UploadedById, GETDATE());
                  SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new { attachment.TaskId, attachment.FileName, attachment.OriginalName,
                      attachment.FilePath, attachment.FileSize, attachment.UploadedById });
        }

        public async Task<bool> DeleteAttachmentAsync(int id)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteAsync("DELETE FROM TaskAttachment WHERE Id = @Id", new { Id = id }) > 0;
        }

        // ── Comments ──

        public async Task<IEnumerable<TaskComment>> GetCommentsAsync(int taskId)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            var comments = (await conn.QueryAsync<TaskComment>(
                @"SELECT c.Id, c.TaskId, c.UserId, c.CommentText, c.CreatedAt,
                         u.FullName AS UserName, u.ProfileImagePath
                  FROM TaskComment c
                  INNER JOIN UserMaster u ON u.Id = c.UserId
                  WHERE c.TaskId = @TaskId
                  ORDER BY c.CreatedAt DESC, c.Id DESC",
                new { TaskId = taskId })).ToList();

            var files = (await conn.QueryAsync<TaskCommentAttachment>(
                "SELECT * FROM TaskCommentAttachment WHERE TaskId = @TaskId ORDER BY Id",
                new { TaskId = taskId })).ToLookup(a => a.CommentId);
            foreach (var c in comments) c.Attachments = files[c.Id].ToList();
            return comments;
        }

        public async Task AddCommentAttachmentAsync(TaskCommentAttachment a)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            await conn.ExecuteAsync(
                @"INSERT INTO TaskCommentAttachment (CommentId, TaskId, OriginalName, StoredName, FileSize, UploadedById)
                  VALUES (@CommentId, @TaskId, @OriginalName, @StoredName, @FileSize, @UploadedById)", a);
        }

        public async Task<TaskCommentAttachment?> GetCommentAttachmentAsync(int id)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.QuerySingleOrDefaultAsync<TaskCommentAttachment>(
                "SELECT * FROM TaskCommentAttachment WHERE Id = @id", new { id });
        }

        public async Task<int> AddCommentAsync(TaskComment comment)
        {
            using var conn = CreateConnection();
            await ((SqlConnection)conn).OpenAsync();
            return await conn.ExecuteScalarAsync<int>(
                @"INSERT INTO TaskComment (TaskId, UserId, CommentText, CreatedAt)
                  VALUES (@TaskId, @UserId, @CommentText, GETDATE());
                  SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new { comment.TaskId, comment.UserId, comment.CommentText });
        }

        // ── Private Helpers ──

        private async Task<string> GenerateTaskNumberAsync(IDbConnection conn)
        {
            var today = DateTime.Today;
            // Financial year starts April 1st
            var startYear = today.Month >= 4 ? today.Year : today.Year - 1;
            var fyPrefix = $"T-{(startYear % 100):00}{(startYear + 1) % 100:00}"; // e.g. T-2627

            var sql = @"
                SELECT MAX(CAST(SUBSTRING(TaskNumber, 8, 6) AS INT)) 
                FROM DailyTaskLog 
                WHERE TaskNumber LIKE @Prefix + '%' AND ISNUMERIC(SUBSTRING(TaskNumber, 8, 6)) = 1";
            
            var maxNumber = await conn.ExecuteScalarAsync<int?>(sql, new { Prefix = fyPrefix }) ?? 0;
            return $"{fyPrefix}{(maxNumber + 1):D6}";
        }

        /// <summary>Active enquiry clients, plus <paramref name="includeId"/> (a task's current client) even if inactive.</summary>
        public async Task<List<Models.ViewModels.TaskClientOption>> GetClientOptionsAsync(int? includeId = null)
        {
            using var conn = CreateConnection();
            return (await conn.QueryAsync<Models.ViewModels.TaskClientOption>(@"
                SELECT Id, CompanyName, ClientCode, IsActive FROM EnquiryClient
                WHERE IsActive = 1 OR Id = @includeId ORDER BY CompanyName", new { includeId })).ToList();
        }

        /// <summary>Clients used on at least one task (filter list), so old/inactive ones stay filterable.</summary>
        public async Task<List<Models.ViewModels.TaskClientOption>> GetClientsUsedOnTasksAsync()
        {
            using var conn = CreateConnection();
            return (await conn.QueryAsync<Models.ViewModels.TaskClientOption>(@"
                IF COL_LENGTH('dbo.DailyTaskLog','EnquiryClientId') IS NOT NULL
                    SELECT ec.Id, ec.CompanyName, ec.ClientCode, ec.IsActive FROM EnquiryClient ec
                    WHERE EXISTS (SELECT 1 FROM DailyTaskLog t WHERE t.EnquiryClientId = ec.Id)
                    ORDER BY ec.CompanyName")).ToList();
        }

        private static void AppendFilters(ref string sql, DynamicParameters p,
            DateTime? from, DateTime? to, int? taskTypeId, int? categoryId, string? status, string? search, int? priorityId,
            int? enquiryClientId = null)
        {
            if (enquiryClientId.HasValue) { sql += " AND t.EnquiryClientId = @EnquiryClientId"; p.Add("EnquiryClientId", enquiryClientId.Value); }
            if (from.HasValue) { sql += " AND t.TaskDate >= @From"; p.Add("From", from.Value); }
            if (to.HasValue) { sql += " AND t.TaskDate <= @To"; p.Add("To", to.Value); }
            if (taskTypeId.HasValue) { sql += " AND t.TaskTypeId = @TaskTypeId"; p.Add("TaskTypeId", taskTypeId.Value); }
            if (categoryId.HasValue) { sql += " AND t.TaskCategoryId = @CategoryId"; p.Add("CategoryId", categoryId.Value); }
            if (!string.IsNullOrWhiteSpace(status)) { sql += " AND t.Status = @Status"; p.Add("Status", status); }
            if (priorityId.HasValue) { sql += " AND t.PriorityId = @PriorityId"; p.Add("PriorityId", priorityId.Value); }
            if (!string.IsNullOrWhiteSpace(search))
            {
                sql += " AND (t.TaskTitle LIKE @Search OR t.Description LIKE @Search)";
                p.Add("Search", $"%{search}%");
            }
        }
    }
}
