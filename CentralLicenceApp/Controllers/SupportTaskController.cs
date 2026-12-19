using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Threading.Tasks;
using CentralLicenceApp.Filters;
using CentralLicenceApp.Helpers;
using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;
using CentralLicenceApp.Repositories;
using CentralLicenceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>
    /// Business Unit › Support Calls &amp; Visits › Support Tasks: work given to support users. Administrators and Ticket Admins
    /// create it; the assigned person reads it, with its mapped tickets and tasks, and logs visits or calls against it.
    /// </summary>
    [Authorize(Roles = SupportRoles.Access)]
    public class SupportTaskController : Controller
    {
        private readonly ISupportRepository _repo;
        private readonly ITicketPriorityRepository _priorities;
        private readonly IPermissionService _permissions;
        private readonly ISupportNotificationService _notify;

        public SupportTaskController(ISupportRepository repo, ITicketPriorityRepository priorities, IPermissionService permissions, ISupportNotificationService notify)
        {
            _repo = repo;
            _priorities = priorities;
            _permissions = permissions;
            _notify = notify;
        }

        private bool IsAdmin => _permissions.IsSuperAdmin(User) || SupportRoles.Managers.Split(',').Any(User.IsInRole);
        private int CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        private int? OwnerId => IsAdmin ? null : CurrentUserId;

        public async Task<IActionResult> Index(string? show, int? userId, int? clientId, string? type, string? search)
        {
            show = show == "All" || SupportTaskStatuses.All.Contains(show) ? show! : "Open";
            var filter = new SupportTaskFilter
            {
                UserId = OwnerId ?? userId, ClientId = clientId, Type = SupportCallTypes.IsValid(type) ? type : null,
                Status = SupportTaskStatuses.All.Contains(show) ? show : null, OpenOnly = show == "Open",
                Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()
            };
            var tasks = await _repo.GetTasksAsync(filter);
            var clients = await _repo.GetTaskClientsAsync();
            if (!IsAdmin)
            {
                filter.UserId = null;   // not something they chose
                clients = clients.Where(c => (c.UserIds ?? "").Split(',').Contains(CurrentUserId.ToString())).ToList();
            }
            return View(new SupportTaskIndexViewModel { IsAdmin = IsAdmin, Filter = filter, Show = show, Tasks = tasks, Clients = clients, Users = IsAdmin ? await _repo.GetUsersAsync() : new() });
        }

        public async Task<IActionResult> Details(int id)
        {
            var task = await _repo.GetTaskAsync(id, OwnerId);
            if (task == null) return NotFound();
            if (!IsAdmin && task.SeenAt == null) await _repo.MarkTaskSeenAsync(id, CurrentUserId);   // stops the highlight on My Clients
            return View(new SupportTaskDetailsViewModel { Task = task, IsAdmin = IsAdmin });
        }

        [Authorize(Roles = SupportRoles.Managers)]
        public async Task<IActionResult> Create(int? clientId, int? userId)
        {
            var vm = await FormAsync(new SupportTask { EnquiryClientId = clientId ?? -1, AssignedToUserId = userId ?? -1 });
            if (vm.Users.Count > 0) return View("Form", vm);
            TempData["Warning"] = "No user has the Support role yet. Ask an administrator to give the Support role to the people who visit or call clients.";
            return RedirectToAction(nameof(Index));
        }

        [Authorize(Roles = SupportRoles.Managers)]
        public async Task<IActionResult> Edit(int id)
        {
            var task = await _repo.GetTaskAsync(id, null);
            if (task == null) return NotFound();
            if (task.IsOpen) return View("Form", await FormAsync(task));
            TempData["Error"] = $"{task.TaskNo} is {SupportTaskStatuses.Label(task.Status).ToLowerInvariant()}. Reopen it before changing it.";
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task<SupportTaskFormViewModel> FormAsync(SupportTask task)
        {
            var vm = new SupportTaskFormViewModel
            {
                Task = task, Clients = await _repo.GetTaskClientsAsync(), Users = (await _repo.GetUsersAsync()).Where(u => u.CanLog).ToList(),
                Priorities = (await _priorities.GetAllActiveAsync()).ToList()
            };
            if (task.IsUnsaved) return vm;
            // Values chosen earlier stay selectable even when they were switched off since.
            if (vm.Clients.All(c => c.Id != task.EnquiryClientId)) vm.Clients.Add(new SupportTaskClient { Id = task.EnquiryClientId, CompanyName = task.ClientName, City = task.ClientCity });
            if (vm.Users.All(u => u.Id != task.AssignedToUserId)) vm.Users.Add(new SupportUser { Id = task.AssignedToUserId, Name = task.AssignedToName });
            if (vm.Priorities.All(p => p.Id != task.PriorityId)) vm.Priorities.Add(new TicketPriorityMaster { Id = task.PriorityId, PriorityName = task.PriorityName });
            return vm;
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers)]
        public Task<IActionResult> Create(SupportTaskForm form) => SaveAsync(form, null);

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers)]
        public async Task<IActionResult> Edit(int id, SupportTaskForm form)
        {
            var old = await _repo.GetTaskAsync(id, null);
            return old == null ? NotFound() : await SaveAsync(form, old);
        }

        /// <summary>Posted in the background: problems go back as a list, so the page keeps what was typed.</summary>
        private async Task<IActionResult> SaveAsync(SupportTaskForm f, SupportTask? old)
        {
            var errors = new List<string>();
            var allowed = await FormAsync(old ?? new SupportTask());
            var client = allowed.Clients.FirstOrDefault(c => c.Id == f.EnquiryClientId);
            var user = allowed.Users.FirstOrDefault(u => u.Id == f.AssignedToUserId);
            if (client == null) errors.Add("Choose the client.");
            if (!SupportCallTypes.IsValid(f.CallType)) errors.Add("Choose the support type.");
            if (allowed.Priorities.All(p => p.Id != f.PriorityId)) errors.Add("Choose the priority.");
            if (user == null) errors.Add("Choose who the task is assigned to.");
            var title = f.Title?.Trim() ?? "";
            var instructions = string.IsNullOrWhiteSpace(f.Instructions) ? null : f.Instructions.Trim();
            if (title.Length == 0) errors.Add("Write what has to be done.");
            if (title.Length > 200) errors.Add("“What has to be done” can be at most 200 characters.");
            if (instructions?.Length > 2000) errors.Add("The instructions can be at most 2,000 characters.");
            if (f.DueDate != null && f.DueDate.Value.Date != old?.DueDate && (f.DueDate < DateTime.Today || f.DueDate > DateTime.Today.AddYears(2))) errors.Add("The due date must be today or later.");
            var tickets = await SupportLinks.ResolveAsync(f.TicketNumbers, _repo.GetTicketsByNumberAsync, "Ticket", f.EnquiryClientId, errors);
            var tasks = await SupportLinks.ResolveAsync(f.TaskNumbers, _repo.GetTasksByNumberAsync, "Task", f.EnquiryClientId, errors);
            if (errors.Count == 0 && !ModelState.IsValid) errors.Add("Some values could not be read. Check the date.");
            if (errors.Count > 0) return UnprocessableEntity(new { errors = errors.Distinct() });

            var task = new SupportTask
            {
                Id = old?.Id ?? SupportTask.NotSaved, EnquiryClientId = client!.Id, CallType = f.CallType!, PriorityId = f.PriorityId!.Value, AssignedToUserId = user!.Id,
                Title = title, Instructions = instructions, DueDate = f.DueDate?.Date
            };
            var (id, clientAdded, error) = await _repo.SaveTaskAsync(task, tickets, tasks, CurrentUserId);
            if (error != null) return UnprocessableEntity(new { errors = new[] { error } });
            var newForPerson = old == null || old.AssignedToUserId != user.Id;
            if (newForPerson) _notify.QueueTaskAssigned(id, $"{Request.Scheme}://{Request.Host}{Request.PathBase}");
            var (who, where) = (WebUtility.HtmlEncode(user.Name), WebUtility.HtmlEncode(client.CompanyName));
            TempData["Success"] = (old == null ? $"Task assigned to <strong>{who}</strong>." : "Task updated.") + (clientAdded ? $" {where} was added to their clients." : "") + (newForPerson ? await ContactHintAsync(user.Id) : "");
            return Json(new { url = Url.Action(nameof(Details), new { id }) });
        }

        /// <summary>Says when the message about the task can't reach the person on both channels.</summary>
        private async Task<string> ContactHintAsync(int userId)
        {
            var p = await _repo.GetNotifyPersonAsync(userId);
            var missing = new[] { string.IsNullOrWhiteSpace(p?.PhoneNumber) ? "mobile number" : null, string.IsNullOrWhiteSpace(p?.Email) ? "email" : null }.OfType<string>().ToList();
            return missing.Count switch
            {
                0 => "",
                1 => $"<br>They have no {missing[0]} in User Management, so they are told only by {(missing[0] == "email" ? "WhatsApp" : "email")}.",
                _ => "<br>They have no mobile number or email in User Management, so no message was sent. Please tell them yourself."
            };
        }

        // ── Closing ────────────────────────────────────────────────────────

        /// <summary>By the assigned person or a manager, once something is logged.</summary>
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Complete(int id) => Done(await _repo.CompleteTaskAsync(id, CurrentUserId, OwnerId), "Task completed.", id);

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers), RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> Cancel(int id, string? reason)
        {
            reason = reason?.Trim();
            if (string.IsNullOrEmpty(reason)) return Done("Write why the task is cancelled.", "", id);
            return Done(await _repo.CancelTaskAsync(id, reason.Length <= 400 ? reason : reason[..400], CurrentUserId), "Task cancelled.", id);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers), RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> Reopen(int id) => Done(await _repo.ReopenTaskAsync(id, CurrentUserId), "Task reopened.", id);

        private IActionResult Done(string? error, string success, int id)
        {
            if (error == null) TempData["Success"] = success;
            else TempData["Error"] = WebUtility.HtmlEncode(error);
            return RedirectToAction(nameof(Details), new { id });
        }
    }
}
