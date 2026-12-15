using CentralLicenceApp.Models;
using Microsoft.AspNetCore.Http;

namespace CentralLicenceApp.Models.ViewModels
{
    public class DailyTaskLogIndexViewModel
    {
        public List<DailyTaskLog> Tasks { get; set; } = new();
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public int? TaskTypeFilter { get; set; }
        public int? CategoryFilter { get; set; }
        public string? StatusFilter { get; set; }
        public int? PriorityFilter { get; set; }
        public List<TicketPriorityMaster> Priorities { get; set; } = new();
        /// <summary>Client (Enquiry Client) filter and its options.</summary>
        public int? ClientFilter { get; set; }
        public List<TaskClientOption> Clients { get; set; } = new();
        public int? UserFilter { get; set; }
        public string? SearchTerm { get; set; }

        // Lookups
        public List<TaskTypeMaster> TaskTypes { get; set; } = new();
        public List<TaskCategoryMaster> TaskCategories { get; set; } = new();
        public List<UserMaster> TeamMembers { get; set; } = new();

        // Summary
        public int TotalTasks { get; set; }
        public int TotalMinutes { get; set; }
        public int DevMinutes { get; set; }
        public int SupportMinutes { get; set; }
        public int PendingCount { get; set; }
        public int InProgressCount { get; set; }
        public int CompletedCount { get; set; }
        public int CancelledCount { get; set; }

        public bool IsManagerView { get; set; }
        public bool CanCreateTask { get; set; }
        public bool CanEditDelete { get; set; }
    }

    public class DailyTaskLogFormViewModel
    {
        public DailyTaskLog Task { get; set; } = new();
        public List<TaskTypeMaster> TaskTypes { get; set; } = new();
        public List<TaskCategoryMaster> TaskCategories { get; set; } = new();
        public List<ProjectModuleMaster> Projects { get; set; } = new();
        public List<UserMaster> AssignableUsers { get; set; } = new();
        public List<TicketPriorityMaster> Priorities { get; set; } = new();
        /// <summary>Active enquiry clients (+ the task's current one) for the optional Client field.</summary>
        public List<TaskClientOption> Clients { get; set; } = new();
        public bool IsEdit { get; set; }

        // Attachment upload (Create & Edit)
        public List<IFormFile> Attachments { get; set; } = new();
        // Already-persisted attachments (Edit only — shown with delete option)
        public List<TaskAttachment> ExistingAttachments { get; set; } = new();
    }

    public class TaskLogDashboardViewModel
    {
        public int TotalTasks { get; set; }
        public int TotalMinutes { get; set; }
        public int DevMinutes { get; set; }
        public int SupportMinutes { get; set; }
        public int PendingCount { get; set; }
        public int CompletedCount { get; set; }
        public List<UserTaskSummary> TeamSummary { get; set; } = new();
    }

    public class UserTaskSummary
    {
        public int UserId { get; set; }
        public string UserName { get; set; } = string.Empty;
        public int TotalTasks { get; set; }
        public int TotalMinutes { get; set; }
        public int DevMinutes { get; set; }
        public int SupportMinutes { get; set; }
    }

    /// <summary>Enquiry Client shown in the task Client dropdown / filter.</summary>
    public class TaskClientOption
    {
        public int Id { get; set; }
        public string CompanyName { get; set; } = string.Empty;
        public string? ClientCode { get; set; }
        public bool IsActive { get; set; }
        public string Label => CompanyName + (string.IsNullOrWhiteSpace(ClientCode) ? "" : $" ({ClientCode})") + (IsActive ? "" : " (inactive)");
    }
}
