using System;
using System.Collections.Generic;

namespace CentralLicenceApp.Models
{
    public static class SupportTaskStatuses
    {
        public const string Assigned = "Assigned";
        public const string InProgress = "InProgress";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";
        public static readonly string[] All = { Assigned, InProgress, Completed, Cancelled };
        public static bool IsOpen(string? status) => status is Assigned or InProgress;
        public static string Label(string status) => status == InProgress ? "In progress" : status;
        public static string Badge(string status) => status switch { Completed => "badge-ok", Cancelled => "badge-neu", InProgress => "sc-progress", _ => "badge-warn" };
    }

    /// <summary>Work given to a support user. Its visits or calls are logged against it, with its client and type.</summary>
    public class SupportTask
    {
        /// <summary>Not 0, see <see cref="SupportCall.NotSaved"/>.</summary>
        public const int NotSaved = -1;

        public int Id { get; set; } = NotSaved;
        public bool IsUnsaved => Id == NotSaved;
        public string TaskNo { get; set; } = string.Empty;
        public int EnquiryClientId { get; set; }
        public string CallType { get; set; } = SupportCallTypes.Visit;
        public int PriorityId { get; set; }
        public int AssignedToUserId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? Instructions { get; set; }
        public DateTime? DueDate { get; set; }
        public string Status { get; set; } = SupportTaskStatuses.Assigned;
        public DateTime? SeenAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string? CancelReason { get; set; }
        public int CreatedByUserId { get; set; }
        public DateTime CreatedAt { get; set; }

        // Joined for display
        public string ClientName { get; set; } = string.Empty;
        public string? ClientCode { get; set; }
        public string? ClientCity { get; set; }
        public string AssignedToName { get; set; } = string.Empty;
        public string? CreatedByName { get; set; }
        public string PriorityName { get; set; } = string.Empty;
        public string? PriorityColor { get; set; }
        public int EntryCount { get; set; }

        public List<SupportLink> Tickets { get; set; } = new();
        public List<SupportLink> Tasks { get; set; } = new();
        public List<SupportCall> Entries { get; set; } = new();
        public List<SupportCallHistory> History { get; set; } = new();

        public bool IsVisit => CallType == SupportCallTypes.Visit;
        public bool IsOpen => SupportTaskStatuses.IsOpen(Status);
        /// <summary>The assigned user has not opened it yet: highlighted on My Clients.</summary>
        public bool IsNew => Status == SupportTaskStatuses.Assigned && SeenAt == null;
        public bool IsOverdue => IsOpen && DueDate < DateTime.Today;
        public string TypeLabel => SupportCallTypes.TaskLabel(CallType);
    }

    /// <summary>Someone who gets a WhatsApp / email message about a task or an entry.</summary>
    public class SupportNotifyPerson
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        /// <summary>Has a role that may open the module, so a link makes sense.</summary>
        public bool CanOpen { get; set; }
    }

    public class SupportTaskFilter
    {
        public int? UserId { get; set; }
        public int? ClientId { get; set; }
        public string? Type { get; set; }
        /// <summary>One status, or null together with <see cref="OpenOnly"/> for the open ones.</summary>
        public string? Status { get; set; }
        public bool OpenOnly { get; set; }
        public string? Search { get; set; }
    }

    /// <summary>A client on the task form, with the support users who already look after it.</summary>
    public class SupportTaskClient
    {
        public int Id { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public string? City { get; set; }
        public string? UserIds { get; set; }
    }
}
