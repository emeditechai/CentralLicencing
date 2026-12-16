using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace CentralLicenceApp.Models
{
    /// <summary>Business Unit › Campaign: a reusable design (rich text + one image).</summary>
    public class CampaignTemplate
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Subject { get; set; }
        public string BodyHtml { get; set; } = string.Empty;
        /// <summary>True when the message was written as raw HTML (sent as designed).</summary>
        public bool BodyIsHtml { get; set; }
        public string? ImagePath { get; set; }
        public bool IsActive { get; set; } = true;
        public int? CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public int? UpdatedBy { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public int CampaignCount { get; set; }
    }

    public static class CampaignChannels
    {
        public const string Email = "Email", WhatsApp = "WhatsApp", Both = "Both";
        public static readonly string[] All = { Email, WhatsApp, Both };
        public static bool HasEmail(string c) => c == Email || c == Both;
        public static bool HasWhatsApp(string c) => c == WhatsApp || c == Both;
    }

    public static class CampaignAudiences
    {
        public const string EnquiryClients = "EnquiryClients", Users = "Users", ImportedContacts = "ImportedContacts";
        public static readonly string[] All = { EnquiryClients, Users, ImportedContacts };
        public static string Label(string a) => a switch { Users => "Users (staff)", ImportedContacts => "Imported contacts", _ => "Enquiry Clients" };
    }

    public static class CampaignStatuses
    {
        public const string Queued = "Queued", Scheduled = "Scheduled", Sending = "Sending", Sent = "Sent", Failed = "Failed", Cancelled = "Cancelled";
    }

    public static class DeliveryStatuses
    {
        public const string Pending = "Pending", Sent = "Sent", Failed = "Failed", Skipped = "Skipped", NotApplicable = "NotApplicable";
    }

    public class Campaign
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int? TemplateId { get; set; }
        public string? Subject { get; set; }
        public string BodyHtml { get; set; } = string.Empty;
        /// <summary>True when the message was written as raw HTML (sent as designed).</summary>
        public bool BodyIsHtml { get; set; }
        public string? ImagePath { get; set; }
        public string Channel { get; set; } = CampaignChannels.Email;
        public string Audience { get; set; } = CampaignAudiences.EnquiryClients;
        public string SelectionMode { get; set; } = "All";
        public string Status { get; set; } = CampaignStatuses.Queued;
        public DateTime? ScheduledAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string? BaseUrl { get; set; }
        public int TotalRecipients { get; set; }
        public int? CreatedBy { get; set; }
        public string? CreatedByName { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? CancelledAt { get; set; }

        // Aggregates (list / details)
        public int SentCount { get; set; }
        public int FailedCount { get; set; }
        public int SkippedCount { get; set; }
        public int PendingCount { get; set; }
        public string? TemplateName { get; set; }

        public bool CanCancel => Status is CampaignStatuses.Scheduled or CampaignStatuses.Queued;

        public string StatusStyle => Status switch
        {
            CampaignStatuses.Sent => "background:#dcfce7;color:#15803d;",
            CampaignStatuses.Sending => "background:#e0f2fe;color:#0369a1;",
            CampaignStatuses.Scheduled => "background:#ede9fe;color:#6d28d9;",
            CampaignStatuses.Queued => "background:#fef3c7;color:#b45309;",
            CampaignStatuses.Failed => "background:#fee2e2;color:#b91c1c;",
            _ => "background:#f1f5f9;color:#64748b;"
        };
    }

    public class CampaignRecipient
    {
        public long Id { get; set; }
        public int CampaignId { get; set; }
        public string RecipientType { get; set; } = string.Empty;   // EnquiryContact | User
        public int RefId { get; set; }
        public string? Name { get; set; }
        public string? Company { get; set; }
        public string? Email { get; set; }
        public string? Mobile { get; set; }
        public string EmailStatus { get; set; } = DeliveryStatuses.NotApplicable;
        public string WhatsAppStatus { get; set; } = DeliveryStatuses.NotApplicable;
        public string? Error { get; set; }
        public DateTime? SentAt { get; set; }
    }

    /// <summary>A person who could receive a campaign (before opt-outs / channel checks).</summary>
    public class CampaignAudienceMember
    {
        public string RecipientType { get; set; } = string.Empty;
        public int RefId { get; set; }
        public int GroupId { get; set; }          // EnquiryClientId, or UserId for staff
        public string? Name { get; set; }
        public string? Company { get; set; }
        public string? Email { get; set; }
        public string? Mobile { get; set; }
        public bool WhatsAppOptOut { get; set; }
    }

    /// <summary>A contact imported from Excel (reusable for future campaigns). Mobile (digits) is unique.</summary>
    public class CampaignContact
    {
        public int Id { get; set; }
        public string ContactName { get; set; } = string.Empty;
        public string Mobile { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? Address { get; set; }
        public string? Pincode { get; set; }
        public string? CompanyName { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    /// <summary>Outcome of an Excel / CSV contact import.</summary>
    public class ContactImportResult
    {
        public int TotalRows { get; set; }
        public int Created { get; set; }
        public int Updated { get; set; }
        public List<ContactImportError> Errors { get; set; } = new();
        public List<int> ImportedIds { get; set; } = new();
        public string? FatalError { get; set; }
        public int Rejected => Errors.Count;
    }

    public class ContactImportError
    {
        public int Row { get; set; }
        public string? Name { get; set; }
        public string? Mobile { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>Item for the "choose people" list (an enquiry client, or a user).</summary>
    public class CampaignPickItem
    {
        public int Id { get; set; }
        public string Label { get; set; } = string.Empty;
        public string? Sub { get; set; }
    }
}

namespace CentralLicenceApp.Models.ViewModels
{
    public class CampaignTemplateFormViewModel
    {
        public int Id { get; set; }
        [Required(ErrorMessage = "Name is required"), StringLength(150)]
        public string Name { get; set; } = string.Empty;
        [StringLength(200)]
        [Display(Name = "Email subject")]
        public string? Subject { get; set; }
        [Display(Name = "Message")]
        public string? BodyHtml { get; set; }
        public bool BodyIsHtml { get; set; }
        public string? ImagePath { get; set; }
        public IFormFile? ImageFile { get; set; }
        public bool RemoveImage { get; set; }
        public bool IsActive { get; set; } = true;
        public bool IsNew => Id == 0;
    }

    public class CampaignFormViewModel
    {
        [Required(ErrorMessage = "Campaign name is required"), StringLength(150)]
        [Display(Name = "Campaign name")]
        public string Name { get; set; } = string.Empty;
        public int? TemplateId { get; set; }
        [StringLength(200)]
        [Display(Name = "Email subject")]
        public string? Subject { get; set; }
        public string? BodyHtml { get; set; }
        public bool BodyIsHtml { get; set; }
        public string Channel { get; set; } = CampaignChannels.Email;
        public string Audience { get; set; } = CampaignAudiences.EnquiryClients;
        /// <summary>All | Selected</summary>
        public string SelectionMode { get; set; } = "All";
        public List<int> SelectedIds { get; set; } = new();
        /// <summary>Now | Schedule</summary>
        public string SendMode { get; set; } = "Now";
        public DateTime? ScheduledAt { get; set; }
        public IFormFile? ImageFile { get; set; }
        /// <summary>Use the template's image when no new image is uploaded.</summary>
        public bool UseTemplateImage { get; set; } = true;
        public bool RemoveImage { get; set; }
        public bool SaveAsTemplate { get; set; }
        public string? NewTemplateName { get; set; }
    }
}
