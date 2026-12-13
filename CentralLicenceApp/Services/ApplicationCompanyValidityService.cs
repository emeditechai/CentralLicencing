using System;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace CentralLicenceApp.Services
{
    public sealed record AppValidityResult(bool Success, string Message, DateTime? OldFrom = null, DateTime? OldTo = null);

    /// <summary>
    /// Updates Valid From / Valid To in the company's application database (EMR dbo.CompanyMaster, which the
    /// application uses to allow web sign-in), through the connection string stored in Central_Company.
    /// Guarded: the row must exist with the same CompanyId AND CompanyCode, so a wrong connection string can
    /// never change another company. Never throws; never logs the connection string.
    /// </summary>
    public interface IApplicationCompanyValidityService
    {
        Task<AppValidityResult> UpdateAsync(string? connectionString, int applicationCompanyId, string companyCode,
                                            DateTime validFrom, DateTime validTo);
    }

    public class ApplicationCompanyValidityService : IApplicationCompanyValidityService
    {
        private const int ConnectTimeoutSeconds = 10;
        private const int CommandTimeoutSeconds = 20;
        private readonly ILogger<ApplicationCompanyValidityService> _logger;

        public ApplicationCompanyValidityService(ILogger<ApplicationCompanyValidityService> logger) => _logger = logger;

        public async Task<AppValidityResult> UpdateAsync(string? connectionString, int applicationCompanyId, string companyCode,
                                                         DateTime validFrom, DateTime validTo)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                return new(false, "This company has no application database connection configured, so the application could not be updated.");

            SqlConnectionStringBuilder csb;
            try { csb = new SqlConnectionStringBuilder(connectionString); }
            catch (Exception) { return new(false, "The stored application connection string is not valid."); }
            if (csb.ConnectTimeout <= 0 || csb.ConnectTimeout > ConnectTimeoutSeconds) csb.ConnectTimeout = ConnectTimeoutSeconds;
            csb.ApplicationName = "CentralLicence – company validity";

            try
            {
                await using var conn = new SqlConnection(csb.ConnectionString);
                await conn.OpenAsync();

                var hasColumns = await conn.ExecuteScalarAsync<int>(
                    "SELECT CASE WHEN COL_LENGTH('dbo.CompanyMaster','ValidFrom') IS NOT NULL AND COL_LENGTH('dbo.CompanyMaster','ValidTo') IS NOT NULL THEN 1 ELSE 0 END",
                    commandTimeout: CommandTimeoutSeconds);
                if (hasColumns == 0)
                    return new(false, "The application database has no company validity dates yet (EMR script 2472 not applied). Nothing was changed.");

                await using var tx = await conn.BeginTransactionAsync();
                var row = await conn.QuerySingleOrDefaultAsync<(string CompanyCode, DateTime ValidFrom, DateTime ValidTo)?>(
                    "SELECT CompanyCode, ValidFrom, ValidTo FROM dbo.CompanyMaster WITH (UPDLOCK) WHERE CompanyId = @id",
                    new { id = applicationCompanyId }, (SqlTransaction)tx, CommandTimeoutSeconds);
                if (row == null)
                {
                    await tx.RollbackAsync();
                    return new(false, $"Company #{applicationCompanyId} was not found in the application database. Nothing was changed.");
                }
                if (!string.Equals(row.Value.CompanyCode?.Trim(), companyCode.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    await tx.RollbackAsync();
                    return new(false, $"Safety check failed: the application database has code \"{row.Value.CompanyCode}\" for company #{applicationCompanyId}, not \"{companyCode}\". Nothing was changed.");
                }

                var n = await conn.ExecuteAsync(
                    "UPDATE dbo.CompanyMaster SET ValidFrom = @from, ValidTo = @to WHERE CompanyId = @id",
                    new { id = applicationCompanyId, from = validFrom.Date, to = validTo.Date }, (SqlTransaction)tx, CommandTimeoutSeconds);
                if (n != 1)
                {
                    await tx.RollbackAsync();
                    return new(false, "The application database did not accept the change. Nothing was changed.");
                }
                await tx.CommitAsync();
                return new(true, "Application database updated.", row.Value.ValidFrom, row.Value.ValidTo);
            }
            catch (SqlException ex)
            {
                // Message only (no connection string). Typical: server unreachable, login failed, check constraint.
                _logger.LogWarning("Application company validity update failed for app company {AppCompanyId} ({Code}) on {Server}/{Db}: {Error}",
                    applicationCompanyId, companyCode, csb.DataSource, csb.InitialCatalog, ex.Message);
                return new(false, $"The application database could not be updated ({csb.DataSource}/{csb.InitialCatalog}): {ex.Message} Nothing was changed.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Application company validity update failed for app company {AppCompanyId} ({Code})", applicationCompanyId, companyCode);
                return new(false, "The application database could not be updated. Nothing was changed.");
            }
        }
    }
}
