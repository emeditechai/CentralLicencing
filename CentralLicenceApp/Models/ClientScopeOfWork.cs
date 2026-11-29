using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace CentralLicenceApp.Models
{
    /// <summary>Business Unit › Client Scope of Work Agreement.</summary>
    public class ClientScopeOfWork
    {
        /// <summary>Same limit as quotations.</summary>
        public const int MaxSignatories = 3;

        public int Id { get; set; }
        public string AgreementName { get; set; } = string.Empty;
        public int PartyId { get; set; }
        public DateTime? ImplementationStartDate { get; set; }
        public DateTime? ImplementationEndDate { get; set; }
        public DateTime? GoLiveDate { get; set; }
        public string AgreementContent { get; set; } = string.Empty;
        public string? HeaderImagePath { get; set; }
        public string? FooterImagePath { get; set; }
        public bool IsActive { get; set; } = true;
        public int? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public int? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }

        /// <summary>Signatory user IDs in print order (left → right), max 3.</summary>
        public List<int> SignatoryUserIds { get; set; } = new();
        public List<UserMaster> Signatories { get; set; } = new();

        // Joined for display / print
        public string? PartyName { get; set; }
        public string? PartyAddress { get; set; }
        public string? PartyContactPerson { get; set; }
        public string? PartyMobile { get; set; }
        public string? PartyEmail { get; set; }
        public string? PartyGSTINNo { get; set; }
        public string? CreatedByName { get; set; }
        public string? UpdatedByName { get; set; }
    }

    /// <summary>Light row for the Scope of Work dropdown on quotations.</summary>
    public class ScopeOfWorkOption
    {
        public int Id { get; set; }
        public string AgreementName { get; set; } = string.Empty;
        public int PartyId { get; set; }
        public bool IsActive { get; set; }
        public DateTime? ImplementationStartDate { get; set; }
        public DateTime? GoLiveDate { get; set; }
    }
}

namespace CentralLicenceApp.Models.ViewModels
{
    public class ClientScopeOfWorkFormViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Name is required")]
        [StringLength(200, ErrorMessage = "Name can be at most 200 characters")]
        [Display(Name = "Name")]
        public string AgreementName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Select a client")]
        [Range(1, int.MaxValue, ErrorMessage = "Select a client")]
        [Display(Name = "Client Name")]
        public int? PartyId { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Proposed Implementation Start Date")]
        public DateTime? ImplementationStartDate { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Proposed Implementation End Date")]
        public DateTime? ImplementationEndDate { get; set; }

        [DataType(DataType.Date)]
        [Display(Name = "Proposed Go-Live Date")]
        public DateTime? GoLiveDate { get; set; }

        [Display(Name = "Agreement Content")]
        public string? AgreementContent { get; set; }

        [Display(Name = "Is Active")]
        public bool IsActive { get; set; } = true;

        public List<int> SignatoryUserIds { get; set; } = new();

        // Current images (always reloaded from DB on post) + new uploads / remove flags
        public string? HeaderImagePath { get; set; }
        public string? FooterImagePath { get; set; }
        public IFormFile? HeaderImageFile { get; set; }
        public IFormFile? FooterImageFile { get; set; }
        public bool RemoveHeaderImage { get; set; }

        /// <summary>Set when created from a quotation: the new agreement is linked to it after saving.</summary>
        public int? ForQuotationId { get; set; }

        /// <summary>New agreement started as a copy of this one (header/footer images are duplicated on save).</summary>
        public int? CopyFromId { get; set; }
        public bool RemoveFooterImage { get; set; }

        public bool IsNew => Id == 0;
    }
}
