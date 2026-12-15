using System;
using System.Linq;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CentralLicenceApp.Repositories
{
    public class PartyMasterRepository : IPartyMasterRepository
    {
        private readonly string _connectionString;

        public PartyMasterRepository(string connectionString)
        {
            _connectionString = connectionString;
        }

        private IDbConnection CreateConnection() => new SqlConnection(_connectionString);

        private const string PartySelect = @"
            SELECT p.*, ec.CompanyName AS EnquiryClientName, ec.ClientCode AS EnquiryClientCode
            FROM PartyMaster p
            LEFT JOIN EnquiryClient ec ON ec.Id = p.EnquiryClientId";

        public async Task EnsureSchemaAsync()
        {
            var path = Helpers.SqlScriptPath.Resolve("103_PartyMasterFromEnquiryClient.sql");
            if (!System.IO.File.Exists(path)) return;
            using var conn = CreateConnection();
            var sql = (await System.IO.File.ReadAllTextAsync(path)).Replace("\r\n", "\n");
            foreach (var batch in sql.Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries))
                if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
        }

        private const string SourceSelect = @"
            SELECT ec.Id, ec.ClientCode, ec.CompanyName, ec.GSTIN, ec.Address, ec.City, ec.State, ec.IsActive,
                   pc.Name AS ContactName, pc.Mobile AS ContactMobile, pc.Email AS ContactEmail,
                   p.Id AS UsedByPartyId, p.PartyName AS UsedByPartyName
            FROM EnquiryClient ec
            OUTER APPLY (SELECT TOP 1 c.Name, c.Mobile, c.Email FROM EnquiryClientContact c
                         WHERE c.EnquiryClientId = ec.Id ORDER BY c.IsPrimary DESC, c.Id) pc
            LEFT JOIN PartyMaster p ON p.EnquiryClientId = ec.Id";

        public async Task<List<PartySourceClient>> GetAvailableEnquiryClientsAsync()
        {
            using var conn = CreateConnection();
            return (await conn.QueryAsync<PartySourceClient>(
                SourceSelect + " WHERE ec.IsActive = 1 AND p.Id IS NULL ORDER BY ec.CompanyName")).ToList();
        }

        public async Task<PartySourceClient?> GetEnquiryClientAsync(int enquiryClientId)
        {
            using var conn = CreateConnection();
            return await conn.QuerySingleOrDefaultAsync<PartySourceClient>(SourceSelect + " WHERE ec.Id = @enquiryClientId", new { enquiryClientId });
        }

        public async Task<bool> LinkEnquiryClientAsync(int partyId, int enquiryClientId)
        {
            using var conn = CreateConnection();
            // Only an unlinked party; the unique index enforces 1:1 on the client side.
            return await conn.ExecuteAsync(
                "UPDATE PartyMaster SET EnquiryClientId = @enquiryClientId WHERE Id = @partyId AND EnquiryClientId IS NULL",
                new { partyId, enquiryClientId }) > 0;
        }

        public async Task<IEnumerable<PartyMaster>> GetAllAsync()
        {
            using var conn = CreateConnection();
            return await conn.QueryAsync<PartyMaster>(
                PartySelect + " ORDER BY p.PartyName");
        }

        public async Task<IEnumerable<PartyMaster>> GetAllActiveAsync()
        {
            using var conn = CreateConnection();
            return await conn.QueryAsync<PartyMaster>(
                PartySelect + " WHERE p.IsActive = 1 ORDER BY p.PartyName");
        }

        public async Task<PartyMaster?> GetByIdAsync(int id)
        {
            using var conn = CreateConnection();
            return await conn.QuerySingleOrDefaultAsync<PartyMaster>(
                PartySelect + " WHERE p.Id = @Id", new { Id = id });
        }

        public async Task<int> CreateAsync(PartyMaster party)
        {
            using var conn = CreateConnection();
            party.CreatedAt = DateTime.Now;
            const string sql = @"
                INSERT INTO PartyMaster (PartyName, ContactPerson, Mobile, Email, Address, GSTINNo, PANNo, IsActive, CreatedAt, EnquiryClientId)
                VALUES (@PartyName, @ContactPerson, @Mobile, @Email, @Address, @GSTINNo, @PANNo, @IsActive, @CreatedAt, @EnquiryClientId);
                SELECT CAST(SCOPE_IDENTITY() AS INT);";
            return await conn.ExecuteScalarAsync<int>(sql, party);
        }

        public async Task<bool> UpdateAsync(PartyMaster party)
        {
            using var conn = CreateConnection();
            const string sql = @"
                UPDATE PartyMaster SET
                    PartyName     = @PartyName,
                    ContactPerson = @ContactPerson,
                    Mobile        = @Mobile,
                    Email         = @Email,
                    Address       = @Address,
                    GSTINNo       = @GSTINNo,
                    PANNo         = @PANNo,
                    IsActive      = @IsActive
                WHERE Id = @Id";
            return await conn.ExecuteAsync(sql, party) > 0;
        }

        public async Task<(bool CanDelete, string? Reason)> ValidateDeleteAsync(int id)
        {
            using var conn = CreateConnection();
            var quotationCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM Quotation WHERE PartyId = @Id", new { Id = id });
            if (quotationCount > 0)
                return (false, $"This party cannot be deleted because it is linked to {quotationCount} quotation(s).");

            var invoiceCount = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM Invoice WHERE PartyId = @Id", new { Id = id });
            if (invoiceCount > 0)
                return (false, $"This party cannot be deleted because it is linked to {invoiceCount} invoice(s).");

            var sowCount = await conn.ExecuteScalarAsync<int>(
                "IF OBJECT_ID('dbo.ClientScopeOfWork') IS NULL SELECT 0 ELSE SELECT COUNT(1) FROM ClientScopeOfWork WHERE PartyId = @Id", new { Id = id });
            if (sowCount > 0)
                return (false, $"This party cannot be deleted because it is linked to {sowCount} scope of work agreement(s).");

            return (true, null);
        }

        public async Task<bool> DeleteAsync(int id)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteAsync(
                "DELETE FROM PartyMaster WHERE Id = @Id", new { Id = id }) > 0;
        }
    }
}
