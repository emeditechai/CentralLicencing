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
    public interface IClientScopeOfWorkRepository
    {
        /// <summary>Creates the tables, Business Unit menu entry and Quotation link column and client-link table if missing (093–095).</summary>
        Task EnsureSchemaAsync();
        /// <summary>
        /// Agreements for one client that the quotation may use: active ones NOT linked to another quotation
        /// (a scope of work belongs to one quotation), plus <paramref name="includeId"/> (its current one).
        /// </summary>
        Task<List<ScopeOfWorkOption>> GetOptionsForPartyAsync(int partyId, int? includeId = null, int quotationId = 0);
        /// <summary>Number of quotations linked to the agreement.</summary>
        Task<int> CountLinkedQuotationsAsync(int id);
        Task<bool> IsLinkedToQuotationAsync(int id, int quotationId);
        /// <summary>Quotations using each of the given records (one record can be reused by many quotations).</summary>
        Task<Dictionary<int, List<(int Id, string QuotationNo)>>> GetLinkedQuotationsAsync(IEnumerable<int> ids);
        Task<string?> GetQuotationNoAsync(int quotationId);
        /// <summary>Quotation (id, no, party) for "new scope of work for this quotation"; null if missing/cancelled.</summary>
        Task<(int Id, string QuotationNo, int PartyId, int? ScopeOfWorkId)?> GetQuotationForSowAsync(int quotationId);
        /// <summary>Links the agreement to the quotation only if it has none yet and belongs to the same party.</summary>
        Task<bool> LinkToQuotationIfFreeAsync(int id, int quotationId, int partyId);
        Task<List<ClientScopeOfWork>> GetAllAsync(string? search, int? partyId);
        /// <summary>Loads an agreement with client details and signatories (in print order).</summary>
        Task<ClientScopeOfWork?> GetByIdAsync(int id);
        Task<int> CreateAsync(ClientScopeOfWork sow);
        Task<bool> UpdateAsync(ClientScopeOfWork sow);
        Task<bool> DeleteAsync(int id);
        /// <summary>Replaces only the generated content and template data (e.g. to fill the document ID after insert).</summary>
        Task UpdateGeneratedContentAsync(int id, string content, string? templateData);
    }

    public class ClientScopeOfWorkRepository : IClientScopeOfWorkRepository
    {
        private readonly string _connectionString;

        public ClientScopeOfWorkRepository(string connectionString) => _connectionString = connectionString;

        private SqlConnection CreateConnection() => new SqlConnection(_connectionString);

        private const string Select = @"
            SELECT s.*, p.PartyName, p.Address AS PartyAddress, p.ContactPerson AS PartyContactPerson,
                   p.Mobile AS PartyMobile, p.Email AS PartyEmail, p.GSTINNo AS PartyGSTINNo,
                   cu.FullName AS CreatedByName, uu.FullName AS UpdatedByName
            FROM ClientScopeOfWork s
            INNER JOIN PartyMaster p ON p.Id = s.PartyId
            LEFT JOIN UserMaster cu ON cu.Id = s.CreatedBy
            LEFT JOIN UserMaster uu ON uu.Id = s.UpdatedBy";

        private static readonly string[] SchemaScripts =
        {
            "093_CreateClientScopeOfWork.sql",
            "094_AddScopeOfWorkToQuotation.sql",
            "095_CreateScopeOfWorkShare.sql",
            "096_ScopeOfWorkShareRevisionRequest.sql",
            "098_UniqueScopeOfWorkPerQuotation.sql",
            "099_ScopeOfWorkShareMergeDocuments.sql",
            "100_ScopeOfWorkHeaderFooterSize.sql",
            "101_ScopeOfWorkTemplateData.sql"
        };

        public async Task EnsureSchemaAsync()
        {
            using var conn = CreateConnection();
            foreach (var script in SchemaScripts)
            {
                var path = Helpers.SqlScriptPath.Resolve(script);
                if (!File.Exists(path)) continue;
                var sql = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n");
                foreach (var batch in sql.Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries))
                    if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
            }
        }

        public async Task<List<ScopeOfWorkOption>> GetOptionsForPartyAsync(int partyId, int? includeId = null, int quotationId = 0)
        {
            using var conn = CreateConnection();
            return (await conn.QueryAsync<ScopeOfWorkOption>(@"
                SELECT s.Id, s.AgreementName, s.PartyId, s.IsActive, s.ImplementationStartDate, s.GoLiveDate
                FROM ClientScopeOfWork s
                WHERE s.PartyId = @partyId
                  AND (s.Id = @includeId
                       OR (s.IsActive = 1
                           AND NOT EXISTS (SELECT 1 FROM Quotation q WHERE q.ScopeOfWorkId = s.Id AND q.Id <> @quotationId)))
                ORDER BY s.AgreementName", new { partyId, includeId, quotationId })).ToList();
        }

        public async Task<bool> IsLinkedToQuotationAsync(int id, int quotationId)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM Quotation WHERE Id = @quotationId AND ScopeOfWorkId = @id", new { id, quotationId }) > 0;
        }

        public async Task<string?> GetQuotationNoAsync(int quotationId)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteScalarAsync<string?>("SELECT QuotationNo FROM Quotation WHERE Id = @quotationId", new { quotationId });
        }

        public async Task<int> CountLinkedQuotationsAsync(int id)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteScalarAsync<int>(
                "IF COL_LENGTH('dbo.Quotation', 'ScopeOfWorkId') IS NULL SELECT 0 ELSE SELECT COUNT(1) FROM Quotation WHERE ScopeOfWorkId = @id",
                new { id });
        }

        public async Task<List<ClientScopeOfWork>> GetAllAsync(string? search, int? partyId)
        {
            using var conn = CreateConnection();
            var where = new List<string>();
            if (!string.IsNullOrWhiteSpace(search)) where.Add("(s.AgreementName LIKE @S OR p.PartyName LIKE @S)");
            if (partyId is > 0) where.Add("s.PartyId = @PartyId");
            var sql = Select + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") + " ORDER BY s.CreatedAt DESC";
            var list = (await conn.QueryAsync<ClientScopeOfWork>(sql, new { S = $"%{search?.Trim()}%", PartyId = partyId })).ToList();

            if (list.Count > 0)
            {
                var rows = await conn.QueryAsync<(int ScopeOfWorkId, int Id, string? FullName, string Username)>(@"
                    SELECT x.ScopeOfWorkId, u.Id, u.FullName, u.Username
                    FROM ClientScopeOfWorkSignatories x
                    INNER JOIN UserMaster u ON u.Id = x.UserId
                    WHERE x.ScopeOfWorkId IN @Ids
                    ORDER BY x.ScopeOfWorkId, x.SortOrder", new { Ids = list.Select(l => l.Id).ToList() });
                var bySow = rows.ToLookup(r => r.ScopeOfWorkId);
                foreach (var s in list)
                    s.Signatories = bySow[s.Id].Select(r => new UserMaster { Id = r.Id, FullName = r.FullName, Username = r.Username }).ToList();
            }
            return list;
        }

        public async Task<ClientScopeOfWork?> GetByIdAsync(int id)
        {
            using var conn = CreateConnection();
            var sow = await conn.QuerySingleOrDefaultAsync<ClientScopeOfWork>(Select + " WHERE s.Id = @id", new { id });
            if (sow == null) return null;

            sow.Signatories = (await conn.QueryAsync<UserMaster>(@"
                SELECT u.Id, u.FullName, u.Username, u.DigitalSignaturePath
                FROM ClientScopeOfWorkSignatories x
                INNER JOIN UserMaster u ON u.Id = x.UserId
                WHERE x.ScopeOfWorkId = @id
                ORDER BY x.SortOrder", new { id })).ToList();
            sow.SignatoryUserIds = sow.Signatories.Select(u => u.Id).ToList();
            return sow;
        }

        public async Task<int> CreateAsync(ClientScopeOfWork sow)
        {
            using var conn = CreateConnection();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO ClientScopeOfWork
                    (AgreementName, PartyId, ImplementationStartDate, ImplementationEndDate, GoLiveDate, AgreementContent,
                     HeaderImagePath, FooterImagePath, IsActive, CreatedBy, CreatedAt,
                     HeaderWidthPct, HeaderHeightMm, HeaderStretch, FooterWidthPct, FooterHeightMm, FooterStretch,
                     WatermarkText, WatermarkOpacity, SowTemplateData)
                VALUES
                    (@AgreementName, @PartyId, @ImplementationStartDate, @ImplementationEndDate, @GoLiveDate, @AgreementContent,
                     @HeaderImagePath, @FooterImagePath, @IsActive, @CreatedBy, GETDATE(),
                     @HeaderWidthPct, @HeaderHeightMm, @HeaderStretch, @FooterWidthPct, @FooterHeightMm, @FooterStretch,
                     @WatermarkText, @WatermarkOpacity, @SowTemplateData);
                SELECT CAST(SCOPE_IDENTITY() AS INT);", sow, tx);
            await SaveSignatoriesAsync(conn, tx, id, sow.SignatoryUserIds);
            tx.Commit();
            return id;
        }

        public async Task<bool> UpdateAsync(ClientScopeOfWork sow)
        {
            using var conn = CreateConnection();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var updated = await conn.ExecuteAsync(@"
                UPDATE ClientScopeOfWork SET
                    AgreementName           = @AgreementName,
                    PartyId                 = @PartyId,
                    ImplementationStartDate = @ImplementationStartDate,
                    ImplementationEndDate   = @ImplementationEndDate,
                    GoLiveDate              = @GoLiveDate,
                    AgreementContent        = @AgreementContent,
                    HeaderImagePath         = @HeaderImagePath,
                    FooterImagePath         = @FooterImagePath,
                    HeaderWidthPct          = @HeaderWidthPct,
                    HeaderHeightMm          = @HeaderHeightMm,
                    HeaderStretch           = @HeaderStretch,
                    FooterWidthPct          = @FooterWidthPct,
                    FooterHeightMm          = @FooterHeightMm,
                    FooterStretch           = @FooterStretch,
                    WatermarkText           = @WatermarkText,
                    WatermarkOpacity        = @WatermarkOpacity,
                    SowTemplateData         = @SowTemplateData,
                    IsActive                = @IsActive,
                    UpdatedBy               = @UpdatedBy,
                    UpdatedAt               = GETDATE()
                WHERE Id = @Id", sow, tx) > 0;
            if (!updated) { tx.Rollback(); return false; }
            await SaveSignatoriesAsync(conn, tx, sow.Id, sow.SignatoryUserIds);
            tx.Commit();
            return true;
        }

        public async Task UpdateGeneratedContentAsync(int id, string content, string? templateData)
        {
            using var conn = CreateConnection();
            await conn.ExecuteAsync("UPDATE ClientScopeOfWork SET AgreementContent = @content, SowTemplateData = @templateData WHERE Id = @id",
                new { id, content, templateData });
        }

        public async Task<bool> DeleteAsync(int id)
        {
            using var conn = CreateConnection();
            // Signatory rows go with it (ON DELETE CASCADE).
            return await conn.ExecuteAsync("DELETE FROM ClientScopeOfWork WHERE Id = @id", new { id }) > 0;
        }

        private static async Task SaveSignatoriesAsync(SqlConnection conn, SqlTransaction tx, int sowId, IEnumerable<int> userIds)
        {
            await conn.ExecuteAsync("DELETE FROM ClientScopeOfWorkSignatories WHERE ScopeOfWorkId = @sowId", new { sowId }, tx);
            var ids = userIds.Distinct().Take(ClientScopeOfWork.MaxSignatories).ToList();
            for (var i = 0; i < ids.Count; i++)
                await conn.ExecuteAsync(
                    "INSERT INTO ClientScopeOfWorkSignatories (ScopeOfWorkId, UserId, SortOrder) VALUES (@sowId, @userId, @sort)",
                    new { sowId, userId = ids[i], sort = i + 1 }, tx);
        }

        public async Task<Dictionary<int, List<(int Id, string QuotationNo)>>> GetLinkedQuotationsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new();
            using var conn = CreateConnection();
            var rows = await conn.QueryAsync<(int Key, int Id, string QuotationNo)>(@"
                IF COL_LENGTH('dbo.Quotation', 'ScopeOfWorkId') IS NOT NULL
                    SELECT ScopeOfWorkId AS [Key], Id, QuotationNo FROM Quotation
                    WHERE ScopeOfWorkId IN @list ORDER BY QuotationDate DESC, Id DESC", new { list });
            return rows.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Select(r => (r.Id, r.QuotationNo)).ToList());
        }

        public async Task<(int Id, string QuotationNo, int PartyId, int? ScopeOfWorkId)?> GetQuotationForSowAsync(int quotationId)
        {
            using var conn = CreateConnection();
            var rows = await conn.QueryAsync<(int Id, string QuotationNo, int PartyId, int? ScopeOfWorkId)>(
                "SELECT Id, QuotationNo, PartyId, ScopeOfWorkId FROM Quotation WHERE Id = @quotationId AND Status <> N'Cancelled'",
                new { quotationId });
            return rows.Cast<(int, string, int, int?)?>().FirstOrDefault();
        }

        public async Task<bool> LinkToQuotationIfFreeAsync(int id, int quotationId, int partyId)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteAsync(@"
                UPDATE Quotation SET ScopeOfWorkId = @id
                WHERE Id = @quotationId AND PartyId = @partyId AND ScopeOfWorkId IS NULL AND Status <> N'Cancelled'
                  AND NOT EXISTS (SELECT 1 FROM Quotation x WHERE x.ScopeOfWorkId = @id)",
                new { id, quotationId, partyId }) > 0;
        }
    }
}
