using System.Collections.Generic;
using System.Threading.Tasks;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Repositories
{
    public interface IPartyMasterRepository
    {
        Task<IEnumerable<PartyMaster>> GetAllAsync();
        Task<IEnumerable<PartyMaster>> GetAllActiveAsync();
        Task<PartyMaster?> GetByIdAsync(int id);
        Task<int> CreateAsync(PartyMaster party);
        Task<bool> UpdateAsync(PartyMaster party);
        Task<(bool CanDelete, string? Reason)> ValidateDeleteAsync(int id);
        Task<bool> DeleteAsync(int id);
        /// <summary>Adds PartyMaster.EnquiryClientId + 1:1 unique index if missing (103 script).</summary>
        Task EnsureSchemaAsync();
        /// <summary>Active enquiry clients not yet used by a party (for "Copy from Enquiry Client").</summary>
        Task<List<PartySourceClient>> GetAvailableEnquiryClientsAsync();
        /// <summary>One enquiry client with its primary contact and the party already using it, if any.</summary>
        Task<PartySourceClient?> GetEnquiryClientAsync(int enquiryClientId);
        /// <summary>Links an older (unlinked) party to an enquiry client. False if the party is already linked or missing.</summary>
        Task<bool> LinkEnquiryClientAsync(int partyId, int enquiryClientId);
    }
}
