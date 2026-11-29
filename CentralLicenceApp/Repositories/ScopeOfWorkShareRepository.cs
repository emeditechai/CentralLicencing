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
    public interface IScopeOfWorkShareRepository
    {
        /// <summary>Inserts a new share and revokes older open (unsigned) shares of the same agreement, in one transaction.</summary>
        Task<int> CreateAsync(ScopeOfWorkShare share);
        Task<ScopeOfWorkShare?> GetByIdAsync(int id);
        Task<ScopeOfWorkShare?> GetByTokenHashAsync(string tokenHash);
        /// <summary>All links of an agreement (newest first). VersionNo counts within each quotation's flow.</summary>
        Task<List<ScopeOfWorkShare>> GetForScopeOfWorkAsync(int scopeOfWorkId);
        /// <summary>Links of one flow: the agreement for one quotation (null = sent without a quotation). Newest first.</summary>
        Task<List<ScopeOfWorkShare>> GetForFlowAsync(int scopeOfWorkId, int? quotationId);
        Task<int> CountForScopeOfWorkAsync(int scopeOfWorkId);
        /// <summary>Latest link of each quotation flow, for the given agreements (agreement list summary).</summary>
        Task<List<ScopeOfWorkShare>> GetLatestPerFlowAsync(IEnumerable<int> scopeOfWorkIds);
        /// <summary>Of the given quotations, those whose linked agreement's newest link was sent back for changes.</summary>
        Task<HashSet<int>> GetQuotationIdsWithPendingRevisionAsync(IEnumerable<int> quotationIds);

        Task MarkViewedAsync(int id);
        /// <summary>Stores a new OTP hash; resets attempts and updates the per-day send counter.</summary>
        Task SaveOtpAsync(int id, string otpHash, DateTime expiresAt, int sendCountDay, DateTime sendDay);
        Task IncrementOtpAttemptsAsync(int id);
        Task MarkVerifiedAsync(int id);
        /// <summary>Records the signature only if the share is still open (returns false if it was signed/revoked meanwhile).</summary>
        Task<bool> SignAsync(ScopeOfWorkShare share);
        Task SetSignedPdfAsync(int id, string fileName);
        Task<bool> RevokeAsync(int id, int? userId);
        /// <summary>Client sends the agreement back for changes (only while the link is open).</summary>
        Task<bool> RequestRevisionAsync(int id, string requestedBy, string comments);
    }

    public class ScopeOfWorkShareRepository : IScopeOfWorkShareRepository
    {
        private readonly string _connectionString;

        public ScopeOfWorkShareRepository(string connectionString) => _connectionString = connectionString;

        private SqlConnection CreateConnection() => new SqlConnection(_connectionString);

        private const string Select = @"
            SELECT s.*, u.FullName AS SentByName, q.QuotationNo
            FROM ScopeOfWorkShare s
            LEFT JOIN UserMaster u ON u.Id = s.SentBy
            LEFT JOIN Quotation q ON q.Id = s.QuotationId";

        public async Task<int> CreateAsync(ScopeOfWorkShare share)
        {
            using var conn = CreateConnection();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();

            // One open link per flow (agreement + quotation): older unsigned links of the SAME quotation stop working.
            // Other quotations using the same agreement keep their own flow.
            await conn.ExecuteAsync(@"
                UPDATE ScopeOfWorkShare SET Status = N'Revoked', RevokedAt = GETDATE(), RevokedBy = @SentBy
                WHERE ScopeOfWorkId = @ScopeOfWorkId AND Status IN (N'Sent', N'Viewed')
                  AND ((@QuotationId IS NULL AND QuotationId IS NULL) OR QuotationId = @QuotationId)",
                new { share.ScopeOfWorkId, share.SentBy, share.QuotationId }, tx);

            var id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO ScopeOfWorkShare
                    (ScopeOfWorkId, QuotationId, TokenHash, Status, RecipientName, RecipientEmail, RecipientMobile,
                     SentViaEmail, SentViaWhatsApp, SentBy, SentAt, ExpiresAt,
                     SnapshotName, SnapshotContent, SnapshotStartDate, SnapshotEndDate, SnapshotGoLiveDate, ContentHash,
                     IncludeQuotation, IncludeLetter, QuotationSnapshotJson, LetterSnapshotJson)
                VALUES
                    (@ScopeOfWorkId, @QuotationId, @TokenHash, N'Sent', @RecipientName, @RecipientEmail, @RecipientMobile,
                     @SentViaEmail, @SentViaWhatsApp, @SentBy, @SentAt, @ExpiresAt,
                     @SnapshotName, @SnapshotContent, @SnapshotStartDate, @SnapshotEndDate, @SnapshotGoLiveDate, @ContentHash,
                     @IncludeQuotation, @IncludeLetter, @QuotationSnapshotJson, @LetterSnapshotJson);
                SELECT CAST(SCOPE_IDENTITY() AS INT);", share, tx);

            tx.Commit();
            return id;
        }

        public async Task<ScopeOfWorkShare?> GetByIdAsync(int id)
        {
            using var conn = CreateConnection();
            return await conn.QuerySingleOrDefaultAsync<ScopeOfWorkShare>(Select + " WHERE s.Id = @id", new { id });
        }

        public async Task<ScopeOfWorkShare?> GetByTokenHashAsync(string tokenHash)
        {
            using var conn = CreateConnection();
            return await conn.QuerySingleOrDefaultAsync<ScopeOfWorkShare>(Select + " WHERE s.TokenHash = @tokenHash", new { tokenHash });
        }

        public async Task<List<ScopeOfWorkShare>> GetForScopeOfWorkAsync(int scopeOfWorkId)
        {
            using var conn = CreateConnection();
            var list = (await conn.QueryAsync<ScopeOfWorkShare>(Select + " WHERE s.ScopeOfWorkId = @scopeOfWorkId ORDER BY s.SentAt DESC, s.Id DESC",
                new { scopeOfWorkId })).ToList();
            NumberVersions(list);
            return list;
        }

        public async Task<List<ScopeOfWorkShare>> GetForFlowAsync(int scopeOfWorkId, int? quotationId)
        {
            using var conn = CreateConnection();
            var list = (await conn.QueryAsync<ScopeOfWorkShare>(Select + @"
                WHERE s.ScopeOfWorkId = @scopeOfWorkId
                  AND ((@quotationId IS NULL AND s.QuotationId IS NULL) OR s.QuotationId = @quotationId)
                ORDER BY s.SentAt DESC, s.Id DESC", new { scopeOfWorkId, quotationId })).ToList();
            NumberVersions(list);
            return list;
        }

        /// <summary>v1, v2… per quotation flow (list is newest first).</summary>
        private static void NumberVersions(List<ScopeOfWorkShare> newestFirst)
        {
            foreach (var flow in newestFirst.GroupBy(s => s.QuotationId))
            {
                var items = flow.ToList();
                for (var i = 0; i < items.Count; i++) items[i].VersionNo = items.Count - i;
            }
        }

        public async Task<int> CountForScopeOfWorkAsync(int scopeOfWorkId)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteScalarAsync<int>(
                "IF OBJECT_ID('dbo.ScopeOfWorkShare') IS NULL SELECT 0 ELSE SELECT COUNT(1) FROM ScopeOfWorkShare WHERE ScopeOfWorkId = @scopeOfWorkId",
                new { scopeOfWorkId });
        }

        public async Task MarkViewedAsync(int id)
        {
            using var conn = CreateConnection();
            await conn.ExecuteAsync(@"
                UPDATE ScopeOfWorkShare
                SET FirstViewedAt = ISNULL(FirstViewedAt, GETDATE()),
                    Status = CASE WHEN Status = N'Sent' THEN N'Viewed' ELSE Status END
                WHERE Id = @id", new { id });
        }

        public async Task SaveOtpAsync(int id, string otpHash, DateTime expiresAt, int sendCountDay, DateTime sendDay)
        {
            using var conn = CreateConnection();
            await conn.ExecuteAsync(@"
                UPDATE ScopeOfWorkShare
                SET OtpHash = @otpHash, OtpExpiresAt = @expiresAt, OtpAttempts = 0, OtpLastSentAt = @sentAt,
                    OtpSendCountDay = @sendCountDay, OtpSendDay = @sendDay
                WHERE Id = @id", new { id, otpHash, expiresAt, sendCountDay, sentAt = sendDay, sendDay = sendDay.Date });
        }

        public async Task IncrementOtpAttemptsAsync(int id)
        {
            using var conn = CreateConnection();
            await conn.ExecuteAsync("UPDATE ScopeOfWorkShare SET OtpAttempts = OtpAttempts + 1 WHERE Id = @id", new { id });
        }

        public async Task MarkVerifiedAsync(int id)
        {
            using var conn = CreateConnection();
            // OTP is single-use: clear it once it has been accepted.
            await conn.ExecuteAsync(@"
                UPDATE ScopeOfWorkShare
                SET VerifiedAt = @now, OtpHash = NULL, OtpExpiresAt = NULL, OtpAttempts = 0
                WHERE Id = @id", new { id, now = DateTime.Now });
        }

        public async Task<bool> SignAsync(ScopeOfWorkShare share)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteAsync(@"
                UPDATE ScopeOfWorkShare SET
                    Status = N'Signed', SignedAt = @Now,
                    SignerName = @SignerName, SignerDesignation = @SignerDesignation,
                    SignatureMethod = @SignatureMethod, SignatureFile = @SignatureFile,
                    SignerIp = @SignerIp, SignerUserAgent = @SignerUserAgent
                WHERE Id = @Id AND Status IN (N'Sent', N'Viewed') AND ExpiresAt > @Now",
                new { share.Id, share.SignerName, share.SignerDesignation, share.SignatureMethod, share.SignatureFile,
                      share.SignerIp, share.SignerUserAgent, Now = DateTime.Now }) > 0;
        }

        public async Task SetSignedPdfAsync(int id, string fileName)
        {
            using var conn = CreateConnection();
            await conn.ExecuteAsync("UPDATE ScopeOfWorkShare SET SignedPdfFile = @fileName WHERE Id = @id", new { id, fileName });
        }

        public async Task<bool> RevokeAsync(int id, int? userId)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteAsync(@"
                UPDATE ScopeOfWorkShare SET Status = N'Revoked', RevokedAt = GETDATE(), RevokedBy = @userId
                WHERE Id = @id AND Status IN (N'Sent', N'Viewed')", new { id, userId }) > 0;
        }

        public async Task<bool> RequestRevisionAsync(int id, string requestedBy, string comments)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteAsync(@"
                UPDATE ScopeOfWorkShare
                SET Status = N'RevisionRequested', RevisionRequestedAt = @now,
                    RevisionRequestedBy = @requestedBy, RevisionComments = @comments
                WHERE Id = @id AND Status IN (N'Sent', N'Viewed') AND ExpiresAt > @now",
                new { id, requestedBy, comments, now = DateTime.Now }) > 0;
        }

        public async Task<HashSet<int>> GetQuotationIdsWithPendingRevisionAsync(IEnumerable<int> quotationIds)
        {
            var ids = quotationIds.Distinct().ToList();
            if (ids.Count == 0) return new();
            using var conn = CreateConnection();
            var rows = await conn.QueryAsync<int>(@"
                SELECT q.Id
                FROM Quotation q
                CROSS APPLY (SELECT TOP 1 s.Status FROM ScopeOfWorkShare s
                             WHERE s.ScopeOfWorkId = q.ScopeOfWorkId AND s.QuotationId = q.Id
                             ORDER BY s.SentAt DESC, s.Id DESC) latest
                WHERE q.Id IN @ids AND latest.Status = N'RevisionRequested'", new { ids });
            return rows.ToHashSet();
        }

        public async Task<List<ScopeOfWorkShare>> GetLatestPerFlowAsync(IEnumerable<int> scopeOfWorkIds)
        {
            var ids = scopeOfWorkIds.Distinct().ToList();
            if (ids.Count == 0) return new();
            using var conn = CreateConnection();
            return (await conn.QueryAsync<ScopeOfWorkShare>(@"
                SELECT x.* FROM (
                    SELECT s.*, u.FullName AS SentByName, q.QuotationNo,
                           ROW_NUMBER() OVER (PARTITION BY s.ScopeOfWorkId, ISNULL(s.QuotationId, 0) ORDER BY s.SentAt DESC, s.Id DESC) AS rn
                    FROM ScopeOfWorkShare s
                    LEFT JOIN UserMaster u ON u.Id = s.SentBy
                    LEFT JOIN Quotation q ON q.Id = s.QuotationId
                    WHERE s.ScopeOfWorkId IN @ids) x
                WHERE x.rn = 1", new { ids })).ToList();
        }
    }
}
