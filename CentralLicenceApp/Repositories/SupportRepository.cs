using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using CentralLicenceApp.Services;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CentralLicenceApp.Repositories
{
    /// <summary>
    /// Business Unit › Support Calls &amp; Visits: client assignment, pay setup and the visit / call log.
    /// Methods that change something return an error text for the user, or null when it worked.
    /// <c>ownerId</c> limits a call to that user's own entries; null means an administrator, who may open all of them.
    /// </summary>
    public partial interface ISupportRepository
    {
        /// <summary>Creates the Support role, tables and menus if missing (111, 112). Needs the enquiry, ticket and task tables.</summary>
        Task EnsureSchemaAsync();

        Task<List<SupportUser>> GetUsersAsync();
        Task<SupportUser?> GetUserAsync(int id);

        /// <summary>Active clients assigned to the user now, with their contacts.</summary>
        Task<List<SupportClient>> GetClientsAsync(int userId);
        Task<List<SupportClientChoice>> GetClientChoicesAsync(int userId);
        Task<Dictionary<int, List<string>>> GetClientNamesByUserAsync();
        /// <summary>True when the client is assigned to the user, or the user already has an entry for it.</summary>
        Task<bool> CanUseClientAsync(int userId, int clientId);
        /// <summary>Refuses to take away a client with an open task of this user.</summary>
        Task<(int Added, int Removed, string? Error)> SaveClientsAsync(int userId, IReadOnlyCollection<int> clientIds, int byUserId);

        Task<List<SupportPayTerm>> GetTermsAsync(int? userId = null);
        Task<SupportPayTerm?> GetTermAsync(int userId, string callType, DateTime day);
        /// <summary>Last day with an approved entry: pay can only change after it.</summary>
        Task<DateTime?> GetLastApprovedDayAsync(int userId, string callType);
        /// <summary>First day with an entry that has no pay setup yet.</summary>
        Task<DateTime?> GetFirstUnpricedDayAsync(int userId, string callType);
        Task<string?> SaveTermAsync(SupportPayTerm term, int byUserId);
        Task<string?> DeleteTermAsync(int id, int byUserId);

        Task<List<SupportCall>> GetCallsAsync(SupportCallFilter filter);
        Task<List<SupportClient>> GetLoggedClientsAsync(int? ownerId);
        /// <summary>How many entries have this status, and the day of the oldest one.</summary>
        Task<(int Count, DateTime? Oldest)> CountByStatusAsync(string status, int? ownerId);
        Task<SupportCall?> GetCallAsync(int id, int? ownerId);
        /// <summary>An earlier entry of the same day that must be decided first, because it takes the day's first hours.</summary>
        Task<SupportCall?> GetEarlierWaitingAsync(SupportCall call);
        Task<SupportPayResult> PreviewPayAsync(int userId, string callType, DateTime startAt, int minutes, int? editingId);
        /// <summary>Creates (<see cref="SupportCall.IsNew"/>) or updates an entry with its trips, links and files, and works out the pay again.</summary>
        Task<(int Id, string? Error)> SaveCallAsync(SupportCall call, IReadOnlyCollection<int> ticketIds, IReadOnlyCollection<int> taskIds,
            IReadOnlyCollection<SupportCallFile> newFiles, IReadOnlyCollection<int> removeFileIds, int byUserId, int? ownerId);
        Task<string?> ApproveAsync(int id, decimal? travelApproved, string? remarks, int byUserId);
        Task<string?> RejectAsync(int id, string remarks, int byUserId);
        Task<string?> ReopenAsync(int id, int byUserId);
        Task<string?> DeleteCallAsync(int id, int byUserId, int? ownerId);
        Task<SupportCallFile?> GetFileAsync(int id);

        /// <summary>Tickets of the client, then ones with no client recorded. Others' tickets without a client are found only by their exact number.</summary>
        Task<List<SupportLink>> SearchTicketsAsync(int clientId, string? search, int userId, bool showAll);
        Task<List<SupportLink>> SearchTasksAsync(int clientId, string? search, int userId, bool showAll);
        Task<List<SupportLink>> GetTicketsByNumberAsync(IReadOnlyCollection<string> numbers);
        Task<List<SupportLink>> GetTasksByNumberAsync(IReadOnlyCollection<string> numbers);
    }

    public partial class SupportRepository : ISupportRepository
    {
        private readonly string _cs;
        public SupportRepository(string connectionString) => _cs = connectionString;
        private SqlConnection Conn() => new(_cs);

        public async Task EnsureSchemaAsync()
        {
            using var conn = Conn();
            foreach (var script in new[] { "111_CreateSupportCalls.sql", "112_CreateSupportTasks.sql" })
            {
                var path = Helpers.SqlScriptPath.Resolve(script);
                if (!File.Exists(path)) continue;
                var sql = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n");
                foreach (var batch in sql.Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries))
                    if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
            }
        }

        // ── Users ──────────────────────────────────────────────────────────

        private const string UserSelect = @"
            SELECT * FROM (
                SELECT u.Id, COALESCE(NULLIF(LTRIM(RTRIM(u.FullName)), ''), u.Username) AS Name, u.Username, u.PhoneNumber, u.Email, u.IsActive,
                       CAST(CASE WHEN EXISTS (SELECT 1 FROM RoleMaster r WHERE r.RoleName = N'Support' AND r.IsActive = 1
                                              AND (r.Id = u.RoleId OR EXISTS (SELECT 1 FROM UserRoleMap m WHERE m.UserId = u.Id AND m.RoleId = r.Id)))
                                 THEN 1 ELSE 0 END AS BIT) AS HasRole
                FROM UserMaster u) x";

        public async Task<List<SupportUser>> GetUsersAsync()
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportUser>(UserSelect + @"
                WHERE (x.HasRole = 1 AND x.IsActive = 1) OR EXISTS (SELECT 1 FROM SupportCall c WHERE c.UserId = x.Id AND c.IsDeleted = 0)
                   OR EXISTS (SELECT 1 FROM SupportTask t WHERE t.AssignedToUserId = x.Id)
                ORDER BY x.Name")).ToList();
        }

        public async Task<SupportUser?> GetUserAsync(int id)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<SupportUser>(UserSelect + " WHERE x.Id = @id", new { id });
        }

        // ── Client assignment ──────────────────────────────────────────────

        public async Task<List<SupportClient>> GetClientsAsync(int userId)
        {
            using var conn = Conn();
            using var multi = await conn.QueryMultipleAsync(@"
                SELECT c.Id, c.ClientCode, c.CompanyName, c.Address, c.City, c.State, c.IsActive, a.AssignedAt,
                       (SELECT MAX(s.StartAt) FROM SupportCall s WHERE s.UserId = @userId AND s.EnquiryClientId = c.Id AND s.CallType = 'Visit' AND s.IsDeleted = 0 AND s.Status <> 'Rejected') AS LastVisitAt,
                       (SELECT MAX(s.StartAt) FROM SupportCall s WHERE s.UserId = @userId AND s.EnquiryClientId = c.Id AND s.CallType = 'Phone' AND s.IsDeleted = 0 AND s.Status <> 'Rejected') AS LastPhoneAt
                FROM SupportClientAssignment a
                JOIN EnquiryClient c ON c.Id = a.EnquiryClientId
                WHERE a.UserId = @userId AND a.EndedAt IS NULL
                  AND (c.IsActive = 1 OR EXISTS (SELECT 1 FROM SupportTask t WHERE t.AssignedToUserId = @userId AND t.EnquiryClientId = c.Id AND t.Status IN ('Assigned', 'InProgress')))
                ORDER BY c.CompanyName;

                SELECT k.* FROM EnquiryClientContact k
                JOIN SupportClientAssignment a ON a.EnquiryClientId = k.EnquiryClientId AND a.UserId = @userId AND a.EndedAt IS NULL
                ORDER BY k.IsPrimary DESC, k.Id;", new { userId });
            var clients = (await multi.ReadAsync<SupportClient>()).ToList();
            var contacts = (await multi.ReadAsync<EnquiryClientContact>()).ToLookup(k => k.EnquiryClientId);
            foreach (var c in clients) c.Contacts = contacts[c.Id].ToList();
            return clients;
        }

        public async Task<List<SupportClientChoice>> GetClientChoicesAsync(int userId)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportClientChoice>(@"
                SELECT c.Id, c.ClientCode, c.CompanyName, c.City, c.IsActive, CAST(CASE WHEN a.Id IS NULL THEN 0 ELSE 1 END AS BIT) AS Assigned,
                       (SELECT STRING_AGG(COALESCE(NULLIF(u.FullName, ''), u.Username), ', ') FROM SupportClientAssignment o JOIN UserMaster u ON u.Id = o.UserId
                        WHERE o.EnquiryClientId = c.Id AND o.EndedAt IS NULL AND o.UserId <> @userId) AS AlsoAssignedTo
                FROM EnquiryClient c
                LEFT JOIN SupportClientAssignment a ON a.EnquiryClientId = c.Id AND a.UserId = @userId AND a.EndedAt IS NULL
                WHERE c.IsActive = 1 OR a.Id IS NOT NULL
                ORDER BY CASE WHEN a.Id IS NULL THEN 1 ELSE 0 END, c.CompanyName", new { userId })).ToList();
        }

        public async Task<Dictionary<int, List<string>>> GetClientNamesByUserAsync()
        {
            using var conn = Conn();
            return (await conn.QueryAsync<(int UserId, string Name)>(@"
                SELECT a.UserId, c.CompanyName FROM SupportClientAssignment a JOIN EnquiryClient c ON c.Id = a.EnquiryClientId
                WHERE a.EndedAt IS NULL ORDER BY c.CompanyName")).GroupBy(x => x.UserId).ToDictionary(g => g.Key, g => g.Select(x => x.Name).ToList());
        }

        private const string CanUseClientSql = @"
            SELECT CASE WHEN EXISTS (SELECT 1 FROM SupportClientAssignment a JOIN EnquiryClient c ON c.Id = a.EnquiryClientId AND c.IsActive = 1
                                     WHERE a.UserId = @userId AND a.EnquiryClientId = @clientId AND a.EndedAt IS NULL) THEN 1 ELSE 0 END";

        public async Task<bool> CanUseClientAsync(int userId, int clientId)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<int>(CanUseClientSql, new { userId, clientId }) == 1
                || await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM SupportCall WHERE UserId = @userId AND EnquiryClientId = @clientId AND IsDeleted = 0", new { userId, clientId }) > 0;
        }

        public async Task<(int Added, int Removed, string? Error)> SaveClientsAsync(int userId, IReadOnlyCollection<int> clientIds, int byUserId)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            await LockUserAsync(conn, tx, userId);
            var now = (await conn.QueryAsync<int>("SELECT EnquiryClientId FROM SupportClientAssignment WHERE UserId = @userId AND EndedAt IS NULL", new { userId }, tx)).ToHashSet();
            var remove = now.Except(clientIds).ToList();
            var add = clientIds.Except(now).ToList();
            var busy = remove.Count == 0 ? new() : (await conn.QueryAsync<string>(@"
                SELECT c.CompanyName + ' (' + t.TaskNo + ')' FROM SupportTask t JOIN EnquiryClient c ON c.Id = t.EnquiryClientId
                WHERE t.AssignedToUserId = @userId AND t.Status IN ('Assigned', 'InProgress') AND t.EnquiryClientId IN @remove ORDER BY t.Id", new { userId, remove }, tx)).ToList();
            if (busy.Count > 0) return (0, 0, $"Nothing was saved. These clients still have open tasks for this person: {string.Join(", ", busy)}. Complete or cancel the tasks first.");
            var removed = 0;
            var added = 0;
            foreach (var clientId in remove)
                removed += await conn.ExecuteAsync("UPDATE SupportClientAssignment SET EndedAt = GETDATE(), EndedByUserId = @byUserId WHERE UserId = @userId AND EnquiryClientId = @clientId AND EndedAt IS NULL",
                    new { userId, clientId, byUserId }, tx);
            foreach (var clientId in add)
                added += await conn.ExecuteAsync("INSERT INTO SupportClientAssignment (UserId, EnquiryClientId, AssignedByUserId) SELECT @userId, Id, @byUserId FROM EnquiryClient WHERE Id = @clientId AND IsActive = 1",
                    new { userId, clientId, byUserId }, tx);
            tx.Commit();
            return (added, removed, null);
        }

        // ── Pay setup ──────────────────────────────────────────────────────

        private const string TermSelect = "SELECT t.*, COALESCE(NULLIF(u.FullName, ''), u.Username) AS CreatedByName FROM SupportPayTerm t LEFT JOIN UserMaster u ON u.Id = COALESCE(t.UpdatedByUserId, t.CreatedByUserId)";

        public async Task<List<SupportPayTerm>> GetTermsAsync(int? userId = null)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportPayTerm>(TermSelect + " WHERE (@userId IS NULL OR t.UserId = @userId) ORDER BY t.UserId, t.CallType DESC, t.EffectiveFrom DESC", new { userId })).ToList();
        }

        public async Task<SupportPayTerm?> GetTermAsync(int userId, string callType, DateTime day)
        {
            using var conn = Conn();
            return TermOn(await TermsOfAsync(conn, null, userId, callType), day);
        }

        private static async Task<List<SupportPayTerm>> TermsOfAsync(SqlConnection conn, SqlTransaction? tx, int userId, string callType) =>
            (await conn.QueryAsync<SupportPayTerm>("SELECT * FROM SupportPayTerm WHERE UserId = @userId AND CallType = @callType", new { userId, callType }, tx)).ToList();

        private static SupportPayTerm? TermOn(IEnumerable<SupportPayTerm> terms, DateTime day) =>
            terms.Where(t => t.EffectiveFrom <= day.Date).OrderByDescending(t => t.EffectiveFrom).FirstOrDefault();

        private const string LastApprovedSql = "SELECT MAX(CallDate) FROM SupportCall WHERE UserId = @userId AND CallType = @callType AND Status = 'Approved' AND IsDeleted = 0";

        public async Task<DateTime?> GetLastApprovedDayAsync(int userId, string callType)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<DateTime?>(LastApprovedSql, new { userId, callType });
        }

        public async Task<DateTime?> GetFirstUnpricedDayAsync(int userId, string callType)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<DateTime?>(
                "SELECT MIN(CallDate) FROM SupportCall WHERE UserId = @userId AND CallType = @callType AND Status = 'Submitted' AND PayTermId IS NULL AND IsDeleted = 0", new { userId, callType });
        }

        private static string ApprovedAlready(string callType, DateTime last) =>
            $"{SupportCallTypes.Plural(callType)} up to {last:dd MMM yyyy} are already approved with the earlier pay. Choose a later date, or reopen those entries first.";

        public async Task<string?> SaveTermAsync(SupportPayTerm term, int byUserId)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            await LockUserAsync(conn, tx, term.UserId);
            var last = await conn.ExecuteScalarAsync<DateTime?>(LastApprovedSql, new { userId = term.UserId, callType = term.CallType }, tx);
            if (last >= term.EffectiveFrom.Date) return ApprovedAlready(term.CallType, last.Value);

            var p = new DynamicParameters(term);
            p.Add("By", byUserId);
            var updated = await conn.ExecuteAsync(@"
                UPDATE SupportPayTerm SET PayBasis = @PayBasis, BaseHours = @BaseHours, BaseAmount = @BaseAmount, ExtraHourRate = @ExtraHourRate, HoursPer = @HoursPer,
                       ShortRule = @ShortRule, ExtraRule = @ExtraRule, PerCallAmount = @PerCallAmount, TravelRatePerKm = @TravelRatePerKm, UpdatedByUserId = @By, UpdatedAt = GETDATE()
                WHERE UserId = @UserId AND CallType = @CallType AND EffectiveFrom = @EffectiveFrom", p, tx);
            if (updated == 0)
                await conn.ExecuteAsync(@"
                    INSERT INTO SupportPayTerm (UserId, CallType, EffectiveFrom, PayBasis, BaseHours, BaseAmount, ExtraHourRate, HoursPer, ShortRule, ExtraRule, PerCallAmount, TravelRatePerKm, CreatedByUserId)
                    VALUES (@UserId, @CallType, @EffectiveFrom, @PayBasis, @BaseHours, @BaseAmount, @ExtraHourRate, @HoursPer, @ShortRule, @ExtraRule, @PerCallAmount, @TravelRatePerKm, @By)", p, tx);
            await RecalculateAsync(conn, tx, term.UserId, term.CallType, term.EffectiveFrom.Date, null, byUserId);
            tx.Commit();
            return null;
        }

        public async Task<string?> DeleteTermAsync(int id, int byUserId)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var term = await conn.QuerySingleOrDefaultAsync<SupportPayTerm>("SELECT * FROM SupportPayTerm WHERE Id = @id", new { id }, tx);
            if (term == null) return "This pay setup no longer exists.";
            await LockUserAsync(conn, tx, term.UserId);
            var last = await conn.ExecuteScalarAsync<DateTime?>(LastApprovedSql, new { userId = term.UserId, callType = term.CallType }, tx);
            if (last >= term.EffectiveFrom) return $"This pay setup was used for approved {SupportCallTypes.Plural(term.CallType).ToLowerInvariant()}, so it is kept. Add a new one with a later date instead.";
            await conn.ExecuteAsync("UPDATE SupportCall SET PayTermId = NULL WHERE PayTermId = @id; DELETE FROM SupportPayTerm WHERE Id = @id;", new { id }, tx);
            await RecalculateAsync(conn, tx, term.UserId, term.CallType, term.EffectiveFrom, null, byUserId);
            tx.Commit();
            return null;
        }

        // ── The log ────────────────────────────────────────────────────────

        private const string CallSelect = @"
            SELECT s.*, COALESCE(NULLIF(u.FullName, ''), u.Username) AS UserName, c.CompanyName AS ClientName, c.ClientCode, c.City AS ClientCity, st.TaskNo AS SupportTaskNo, st.Title AS SupportTaskTitle,
                   COALESCE(NULLIF(cr.FullName, ''), cr.Username) AS CreatedByName, COALESCE(NULLIF(de.FullName, ''), de.Username) AS DecidedByName,
                   (SELECT STRING_AGG(t.TicketNumber, ', ') FROM SupportCallTicket l JOIN HelpDeskTicket t ON t.Id = l.TicketId WHERE l.SupportCallId = s.Id) AS TicketNumbers,
                   (SELECT STRING_AGG(t.TaskNumber, ', ') FROM SupportCallTask l JOIN DailyTaskLog t ON t.Id = l.TaskId WHERE l.SupportCallId = s.Id) AS TaskNumbers,
                   (SELECT COUNT(*) FROM SupportCallFile f WHERE f.SupportCallId = s.Id) AS FileCount
            FROM SupportCall s
            JOIN UserMaster u ON u.Id = s.UserId
            JOIN EnquiryClient c ON c.Id = s.EnquiryClientId
            LEFT JOIN SupportTask st ON st.Id = s.SupportTaskId
            LEFT JOIN UserMaster cr ON cr.Id = s.CreatedByUserId
            LEFT JOIN UserMaster de ON de.Id = s.DecidedByUserId
            WHERE s.IsDeleted = 0";

        public async Task<List<SupportCall>> GetCallsAsync(SupportCallFilter f)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportCall>(CallSelect + @"
                AND s.CallDate BETWEEN @From AND @To
                AND (@UserId IS NULL OR s.UserId = @UserId)
                AND (@ClientId IS NULL OR s.EnquiryClientId = @ClientId)
                AND (@Type IS NULL OR s.CallType = @Type)
                AND (@Status IS NULL OR s.Status = @Status)
                AND (@Search IS NULL OR CHARINDEX(@Search, s.CallNo) > 0 OR CHARINDEX(@Search, c.CompanyName) > 0 OR CHARINDEX(@Search, s.WorkDone) > 0 OR CHARINDEX(@Search, s.ContactName) > 0 OR CHARINDEX(@Search, st.TaskNo) > 0
                     OR EXISTS (SELECT 1 FROM SupportCallTicket l JOIN HelpDeskTicket t ON t.Id = l.TicketId WHERE l.SupportCallId = s.Id AND CHARINDEX(@Search, t.TicketNumber) > 0)
                     OR EXISTS (SELECT 1 FROM SupportCallTask l JOIN DailyTaskLog t ON t.Id = l.TaskId WHERE l.SupportCallId = s.Id AND CHARINDEX(@Search, t.TaskNumber) > 0))
                ORDER BY s.StartAt DESC, s.Id DESC", f)).ToList();
        }

        public async Task<List<SupportClient>> GetLoggedClientsAsync(int? ownerId)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<SupportClient>(@"
                SELECT c.Id, c.ClientCode, c.CompanyName, c.City, c.IsActive FROM EnquiryClient c
                WHERE EXISTS (SELECT 1 FROM SupportCall s WHERE s.EnquiryClientId = c.Id AND s.IsDeleted = 0 AND (@ownerId IS NULL OR s.UserId = @ownerId))
                   OR EXISTS (SELECT 1 FROM SupportClientAssignment a WHERE a.EnquiryClientId = c.Id AND a.EndedAt IS NULL AND (@ownerId IS NULL OR a.UserId = @ownerId))
                ORDER BY c.CompanyName", new { ownerId })).ToList();
        }

        public async Task<(int Count, DateTime? Oldest)> CountByStatusAsync(string status, int? ownerId)
        {
            using var conn = Conn();
            return await conn.QuerySingleAsync<(int, DateTime?)>(
                "SELECT COUNT(*), MIN(CallDate) FROM SupportCall WHERE Status = @status AND IsDeleted = 0 AND (@ownerId IS NULL OR UserId = @ownerId)", new { status, ownerId });
        }

        public async Task<SupportCall?> GetCallAsync(int id, int? ownerId)
        {
            using var conn = Conn();
            var call = await conn.QuerySingleOrDefaultAsync<SupportCall>(CallSelect + " AND s.Id = @id AND (@ownerId IS NULL OR s.UserId = @ownerId)", new { id, ownerId });
            if (call == null) return null;
            using var multi = await conn.QueryMultipleAsync($@"
                SELECT x.* FROM ({TicketSelect}) x JOIN SupportCallTicket l ON l.TicketId = x.Id AND l.SupportCallId = @id ORDER BY x.Number;
                SELECT x.* FROM ({TaskSelect}) x JOIN SupportCallTask l ON l.TaskId = x.Id AND l.SupportCallId = @id ORDER BY x.Number;
                SELECT FromPlace, ToPlace, TravelMode, DistanceKm, RatePerKm, Amount FROM SupportCallTravel WHERE SupportCallId = @id ORDER BY SortOrder, Id;
                SELECT * FROM SupportCallFile WHERE SupportCallId = @id ORDER BY Id;
                SELECT h.Action, h.Remarks, h.At, COALESCE(NULLIF(u.FullName, ''), u.Username) AS ByName FROM SupportCallHistory h LEFT JOIN UserMaster u ON u.Id = h.ByUserId WHERE h.SupportCallId = @id ORDER BY h.Id DESC;", new { id });
            call.Tickets = (await multi.ReadAsync<SupportLink>()).ToList();
            call.Tasks = (await multi.ReadAsync<SupportLink>()).ToList();
            call.Trips = (await multi.ReadAsync<SupportTravel>()).ToList();
            call.Files = (await multi.ReadAsync<SupportCallFile>()).ToList();
            call.History = (await multi.ReadAsync<SupportCallHistory>()).ToList();
            return call;
        }

        private const string EarlierWaitingSql = @"
            SELECT TOP 1 e.* FROM SupportCall e
            JOIN SupportPayTerm t ON t.Id = e.PayTermId AND t.PayBasis = 'Hourly' AND t.HoursPer = 'Day'
            WHERE e.UserId = @UserId AND e.CallType = @CallType AND e.CallDate = @CallDate AND e.Status = 'Submitted' AND e.IsDeleted = 0
              AND (e.StartAt < @StartAt OR (e.StartAt = @StartAt AND e.Id < @Id))
            ORDER BY e.StartAt, e.Id";

        public async Task<SupportCall?> GetEarlierWaitingAsync(SupportCall call)
        {
            using var conn = Conn();
            return await conn.QueryFirstOrDefaultAsync<SupportCall>(EarlierWaitingSql, call);
        }

        public async Task<SupportPayResult> PreviewPayAsync(int userId, string callType, DateTime startAt, int minutes, int? editingId)
        {
            using var conn = Conn();
            var term = TermOn(await TermsOfAsync(conn, null, userId, callType), startAt);
            var day = await DayRowsAsync(conn, null, userId, callType, startAt.Date, startAt.Date);
            var id = editingId ?? int.MaxValue;   // a new entry comes after the others of the same minute
            var items = day.Where(r => r.Id != id).Select(r => r.ToItem()).Append(new SupportPayItem(id, startAt, minutes));
            return SupportPayCalculator.Calculate(term, items).Single(r => r.Id == id);
        }

        public async Task<(int Id, string? Error)> SaveCallAsync(SupportCall call, IReadOnlyCollection<int> ticketIds, IReadOnlyCollection<int> taskIds,
            IReadOnlyCollection<SupportCallFile> newFiles, IReadOnlyCollection<int> removeFileIds, int byUserId, int? ownerId)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            await LockUserAsync(conn, tx, call.UserId);

            var isNew = call.IsNew;
            var old = isNew ? null : await conn.QuerySingleOrDefaultAsync<SupportCall>(
                "SELECT * FROM SupportCall WHERE Id = @Id AND UserId = @UserId AND IsDeleted = 0 AND (@ownerId IS NULL OR UserId = @ownerId)", new { call.Id, call.UserId, ownerId }, tx);
            if (!isNew && old == null) return (0, "This entry no longer exists.");
            if (old?.IsApproved == true) return (0, "This entry has just been approved, so it can't be changed.");

            // The database clock is the one every time in the app is stored in.
            var now = await conn.ExecuteScalarAsync<DateTime>("SELECT GETDATE()", transaction: tx);
            if (call.EndAt > now.AddMinutes(5)) return (0, $"The end time is in the future ({call.EndAt:dd MMM yyyy, h:mm tt}). Log it after it has finished.");

            if (isNew)
            {
                // Checked again now that nobody else can change this user's tasks.
                var task = await conn.QuerySingleOrDefaultAsync<SupportTask>("SELECT * FROM SupportTask WHERE Id = @SupportTaskId AND AssignedToUserId = @UserId", call, tx);
                if (task == null) return (0, "This task is no longer assigned to the selected person.");
                if (!task.IsOpen) return (0, $"{task.TaskNo} is already {SupportTaskStatuses.Label(task.Status).ToLowerInvariant()}, so nothing more can be logged for it.");
                if (task.CallType != call.CallType || task.EnquiryClientId != call.EnquiryClientId) return (0, $"{task.TaskNo} has just been changed. Reload the page and try again.");
            }

            var clash = await conn.QueryFirstOrDefaultAsync<SupportCall>(@"
                SELECT TOP 1 s.*, c.CompanyName AS ClientName FROM SupportCall s JOIN EnquiryClient c ON c.Id = s.EnquiryClientId
                WHERE s.UserId = @UserId AND s.CallType = @CallType AND s.Id <> @Id AND s.IsDeleted = 0 AND s.Status <> 'Rejected' AND s.StartAt < @EndAt AND s.EndAt > @StartAt
                ORDER BY s.StartAt", call, tx);
            if (clash != null) return (0, $"The time overlaps with {clash.CallNo} ({clash.ClientName}, {clash.StartAt:dd MMM}, {clash.When}).");

            var p = new DynamicParameters(call);
            p.Add("By", byUserId);
            if (isNew)
                call.Id = await conn.ExecuteScalarAsync<int>(@"
                    INSERT INTO SupportCall (UserId, EnquiryClientId, CallType, CallDate, StartAt, EndAt, Minutes, ContactName, ContactMobile, WorkDone, TravelClaimed, SupportTaskId, CompletesTask, CreatedByUserId)
                    VALUES (@UserId, @EnquiryClientId, @CallType, @CallDate, @StartAt, @EndAt, @Minutes, @ContactName, @ContactMobile, @WorkDone, @TravelClaimed, @SupportTaskId, @CompletesTask, @By);
                    SELECT CAST(SCOPE_IDENTITY() AS INT);", p, tx);
            else
                await conn.ExecuteAsync(@"
                    UPDATE SupportCall SET CompletesTask = @CompletesTask, CallDate = @CallDate, StartAt = @StartAt, EndAt = @EndAt, Minutes = @Minutes, ContactName = @ContactName,
                           ContactMobile = @ContactMobile, WorkDone = @WorkDone, TravelClaimed = @TravelClaimed, TravelApproved = NULL, Status = 'Submitted', DecidedByUserId = NULL,
                           DecidedAt = NULL, DecisionRemarks = NULL, UpdatedByUserId = @By, UpdatedAt = GETDATE()
                    WHERE Id = @Id", p, tx);

            var id = call.Id;
            await conn.ExecuteAsync("DELETE FROM SupportCallTicket WHERE SupportCallId = @id; DELETE FROM SupportCallTask WHERE SupportCallId = @id; DELETE FROM SupportCallTravel WHERE SupportCallId = @id;", new { id }, tx);
            foreach (var linkId in ticketIds.Distinct()) await conn.ExecuteAsync("INSERT INTO SupportCallTicket (SupportCallId, TicketId) VALUES (@id, @linkId)", new { id, linkId }, tx);
            foreach (var linkId in taskIds.Distinct()) await conn.ExecuteAsync("INSERT INTO SupportCallTask (SupportCallId, TaskId) VALUES (@id, @linkId)", new { id, linkId }, tx);
            var order = 0;
            foreach (var t in call.Trips)
                await conn.ExecuteAsync(@"
                    INSERT INTO SupportCallTravel (SupportCallId, SortOrder, FromPlace, ToPlace, TravelMode, DistanceKm, RatePerKm, Amount)
                    VALUES (@id, @order, @FromPlace, @ToPlace, @TravelMode, @DistanceKm, @RatePerKm, @Amount)",
                    new { id, order = ++order, t.FromPlace, t.ToPlace, t.TravelMode, t.DistanceKm, t.RatePerKm, t.Amount }, tx);
            foreach (var fileId in removeFileIds) await conn.ExecuteAsync("DELETE FROM SupportCallFile WHERE Id = @fileId AND SupportCallId = @id", new { fileId, id }, tx);
            foreach (var f in newFiles)
                await conn.ExecuteAsync("INSERT INTO SupportCallFile (SupportCallId, OriginalName, StoredName, FileSize, UploadedByUserId) VALUES (@id, @OriginalName, @StoredName, @FileSize, @byUserId)",
                    new { id, f.OriginalName, f.StoredName, f.FileSize, byUserId }, tx);

            await AddHistoryAsync(conn, tx, id, isNew ? "Submitted" : old!.IsRejected ? "Changed and submitted again" : "Changed", null, byUserId);
            await RecalculateAsync(conn, tx, call.UserId, call.CallType, call.CallDate, call.CallDate, byUserId);
            if (old != null && old.CallDate != call.CallDate) await RecalculateAsync(conn, tx, call.UserId, call.CallType, old.CallDate, old.CallDate, byUserId);
            await RefreshTaskAsync(conn, tx, isNew ? call.SupportTaskId : old!.SupportTaskId, byUserId);
            tx.Commit();
            return (id, null);
        }

        // ── Approval ───────────────────────────────────────────────────────

        public Task<string?> ApproveAsync(int id, decimal? travelApproved, string? remarks, int byUserId) => ChangeAsync(id, null, byUserId, async (conn, tx, call) =>
        {
            if (!call.IsWaiting) return $"{call.CallNo} is already {call.Status.ToLowerInvariant()}.";
            if (call.PayTermId == null) return $"Pay for {SupportCallTypes.Plural(call.CallType).ToLowerInvariant()} is not set up for {call.CallDate:dd MMM yyyy}, so {call.CallNo} can't be approved yet. Add it in Pay Setup first.";
            var earlier = await conn.QueryFirstOrDefaultAsync<SupportCall>(EarlierWaitingSql, call, tx);
            if (earlier != null) return $"Decide {earlier.CallNo} first: it is earlier on the same day and takes the day's first hours.";
            var travel = travelApproved ?? call.TravelClaimed;
            if (travel < 0 || travel > call.TravelClaimed) return $"Approved travel must be between ₹0 and the {SupportText.Money(call.TravelClaimed)} claimed.";
            if (travel < call.TravelClaimed && string.IsNullOrWhiteSpace(remarks)) return "Say in the remarks why the travel amount is reduced.";
            await conn.ExecuteAsync("UPDATE SupportCall SET Status = 'Approved', TravelApproved = @travel, DecidedByUserId = @byUserId, DecidedAt = GETDATE(), DecisionRemarks = @remarks WHERE Id = @id",
                new { id, travel, byUserId, remarks }, tx);
            var amounts = $"Pay {SupportText.Money(call.PayAmount)}" + (call.TravelClaimed > 0 ? $", travel {SupportText.Money(travel)}" + (travel < call.TravelClaimed ? $" of {SupportText.Money(call.TravelClaimed)}" : "") : "");
            await AddHistoryAsync(conn, tx, id, "Approved", string.IsNullOrWhiteSpace(remarks) ? amounts : $"{amounts}. {remarks}", byUserId);
            return null;
        });

        public Task<string?> RejectAsync(int id, string remarks, int byUserId) => ChangeAsync(id, null, byUserId, async (conn, tx, call) =>
        {
            if (!call.IsWaiting) return $"{call.CallNo} is already {call.Status.ToLowerInvariant()}.";
            await conn.ExecuteAsync(@"UPDATE SupportCall SET Status = 'Rejected', TravelApproved = NULL, PayAmount = 0, PayNote = NULL, PayTermId = NULL,
                DecidedByUserId = @byUserId, DecidedAt = GETDATE(), DecisionRemarks = @remarks WHERE Id = @id", new { id, byUserId, remarks }, tx);
            await AddHistoryAsync(conn, tx, id, "Rejected", remarks, byUserId);
            return null;
        });

        public Task<string?> ReopenAsync(int id, int byUserId) => ChangeAsync(id, null, byUserId, async (conn, tx, call) =>
        {
            if (!call.IsApproved) return $"{call.CallNo} is not approved.";
            await conn.ExecuteAsync("UPDATE SupportCall SET Status = 'Submitted', TravelApproved = NULL, DecidedByUserId = NULL, DecidedAt = NULL, DecisionRemarks = NULL WHERE Id = @id", new { id }, tx);
            await AddHistoryAsync(conn, tx, id, "Reopened", "Approval removed", byUserId);
            return null;
        });

        public Task<string?> DeleteCallAsync(int id, int byUserId, int? ownerId) => ChangeAsync(id, ownerId, byUserId, async (conn, tx, call) =>
        {
            if (call.IsApproved) return $"{call.CallNo} is approved, so it can't be deleted.";
            await conn.ExecuteAsync("UPDATE SupportCall SET IsDeleted = 1, PayTermId = NULL, UpdatedByUserId = @byUserId, UpdatedAt = GETDATE() WHERE Id = @id", new { id, byUserId }, tx);
            await AddHistoryAsync(conn, tx, id, "Deleted", null, byUserId);
            return null;
        });

        /// <summary>Runs one change on an entry while the user's log is locked, then works out that day's pay again.</summary>
        private async Task<string?> ChangeAsync(int id, int? ownerId, int byUserId, Func<SqlConnection, SqlTransaction, SupportCall, Task<string?>> change)
        {
            const string sql = "SELECT * FROM SupportCall WHERE Id = @id AND IsDeleted = 0 AND (@ownerId IS NULL OR UserId = @ownerId)";
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var found = await conn.QuerySingleOrDefaultAsync<SupportCall>(sql, new { id, ownerId }, tx);
            if (found == null) return "This entry no longer exists.";
            await LockUserAsync(conn, tx, found.UserId);
            var call = await conn.QuerySingleOrDefaultAsync<SupportCall>(sql, new { id, ownerId }, tx);   // as it is now that nobody else can change it
            if (call == null) return "This entry no longer exists.";
            if (await change(conn, tx, call) is { } error) return error;
            await RecalculateAsync(conn, tx, call.UserId, call.CallType, call.CallDate, call.CallDate, byUserId);
            await RefreshTaskAsync(conn, tx, call.SupportTaskId, byUserId);
            tx.Commit();
            return null;
        }

        public async Task<SupportCallFile?> GetFileAsync(int id)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<SupportCallFile>("SELECT * FROM SupportCallFile WHERE Id = @id", new { id });
        }

        // ── Pay calculation on stored entries ──────────────────────────────

        private class PayRow
        {
            public int Id { get; set; }
            public DateTime CallDate { get; set; }
            public DateTime StartAt { get; set; }
            public int Minutes { get; set; }
            public string Status { get; set; } = string.Empty;
            public DateTime? DecidedAt { get; set; }
            public decimal PayAmount { get; set; }
            public string? PayNote { get; set; }
            public int? PayTermId { get; set; }
            public SupportPayItem ToItem() => new(Id, StartAt, Minutes, Status == SupportCallStatuses.Approved ? DecidedAt : null);
        }

        private static async Task<List<PayRow>> DayRowsAsync(SqlConnection conn, SqlTransaction? tx, int userId, string callType, DateTime from, DateTime? to) =>
            (await conn.QueryAsync<PayRow>(@"
                SELECT Id, CallDate, StartAt, Minutes, Status, DecidedAt, PayAmount, PayNote, PayTermId FROM SupportCall
                WHERE UserId = @userId AND CallType = @callType AND CallDate >= @from AND (@to IS NULL OR CallDate <= @to) AND IsDeleted = 0 AND Status <> 'Rejected'",
                new { userId, callType, from, to }, tx)).ToList();

        private static async Task RecalculateAsync(SqlConnection conn, SqlTransaction tx, int userId, string callType, DateTime from, DateTime? to, int byUserId)
        {
            var terms = await TermsOfAsync(conn, tx, userId, callType);
            foreach (var day in (await DayRowsAsync(conn, tx, userId, callType, from, to)).GroupBy(r => r.CallDate))
            {
                var term = TermOn(terms, day.Key);
                var rows = day.ToDictionary(r => r.Id);
                foreach (var result in SupportPayCalculator.Calculate(term, day.Select(r => r.ToItem())))
                {
                    var row = rows[result.Id];
                    if (row.PayAmount == result.Amount && row.PayNote == result.Note && row.PayTermId == term?.Id) continue;
                    await conn.ExecuteAsync("UPDATE SupportCall SET PayAmount = @Amount, PayNote = @Note, PayTermId = @termId WHERE Id = @Id", new { result.Amount, result.Note, termId = term?.Id, result.Id }, tx);
                    if (row.Status == SupportCallStatuses.Approved && row.PayAmount != result.Amount)
                        await AddHistoryAsync(conn, tx, row.Id, "Pay changed", $"{SupportText.Money(row.PayAmount)} → {SupportText.Money(result.Amount)}, because another entry of the same day changed", byUserId);
                }
            }
        }

        private static Task AddHistoryAsync(SqlConnection conn, SqlTransaction tx, int callId, string action, string? remarks, int byUserId) =>
            conn.ExecuteAsync("INSERT INTO SupportCallHistory (SupportCallId, Action, Remarks, ByUserId) VALUES (@callId, @action, @remarks, @byUserId)",
                new { callId, action, remarks = remarks?.Length > 500 ? remarks[..500] : remarks, byUserId }, tx);

        /// <summary>One change at a time per user, so overlapping times and the day's pay are always checked against the latest entries.</summary>
        private static Task LockUserAsync(SqlConnection conn, SqlTransaction tx, int userId) => conn.ExecuteAsync(@"
            DECLARE @result INT;
            EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @result < 0 THROW 51000, 'The support log is busy. Try again in a moment.', 1;", new { resource = $"SupportCall:{userId}" }, tx);

        // ── Tickets and tasks ──────────────────────────────────────────────

        // A ticket belongs to the client of the login that raised it, or of a task made from it.
        private const string TicketSelect = @"
            SELECT t.Id, t.TicketNumber AS Number, t.Subject AS Title, t.Status, t.CreatedAt, t.CreatedById AS OwnerA, t.AssignedToId AS OwnerB,
                   COALESCE(tp.EnquiryClientId, (SELECT TOP 1 d.EnquiryClientId FROM DailyTaskLog d WHERE d.TicketId = t.Id AND d.EnquiryClientId IS NOT NULL ORDER BY d.Id)) AS EnquiryClientId
            FROM HelpDeskTicket t
            LEFT JOIN UserMaster tu ON tu.Id = t.CreatedById
            LEFT JOIN PartyMaster tp ON tp.Id = tu.ClientId";

        private const string TaskSelect = @"
            SELECT k.Id, k.TaskNumber AS Number, k.TaskTitle AS Title, k.Status, k.CreatedAt, k.UserId AS OwnerA, k.AssignedToUserId AS OwnerB,
                   COALESCE(k.EnquiryClientId, kp.EnquiryClientId) AS EnquiryClientId
            FROM DailyTaskLog k
            LEFT JOIN HelpDeskTicket kt ON kt.Id = k.TicketId
            LEFT JOIN UserMaster ku ON ku.Id = kt.CreatedById
            LEFT JOIN PartyMaster kp ON kp.Id = ku.ClientId";

        public Task<List<SupportLink>> SearchTicketsAsync(int clientId, string? search, int userId, bool showAll) => SearchAsync(TicketSelect, clientId, search, userId, showAll);
        public Task<List<SupportLink>> SearchTasksAsync(int clientId, string? search, int userId, bool showAll) => SearchAsync(TaskSelect, clientId, search, userId, showAll);
        public Task<List<SupportLink>> GetTicketsByNumberAsync(IReadOnlyCollection<string> numbers) => ByNumberAsync(TicketSelect, numbers);
        public Task<List<SupportLink>> GetTasksByNumberAsync(IReadOnlyCollection<string> numbers) => ByNumberAsync(TaskSelect, numbers);

        private async Task<List<SupportLink>> SearchAsync(string select, int clientId, string? search, int userId, bool showAll)
        {
            using var conn = Conn();
            search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
            return (await conn.QueryAsync<SupportLink>($@"
                SELECT TOP 30 x.* FROM ({select}) x
                WHERE x.Number IS NOT NULL
                  AND (x.EnquiryClientId = @clientId OR (x.EnquiryClientId IS NULL AND (@showAll = 1 OR x.OwnerA = @userId OR x.OwnerB = @userId OR x.Number = @search)))
                  AND (@search IS NULL OR CHARINDEX(@search, x.Number) > 0 OR CHARINDEX(@search, x.Title) > 0)
                ORDER BY CASE WHEN x.EnquiryClientId = @clientId THEN 0 ELSE 1 END, CASE WHEN x.Status IN (N'Closed', N'Resolved', N'Completed', N'Cancelled') THEN 1 ELSE 0 END, x.CreatedAt DESC",
                new { clientId, search, userId, showAll })).ToList();
        }

        private async Task<List<SupportLink>> ByNumberAsync(string select, IReadOnlyCollection<string> numbers)
        {
            if (numbers.Count == 0) return new();
            using var conn = Conn();
            return (await conn.QueryAsync<SupportLink>($"SELECT x.* FROM ({select}) x WHERE x.Number IN @numbers", new { numbers })).ToList();
        }
    }
}
