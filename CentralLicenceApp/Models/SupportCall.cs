using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CentralLicenceApp.Models
{
    /// <summary>Roles allowed into Business Unit › Support Calls &amp; Visits.</summary>
    public static class SupportRoles
    {
        public const string Administrator = "Administrator";
        public const string TicketAdmin = "Ticket Admin";
        /// <summary>See and manage everything in the module.</summary>
        public const string Managers = Administrator + "," + TicketAdmin;
        /// <summary>Sees only their own assigned clients and their own entries.</summary>
        public const string Support = "Support";
        public const string Access = Managers + "," + Support;
    }

    public static class SupportCallTypes
    {
        public const string Visit = "Visit";
        public const string Phone = "Phone";
        public static readonly string[] All = { Visit, Phone };
        public static bool IsValid(string? type) => type != null && All.Contains(type);
        public static string Label(string type) => type == Phone ? "Phone call" : "Visit";
        /// <summary>Support type on tasks.</summary>
        public static string TaskLabel(string type) => type == Phone ? "Online / phone call" : "Visit";
        public static string Plural(string type) => type == Phone ? "Phone calls" : "Visits";
    }

    public static class SupportCallStatuses
    {
        public const string Submitted = "Submitted";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public static readonly string[] All = { Submitted, Approved, Rejected };
        public static string Label(string status) => status == Submitted ? "Waiting for approval" : status;
        public static string Short(string status) => status == Submitted ? "Waiting" : status;
        public static string Badge(string status) => status switch { Approved => "badge-ok", Rejected => "badge-err", _ => "badge-warn" };
    }

    public static class SupportPayBasis
    {
        public const string Hourly = "Hourly";
        public const string PerCall = "PerCall";
        public const string None = "None";
        public static readonly string[] All = { Hourly, PerCall, None };
    }

    /// <summary>Whether the "first N hours" are counted once a day or for every visit / call.</summary>
    public static class SupportHoursPer
    {
        public const string Day = "Day";
        public const string Call = "Call";
        public static readonly string[] All = { Day, Call };
    }

    /// <summary>What is paid when less than the first N hours were worked.</summary>
    public static class SupportShortRule
    {
        public const string Full = "Full";
        public const string Share = "Share";
        public static readonly string[] All = { Full, Share };
    }

    /// <summary>How a part of an extra hour is counted.</summary>
    public static class SupportExtraRule
    {
        public const string Minute = "Minute";
        public const string Started = "Started";
        public const string Completed = "Completed";
        public static readonly string[] All = { Minute, Started, Completed };
    }

    public static class SupportTravelModes
    {
        public const string OwnBike = "Own bike";
        public const string OwnCar = "Own car";
        public static readonly string[] All = { "Bus", "Auto", "Metro", "Train", "Taxi / cab", OwnBike, OwnCar, "Other" };
        /// <summary>Paid by distance when the user's pay setup has a rate per km.</summary>
        public static bool IsOwnVehicle(string? mode) => mode is OwnBike or OwnCar;
    }

    /// <summary>Short texts for hours and rupees.</summary>
    public static class SupportText
    {
        private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

        /// <summary>₹400, or ₹16.67 when there are paise.</summary>
        public static string Money(decimal amount) => "₹" + amount.ToString(amount == decimal.Truncate(amount) ? "N0" : "N2", India);

        /// <summary>Daily task descriptions are HTML; support users get them as plain text.</summary>
        public static string Plain(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return "";
            var text = System.Text.RegularExpressions.Regex.Replace(html, @"<br\s*/?>|</(p|div|li|h\d|tr)>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(text, "<[^>]*>", "")).Trim();
        }

        /// <summary>"5 h", "45 m" or "5 h 30 m".</summary>
        public static string Hours(int minutes)
        {
            int h = minutes / 60, m = minutes % 60;
            return h == 0 ? $"{m} m" : m == 0 ? $"{h} h" : $"{h} h {m} m";
        }
    }

    /// <summary>A user who can be assigned clients, with their totals for the list pages.</summary>
    public class SupportUser
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string? PhoneNumber { get; set; }
        public string? Email { get; set; }
        public bool IsActive { get; set; }
        /// <summary>Has the Support role now. Others appear only because of older entries.</summary>
        public bool HasRole { get; set; }
        public bool CanLog => IsActive && HasRole;
    }

    /// <summary>An enquiry client as a support user needs it: who, where and whom to contact.</summary>
    public class SupportClient
    {
        public int Id { get; set; }
        public string? ClientCode { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public string? Address { get; set; }
        public string? City { get; set; }
        public string? State { get; set; }
        public bool IsActive { get; set; }
        public DateTime AssignedAt { get; set; }
        public DateTime? LastVisitAt { get; set; }
        public DateTime? LastPhoneAt { get; set; }
        public List<EnquiryClientContact> Contacts { get; set; } = new();
        public string Place => string.Join(", ", new[] { Address, City, State }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    /// <summary>A client on the assignment page.</summary>
    public class SupportClientChoice
    {
        public int Id { get; set; }
        public string? ClientCode { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public string? City { get; set; }
        public bool IsActive { get; set; }
        public bool Assigned { get; set; }
        /// <summary>Other support users who look after the same client.</summary>
        public string? AlsoAssignedTo { get; set; }
    }

    /// <summary>What a user is paid for one type of call from a date onwards.</summary>
    public class SupportPayTerm
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public string CallType { get; set; } = SupportCallTypes.Visit;
        public DateTime EffectiveFrom { get; set; }
        public string PayBasis { get; set; } = SupportPayBasis.Hourly;
        public decimal BaseHours { get; set; }
        public decimal BaseAmount { get; set; }
        public decimal ExtraHourRate { get; set; }
        public string HoursPer { get; set; } = SupportHoursPer.Day;
        public string ShortRule { get; set; } = SupportShortRule.Full;
        public string ExtraRule { get; set; } = SupportExtraRule.Minute;
        public decimal PerCallAmount { get; set; }
        /// <summary>Visits only: paid per km for trips by own vehicle. Null = the actual amount is claimed.</summary>
        public decimal? TravelRatePerKm { get; set; }
        public int? CreatedByUserId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string? CreatedByName { get; set; }

        public int BaseMinutes => (int)Math.Round(BaseHours * 60m, MidpointRounding.AwayFromZero);

        /// <summary>One line, e.g. "₹400 for the first 5 h of the day, then ₹50 per extra hour".</summary>
        public string Summary
        {
            get
            {
                var one = CallType == SupportCallTypes.Phone ? "call" : "visit";
                if (PayBasis == SupportPayBasis.None) return "No pay";
                if (PayBasis == SupportPayBasis.PerCall) return $"{SupportText.Money(PerCallAmount)} per {one}";
                if (BaseMinutes == 0) return $"{SupportText.Money(ExtraHourRate)} per hour";
                return $"{SupportText.Money(BaseAmount)} for the first {SupportText.Hours(BaseMinutes)} of {(HoursPer == SupportHoursPer.Day ? "the day" : $"each {one}")}, "
                    + (ExtraHourRate > 0 ? $"then {SupportText.Money(ExtraHourRate)} per extra hour" : "nothing for extra hours");
            }
        }

        /// <summary>The smaller rules of an hourly setup; empty for the other kinds.</summary>
        public string FinePrint
        {
            get
            {
                if (PayBasis != SupportPayBasis.Hourly) return "";
                var parts = new List<string>();
                if (BaseMinutes > 0)
                    parts.Add(ShortRule == SupportShortRule.Full
                        ? $"Less than {SupportText.Hours(BaseMinutes)}: full {SupportText.Money(BaseAmount)}"
                        : $"Less than {SupportText.Hours(BaseMinutes)}: paid in proportion");
                if (ExtraHourRate > 0)
                    parts.Add(ExtraRule switch
                    {
                        SupportExtraRule.Started => "part hours count as a full hour",
                        SupportExtraRule.Completed => "only completed hours count",
                        _ => "part hours paid by the minute"
                    });
                return string.Join("; ", parts);
            }
        }
    }

    /// <summary>One visit or phone call against a client.</summary>
    public class SupportCall
    {
        /// <summary>Not 0: a table whose numbering was reset can hold a row with Id 0.</summary>
        public const int NotSaved = -1;

        public int Id { get; set; } = NotSaved;
        public bool IsNew => Id == NotSaved;
        public string CallNo { get; set; } = string.Empty;
        public int UserId { get; set; }
        public int EnquiryClientId { get; set; }
        public string CallType { get; set; } = SupportCallTypes.Visit;
        public DateTime CallDate { get; set; }
        public DateTime StartAt { get; set; }
        public DateTime EndAt { get; set; }
        public int Minutes { get; set; }
        public string? ContactName { get; set; }
        public string? ContactMobile { get; set; }
        public string WorkDone { get; set; } = string.Empty;
        /// <summary>The support task it was logged for; null only for entries older than tasks.</summary>
        public int? SupportTaskId { get; set; }
        /// <summary>The work of the task is finished with this entry.</summary>
        public bool CompletesTask { get; set; }

        public int? PayTermId { get; set; }
        public decimal PayAmount { get; set; }
        public string? PayNote { get; set; }
        public decimal TravelClaimed { get; set; }
        public decimal? TravelApproved { get; set; }

        public string Status { get; set; } = SupportCallStatuses.Submitted;
        public int? DecidedByUserId { get; set; }
        public DateTime? DecidedAt { get; set; }
        public string? DecisionRemarks { get; set; }
        public int CreatedByUserId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        // Joined for display
        public string UserName { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public string? ClientCode { get; set; }
        public string? ClientCity { get; set; }
        public string? CreatedByName { get; set; }
        public string? DecidedByName { get; set; }
        public string? SupportTaskNo { get; set; }
        public string? SupportTaskTitle { get; set; }
        public string? TicketNumbers { get; set; }
        public string? TaskNumbers { get; set; }
        public int FileCount { get; set; }

        // Loaded for one entry
        public List<SupportLink> Tickets { get; set; } = new();
        public List<SupportLink> Tasks { get; set; } = new();
        public List<SupportTravel> Trips { get; set; } = new();
        public List<SupportCallFile> Files { get; set; } = new();
        public List<SupportCallHistory> History { get; set; } = new();

        public bool IsVisit => CallType == SupportCallTypes.Visit;
        public bool IsApproved => Status == SupportCallStatuses.Approved;
        public bool IsRejected => Status == SupportCallStatuses.Rejected;
        public bool IsWaiting => Status == SupportCallStatuses.Submitted;
        /// <summary>Approved travel, or the claim while it is still waiting.</summary>
        public decimal TravelAmount => TravelApproved ?? TravelClaimed;
        public decimal Total => PayAmount + TravelAmount;
        public bool PayMissing => PayTermId == null && !IsRejected;
        public string TypeLabel => SupportCallTypes.Label(CallType);
        public string When => StartAt.ToString("h:mm tt", CultureInfo.InvariantCulture) + " – " + EndAt.ToString("h:mm tt", CultureInfo.InvariantCulture)
            + (EndAt.Date > StartAt.Date ? " (next day)" : "");
    }

    /// <summary>A ticket or task linked to a call, or offered for linking.</summary>
    public class SupportLink
    {
        public int Id { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        /// <summary>The client it belongs to; null when none is recorded.</summary>
        public int? EnquiryClientId { get; set; }

        // Loaded for the support task page
        public int SupportTaskId { get; set; }
        public string? Description { get; set; }
        public string? PriorityName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class SupportTravel
    {
        public string? FromPlace { get; set; }
        public string? ToPlace { get; set; }
        public string? TravelMode { get; set; }
        public decimal? DistanceKm { get; set; }
        public decimal? RatePerKm { get; set; }
        public decimal? Amount { get; set; }
        public bool IsEmpty => string.IsNullOrWhiteSpace(FromPlace) && string.IsNullOrWhiteSpace(ToPlace) && DistanceKm == null && Amount == null;
    }

    public class SupportCallFile
    {
        public int Id { get; set; }
        public int SupportCallId { get; set; }
        public string OriginalName { get; set; } = string.Empty;
        public string StoredName { get; set; } = string.Empty;
        public long FileSize { get; set; }
        public int UploadedByUserId { get; set; }
    }

    public class SupportCallHistory
    {
        public string Action { get; set; } = string.Empty;
        public string? Remarks { get; set; }
        public DateTime At { get; set; }
        public string? ByName { get; set; }
    }

    public class SupportCallFilter
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public int? UserId { get; set; }
        public int? ClientId { get; set; }
        public string? Type { get; set; }
        public string? Status { get; set; }
        public string? Search { get; set; }
    }
}
