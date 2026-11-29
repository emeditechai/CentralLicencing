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
    public interface IAuthorizedSignatoryLetterRepository
    {
        /// <summary>Creates/updates the tables and Administration menu entry if missing (091, 092 scripts).</summary>
        Task EnsureSchemaAsync();
        Task<List<AuthorizedSignatoryLetter>> GetAllAsync(string? search);
        /// <summary>Loads a letter with its signatories (in print order).</summary>
        Task<AuthorizedSignatoryLetter?> GetByIdAsync(int id);
        Task<bool> IsNameExistsAsync(string name, int? excludeId = null);
        Task<int> CreateAsync(AuthorizedSignatoryLetter letter);
        Task<bool> UpdateAsync(AuthorizedSignatoryLetter letter);
        Task<bool> DeleteAsync(int id);
        /// <summary>Active letters for the quotation dropdown, plus <paramref name="includeId"/> (kept even if inactive).</summary>
        Task<List<(int Id, string LetterName, bool IsActive)>> GetOptionsAsync(int? includeId = null);
        Task<int> CountLinkedQuotationsAsync(int id);
        /// <summary>Quotations using each of the given records (one record can be reused by many quotations).</summary>
        Task<Dictionary<int, List<(int Id, string QuotationNo)>>> GetLinkedQuotationsAsync(IEnumerable<int> ids);
    }

    public class AuthorizedSignatoryLetterRepository : IAuthorizedSignatoryLetterRepository
    {
        private static readonly string[] SchemaScripts =
        {
            "091_CreateAuthorizedSignatoryLetter.sql",
            "092_AuthorizedSignatoryLetterImagesAndSignatories.sql",
            "097_AddSignatoryLetterToQuotation.sql"
        };

        private readonly string _connectionString;

        public AuthorizedSignatoryLetterRepository(string connectionString) => _connectionString = connectionString;

        private SqlConnection CreateConnection() => new SqlConnection(_connectionString);

        private const string Select = @"
            SELECT l.*, cu.FullName AS CreatedByName, uu.FullName AS UpdatedByName
            FROM AuthorizedSignatoryLetter l
            LEFT JOIN UserMaster cu ON cu.Id = l.CreatedBy
            LEFT JOIN UserMaster uu ON uu.Id = l.UpdatedBy";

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

        public async Task<List<AuthorizedSignatoryLetter>> GetAllAsync(string? search)
        {
            using var conn = CreateConnection();
            var sql = Select;
            if (!string.IsNullOrWhiteSpace(search)) sql += " WHERE l.LetterName LIKE @S";
            var letters = (await conn.QueryAsync<AuthorizedSignatoryLetter>(sql + " ORDER BY l.LetterName",
                new { S = $"%{search?.Trim()}%" })).ToList();

            if (letters.Count > 0)
            {
                // Signatory names for the list, in one query.
                var rows = await conn.QueryAsync<(int LetterId, int Id, string? FullName, string Username)>(@"
                    SELECT s.LetterId, u.Id, u.FullName, u.Username
                    FROM AuthorizedSignatoryLetterSignatories s
                    INNER JOIN UserMaster u ON u.Id = s.UserId
                    WHERE s.LetterId IN @Ids
                    ORDER BY s.LetterId, s.SortOrder", new { Ids = letters.Select(l => l.Id).ToList() });
                var byLetter = rows.ToLookup(r => r.LetterId);
                foreach (var l in letters)
                    l.Signatories = byLetter[l.Id]
                        .Select(r => new UserMaster { Id = r.Id, FullName = r.FullName, Username = r.Username })
                        .ToList();
            }
            return letters;
        }

        public async Task<AuthorizedSignatoryLetter?> GetByIdAsync(int id)
        {
            using var conn = CreateConnection();
            var letter = await conn.QuerySingleOrDefaultAsync<AuthorizedSignatoryLetter>(Select + " WHERE l.Id = @id", new { id });
            if (letter == null) return null;

            letter.Signatories = (await conn.QueryAsync<UserMaster>(@"
                SELECT u.Id, u.FullName, u.Username, u.DigitalSignaturePath
                FROM AuthorizedSignatoryLetterSignatories s
                INNER JOIN UserMaster u ON u.Id = s.UserId
                WHERE s.LetterId = @id
                ORDER BY s.SortOrder", new { id })).ToList();
            letter.SignatoryUserIds = letter.Signatories.Select(u => u.Id).ToList();
            return letter;
        }

        public async Task<bool> IsNameExistsAsync(string name, int? excludeId = null)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM AuthorizedSignatoryLetter WHERE LetterName = @Name AND (@ExcludeId IS NULL OR Id <> @ExcludeId)",
                new { Name = name.Trim(), ExcludeId = excludeId }) > 0;
        }

        public async Task<int> CreateAsync(AuthorizedSignatoryLetter letter)
        {
            using var conn = CreateConnection();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO AuthorizedSignatoryLetter (LetterName, LetterContent, LetterHeadPath, FooterPath, IsActive, CreatedBy, CreatedAt)
                VALUES (@LetterName, @LetterContent, @LetterHeadPath, @FooterPath, @IsActive, @CreatedBy, GETDATE());
                SELECT CAST(SCOPE_IDENTITY() AS INT);", letter, tx);
            await SaveSignatoriesAsync(conn, tx, id, letter.SignatoryUserIds);
            tx.Commit();
            return id;
        }

        public async Task<bool> UpdateAsync(AuthorizedSignatoryLetter letter)
        {
            using var conn = CreateConnection();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var updated = await conn.ExecuteAsync(@"
                UPDATE AuthorizedSignatoryLetter SET
                    LetterName     = @LetterName,
                    LetterContent  = @LetterContent,
                    LetterHeadPath = @LetterHeadPath,
                    FooterPath     = @FooterPath,
                    IsActive       = @IsActive,
                    UpdatedBy      = @UpdatedBy,
                    UpdatedAt      = GETDATE()
                WHERE Id = @Id", letter, tx) > 0;
            if (!updated) { tx.Rollback(); return false; }
            await SaveSignatoriesAsync(conn, tx, letter.Id, letter.SignatoryUserIds);
            tx.Commit();
            return true;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            using var conn = CreateConnection();
            // Signatory rows go with it (ON DELETE CASCADE).
            return await conn.ExecuteAsync("DELETE FROM AuthorizedSignatoryLetter WHERE Id = @id", new { id }) > 0;
        }

        private static async Task SaveSignatoriesAsync(SqlConnection conn, SqlTransaction tx, int letterId, IEnumerable<int> userIds)
        {
            await conn.ExecuteAsync("DELETE FROM AuthorizedSignatoryLetterSignatories WHERE LetterId = @letterId", new { letterId }, tx);
            var ids = userIds.Distinct().Take(AuthorizedSignatoryLetter.MaxSignatories).ToList();
            for (var i = 0; i < ids.Count; i++)
                await conn.ExecuteAsync(
                    "INSERT INTO AuthorizedSignatoryLetterSignatories (LetterId, UserId, SortOrder) VALUES (@letterId, @userId, @sort)",
                    new { letterId, userId = ids[i], sort = i + 1 }, tx);
        }

        public async Task<List<(int Id, string LetterName, bool IsActive)>> GetOptionsAsync(int? includeId = null)
        {
            using var conn = CreateConnection();
            return (await conn.QueryAsync<(int Id, string LetterName, bool IsActive)>(@"
                SELECT Id, LetterName, IsActive FROM AuthorizedSignatoryLetter
                WHERE IsActive = 1 OR Id = @includeId ORDER BY LetterName", new { includeId })).ToList();
        }

        public async Task<int> CountLinkedQuotationsAsync(int id)
        {
            using var conn = CreateConnection();
            return await conn.ExecuteScalarAsync<int>(
                "IF COL_LENGTH('dbo.Quotation', 'AuthorizedSignatoryLetterId') IS NULL SELECT 0 ELSE SELECT COUNT(1) FROM Quotation WHERE AuthorizedSignatoryLetterId = @id",
                new { id });
        }

        public async Task<Dictionary<int, List<(int Id, string QuotationNo)>>> GetLinkedQuotationsAsync(IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new();
            using var conn = CreateConnection();
            var rows = await conn.QueryAsync<(int Key, int Id, string QuotationNo)>(@"
                IF COL_LENGTH('dbo.Quotation', 'AuthorizedSignatoryLetterId') IS NOT NULL
                    SELECT AuthorizedSignatoryLetterId AS [Key], Id, QuotationNo FROM Quotation
                    WHERE AuthorizedSignatoryLetterId IN @list ORDER BY QuotationDate DESC, Id DESC", new { list });
            return rows.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Select(r => (r.Id, r.QuotationNo)).ToList());
        }
    }
}
