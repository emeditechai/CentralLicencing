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
        /// <summary>JSON of <see cref="SowTemplateData"/> when built from the SOW template; null = free text.</summary>
        public string? SowTemplateData { get; set; }
        public bool IsTemplateBased => !string.IsNullOrWhiteSpace(SowTemplateData);
        public string? HeaderImagePath { get; set; }
        public string? FooterImagePath { get; set; }

        // Header / footer size on the A4 page (see ImageSize)
        public int? HeaderWidthPct { get; set; }
        public int? HeaderHeightMm { get; set; }
        public bool HeaderStretch { get; set; }
        public int? FooterWidthPct { get; set; }
        public int? FooterHeightMm { get; set; }
        public bool FooterStretch { get; set; }

        /// <summary>Inline CSS for the header image (print, PDF and client portal).</summary>
        public string HeaderImgStyle => ImageSize.Css(HeaderWidthPct, HeaderHeightMm, HeaderStretch, ImageSize.HeaderMaxAutoMm);
        /// <summary>Inline CSS for the footer image.</summary>
        public string FooterImgStyle => ImageSize.Css(FooterWidthPct, FooterHeightMm, FooterStretch, ImageSize.FooterMaxAutoMm);
        /// <summary>Space kept at the bottom of every printed page for the footer.</summary>
        /// <summary>
        /// Space kept at the bottom of every printed page for the footer. With automatic height the real height
        /// depends on the image, so a safe default is used; set a height in mm for an exact fit.
        /// </summary>
        public int FooterReserveMm => (FooterHeightMm ?? ImageSize.FooterMaxAutoMm) + 6;

        /// <summary>Optional watermark text across the body of every page.</summary>
        public string? WatermarkText { get; set; }
        /// <summary>Watermark opacity in % (5–40; null = 12).</summary>
        public int? WatermarkOpacity { get; set; }
        /// <summary>CSS background for the document body (empty when there is no watermark).</summary>
        public string WatermarkCss => Watermark.Css(WatermarkText, WatermarkOpacity);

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

    /// <summary>Header/footer image sizing rules (width % of the page, height in mm).</summary>
    public static class ImageSize
    {
        public const int MinWidthPct = 20, MaxWidthPct = 100;
        public const int MinHeightMm = 5, MaxHeaderHeightMm = 80, MaxFooterHeightMm = 50;
        public const int HeaderMaxAutoMm = 42, FooterMaxAutoMm = 24;

        public static string Css(int? widthPct, int? heightMm, bool stretch, int maxAutoMm)
        {
            var w = Math.Clamp(widthPct ?? 100, MinWidthPct, MaxWidthPct);
            // Automatic height follows the width (no cap), so 100% really reaches both page edges.
            var h = heightMm.HasValue ? $"height:{heightMm.Value}mm;max-height:none;" : "height:auto;max-height:none;";
            var fit = heightMm.HasValue && stretch ? "fill" : "contain";
            return $"display:block;width:{w}%;max-width:none;{h}object-fit:{fit};margin-left:auto;margin-right:auto;";
        }
    }

    /// <summary>
    /// Watermark as a repeating background: one A4-proportioned tile (210×297) with the text rotated
    /// diagonally in its centre, scaled to the body width — so it shows once per page height on screen,
    /// in print and in the PDF (backgrounds are printed), behind the text.
    /// </summary>
    public static class Watermark
    {
        public const int MaxLength = 60, MinOpacity = 5, MaxOpacity = 40, DefaultOpacity = 12;

        public static string Css(string? text, int? opacityPct)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var op = Math.Clamp(opacityPct ?? DefaultOpacity, MinOpacity, MaxOpacity) / 100.0;
            var fs = Math.Clamp(330.0 / Math.Max(text.Length, 4), 8, 40);    // longer text → smaller font; whole text stays inside the page
            var svg =
                "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 210 297' width='210' height='297'>" +
                "<text x='105' y='148.5' text-anchor='middle' dominant-baseline='middle' transform='rotate(-35 105 148.5)' " +
                $"font-family='Arial, Helvetica, sans-serif' font-weight='700' font-size='{fs.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}' " +
                $"fill='#475569' fill-opacity='{op.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}'>" +
                System.Security.SecurityElement.Escape(text) + "</text></svg>";
            var uri = "data:image/svg+xml;charset=utf-8," + Uri.EscapeDataString(svg);
            return $"background-image:url(\"{uri}\");background-repeat:repeat-y;background-size:100% auto;background-position:center top;";
        }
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

        /// <summary>Free text: the whole agreement. Template mode: the optional "Additional terms".</summary>
        [Display(Name = "Agreement Content")]
        public string? AgreementContent { get; set; }

        /// <summary>True = build the agreement from the eMeditechPlus SOW template (structured sections).</summary>
        public bool UseTemplate { get; set; } = true;

        /// <summary>Posted JSON of <see cref="SowTemplateData"/> (template mode only).</summary>
        public string? SowTemplateJson { get; set; }

        /// <summary>Optional change summary for the version-history row this save adds (template mode).</summary>
        [StringLength(300, ErrorMessage = "Change summary can be at most 300 characters")]
        public string? VersionNote { get; set; }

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

        [Range(ImageSize.MinWidthPct, ImageSize.MaxWidthPct, ErrorMessage = "Header width must be 20–100%")]
        public int? HeaderWidthPct { get; set; } = 100;
        [Range(ImageSize.MinHeightMm, ImageSize.MaxHeaderHeightMm, ErrorMessage = "Header height must be 5–80 mm (leave empty for automatic)")]
        public int? HeaderHeightMm { get; set; }
        public bool HeaderStretch { get; set; }
        [Range(ImageSize.MinWidthPct, ImageSize.MaxWidthPct, ErrorMessage = "Footer width must be 20–100%")]
        public int? FooterWidthPct { get; set; } = 100;
        [Range(ImageSize.MinHeightMm, ImageSize.MaxFooterHeightMm, ErrorMessage = "Footer height must be 5–50 mm (leave empty for automatic)")]
        public int? FooterHeightMm { get; set; }
        public bool FooterStretch { get; set; }
        public bool RemoveFooterImage { get; set; }

        [StringLength(Watermark.MaxLength, ErrorMessage = "Watermark can be at most 60 characters")]
        [Display(Name = "Watermark text")]
        public string? WatermarkText { get; set; }
        [Range(Watermark.MinOpacity, Watermark.MaxOpacity, ErrorMessage = "Watermark opacity must be 5–40%")]
        public int? WatermarkOpacity { get; set; } = Watermark.DefaultOpacity;

        public bool IsNew => Id == 0;
    }
}
