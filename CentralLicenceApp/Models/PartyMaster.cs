using System.Linq;
using System;

namespace CentralLicenceApp.Models
{
    public class PartyMaster
    {
        public int Id { get; set; }
        public string PartyName { get; set; } = string.Empty;
        /// <summary>The Enquiry Client this party was created from (1:1). Null for parties created before that rule.</summary>
        public int? EnquiryClientId { get; set; }
        /// <summary>Joined for display.</summary>
        public string? EnquiryClientName { get; set; }
        public string? EnquiryClientCode { get; set; }
        public string? ContactPerson { get; set; }
        public string? Mobile { get; set; }
        public string? Email { get; set; }
        public string? Address { get; set; }
        public string? GSTINNo { get; set; }
        public string? PANNo { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Enquiry Client offered on "New Party" (not yet used by a party), with its primary contact.</summary>
    public class PartySourceClient
    {
        public int Id { get; set; }
        public string? ClientCode { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public string? GSTIN { get; set; }
        public string? Address { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public bool IsActive { get; set; }
        public string? ContactName { get; set; }
        public string? ContactMobile { get; set; }
        public string? ContactEmail { get; set; }
        /// <summary>Party already created from this client (null = free).</summary>
        public int? UsedByPartyId { get; set; }
        public string? UsedByPartyName { get; set; }

        /// <summary>Address, city and state as one line (Party Master has a single address field).</summary>
        public string FullAddress => string.Join(", ", new[] { Address, City, State }
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));
    }
}
