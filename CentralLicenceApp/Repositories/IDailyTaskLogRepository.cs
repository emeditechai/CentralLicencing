using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;

namespace CentralLicenceApp.Repositories
{
    public interface IDailyTaskLogRepository
    {
        // Task CRUD
        Task<IEnumerable<DailyTaskLog>> GetTasksAsync(int userId, string currentUserFullName, DateTime? from, DateTime? to,
            int? taskTypeId, int? categoryId, string? status, string? search, int? priorityId = null, int? enquiryClientId = null);
        Task<IEnumerable<DailyTaskLog>> GetAssignedTasksAsync(int userId, string currentUserFullName, DateTime? from, DateTime? to,
            int? taskTypeId, int? categoryId, string? status, string? search, int? priorityId = null, int? enquiryClientId = null);
        Task<IEnumerable<DailyTaskLog>> GetTeamTasksAsync(IEnumerable<int> userIds, string currentUserFullName, DateTime? from, DateTime? to,
            int? taskTypeId, int? categoryId, string? status, int? userFilter, string? search, int? priorityId = null, int? enquiryClientId = null);
        Task<DailyTaskLog?> GetByIdAsync(int id, string currentUserFullName = "");
        Task<int> CreateAsync(DailyTaskLog task);
        Task<bool> UpdateAsync(DailyTaskLog task);
        Task<bool> UpdateTaskStatusAsync(int id, string status);
        Task<bool> DeleteAsync(int id);

        // Time Log CRUD
        Task<IEnumerable<TaskTimeLog>> GetTimeLogsAsync(int taskId);
        Task<TaskTimeLog?> GetTimeLogByIdAsync(int id);
        Task<int> AddTimeLogAsync(TaskTimeLog entry);
        Task<bool> DeleteTimeLogAsync(int id);

        // Masters
        Task<IEnumerable<TaskTypeMaster>> GetTaskTypesAsync();
        Task<IEnumerable<TaskCategoryMaster>> GetTaskCategoriesAsync();
        Task<IEnumerable<ProjectModuleMaster>> GetProjectsAsync();
        Task<ProjectModuleMaster?> GetProjectByIdAsync(int id);
        Task<int> CreateProjectAsync(ProjectModuleMaster project);
        Task<bool> UpdateProjectAsync(ProjectModuleMaster project);

        // Ticket lookup
        Task<IEnumerable<(int Id, string TicketNumber, string Subject)>> SearchTicketsAsync(string term);

        // Assignable users (Ticket Admin + Ticket Agent roles)
        Task<IEnumerable<UserMaster>> GetAssignableUsersAsync();

        // Summary / Dashboard
        Task<(int TotalTasks, int TotalMinutes, int DevMinutes, int SupportMinutes,
              int PendingCount, int InProgressCount, int CompletedCount, int CancelledCount)>
            GetSummaryAsync(int userId, DateTime? from, DateTime? to);
        Task<(int TotalTasks, int TotalMinutes, int DevMinutes, int SupportMinutes,
              int PendingCount, int InProgressCount, int CompletedCount, int CancelledCount)>
            GetAssignedSummaryAsync(int userId, DateTime? from, DateTime? to);
        Task<(int TotalTasks, int TotalMinutes, int DevMinutes, int SupportMinutes,
              int PendingCount, int InProgressCount, int CompletedCount, int CancelledCount)>
            GetTeamSummaryAsync(IEnumerable<int> userIds, DateTime? from, DateTime? to);

        // Ensure tables exist
        Task EnsureTablesAsync();

        // Attachments
        Task<IEnumerable<TaskAttachment>> GetAttachmentsAsync(int taskId);
        Task<TaskAttachment?> GetAttachmentByIdAsync(int id);
        Task<int> AddAttachmentAsync(TaskAttachment attachment);
        Task<bool> DeleteAttachmentAsync(int id);

        // Comments
        Task<IEnumerable<TaskComment>> GetCommentsAsync(int taskId);
        Task<int> AddCommentAsync(TaskComment comment);
        Task AddCommentAttachmentAsync(TaskCommentAttachment attachment);
        Task<TaskCommentAttachment?> GetCommentAttachmentAsync(int id);
        Task<List<Models.ViewModels.TaskClientOption>> GetClientOptionsAsync(int? includeId = null);
        Task<List<Models.ViewModels.TaskClientOption>> GetClientsUsedOnTasksAsync();
    }
}
