using CentralLicenceApp.Models;

namespace CentralLicenceApp.Repositories
{
    public interface ICentralCompanyRepository
    {
        Task EnsureMenuAsync();
        Task<List<CentralCompany>> GetCompaniesAsync(string? search);
        Task<CentralCompany?> GetCompanyAsync(int id);
        Task<List<CentralUser>> GetCompanyUsersAsync(int companyId, string? search);
        Task<CentralUser?> GetUserAsync(long id);
        Task<string?> GetDecryptedConnectionStringAsync(int companyId);

        /// <summary>Central only: API URL / Web URL (the application keeps no copy). Logs changed fields.</summary>
        Task<bool> UpdateUrlsAsync(int companyId, string? apiUrl, string? webUrl, string? changedBy);
        /// <summary>Central copy of the validity (call after the application database was updated). Logs changed fields.</summary>
        Task<bool> UpdateValidityAsync(int companyId, DateTime validFrom, DateTime validTo, string appliedTo, string? changedBy);
        Task<List<CentralCompanyChange>> GetChangeLogAsync(int companyId, int take = 20);
    }
}
