using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;

namespace CentralLicenceApp.Models
{
    public static class LetterTypes
    {
        public const string Offer = "Offer", Appointment = "Appointment";
        public static bool IsValid(string? t) => t is Offer or Appointment;
        public static string Label(string? t) => t == Appointment ? "Appointment Letter" : "Offer Letter";
    }

    /// <summary>What a letter and a letter template have in common: text, page layout and signatories.</summary>
    public abstract class OfferLetterContentBase
    {
        public const int MaxSignatories = 3;

        public int Id { get; set; }
        /// <summary>Offer | Appointment</summary>
        public string LetterType { get; set; } = LetterTypes.Offer;
        public string TypeLabel => LetterTypes.Label(LetterType);
        public string Title { get; set; } = string.Empty;
        /// <summary>Rich text with {{Field}} or {{Field|default}} placeholders.</summary>
        public string LetterContent { get; set; } = string.Empty;
        public string? SignatoryIds { get; set; }
        public string? HeaderImagePath { get; set; }
        public string? FooterImagePath { get; set; }
        public int? HeaderWidthPct { get; set; }
        public int? HeaderHeightMm { get; set; }
        public bool HeaderStretch { get; set; }
        public int? FooterWidthPct { get; set; }
        public int? FooterHeightMm { get; set; }
        public bool FooterStretch { get; set; }
        public string? WatermarkText { get; set; }
        public int? WatermarkOpacity { get; set; }
        public int? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public int? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public string? CreatedByName { get; set; }

        /// <summary>Signatory user IDs in print order.</summary>
        public List<int> GetSignatoryUserIds() => (SignatoryIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => int.TryParse(x, out var id) ? id : 0).Where(x => x > 0).Distinct().ToList();
    }

    public class OfferLetterTemplate : OfferLetterContentBase
    {
        public string TemplateName { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
        public int LetterCount { get; set; }
    }

    /// <summary>Business Unit › Offer Letter issued to one candidate.</summary>
    public class OfferLetter : OfferLetterContentBase
    {
        public int? TemplateId { get; set; }
        /// <summary>Appointment letter: the accepted offer it was converted from.</summary>
        public int? SourceLetterId { get; set; }
        public string CandidateName { get; set; } = string.Empty;
        public string? CandidateAddress { get; set; }
        public string? CandidateEmail { get; set; }
        public string? CandidateMobile { get; set; }
        public string Position { get; set; } = string.Empty;
        public DateTime LetterDate { get; set; }
        public DateTime? JoiningDate { get; set; }
        public string? FieldValuesJson { get; set; }

        public string LetterNo => Id > 0 ? FormatNo(LetterType, CreatedAt, Id) : "(assigned on save)";
        public static string FormatNo(string type, DateTime createdAt, int id) => $"{(type == LetterTypes.Appointment ? "AL" : "OL")}-{createdAt:yyyy}-{id:D4}";
        public string? TemplateName { get; set; }

        // The accepted offer (appointment letters created from one)
        public DateTime? SourceLetterDate { get; set; }
        public DateTime? SourceCreatedAt { get; set; }
        public DateTime? SourceSignedAt { get; set; }
        public string? SourceLetterNo => SourceLetterId.HasValue && SourceCreatedAt.HasValue ? FormatNo(LetterTypes.Offer, SourceCreatedAt.Value, SourceLetterId.Value) : null;

        /// <summary>Offer letter: the appointment letter created from it.</summary>
        public int? AppointmentLetterId { get; set; }
    }

    /// <summary>
    /// The finished letter (fields filled in). Rendered by print, PDF and the candidate portal, and frozen as JSON on
    /// every link sent, so later edits never change what a candidate sees or signed.
    /// </summary>
    public class OfferLetterDocument
    {
        public string LetterNo { get; set; } = string.Empty;
        public string LetterType { get; set; } = LetterTypes.Offer;
        public string TypeLabel => LetterTypes.Label(LetterType);
        public string Title { get; set; } = string.Empty;
        public string ContentHtml { get; set; } = string.Empty;
        public string CandidateName { get; set; } = string.Empty;
        public string Position { get; set; } = string.Empty;
        public string CompanyName { get; set; } = string.Empty;
        public string? CompanyAddress { get; set; }
        public string? HeaderImagePath { get; set; }
        public string? FooterImagePath { get; set; }
        public string HeaderImgStyle { get; set; } = string.Empty;
        public string FooterImgStyle { get; set; } = string.Empty;
        public int? FooterWidthPct { get; set; }
        public int? FooterHeightMm { get; set; }
        public string WatermarkCss { get; set; } = string.Empty;
        public List<OfferLetterSignatory> Signatories { get; set; } = new();
    }

    public class OfferLetterSignatory
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? SignaturePath { get; set; }
    }

