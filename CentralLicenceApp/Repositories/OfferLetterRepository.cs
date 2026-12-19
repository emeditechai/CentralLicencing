using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CentralLicenceApp.Repositories
{
    public interface IOfferLetterRepository
    {
        /// <summary>Creates the tables, starter templates and Business Unit menu entry if missing (108).</summary>
        Task EnsureSchemaAsync();

        Task<List<OfferLetter>> GetLettersAsync(string? search, string? type);
        Task<OfferLetter?> GetLetterAsync(int id);
        /// <summary>Up to 20 letters matching the text that are not linked to another user (User Master auto-suggest).</summary>
        Task<List<OfferLetter>> SuggestForUserAsync(string? search, int? userId);
        Task<int> CreateLetterAsync(OfferLetter letter);
        /// <summary>The accepted offer already has an appointment letter: returns null.</summary>
        Task<int?> TryCreateFromOfferAsync(OfferLetter letter);
        /// <summary>False when the letter is missing or already signed.</summary>
        Task<bool> UpdateLetterAsync(OfferLetter letter);
        /// <summary>False when the letter is missing or was ever sent.</summary>
        Task<bool> DeleteLetterAsync(int id);

        Task<List<OfferLetterTemplate>> GetTemplatesAsync();
        Task<OfferLetterTemplate?> GetTemplateAsync(int id);
        Task<bool> TemplateNameExistsAsync(string letterType, string name, int excludeId);
        Task<int> CreateTemplateAsync(OfferLetterTemplate t);
        Task<bool> UpdateTemplateAsync(OfferLetterTemplate t);
        Task<bool> DeleteTemplateAsync(int id);

        /// <summary>Cancels older unsigned links and adds the new one. Null when the letter is already signed.</summary>
        Task<int?> CreateShareAsync(OfferLetterShare share);
        Task<OfferLetterShare?> GetShareAsync(int id);
        Task<OfferLetterShare?> GetShareByTokenHashAsync(string tokenHash);
        /// <summary>Newest first, numbered v1, v2…</summary>
        Task<List<OfferLetterShare>> GetSharesAsync(int letterId);
        Task<Dictionary<int, OfferLetterShare>> GetLatestSharesAsync(IEnumerable<int> letterIds);
        Task MarkViewedAsync(int id);
        Task SaveOtpAsync(int id, string otpHash, DateTime expiresAt, int sendCountDay, DateTime now);
        /// <summary>Uses up one attempt; false when none are left.</summary>
        Task<bool> TryUseOtpAttemptAsync(int id, int maxAttempts);
        /// <summary>Accepts the code once; false if it was already used or replaced.</summary>
        Task<bool> MarkVerifiedAsync(int id, string otpHash);
        Task<bool> SignAsync(OfferLetterShare share);
        Task SetSignedPdfAsync(int id, string fileName);
        Task<bool> RevokeAsync(int id, int? userId);
        Task<bool> RequestRevisionAsync(int id, string requestedBy, string comments);
    }

    public class OfferLetterRepository : IOfferLetterRepository
    {
        private readonly string _cs;
        public OfferLetterRepository(string connectionString) => _cs = connectionString;
        private SqlConnection Conn() => new(_cs);

        private static readonly string[] ContentColumns =
        {
            "Title", "LetterContent", "SignatoryIds", "HeaderImagePath", "FooterImagePath", "HeaderWidthPct", "HeaderHeightMm", "HeaderStretch",
            "FooterWidthPct", "FooterHeightMm", "FooterStretch", "WatermarkText", "WatermarkOpacity"
        };
        private static readonly string[] LetterColumns = new[]
        {
            "LetterType", "SourceLetterId", "TemplateId", "CandidateName", "CandidateAddress", "CandidateEmail", "CandidateMobile", "Position", "LetterDate", "JoiningDate", "FieldValuesJson"
        }.Concat(ContentColumns).ToArray();
        private static readonly string[] TemplateColumns = new[] { "LetterType", "TemplateName", "IsActive" }.Concat(ContentColumns).ToArray();

        private static string InsertSql(string table, string[] cols) =>
            $"INSERT INTO {table} ({string.Join(", ", cols)}, CreatedBy, CreatedAt) VALUES ({string.Join(", ", cols.Select(c => "@" + c))}, @CreatedBy, GETDATE()); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        private static string UpdateSql(string table, string[] cols) =>
            $"UPDATE {table} SET {string.Join(", ", cols.Select(c => $"{c} = @{c}"))}, UpdatedBy = @UpdatedBy, UpdatedAt = GETDATE() WHERE Id = @Id";

        public async Task EnsureSchemaAsync()
        {
            var path = Helpers.SqlScriptPath.Resolve("108_CreateOfferLetter.sql");
            if (!File.Exists(path)) return;
            using var conn = Conn();
            var sql = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n");
            foreach (var batch in sql.Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries))
                if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
        }

        // ── Letters ──

        private const string LetterSelect = @"
            SELECT l.*, t.TemplateName, u.FullName AS CreatedByName,
                   src.LetterDate AS SourceLetterDate, src.CreatedAt AS SourceCreatedAt,
                   (SELECT MAX(x.SignedAt) FROM OfferLetterShare x WHERE x.OfferLetterId = src.Id AND x.Status = N'Signed') AS SourceSignedAt,
                   (SELECT TOP 1 a.Id FROM OfferLetter a WHERE a.SourceLetterId = l.Id) AS AppointmentLetterId
            FROM OfferLetter l
            LEFT JOIN OfferLetterTemplate t ON t.Id = l.TemplateId
            LEFT JOIN UserMaster u ON u.Id = l.CreatedBy
            LEFT JOIN OfferLetter src ON src.Id = l.SourceLetterId";

        public async Task<List<OfferLetter>> GetLettersAsync(string? search, string? type)
        {
            using var conn = Conn();
            var where = " WHERE (@type IS NULL OR l.LetterType = @type)" + (string.IsNullOrWhiteSpace(search) ? "" :
                " AND (l.CandidateName LIKE @s OR l.Position LIKE @s OR l.CandidateEmail LIKE @s OR l.CandidateMobile LIKE @s)");
            return (await conn.QueryAsync<OfferLetter>(LetterSelect + where + " ORDER BY l.Id DESC", new { s = $"%{search?.Trim()}%", type })).ToList();
        }

        public async Task<OfferLetter?> GetLetterAsync(int id)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<OfferLetter>(LetterSelect + " WHERE l.Id = @id", new { id });
        }

        public async Task<List<OfferLetter>> SuggestForUserAsync(string? search, int? userId)
        {
            using var conn = Conn();
            search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
            return (await conn.QueryAsync<OfferLetter>($@"
                SELECT TOP 20 x.* FROM ({LetterSelect}) x
                WHERE NOT EXISTS (SELECT 1 FROM UserMaster um WHERE um.OfferLetterId = x.Id AND (@userId IS NULL OR um.Id <> @userId))
                  AND (@search IS NULL OR CHARINDEX(@search, x.CandidateName) > 0 OR CHARINDEX(@search, x.Position) > 0
                       OR CHARINDEX(@search, x.CandidateEmail) > 0 OR CHARINDEX(@search, x.CandidateMobile) > 0
                       OR CHARINDEX(@search, CASE x.LetterType WHEN N'Appointment' THEN 'AL-' ELSE 'OL-' END + CONVERT(varchar(4), YEAR(x.CreatedAt)) + '-' + FORMAT(x.Id, '0000')) > 0)
                ORDER BY x.Id DESC", new { search, userId })).ToList();
        }

        public async Task<int> CreateLetterAsync(OfferLetter letter)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<int>(InsertSql("OfferLetter", LetterColumns), letter);
        }

        public async Task<int?> TryCreateFromOfferAsync(OfferLetter letter)
        {
            try { return await CreateLetterAsync(letter); }
            catch (SqlException ex) when (ex.Number is 2601 or 2627) { return null; }   // UX_OfferLetter_Source
        }

        public async Task<bool> UpdateLetterAsync(OfferLetter letter)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(UpdateSql("OfferLetter", LetterColumns) +
                " AND NOT EXISTS (SELECT 1 FROM OfferLetterShare s WHERE s.OfferLetterId = @Id AND s.Status = N'Signed')", letter) > 0;
        }

        public async Task<bool> DeleteLetterAsync(int id)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(
                "DELETE FROM OfferLetter WHERE Id = @id AND NOT EXISTS (SELECT 1 FROM OfferLetterShare s WHERE s.OfferLetterId = @id)", new { id }) > 0;
        }

        // ── Templates ──

        private const string TemplateSelect = @"
            SELECT t.*, u.FullName AS CreatedByName, (SELECT COUNT(*) FROM OfferLetter l WHERE l.TemplateId = t.Id) AS LetterCount
            FROM OfferLetterTemplate t LEFT JOIN UserMaster u ON u.Id = t.CreatedBy";

        public async Task<List<OfferLetterTemplate>> GetTemplatesAsync()
        {
            using var conn = Conn();
            return (await conn.QueryAsync<OfferLetterTemplate>(TemplateSelect + " ORDER BY t.LetterType DESC, t.TemplateName")).ToList();
        }

        public async Task<OfferLetterTemplate?> GetTemplateAsync(int id)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<OfferLetterTemplate>(TemplateSelect + " WHERE t.Id = @id", new { id });
        }

        public async Task<bool> TemplateNameExistsAsync(string letterType, string name, int excludeId)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM OfferLetterTemplate WHERE LetterType = @letterType AND TemplateName = @name AND Id <> @excludeId", new { letterType, name, excludeId }) > 0;
        }

        public async Task<int> CreateTemplateAsync(OfferLetterTemplate t)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<int>(InsertSql("OfferLetterTemplate", TemplateColumns), t);
        }

        public async Task<bool> UpdateTemplateAsync(OfferLetterTemplate t)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(UpdateSql("OfferLetterTemplate", TemplateColumns), t) > 0;
        }

        public async Task<bool> DeleteTemplateAsync(int id)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync("DELETE FROM OfferLetterTemplate WHERE Id = @id", new { id }) > 0;
        }

        // ── Links ──

        private const string ShareSelect = "SELECT s.*, u.FullName AS SentByName FROM OfferLetterShare s LEFT JOIN UserMaster u ON u.Id = s.SentBy";

        public async Task<int?> CreateShareAsync(OfferLetterShare share)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            // Lock the letter row so two sends (or a send and a signature) can't overlap.
            await conn.ExecuteScalarAsync<int?>("SELECT Id FROM OfferLetter WITH (UPDLOCK, HOLDLOCK) WHERE Id = @OfferLetterId", share, tx);
            await conn.ExecuteAsync(@"
                UPDATE OfferLetterShare SET Status = N'Revoked', RevokedAt = GETDATE(), RevokedBy = @SentBy
                WHERE OfferLetterId = @OfferLetterId AND Status IN (N'Sent', N'Viewed')", share, tx);
            if (await conn.ExecuteScalarAsync<int>("SELECT COUNT(1) FROM OfferLetterShare WHERE OfferLetterId = @OfferLetterId AND Status = N'Signed'", share, tx) > 0)
            { tx.Rollback(); return null; }
            var id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO OfferLetterShare
                    (OfferLetterId, TokenHash, Status, RecipientName, RecipientEmail, RecipientMobile, SentViaEmail, SentViaWhatsApp, SentBy, SentAt, ExpiresAt, SnapshotJson, ContentHash)
                VALUES
                    (@OfferLetterId, @TokenHash, N'Sent', @RecipientName, @RecipientEmail, @RecipientMobile, @SentViaEmail, @SentViaWhatsApp, @SentBy, @SentAt, @ExpiresAt, @SnapshotJson, @ContentHash);
                SELECT CAST(SCOPE_IDENTITY() AS INT);", share, tx);
            tx.Commit();
            return id;
        }

        public async Task<OfferLetterShare?> GetShareAsync(int id)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<OfferLetterShare>(ShareSelect + " WHERE s.Id = @id", new { id });
        }

        public async Task<OfferLetterShare?> GetShareByTokenHashAsync(string tokenHash)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<OfferLetterShare>(ShareSelect + " WHERE s.TokenHash = @tokenHash", new { tokenHash });
        }

        public async Task<List<OfferLetterShare>> GetSharesAsync(int letterId)
        {
            using var conn = Conn();
            var list = (await conn.QueryAsync<OfferLetterShare>(ShareSelect + " WHERE s.OfferLetterId = @letterId ORDER BY s.Id DESC", new { letterId })).ToList();
            for (var i = 0; i < list.Count; i++) list[i].VersionNo = list.Count - i;
            return list;
        }

        public async Task<Dictionary<int, OfferLetterShare>> GetLatestSharesAsync(IEnumerable<int> letterIds)
        {
            var ids = letterIds.Distinct().ToHashSet();
            if (ids.Count == 0) return new();
            using var conn = Conn();
            return (await conn.QueryAsync<OfferLetterShare>(@"
                SELECT s.Id, s.OfferLetterId, s.Status, s.SentAt, s.ExpiresAt, s.SignedAt, s.SignerName, s.SignedPdfFile, s.RevisionRequestedAt
                FROM OfferLetterShare s
                WHERE s.Id = (SELECT MAX(x.Id) FROM OfferLetterShare x WHERE x.OfferLetterId = s.OfferLetterId)"))
                .Where(s => ids.Contains(s.OfferLetterId)).ToDictionary(s => s.OfferLetterId);
        }

        public async Task MarkViewedAsync(int id)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                UPDATE OfferLetterShare SET FirstViewedAt = ISNULL(FirstViewedAt, @now),
                       Status = CASE WHEN Status = N'Sent' THEN N'Viewed' ELSE Status END
                WHERE Id = @id", new { id, now = DateTime.Now });
        }

        public async Task SaveOtpAsync(int id, string otpHash, DateTime expiresAt, int sendCountDay, DateTime now)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                UPDATE OfferLetterShare SET OtpHash = @otpHash, OtpExpiresAt = @expiresAt, OtpAttempts = 0, OtpLastSentAt = @now,
                       OtpSendCountDay = @sendCountDay, OtpSendDay = @day
                WHERE Id = @id", new { id, otpHash, expiresAt, sendCountDay, now, day = now.Date });
        }

        public async Task<bool> TryUseOtpAttemptAsync(int id, int maxAttempts)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync("UPDATE OfferLetterShare SET OtpAttempts = OtpAttempts + 1 WHERE Id = @id AND OtpAttempts < @maxAttempts", new { id, maxAttempts }) > 0;
        }

        public async Task<bool> MarkVerifiedAsync(int id, string otpHash)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(@"
                UPDATE OfferLetterShare SET VerifiedAt = @now, OtpHash = NULL, OtpExpiresAt = NULL, OtpAttempts = 0
                WHERE Id = @id AND OtpHash = @otpHash", new { id, otpHash, now = DateTime.Now }) > 0;
        }

        public async Task<bool> SignAsync(OfferLetterShare share)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(@"
                UPDATE OfferLetterShare SET Status = N'Signed', SignedAt = @Now, SignerName = @SignerName,
                       SignatureMethod = @SignatureMethod, SignatureFile = @SignatureFile, SignerIp = @SignerIp, SignerUserAgent = @SignerUserAgent
                WHERE Id = @Id AND Status IN (N'Sent', N'Viewed') AND ExpiresAt > @Now",
                new { share.Id, share.SignerName, share.SignatureMethod, share.SignatureFile, share.SignerIp, share.SignerUserAgent, Now = DateTime.Now }) > 0;
        }

        public async Task SetSignedPdfAsync(int id, string fileName)
        {
            using var conn = Conn();
            await conn.ExecuteAsync("UPDATE OfferLetterShare SET SignedPdfFile = @fileName WHERE Id = @id", new { id, fileName });
        }

        public async Task<bool> RevokeAsync(int id, int? userId)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(@"
                UPDATE OfferLetterShare SET Status = N'Revoked', RevokedAt = GETDATE(), RevokedBy = @userId
                WHERE Id = @id AND Status IN (N'Sent', N'Viewed')", new { id, userId }) > 0;
        }

        public async Task<bool> RequestRevisionAsync(int id, string requestedBy, string comments)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(@"
                UPDATE OfferLetterShare SET Status = N'RevisionRequested', RevisionRequestedAt = @now, RevisionRequestedBy = @requestedBy, RevisionComments = @comments
                WHERE Id = @id AND Status IN (N'Sent', N'Viewed') AND ExpiresAt > @now", new { id, requestedBy, comments, now = DateTime.Now }) > 0;
        }
    }
}
