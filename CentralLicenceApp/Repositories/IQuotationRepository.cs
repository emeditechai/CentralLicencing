using System.Collections.Generic;
using System.Threading.Tasks;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Repositories
{
    public interface IQuotationRepository
    {
        Task<IEnumerable<Quotation>> GetAllAsync();
        Task<Quotation?> GetByIdAsync(int id);
        Task<string> GetNextQuotationNoAsync();
        Task<int> CreateAsync(Quotation quotation);
        Task<bool> UpdateAsync(Quotation quotation);
        Task<bool> UpdateStatusAsync(int id, string status);
        Task<bool> CancelAsync(int id, string remarks);
        Task<bool> DeleteAsync(int id);
        /// <summary>Sets or clears the linked Client Scope of Work agreement.</summary>
        Task<bool> UpdateScopeOfWorkAsync(int id, int? scopeOfWorkId);
        /// <summary>Sets or clears the bound Authorized Signatory Letter.</summary>
        Task<bool> UpdateSignatoryLetterAsync(int id, int? letterId);
    }
}
