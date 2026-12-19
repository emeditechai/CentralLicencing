using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;

namespace CentralLicenceApp.Models.ViewModels
{
    /// <summary>Posted by the visit / phone call form. Everything is optional here; the controller says what is missing.</summary>
    public class SupportCallForm
    {
        public int UserId { get; set; }
        /// <summary>New entries: decides the client and whether it is a visit or a call.</summary>
        public int? SupportTaskId { get; set; }
        public bool CompletesTask { get; set; }
        public DateTime? CallDate { get; set; }
        public TimeSpan? StartTime { get; set; }
        /// <summary>Visits.</summary>
        public TimeSpan? EndTime { get; set; }
        public bool EndsNextDay { get; set; }
        /// <summary>Phone calls.</summary>
        public int? Minutes { get; set; }
        public string? ContactName { get; set; }
        public string? ContactMobile { get; set; }
        public string? WorkDone { get; set; }
        public List<string>? TicketNumbers { get; set; }
        public List<string>? TaskNumbers { get; set; }
        public List<SupportTravel>? Trips { get; set; }
        public List<IFormFile>? Files { get; set; }
        public List<int>? RemoveFileIds { get; set; }
    }

    public class SupportCallFormViewModel
    {
        public SupportCall Call { get; set; } = new();
        public bool IsNew => Call.IsNew;
        /// <summary>Administrators choose whose visit or call it is.</summary>
        public bool IsAdmin { get; set; }
        public List<SupportUser> Users { get; set; } = new();
        /// <summary>For suggesting the person spoken to when an entry is edited.</summary>
        public List<EnquiryClientContact> Contacts { get; set; } = new();
        public DateTime Today { get; set; } = DateTime.Today;
    }

    public class SupportCallIndexViewModel
    {
        public const int MaxRows = 300;

        public SupportCallFilter Filter { get; set; } = new();
        public bool IsAdmin { get; set; }
        public List<SupportCall> Calls { get; set; } = new();
        public List<SupportUser> Users { get; set; } = new();
        public List<SupportClient> Clients { get; set; } = new();
        /// <summary>Administrator: entries waiting anywhere. Support: own rejected entries anywhere.</summary>
        public int AttentionCount { get; set; }
        public DateTime? AttentionOldest { get; set; }

        /// <summary>Rejected entries are listed but never counted.</summary>
        public IEnumerable<SupportCall> Counted => Calls.Where(c => !c.IsRejected);
        public bool HasFilter => Filter.UserId != null || Filter.ClientId != null || Filter.Type != null || Filter.Status != null || Filter.Search != null;
    }

    public class SupportCallDetailsViewModel
    {
        public SupportCall Call { get; set; } = new();
        public bool IsAdmin { get; set; }
        /// <summary>Must be decided before this one (same day, earlier).</summary>
        public SupportCall? EarlierWaiting { get; set; }
    }

    public class SupportMyClientsViewModel
    {
        public List<SupportClient> Clients { get; set; } = new();
        /// <summary>Open tasks, the most urgent first.</summary>
        public List<SupportTask> Tasks { get; set; } = new();
        public SupportPayTerm? VisitPay { get; set; }
        public SupportPayTerm? PhonePay { get; set; }
        public int RejectedCount { get; set; }
        public DateTime? RejectedOldest { get; set; }
    }

    public class SupportTaskIndexViewModel
    {
        public const int MaxRows = 300;

        public bool IsAdmin { get; set; }
        public SupportTaskFilter Filter { get; set; } = new();
        /// <summary>"Open", "All" or one status.</summary>
        public string Show { get; set; } = "Open";
        public List<SupportTask> Tasks { get; set; } = new();
        public List<SupportUser> Users { get; set; } = new();
        public List<SupportTaskClient> Clients { get; set; } = new();
    }

    public class SupportTaskFormViewModel
    {
        public SupportTask Task { get; set; } = new();
        public List<SupportTaskClient> Clients { get; set; } = new();
        public List<SupportUser> Users { get; set; } = new();
        public List<TicketPriorityMaster> Priorities { get; set; } = new();
    }

    public class SupportTaskDetailsViewModel
    {
        public SupportTask Task { get; set; } = new();
        public bool IsAdmin { get; set; }
    }

    /// <summary>Posted by the support task form.</summary>
    public class SupportTaskForm
    {
        public int? EnquiryClientId { get; set; }
        public string? CallType { get; set; }
        public int? PriorityId { get; set; }
        public int? AssignedToUserId { get; set; }
        public string? Title { get; set; }
        public string? Instructions { get; set; }
        public DateTime? DueDate { get; set; }
        public List<string>? TicketNumbers { get; set; }
        public List<string>? TaskNumbers { get; set; }
    }

    public class SupportAssignmentViewModel
    {
        public SupportUser User { get; set; } = new();
        public List<SupportClientChoice> Clients { get; set; } = new();
    }

    public class SupportPayViewModel
    {
        public SupportUser User { get; set; } = new();
        public List<SupportPayTermViewModel> Types { get; set; } = new();
    }

    /// <summary>One type (visit / phone) on the pay setup page.</summary>
    public class SupportPayTermViewModel
    {
        public string CallType { get; set; } = SupportCallTypes.Visit;
        /// <summary>Newest first.</summary>
        public List<SupportPayTerm> Terms { get; set; } = new();
        public SupportPayTerm? Current { get; set; }
        /// <summary>Values the form starts with.</summary>
        public SupportPayTerm Form { get; set; } = new();
        public DateTime? LastApprovedDay { get; set; }
        public bool IsPhone => CallType == SupportCallTypes.Phone;
    }

    /// <summary>Posted by the pay setup form.</summary>
    public class SupportPayForm
    {
        public int UserId { get; set; }
        public string? CallType { get; set; }
        public DateTime? EffectiveFrom { get; set; }
        public string? PayBasis { get; set; }
        public decimal? BaseHours { get; set; }
        public decimal? BaseAmount { get; set; }
        public decimal? ExtraHourRate { get; set; }
        public string? HoursPer { get; set; }
        public string? ShortRule { get; set; }
        public string? ExtraRule { get; set; }
        public decimal? PerCallAmount { get; set; }
        public decimal? TravelRatePerKm { get; set; }
    }
}
