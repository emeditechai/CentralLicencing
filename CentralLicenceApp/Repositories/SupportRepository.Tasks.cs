using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CentralLicenceApp.Repositories
{
    public partial interface ISupportRepository
    {
        Task<List<SupportTask>> GetTasksAsync(SupportTaskFilter filter);
        /// <summary>One task with its mapped tickets and tasks (readable text), entries and history.</summary>
        Task<SupportTask?> GetTaskAsync(int id, int? ownerId);
        /// <summary>Open tasks of a user with their mapped tickets and tasks, for the visit / call form.</summary>
        Task<List<SupportTask>> GetOpenTasksAsync(int userId);
        Task<List<SupportTaskClient>> GetTaskClientsAsync();
        Task<List<EnquiryClientContact>> GetContactsAsync(int clientId);
        /// <summary>Creates or changes a task. A client the person does not look after yet is added to their clients.</summary>
        Task<(int Id, bool ClientAdded, string? Error)> SaveTaskAsync(SupportTask task, IReadOnlyCollection<int> ticketIds, IReadOnlyCollection<int> taskIds, int byUserId);
        Task MarkTaskSeenAsync(int id, int userId);
        Task<string?> CompleteTaskAsync(int id, int byUserId, int? ownerId);
        Task<string?> CancelTaskAsync(int id, string reason, int byUserId);
        Task<string?> ReopenTaskAsync(int id, int byUserId);
        Task<SupportNotifyPerson?> GetNotifyPersonAsync(int userId);
        /// <summary>Active core members and whoever gave the task to the person, without <paramref name="exceptUserId"/>.</summary>
        Task<List<SupportNotifyPerson>> GetCallNotifyPeopleAsync(int callId, int exceptUserId);
    }

    public partial class SupportRepository
    {
        private const string SupportTaskSelect = @"
            SELECT t.*, c.CompanyName AS ClientName, c.ClientCode, c.City AS ClientCity, p.PriorityName, p.ColorCode AS PriorityColor,
                   COALESCE(NULLIF(u.FullName, ''), u.Username) AS AssignedToName, COALESCE(NULLIF(b.FullName, ''), b.Username) AS CreatedByName,
                   (SELECT COUNT(*) FROM SupportCall s WHERE s.SupportTaskId = t.Id AND s.IsDeleted = 0) AS EntryCount
            FROM SupportTask t
            JOIN EnquiryClient c ON c.Id = t.EnquiryClientId
            JOIN TicketPriorityMaster p ON p.Id = t.PriorityId
            JOIN UserMaster u ON u.Id = t.AssignedToUserId
            LEFT JOIN UserMaster b ON b.Id = t.CreatedByUserId";

        public async Task<List<SupportTask>> GetTasksAsync(SupportTaskFilter f)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportTask>(SupportTaskSelect + @"
                WHERE (@UserId IS NULL OR t.AssignedToUserId = @UserId)
                  AND (@ClientId IS NULL OR t.EnquiryClientId = @ClientId)
                  AND (@Type IS NULL OR t.CallType = @Type)
                  AND (@Status IS NULL OR t.Status = @Status)
                  AND (@OpenOnly = 0 OR t.Status IN ('Assigned', 'InProgress'))
                  AND (@Search IS NULL OR CHARINDEX(@Search, t.TaskNo) > 0 OR CHARINDEX(@Search, t.Title) > 0 OR CHARINDEX(@Search, c.CompanyName) > 0
                       OR EXISTS (SELECT 1 FROM SupportTaskTicket l JOIN HelpDeskTicket x ON x.Id = l.TicketId WHERE l.SupportTaskId = t.Id AND CHARINDEX(@Search, x.TicketNumber) > 0)
                       OR EXISTS (SELECT 1 FROM SupportTaskDailyTask l JOIN DailyTaskLog x ON x.Id = l.TaskId WHERE l.SupportTaskId = t.Id AND CHARINDEX(@Search, x.TaskNumber) > 0))
                ORDER BY CASE WHEN t.Status IN ('Assigned', 'InProgress') THEN 0 ELSE 1 END, CASE WHEN t.DueDate < CAST(GETDATE() AS DATE) THEN 0 ELSE 1 END,
                         p.SortOrder DESC, COALESCE(t.DueDate, '9999-12-31'), t.Id DESC", f)).ToList();
        }

        private static readonly string TaskTicketsSql = $@"
            SELECT x.Id, x.Number, x.Title, x.Status, x.EnquiryClientId, l.SupportTaskId, d.Description, d.CreatedAt, p.PriorityName
            FROM ({TicketSelect}) x JOIN SupportTaskTicket l ON l.TicketId = x.Id JOIN HelpDeskTicket d ON d.Id = x.Id LEFT JOIN TicketPriorityMaster p ON p.Id = d.PriorityId
            WHERE l.SupportTaskId IN @ids ORDER BY x.Number;";
        private static readonly string TaskDailyTasksSql = $@"
            SELECT x.Id, x.Number, x.Title, x.Status, x.EnquiryClientId, l.SupportTaskId, d.Description, d.CreatedAt, p.PriorityName
            FROM ({TaskSelect}) x JOIN SupportTaskDailyTask l ON l.TaskId = x.Id JOIN DailyTaskLog d ON d.Id = x.Id LEFT JOIN TicketPriorityMaster p ON p.Id = d.PriorityId
            WHERE l.SupportTaskId IN @ids ORDER BY x.Number;";

        private static async Task LoadLinksAsync(SqlConnection conn, List<SupportTask> tasks)
        {
            if (tasks.Count == 0) return;
            using var multi = await conn.QueryMultipleAsync(TaskTicketsSql + TaskDailyTasksSql, new { ids = tasks.Select(t => t.Id) });
            var tickets = (await multi.ReadAsync<SupportLink>()).ToLookup(x => x.SupportTaskId);
            var daily = (await multi.ReadAsync<SupportLink>()).ToLookup(x => x.SupportTaskId);
            foreach (var t in tasks) (t.Tickets, t.Tasks) = (tickets[t.Id].ToList(), daily[t.Id].ToList());
        }

        public async Task<SupportTask?> GetTaskAsync(int id, int? ownerId)
        {
            using var conn = Conn();
            var task = await conn.QuerySingleOrDefaultAsync<SupportTask>(SupportTaskSelect + " WHERE t.Id = @id AND (@ownerId IS NULL OR t.AssignedToUserId = @ownerId)", new { id, ownerId });
            if (task == null) return null;
            await LoadLinksAsync(conn, new() { task });
            task.Entries = (await conn.QueryAsync<SupportCall>(CallSelect + " AND s.SupportTaskId = @id ORDER BY s.StartAt DESC, s.Id DESC", new { id })).ToList();
            task.History = (await conn.QueryAsync<SupportCallHistory>(@"
                SELECT h.Action, h.Remarks, h.At, COALESCE(NULLIF(u.FullName, ''), u.Username) AS ByName FROM SupportTaskHistory h LEFT JOIN UserMaster u ON u.Id = h.ByUserId
                WHERE h.SupportTaskId = @id ORDER BY h.Id DESC", new { id })).ToList();
            return task;
        }

        public async Task<List<SupportTask>> GetOpenTasksAsync(int userId)
        {
            var tasks = await GetTasksAsync(new SupportTaskFilter { UserId = userId, OpenOnly = true });
            using var conn = Conn();
            await LoadLinksAsync(conn, tasks);
            return tasks;
        }

        public async Task<List<SupportTaskClient>> GetTaskClientsAsync()
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportTaskClient>(@"
                SELECT c.Id, c.CompanyName, c.City,
                       (SELECT STRING_AGG(CAST(a.UserId AS VARCHAR(10)), ',') FROM SupportClientAssignment a WHERE a.EnquiryClientId = c.Id AND a.EndedAt IS NULL) AS UserIds
                FROM EnquiryClient c WHERE c.IsActive = 1 ORDER BY c.CompanyName")).ToList();
        }

        public async Task<List<EnquiryClientContact>> GetContactsAsync(int clientId)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<EnquiryClientContact>("SELECT * FROM EnquiryClientContact WHERE EnquiryClientId = @clientId ORDER BY IsPrimary DESC, Id", new { clientId })).ToList();
        }

        public async Task<(int Id, bool ClientAdded, string? Error)> SaveTaskAsync(SupportTask task, IReadOnlyCollection<int> ticketIds, IReadOnlyCollection<int> taskIds, int byUserId)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var isNew = task.IsUnsaved;
            var holder = isNew ? task.AssignedToUserId : await conn.ExecuteScalarAsync<int?>("SELECT AssignedToUserId FROM SupportTask WHERE Id = @Id", task, tx);
            if (holder == null) return (0, false, "This task no longer exists.");
            foreach (var userId in new[] { holder.Value, task.AssignedToUserId }.Distinct().OrderBy(x => x)) await LockUserAsync(conn, tx, userId);   // same order everywhere, so two changes never wait for each other

            string what;
            string? detail = null;
            if (isNew) what = "Assigned";
            else
            {
                var old = await conn.QuerySingleAsync<SupportTask>(SupportTaskSelect + " WHERE t.Id = @Id", task, tx);
                if (old.AssignedToUserId != holder) return (0, false, "Someone else has just changed this task. Reload the page and try again.");
                if (!old.IsOpen) return (0, false, $"{old.TaskNo} is {SupportTaskStatuses.Label(old.Status).ToLowerInvariant()}. Reopen it before changing it.");
                var moved = old.AssignedToUserId != task.AssignedToUserId;
                if (old.EntryCount > 0 && (moved || old.EnquiryClientId != task.EnquiryClientId || old.CallType != task.CallType))
                    return (0, false, "Work is already logged for this task, so the client, support type and person can't change. Cancel it and create a new task instead.");
                (what, detail) = moved ? ("Reassigned", $"Earlier with {old.AssignedToName}") : ("Changed", null);
                if (!moved) task.SeenAt = old.SeenAt;
            }

            var clientAdded = await conn.ExecuteAsync(@"
                INSERT INTO SupportClientAssignment (UserId, EnquiryClientId, AssignedByUserId)
                SELECT @AssignedToUserId, c.Id, @byUserId FROM EnquiryClient c WHERE c.Id = @EnquiryClientId AND c.IsActive = 1
                  AND NOT EXISTS (SELECT 1 FROM SupportClientAssignment a WHERE a.UserId = @AssignedToUserId AND a.EnquiryClientId = c.Id AND a.EndedAt IS NULL)",
                new { task.AssignedToUserId, task.EnquiryClientId, byUserId }, tx) > 0;

            var p = new DynamicParameters(task);
            p.Add("By", byUserId);
            if (isNew)
                task.Id = await conn.ExecuteScalarAsync<int>(@"
                    INSERT INTO SupportTask (EnquiryClientId, CallType, PriorityId, AssignedToUserId, Title, Instructions, DueDate, CreatedByUserId)
                    VALUES (@EnquiryClientId, @CallType, @PriorityId, @AssignedToUserId, @Title, @Instructions, @DueDate, @By);
                    SELECT CAST(SCOPE_IDENTITY() AS INT);", p, tx);
            else
                await conn.ExecuteAsync(@"
                    UPDATE SupportTask SET EnquiryClientId = @EnquiryClientId, CallType = @CallType, PriorityId = @PriorityId, AssignedToUserId = @AssignedToUserId, Title = @Title,
                           Instructions = @Instructions, DueDate = @DueDate, SeenAt = @SeenAt, UpdatedByUserId = @By, UpdatedAt = GETDATE() WHERE Id = @Id", p, tx);

            var id = task.Id;
            await conn.ExecuteAsync("DELETE FROM SupportTaskTicket WHERE SupportTaskId = @id; DELETE FROM SupportTaskDailyTask WHERE SupportTaskId = @id;", new { id }, tx);
            foreach (var linkId in ticketIds.Distinct()) await conn.ExecuteAsync("INSERT INTO SupportTaskTicket (SupportTaskId, TicketId) VALUES (@id, @linkId)", new { id, linkId }, tx);
            foreach (var linkId in taskIds.Distinct()) await conn.ExecuteAsync("INSERT INTO SupportTaskDailyTask (SupportTaskId, TaskId) VALUES (@id, @linkId)", new { id, linkId }, tx);
            await AddTaskHistoryAsync(conn, tx, id, what, detail, byUserId);
            tx.Commit();
            return (id, clientAdded, null);
        }

        public async Task MarkTaskSeenAsync(int id, int userId)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                UPDATE SupportTask SET SeenAt = GETDATE() WHERE Id = @id AND AssignedToUserId = @userId AND SeenAt IS NULL;
                IF @@ROWCOUNT > 0 INSERT INTO SupportTaskHistory (SupportTaskId, Action, ByUserId) VALUES (@id, N'Opened', @userId);", new { id, userId });
        }

        public Task<string?> CompleteTaskAsync(int id, int byUserId, int? ownerId) => ChangeTaskAsync(id, ownerId, byUserId, async (conn, tx, task) =>
        {
            if (!task.IsOpen) return $"{task.TaskNo} is already {SupportTaskStatuses.Label(task.Status).ToLowerInvariant()}.";
            var marked = await conn.ExecuteAsync(@"
                UPDATE SupportCall SET CompletesTask = 1 WHERE Id = (SELECT TOP 1 Id FROM SupportCall WHERE SupportTaskId = @id AND IsDeleted = 0 AND Status <> 'Rejected' ORDER BY StartAt DESC, Id DESC)", new { id }, tx);
            return marked == 0 ? "Nothing is logged for this task yet, so it can't be completed." : null;
        });

        public Task<string?> CancelTaskAsync(int id, string reason, int byUserId) => ChangeTaskAsync(id, null, byUserId, async (conn, tx, task) =>
        {
            if (!task.IsOpen) return $"{task.TaskNo} is already {SupportTaskStatuses.Label(task.Status).ToLowerInvariant()}.";
            await conn.ExecuteAsync("UPDATE SupportTask SET Status = 'Cancelled', CancelReason = @reason, UpdatedByUserId = @byUserId, UpdatedAt = GETDATE() WHERE Id = @id", new { id, reason, byUserId }, tx);
            await AddTaskHistoryAsync(conn, tx, id, "Cancelled", reason, byUserId);
            return null;
        });

        public Task<string?> ReopenTaskAsync(int id, int byUserId) => ChangeTaskAsync(id, null, byUserId, async (conn, tx, task) =>
        {
            if (task.IsOpen) return $"{task.TaskNo} is already open.";
            // The support user must still look after the client to log anything.
            await conn.ExecuteAsync(@"
                UPDATE SupportCall SET CompletesTask = 0 WHERE SupportTaskId = @id;
                UPDATE SupportTask SET Status = 'Assigned', CancelReason = NULL, UpdatedByUserId = @byUserId, UpdatedAt = GETDATE() WHERE Id = @id;
                INSERT INTO SupportClientAssignment (UserId, EnquiryClientId, AssignedByUserId)
                SELECT t.AssignedToUserId, t.EnquiryClientId, @byUserId FROM SupportTask t WHERE t.Id = @id
                  AND NOT EXISTS (SELECT 1 FROM SupportClientAssignment a WHERE a.UserId = t.AssignedToUserId AND a.EnquiryClientId = t.EnquiryClientId AND a.EndedAt IS NULL);", new { id, byUserId }, tx);
            await AddTaskHistoryAsync(conn, tx, id, "Reopened", null, byUserId);
            return null;
        });

        private const string NotifySelect = @"
            SELECT u.Id, COALESCE(NULLIF(LTRIM(RTRIM(u.FullName)), ''), u.Username) AS Name, u.Email, u.PhoneNumber,
                   CAST(CASE WHEN u.Username = 'admin' OR EXISTS (SELECT 1 FROM RoleMaster r WHERE r.RoleName IN @roles
                        AND (r.Id = u.RoleId OR EXISTS (SELECT 1 FROM UserRoleMap m WHERE m.UserId = u.Id AND m.RoleId = r.Id))) THEN 1 ELSE 0 END AS BIT) AS CanOpen
            FROM UserMaster u WHERE u.IsActive = 1";

        public async Task<SupportNotifyPerson?> GetNotifyPersonAsync(int userId)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<SupportNotifyPerson>(NotifySelect + " AND u.Id = @userId", new { userId, roles = SupportRoles.Access.Split(',') });
        }

        public async Task<List<SupportNotifyPerson>> GetCallNotifyPeopleAsync(int callId, int exceptUserId)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportNotifyPerson>(NotifySelect + @" AND u.Id <> @exceptUserId
                AND (u.IsCoreMember = 1 OR u.Id = (SELECT TOP 1 h.ByUserId FROM SupportTaskHistory h JOIN SupportCall s ON s.SupportTaskId = h.SupportTaskId
                                                   WHERE s.Id = @callId AND h.Action IN (N'Assigned', N'Reassigned') ORDER BY h.Id DESC))
                ORDER BY u.Id", new { callId, exceptUserId, roles = SupportRoles.Managers.Split(',') })).ToList();
        }

        private async Task<string?> ChangeTaskAsync(int id, int? ownerId, int byUserId, Func<SqlConnection, SqlTransaction, SupportTask, Task<string?>> change)
        {
            const string sql = "SELECT * FROM SupportTask WHERE Id = @id AND (@ownerId IS NULL OR AssignedToUserId = @ownerId)";
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var found = await conn.QuerySingleOrDefaultAsync<SupportTask>(sql, new { id, ownerId }, tx);
            if (found == null) return "This task no longer exists.";
            await LockUserAsync(conn, tx, found.AssignedToUserId);
            var task = await conn.QuerySingleOrDefaultAsync<SupportTask>(sql, new { id, ownerId }, tx);
            if (task == null || task.AssignedToUserId != found.AssignedToUserId) return "Someone else has just changed this task. Reload the page and try again.";
            if (await change(conn, tx, task) is { } error) return error;
            await RefreshTaskAsync(conn, tx, id, byUserId);
            tx.Commit();
            return null;
        }

        /// <summary>
        /// The status follows the entries: completed by one that says so, in progress with any other, assigned without.
        /// A rejected entry no longer completes the task, so the work can be corrected or logged again.
        /// </summary>
        private static async Task RefreshTaskAsync(SqlConnection conn, SqlTransaction tx, int? taskId, int byUserId)
        {
            if (taskId == null) return;
            var (old, now, entry) = await conn.QuerySingleAsync<(string, string, string?)>(@"
                SELECT t.Status, CASE WHEN t.Status = 'Cancelled' THEN t.Status WHEN d.CallNo IS NOT NULL THEN 'Completed'
                                      WHEN EXISTS (SELECT 1 FROM SupportCall s WHERE s.SupportTaskId = t.Id AND s.IsDeleted = 0) THEN 'InProgress' ELSE 'Assigned' END, d.CallNo
                FROM SupportTask t
                OUTER APPLY (SELECT TOP 1 s.CallNo FROM SupportCall s WHERE s.SupportTaskId = t.Id AND s.IsDeleted = 0 AND s.Status <> 'Rejected' AND s.CompletesTask = 1 ORDER BY s.Id DESC) d
                WHERE t.Id = @taskId", new { taskId }, tx);
            if (old == now) return;
            await conn.ExecuteAsync("UPDATE SupportTask SET Status = @now, CompletedAt = CASE WHEN @now = 'Completed' THEN GETDATE() END WHERE Id = @taskId", new { taskId, now }, tx);
            await AddTaskHistoryAsync(conn, tx, taskId.Value, SupportTaskStatuses.Label(now), now == SupportTaskStatuses.Completed ? $"With {entry}" : null, byUserId);
        }

        private static Task AddTaskHistoryAsync(SqlConnection conn, SqlTransaction tx, int taskId, string action, string? remarks, int byUserId) =>
            conn.ExecuteAsync("INSERT INTO SupportTaskHistory (SupportTaskId, Action, Remarks, ByUserId) VALUES (@taskId, @action, @remarks, @byUserId)", new { taskId, action, remarks, byUserId }, tx);
    }
}
