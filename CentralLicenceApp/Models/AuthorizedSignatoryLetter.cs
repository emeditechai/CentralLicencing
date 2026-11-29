using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace CentralLicenceApp.Models
{
    /// <summary>Administration › Authorized Signatory Letter Master: a named rich-text (HTML) letter.</summary>
    public class AuthorizedSignatoryLetter
    {
        /// <summary>Maximum number of signatories printed on a letter.</summary>
        public const int MaxSignatories = 4;

        public int Id { get; set; }
        public string LetterName { get; set; } = string.Empty;
        public string LetterContent { get; set; } = string.Empty;
        /// <summary>Image printed at the top of every page (web path, e.g. /uploads/signatory-letters/x.png).</summary>
        public string? LetterHeadPath { get; set; }
        /// <summary>Image printed at the bottom of every page.</summary>
        public string? FooterPath { get; set; }
        public bool IsActive { get; set; } = true;
        public int? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public int? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }

        /// <summary>Selected signatory user IDs in print order (left → right), max 4.</summary>
        public List<int> SignatoryUserIds { get; set; } = new();
        /// <summary>Signatory users loaded for display/print.</summary>
        public List<UserMaster> Signatories { get; set; } = new();

        // Joined for display
        public string? CreatedByName { get; set; }
        public string? UpdatedByName { get; set; }
    }
}

namespace CentralLicenceApp.Models.ViewModels
{
    public class AuthorizedSignatoryLetterFormViewModel
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Name is required")]
        [StringLength(200, ErrorMessage = "Name can be at most 200 characters")]
        [Display(Name = "Name")]
        public string LetterName { get; set; } = string.Empty;

        [Display(Name = "Letter Content")]
        public string? LetterContent { get; set; }

        [Display(Name = "Is Active")]
        public bool IsActive { get; set; } = true;

        /// <summary>Selected signatory user IDs in order (max 4).</summary>
        public List<int> SignatoryUserIds { get; set; } = new();

        // Current images (kept across edits) + new uploads / remove flags
        public string? LetterHeadPath { get; set; }
        public string? FooterPath { get; set; }
        public IFormFile? LetterHeadFile { get; set; }
        public IFormFile? FooterFile { get; set; }
        public bool RemoveLetterHead { get; set; }
        public bool RemoveFooter { get; set; }

        public bool IsNew => Id == 0;
    }
}