    /// <summary>A secure link sent to the candidate, with OTP verification and e-signature.</summary>
    public class OfferLetterShare
    {
        public int Id { get; set; }
        public int OfferLetterId { get; set; }
        public string TokenHash { get; set; } = string.Empty;
        public string Status { get; set; } = ScopeOfWorkShare.Statuses.Sent;
        public string? RecipientName { get; set; }
        public string? RecipientEmail { get; set; }
        public string? RecipientMobile { get; set; }
        public bool SentViaEmail { get; set; }
        public bool SentViaWhatsApp { get; set; }
        public int? SentBy { get; set; }
        public DateTime SentAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public string SnapshotJson { get; set; } = string.Empty;
        public string ContentHash { get; set; } = string.Empty;
        public string? OtpHash { get; set; }
        public DateTime? OtpExpiresAt { get; set; }
        public int OtpAttempts { get; set; }
        public DateTime? OtpLastSentAt { get; set; }
        public int OtpSendCountDay { get; set; }
        public DateTime? OtpSendDay { get; set; }
        public DateTime? FirstViewedAt { get; set; }
        public DateTime? VerifiedAt { get; set; }
        public DateTime? SignedAt { get; set; }
        public string? SignerName { get; set; }
        public string? SignatureMethod { get; set; }
        public string? SignatureFile { get; set; }
        public string? SignerIp { get; set; }
        public string? SignerUserAgent { get; set; }
        public string? SignedPdfFile { get; set; }
        public DateTime? RevokedAt { get; set; }
        public int? RevokedBy { get; set; }
        public DateTime? RevisionRequestedAt { get; set; }
        public string? RevisionRequestedBy { get; set; }
        public string? RevisionComments { get; set; }

        public string? SentByName { get; set; }
        public int VersionNo { get; set; }

        private OfferLetterDocument? _doc;
        public OfferLetterDocument GetDocument() =>
            _doc ??= System.Text.Json.JsonSerializer.Deserialize<OfferLetterDocument>(SnapshotJson) ?? new();

        public bool IsSigned => Status == ScopeOfWorkShare.Statuses.Signed;
        public bool IsRevoked => Status == ScopeOfWorkShare.Statuses.Revoked;
        public bool IsRevisionRequested => Status == ScopeOfWorkShare.Statuses.RevisionRequested;
        public bool IsExpired => !IsSigned && !IsRevisionRequested && DateTime.Now > ExpiresAt;
        public bool IsOpen => !IsSigned && !IsRevoked && !IsRevisionRequested && !IsExpired;

        public string DisplayStatus => IsSigned ? "Signed" : IsRevisionRequested ? "Changes requested" : IsRevoked ? "Cancelled"
                                     : IsExpired ? "Expired" : Status == ScopeOfWorkShare.Statuses.Viewed ? "Opened" : "Sent";

        public string BadgeStyle => DisplayStatus switch
        {
            "Signed" => "background:#dcfce7;color:#15803d;",
            "Changes requested" => "background:#fef3c7;color:#b45309;",
            "Opened" => "background:#e0f2fe;color:#0369a1;",
            "Sent" => "background:#ede9fe;color:#6d28d9;",
            _ => "background:#f1f5f9;color:#64748b;"
        };
    }

    /// <summary>Model of the A4 print page, signed PDF and candidate portal page.</summary>
    public class OfferLetterViewModel
    {
        public OfferLetterDocument Doc { get; set; } = new();
        public OfferLetterShare? Share { get; set; }
        public string? CandidateSignatureDataUri { get; set; }
        public bool AutoPrint { get; set; }
        public bool HideToolbar { get; set; }
        public string? BackUrl { get; set; }
        /// <summary>Fields still without a value (draft preview only).</summary>
        public List<string> MissingFields { get; set; } = new();
        public bool IsSigned => Share?.IsSigned == true;
    }
}

namespace CentralLicenceApp.Models.ViewModels
{
    /// <summary>One form for letters and templates (IsTemplate).</summary>
    public class OfferLetterFormViewModel
    {
        public int Id { get; set; }
        public bool IsTemplate { get; set; }
        public string LetterType { get; set; } = LetterTypes.Offer;
        public bool IsAppointment => LetterType == LetterTypes.Appointment;
        /// <summary>Appointment letter: accepted offer being converted.</summary>
        public int? SourceLetterId { get; set; }
        public bool IsNew => Id == 0;

        // Template only
        public string? TemplateName { get; set; }
        public bool IsActive { get; set; } = true;

        // Letter only
        public int? TemplateId { get; set; }
        public string? CandidateName { get; set; }
        public string? CandidateAddress { get; set; }
        public string? CandidateEmail { get; set; }
        public string? CandidateMobile { get; set; }
        public string? Position { get; set; }
        public DateTime? LetterDate { get; set; }
        public DateTime? JoiningDate { get; set; }
        /// <summary>JSON object: normalised field name → value.</summary>
        public string? FieldValuesJson { get; set; }

        // Both
        public string? Title { get; set; }
        public string? LetterContent { get; set; }
        public List<int> SignatoryUserIds { get; set; } = new();
        public string? HeaderImagePath { get; set; }
        public string? FooterImagePath { get; set; }
        public IFormFile? HeaderImageFile { get; set; }
        public IFormFile? FooterImageFile { get; set; }
        public bool RemoveHeaderImage { get; set; }
        public bool RemoveFooterImage { get; set; }
        public int? HeaderWidthPct { get; set; } = 100;
        public int? HeaderHeightMm { get; set; }
        public bool HeaderStretch { get; set; }
        public int? FooterWidthPct { get; set; } = 100;
        public int? FooterHeightMm { get; set; }
        public bool FooterStretch { get; set; }
        public string? WatermarkText { get; set; }
        public int? WatermarkOpacity { get; set; } = Watermark.DefaultOpacity;
    }
}
