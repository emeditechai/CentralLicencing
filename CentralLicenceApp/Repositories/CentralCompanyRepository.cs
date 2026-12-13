using CentralLicenceApp.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CentralLicenceApp.Repositories
{
    public class CentralCompanyRepository : ICentralCompanyRepository
    {
        private readonly string _connectionString;

        public CentralCompanyRepository(string connectionString) { _connectionString = connectionString; }

        private SqlConnection CreateConnection() => new(_connectionString);

        // ConnectionString / DecryptedConnectionString are deliberately never selected.
        private const string CompanySelect = @"
            SELECT c.ID, c.CompanyCode, c.CompanyName, c.ApplicationCompanyID, c.InstanceKey, c.CreatedDate, c.ModifiedDate, c.ApiUrl, c.WebUrl, c.ValidFrom, c.ValidTo,
                   CAST(CASE WHEN NULLIF(LTRIM(RTRIM(c.ConnectionString)), '') IS NULL THEN 0 ELSE 1 END AS BIT) AS HasConnectionString,
                   (SELECT COUNT(*) FROM Central_Users u WHERE u.CompanyID = c.ID AND u.InstanceKey = c.InstanceKey) AS UserCount,
                   (SELECT MAX(u.CreatedDate) FROM Central_Users u WHERE u.CompanyID = c.ID AND u.InstanceKey = c.InstanceKey) AS LastUserAddedDate
            FROM Central_Company c";

        public async Task EnsureMenuAsync()
        {
            using var conn = CreateConnection();
            foreach (var script in new[] { "088_AddCentralCompanyMenu.sql", "102_CentralCompanyEdit.sql" })
            {
                var path = Helpers.SqlScriptPath.Resolve(script);
                if (!File.Exists(path)) continue;
                var sql = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n");
                foreach (var batch in sql.Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries))
                    if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
            }
        }

        public async Task<bool> UpdateUrlsAsync(int companyId, string? apiUrl, string? webUrl, string? changedBy)
        {
            using var conn = CreateConnection();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var old = await conn.QuerySingleOrDefaultAsync<(string? CompanyCode, string? ApiUrl, string? WebUrl)>(
                "SELECT CompanyCode, ApiUrl, WebUrl FROM Central_Company WITH (UPDLOCK) WHERE ID = @companyId", new { companyId }, tx);
            if (old == default) { tx.Rollback(); return false; }

            await conn.ExecuteAsync("UPDATE Central_Company SET ApiUrl = @apiUrl, WebUrl = @webUrl, ModifiedDate = GETDATE() WHERE ID = @companyId",
                new { companyId, apiUrl, webUrl }, tx);
            await LogAsync(conn, tx, companyId, old.CompanyCode, "ApiUrl", old.ApiUrl, apiUrl, "Central", changedBy);
            await LogAsync(conn, tx, companyId, old.CompanyCode, "WebUrl", old.WebUrl, webUrl, "Central", changedBy);
            tx.Commit();
            return true;
        }

        public async Task<bool> UpdateValidityAsync(int companyId, DateTime validFrom, DateTime validTo, string appliedTo, string? changedBy)
        {
            using var conn = CreateConnection();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var old = await conn.QuerySingleOrDefaultAsync<(string? CompanyCode, DateTime? ValidFrom, DateTime? ValidTo)>(
                "SELECT CompanyCode, ValidFrom, ValidTo FROM Central_Company WITH (UPDLOCK) WHERE ID = @companyId", new { companyId }, tx);
            if (old == default) { tx.Rollback(); return false; }

            await conn.ExecuteAsync("UPDATE Central_Company SET ValidFrom = @validFrom, ValidTo = @validTo, ModifiedDate = GETDATE() WHERE ID = @companyId",
                new { companyId, validFrom = validFrom.Date, validTo = validTo.Date }, tx);
            await LogAsync(conn, tx, companyId, old.CompanyCode, "ValidFrom", old.ValidFrom?.ToString("yyyy-MM-dd"), validFrom.ToString("yyyy-MM-dd"), appliedTo, changedBy);
            await LogAsync(conn, tx, companyId, old.CompanyCode, "ValidTo", old.ValidTo?.ToString("yyyy-MM-dd"), validTo.ToString("yyyy-MM-dd"), appliedTo, changedBy);
            tx.Commit();
            return true;
        }

        public async Task<List<CentralCompanyChange>> GetChangeLogAsync(int companyId, int take = 20)
        {
            using var conn = CreateConnection();
            return (await conn.QueryAsync<CentralCompanyChange>(@"
                IF OBJECT_ID('dbo.CentralCompanyChangeLog') IS NOT NULL
                    SELECT TOP (@take) FieldName, OldValue, NewValue, AppliedTo, ChangedBy, ChangedAt
                    FROM CentralCompanyChangeLog WHERE CentralCompanyId = @companyId ORDER BY ChangedAt DESC, Id DESC",
                new { companyId, take })).ToList();
        }

        /// <summary>One audit row per field that actually changed.</summary>
        private static Task LogAsync(SqlConnection conn, SqlTransaction tx, int companyId, string? code, string field,
                                     string? oldValue, string? newValue, string appliedTo, string? changedBy)
        {
            if (string.Equals(oldValue ?? "", newValue ?? "", StringComparison.Ordinal)) return Task.CompletedTask;
            return conn.ExecuteAsync(@"
                INSERT INTO CentralCompanyChangeLog (CentralCompanyId, CompanyCode, FieldName, OldValue, NewValue, AppliedTo, ChangedBy)
                VALUES (@companyId, @code, @field, @oldValue, @newValue, @appliedTo, @changedBy)",
                new { companyId, code, field, oldValue, newValue, appliedTo, changedBy }, tx);
        }

        public async Task<List<CentralCompany>> GetCompaniesAsync(string? search)
        {
            using var conn = CreateConnection();
            var sql = CompanySelect;
            if (!string.IsNullOrWhiteSpace(search))
                sql += " WHERE c.CompanyName LIKE @S OR c.CompanyCode LIKE @S OR c.ApiUrl LIKE @S OR c.WebUrl LIKE @S";
            return (await conn.QueryAsync<CentralCompany>(sql + " ORDER BY c.CompanyName", new { S = $"%{search?.Trim()}%" })).ToList();
        }

        public async Task<CentralCompany?> GetCompanyAsync(int id)
        {
            using var conn = CreateConnection();
            return await conn.QuerySingleOrDefaultAsync<CentralCompany>(CompanySelect + " WHERE c.ID = @id", new { id });
        }

        // Users belong to a company by CompanyID and InstanceKey together (FK_Central_Users_Company_Instance).
        public async Task<List<CentralUser>> GetCompanyUsersAsync(int companyId, string? search)
        {
            using var conn = CreateConnection();
            var sql = @"SELECT u.ID, u.Username, u.CompanyID, u.ApplicationUserID, u.CreatedDate, u.ModifiedDate, u.InstanceKey,
                               c.CompanyCode, c.CompanyName
                        FROM Central_Users u
                        INNER JOIN Central_Company c ON c.ID = u.CompanyID AND c.InstanceKey = u.InstanceKey
                        WHERE c.ID = @companyId";
            if (!string.IsNullOrWhiteSpace(search)) sql += " AND u.Username LIKE @S";
            return (await conn.QueryAsync<CentralUser>(sql + " ORDER BY u.Username", new { companyId, S = $"%{search?.Trim()}%" })).ToList();
        }

        // Read only when an Administrator asks to reveal it; never part of the page model.
        public async Task<string?> GetDecryptedConnectionStringAsync(int companyId)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteScalarAsync<string?>("SELECT DecryptedConnectionString FROM Central_Company WHERE ID = @companyId", new { companyId });
        }

        public async Task<CentralUser?> GetUserAsync(long id)
        {
            using var conn = CreateConnection();
            return await conn.QuerySingleOrDefaultAsync<CentralUser>(@"
                SELECT u.ID, u.Username, u.CompanyID, u.ApplicationUserID, u.CreatedDate, u.ModifiedDate, u.InstanceKey,
                       c.CompanyCode, c.CompanyName
                FROM Central_Users u
                LEFT JOIN Central_Company c ON c.ID = u.CompanyID AND c.InstanceKey = u.InstanceKey
                WHERE u.ID = @id", new { id });
        }
    }
}
