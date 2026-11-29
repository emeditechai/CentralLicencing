using System;
using System.Collections.Generic;
using System.Linq;

namespace CentralLicenceApp.Models
{
    /// <summary>A secure link to a Scope of Work sent to a client, with OTP verification and e-signature.</summary>
    public class ScopeOfWorkShare
    {
        public static class Statuses
        {
            public const string Sent = "Sent";
            public const string Viewed = "Viewed";
            public const string Signed = "Signed";
            public const string Revoked = "Revoked";
            public const string RevisionRequested = "RevisionRequested";
        }

        public int Id { get; set; }
        public int ScopeOfWorkId { get; set; }
        public int? QuotationId { get; set; }
        public string TokenHash { get; set; } = string.Empty;
        public string Status { get; set; } = Statuses.Sent;

        public string? RecipientName { get; set; }
        public string? RecipientEmail { get; set; }
        public string? RecipientMobile { get; set; }
        public bool SentViaEmail { get; set; }
        public bool SentViaWhatsApp { get; set; }
        public int? SentBy { get; set; }
        public DateTime SentAt { get; set; }
        public DateTime ExpiresAt { get; set; }

        public string SnapshotName { get; set; } = string.Empty;
        public string SnapshotContent { get; set; } = string.Empty;
        public DateTime? SnapshotStartDate { get; set; }
        public DateTime? SnapshotEndDate { get; set; }
        public DateTime? SnapshotGoLiveDate { get; set; }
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
        public string? SignerDesignation { get; set; }
        public string? SignatureMethod { get; set; }
        public string? SignatureFile { get; set; }
        public string? SignerIp { get; set; }
        public string? SignerUserAgent { get; set; }
        public string? SignedPdfFile { get; set; }
        public DateTime? RevokedAt { get; set; }
        public int? RevokedBy { get; set; }

        /// <summary>Client sent the agreement back for changes instead of signing.</summary>
        public DateTime? RevisionRequestedAt { get; set; }
        public string? RevisionRequestedBy { get; set; }
        public string? RevisionComments { get; set; }

        /// <summary>Merged into the signing document: the full quotation before the scope of work.</summary>
        public bool IncludeQuotation { get; set; }
        /// <summary>Merged into the signing document: the quotation's Authorized Signatory Letter after the scope of work.</summary>
        public bool IncludeLetter { get; set; }
        /// <summary>Quotation as sent (frozen), JSON of <see cref="Quotation"/>.</summary>
        public string? QuotationSnapshotJson { get; set; }
        /// <summary>Letter as sent (frozen), JSON of <see cref="LetterSnapshot"/>.</summary>
        public string? LetterSnapshotJson { get; set; }

        private static readonly System.Text.Json.JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

        public Quotation? GetQuotationSnapshot() => IncludeQuotation && !string.IsNullOrEmpty(QuotationSnapshotJson)
            ? System.Text.Json.JsonSerializer.Deserialize<Quotation>(QuotationSnapshotJson, JsonOpts) : null;

        public LetterSnapshot? GetLetterSnapshot() => IncludeLetter && !string.IsNullOrEmpty(LetterSnapshotJson)
            ? System.Text.Json.JsonSerializer.Deserialize<LetterSnapshot>(LetterSnapshotJson, JsonOpts) : null;

        /// <summary>Short description of what was sent, e.g. "Quotation + Scope of Work + Letter".</summary>
        public string ContentsLabel => string.Join(" + ", new[]
        {
            IncludeQuotation ? "Quotation" : null, "Scope of Work", IncludeLetter ? "Letter" : null
        }.Where(x => x != null));

        /// <summary>1 = first version sent; set by the repository when listing.</summary>
        public int VersionNo { get; set; }

        // Joined for display
        public string? SentByName { get; set; }
        public string? QuotationNo { get; set; }

        public bool IsSigned => Status == Statuses.Signed;
        public bool IsRevoked => Status == Statuses.Revoked;
        public bool IsRevisionRequested => Status == Statuses.RevisionRequested;
        public bool IsExpired => !IsSigned && !IsRevisionRequested && DateTime.Now > ExpiresAt;
        /// <summary>Client can still open the link and sign or request changes.</summary>
        public bool IsOpen => !IsSigned && !IsRevoked && !IsRevisionRequested && !IsExpired;

        public string DisplayStatus => IsSigned ? "Signed" : IsRevisionRequested ? "Changes requested" : IsRevoked ? "Cancelled"
                                     : IsExpired ? "Expired" : Status == Statuses.Viewed ? "Opened" : "Sent";

        /// <summary>Badge colours shared by the staff pages.</summary>
        public string BadgeStyle => DisplayStatus switch
        {
            "Signed" => "background:#dcfce7;color:#15803d;",
            "Changes requested" => "background:#fef3c7;color:#b45309;",
            "Opened" => "background:#e0f2fe;color:#0369a1;",
            "Sent" => "background:#ede9fe;color:#6d28d9;",
            _ => "background:#f1f5f9;color:#64748b;"
        };
    }

    /// <summary>Authorized Signatory Letter as merged into a signing document (frozen at send time).</summary>
    public class LetterSnapshot
    {
        public int Id { get; set; }
        public string LetterName { get; set; } = string.Empty;
        public string LetterContent { get; set; } = string.Empty;
        public List<UserMaster> Signatories { get; set; } = new();
    }

    /// <summary>
    /// Everything the Scope of Work A4 document needs (print preview, client portal and signed PDF).
    /// Views render from this model only, so the PDF renderer (no ViewBag) gets the same output.
    /// </summary>
    public class ScopeOfWorkDocumentModel
    {
        public ClientScopeOfWork Sow { get; set; } = new();
        /// <summary>Set when showing a version sent to the client (snapshot content + acceptance).</summary>
        public ScopeOfWorkShare? Share { get; set; }
        /// <summary>data: URI of the client's signature (files are not web-accessible).</summary>
        public string? ClientSignatureDataUri { get; set; }
        public bool AutoPrint { get; set; }
        /// <summary>Hide the screen toolbar (PDF / client portal).</summary>
        public bool HideToolbar { get; set; }
        /// <summary>Toolbar back-link target (signed copy opened from a quotation).</summary>
        public string? BackUrl { get; set; }

        public string Title => Share?.SnapshotName ?? Sow.AgreementName;
        public string Content => Share?.SnapshotContent ?? Sow.AgreementContent;
        public DateTime? StartDate => Share != null ? Share.SnapshotStartDate : Sow.ImplementationStartDate;
        public DateTime? EndDate => Share != null ? Share.SnapshotEndDate : Sow.ImplementationEndDate;
        public DateTime? GoLiveDate => Share != null ? Share.SnapshotGoLiveDate : Sow.GoLiveDate;
        public bool IsSigned => Share?.IsSigned == true;

        /// <summary>Merged parts (only when the link was sent with them).</summary>
        public Quotation? MergedQuotation => Share?.GetQuotationSnapshot();
        public LetterSnapshot? MergedLetter => Share?.GetLetterSnapshot();
    }
}
