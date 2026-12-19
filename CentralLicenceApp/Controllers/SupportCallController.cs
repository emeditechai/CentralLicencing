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
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>
    /// Business Unit › Support Calls &amp; Visits: the visit / phone call log with travel allowance and approval.
    /// Administrators and Ticket Admins see and log everyone's entries; support users only their own.
    /// Every entry is logged for an open support task, which decides the client and whether it is a visit or a call.
    /// </summary>
    [Authorize(Roles = SupportRoles.Access)]
    public class SupportCallController : Controller
    {
        private const int MaxFiles = 5;
        private const int MaxTrips = 20;

        private readonly ISupportRepository _repo;
        private readonly IPermissionService _permissions;
        private readonly ISupportNotificationService _notify;
        private readonly PrivateFileStore _files;

        public SupportCallController(ISupportRepository repo, IPermissionService permissions, ISupportNotificationService notify, IWebHostEnvironment env)
        {
            _repo = repo;
            _permissions = permissions;
            _notify = notify;
            _files = new PrivateFileStore(env, "SupportCallFiles");
        }

        private bool IsAdmin => _permissions.IsSuperAdmin(User) || SupportRoles.Managers.Split(',').Any(User.IsInRole);
        private int CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        /// <summary>Whose entries may be opened: null = everyone's.</summary>
        private int? OwnerId => IsAdmin ? null : CurrentUserId;

        // ── Pages ──────────────────────────────────────────────────────────

        /// <summary>Start page of the Support role: the clients they look after.</summary>
        public async Task<IActionResult> MyClients()
        {
            if (IsAdmin) return RedirectToAction("Index", "SupportTask");
            var rejected = await _repo.CountByStatusAsync(SupportCallStatuses.Rejected, CurrentUserId);
            return View(new SupportMyClientsViewModel
            {
                Clients = await _repo.GetClientsAsync(CurrentUserId),
                Tasks = await _repo.GetTasksAsync(new SupportTaskFilter { UserId = CurrentUserId, OpenOnly = true }),
                VisitPay = await _repo.GetTermAsync(CurrentUserId, SupportCallTypes.Visit, DateTime.Today),
                PhonePay = await _repo.GetTermAsync(CurrentUserId, SupportCallTypes.Phone, DateTime.Today),
                RejectedCount = rejected.Count,
                RejectedOldest = rejected.Oldest
            });
        }

        public async Task<IActionResult> Index(DateTime? from, DateTime? to, int? userId, int? clientId, string? type, string? status, string? search)
        {
            var today = DateTime.Today;
            var (start, end) = (from?.Date ?? new DateTime(today.Year, today.Month, 1), to?.Date ?? today);
            if (start > end) (start, end) = (end, start);
            var filter = new SupportCallFilter
            {
                From = start, To = end, UserId = OwnerId ?? userId, ClientId = clientId,
                Type = SupportCallTypes.IsValid(type) ? type : null,
                Status = SupportCallStatuses.All.Contains(status) ? status : null,
                Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim()
            };
            var attention = await _repo.CountByStatusAsync(IsAdmin ? SupportCallStatuses.Submitted : SupportCallStatuses.Rejected, OwnerId);
            var calls = await _repo.GetCallsAsync(filter);
            if (!IsAdmin) filter.UserId = null;   // not something they chose
            return View(new SupportCallIndexViewModel
            {
                Filter = filter, IsAdmin = IsAdmin, Calls = calls,
                Users = IsAdmin ? await _repo.GetUsersAsync() : new(),
                Clients = await _repo.GetLoggedClientsAsync(OwnerId),
                AttentionCount = attention.Count, AttentionOldest = attention.Oldest
            });
        }

        public async Task<IActionResult> Details(int id)
        {
            var call = await _repo.GetCallAsync(id, OwnerId);
            if (call == null) return NotFound();
            return View(new SupportCallDetailsViewModel
            {
                Call = call, IsAdmin = IsAdmin,
                EarlierWaiting = IsAdmin && call.IsWaiting ? await _repo.GetEarlierWaitingAsync(call) : null
            });
        }

        // GET /SupportCall/Create[?taskId=][&userId=]
        public async Task<IActionResult> Create(int? taskId, int? userId)
        {
            var users = IsAdmin ? (await _repo.GetUsersAsync()).Where(u => u.CanLog).ToList() : new();
            if (IsAdmin && users.Count == 0)
            {
                TempData["Warning"] = "No user has the Support role yet. Open User Management and give the Support role to the people who visit or call clients.";
                return RedirectToAction(nameof(Index));
            }
            var task = taskId == null ? null : await _repo.GetTaskAsync(taskId.Value, OwnerId);
            if (taskId != null && task?.IsOpen != true)
            {
                TempData["Warning"] = "This task is not open any more, so nothing can be logged for it.";
                return RedirectToAction(IsAdmin ? nameof(Index) : nameof(MyClients));
            }
            if (!IsAdmin)
            {
                if (task is { SeenAt: null }) await _repo.MarkTaskSeenAsync(task.Id, CurrentUserId);
                if (task == null && (await _repo.GetTasksAsync(new SupportTaskFilter { UserId = CurrentUserId, OpenOnly = true })).Count == 0)
                {
                    TempData["Warning"] = "You have no open task. A visit or call can be logged only for a task assigned to you.";
                    return RedirectToAction(nameof(MyClients));
                }
            }
            userId = task?.AssignedToUserId ?? userId;
            var forUser = !IsAdmin ? CurrentUserId : users.Any(u => u.Id == userId) ? userId!.Value : users.Count == 1 ? users[0].Id : 0;
            return View("Form", new SupportCallFormViewModel
            {
                IsAdmin = IsAdmin, Users = users,
                Call = new SupportCall { CallType = task?.CallType ?? SupportCallTypes.Visit, UserId = forUser, SupportTaskId = task?.Id }
            });
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(28 * 1024 * 1024)]
        public Task<IActionResult> Create(SupportCallForm form) => SaveAsync(form, null);

        public async Task<IActionResult> Edit(int id)
        {
            var call = await _repo.GetCallAsync(id, OwnerId);
            if (call == null) return NotFound();
            if (call.IsApproved) { TempData["Error"] = "An approved entry can't be changed."; return RedirectToAction(nameof(Details), new { id }); }
            return View("Form", new SupportCallFormViewModel { Call = call, IsAdmin = IsAdmin, Contacts = await _repo.GetContactsAsync(call.EnquiryClientId) });
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(28 * 1024 * 1024)]
        public async Task<IActionResult> Edit(int id, SupportCallForm form)
        {
            var call = await _repo.GetCallAsync(id, OwnerId);
            return call == null ? NotFound() : await SaveAsync(form, call);
        }

        // ── Saving ─────────────────────────────────────────────────────────

        /// <summary>Posted in the background: problems go back as a list, so the page keeps what was typed and the chosen files.</summary>
        private async Task<IActionResult> SaveAsync(SupportCallForm f, SupportCall? old)
        {
            // The person, client and type come from the task and stay as they were logged.
            var userId = old?.UserId ?? (IsAdmin ? f.UserId : CurrentUserId);
            if (old == null && (await _repo.GetUserAsync(userId))?.CanLog != true)
                return Problems(IsAdmin ? "Choose the support person." : "Your login can't log visits and calls. Ask your administrator to check your role.");
            var task = old != null || f.SupportTaskId == null ? null : await _repo.GetTaskAsync(f.SupportTaskId.Value, userId);
            if (old == null && task == null) return Problems("Choose the task this is for.");
            var type = old?.CallType ?? task!.CallType;
            var clientId = old?.EnquiryClientId ?? task!.EnquiryClientId;
            var isVisit = type == SupportCallTypes.Visit;
            var what = isVisit ? "visit" : "call";
            var errors = new List<string>();

            var call = new SupportCall
            {
                Id = old?.Id ?? SupportCall.NotSaved, UserId = userId, CallType = type, EnquiryClientId = clientId,
                SupportTaskId = old != null ? old.SupportTaskId : task!.Id, CompletesTask = f.CompletesTask,
                ContactName = Clean(f.ContactName), ContactMobile = Clean(f.ContactMobile), WorkDone = Clean(f.WorkDone) ?? ""
            };
            if (f.CallDate == null) errors.Add("Enter the date.");
            if (f.StartTime == null) errors.Add("Enter the start time.");
            if (isVisit && f.EndTime == null) errors.Add("Enter the end time.");
            if (!isVisit && f.Minutes is null or < 1 or > 600) errors.Add("Enter how long the call took, from 1 to 600 minutes.");
            if (f.CallDate != null && f.StartTime != null && (isVisit ? f.EndTime != null : f.Minutes is >= 1 and <= 600))
            {
                call.StartAt = f.CallDate.Value.Date + f.StartTime.Value;
                call.CallDate = call.StartAt.Date;
                call.EndAt = isVisit ? f.CallDate.Value.Date + f.EndTime!.Value : call.StartAt.AddMinutes(f.Minutes!.Value);
                if (call.EndAt <= call.StartAt && f.EndsNextDay) call.EndAt = call.EndAt.AddDays(1);
                call.Minutes = (int)(call.EndAt - call.StartAt).TotalMinutes;
                if (call.Minutes <= 0) errors.Add("The end time must be after the start time. If the visit ended after midnight, tick “Ended the next day”.");
            }
            if (call.WorkDone.Length == 0) errors.Add($"Write what was done on this {what}.");
            if (call.WorkDone.Length > 2000) errors.Add("“Work done” can be at most 2,000 characters.");
            if (call.ContactName?.Length > 150) errors.Add("The contact name can be at most 150 characters.");
            if (call.ContactMobile?.Length > 20) errors.Add("The contact mobile can be at most 20 characters.");

            var tickets = await SupportLinks.ResolveAsync(f.TicketNumbers, _repo.GetTicketsByNumberAsync, "Ticket", clientId, errors);
            var tasks = await SupportLinks.ResolveAsync(f.TaskNumbers, _repo.GetTasksByNumberAsync, "Task", clientId, errors);

            var newFiles = isVisit ? (f.Files ?? new()).Where(x => x != null).ToList() : new();
            var removeIds = (f.RemoveFileIds ?? new()).Where(x => old?.Files.Any(o => o.Id == x) == true).Distinct().ToList();
            if (isVisit)
            {
                var rate = call.Minutes > 0 ? (await _repo.GetTermAsync(userId, SupportCallTypes.Visit, call.CallDate))?.TravelRatePerKm : null;
                call.Trips = CheckTrips(f.Trips, rate, errors);
                call.TravelClaimed = call.Trips.Sum(t => t.Amount ?? 0);
                if ((old?.Files.Count ?? 0) - removeIds.Count + newFiles.Count > MaxFiles) errors.Add($"Attach at most {MaxFiles} bills.");
                errors.AddRange(newFiles.Select(PrivateFileStore.Check).OfType<string>());
            }
            if (errors.Count == 0 && !ModelState.IsValid) errors.Add("Some values could not be read. Check the date, times and numbers.");
            if (errors.Count > 0) return Problems(errors.Distinct().ToArray());

            var stored = new List<SupportCallFile>();
            string? error;
            var saved = false;
            int id;
            try
            {
                foreach (var file in newFiles)
                    stored.Add(new SupportCallFile { OriginalName = Shorten(System.IO.Path.GetFileName(file.FileName), 200), StoredName = await _files.SaveAsync(file), FileSize = file.Length });
                (id, error) = await _repo.SaveCallAsync(call, tickets, tasks, stored, removeIds, CurrentUserId, OwnerId);
                saved = error == null;
            }
            finally
            {
                if (!saved) stored.ForEach(x => _files.Delete(x.StoredName));
            }
            if (error != null) return Problems(error);
            foreach (var gone in old?.Files.Where(x => removeIds.Contains(x.Id)) ?? Enumerable.Empty<SupportCallFile>()) _files.Delete(gone.StoredName);

            // Changes to an entry that is already waiting are not announced again.
            if (old == null || old.IsRejected) _notify.QueueCallSubmitted(id, CurrentUserId, old != null, $"{Request.Scheme}://{Request.Host}{Request.PathBase}");

            var result = await _repo.GetCallAsync(id, OwnerId);
            TempData["Success"] = $"{SupportCallTypes.Label(type)} <strong>{result?.CallNo}</strong> {(old == null ? "saved" : "updated")}. It is waiting for approval.";
            return Json(new { url = Url.Action(nameof(Details), new { id }) });
        }

        private UnprocessableEntityObjectResult Problems(params string[] errors) => UnprocessableEntity(new { errors });
        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        private static string Shorten(string name, int max) => name.Length <= max ? name : name[^max..];   // keeps the extension

        /// <summary>Own vehicle is paid by distance when the user has a rate per km; everything else at the actual cost.</summary>
        private static List<SupportTravel> CheckTrips(List<SupportTravel>? trips, decimal? ratePerKm, List<string> errors)
        {
            var list = (trips ?? new()).Where(t => t != null && !t.IsEmpty).ToList();
            if (list.Count > MaxTrips) errors.Add($"Add at most {MaxTrips} trips.");
            for (var i = 0; i < list.Count; i++)
            {
                var t = list[i];
                var row = $"Trip {i + 1}: ";
                (t.FromPlace, t.ToPlace) = (Clean(t.FromPlace), Clean(t.ToPlace));
                if (t.FromPlace == null || t.ToPlace == null) errors.Add(row + "enter where it started and ended.");
                else if (t.FromPlace.Length > 150 || t.ToPlace.Length > 150) errors.Add(row + "place names can be at most 150 characters.");
                if (!SupportTravelModes.All.Contains(t.TravelMode)) errors.Add(row + "choose how you travelled.");
                if (t.DistanceKm is < 0 or > 5000) errors.Add(row + "check the distance.");
                t.RatePerKm = SupportTravelModes.IsOwnVehicle(t.TravelMode) ? ratePerKm : null;
                if (t.RatePerKm != null)
                {
                    if (t.DistanceKm is null or <= 0) { errors.Add(row + "enter the distance in km."); continue; }
                    t.Amount = Math.Round(t.DistanceKm.Value * t.RatePerKm.Value, 2, MidpointRounding.AwayFromZero);
                }
                if (t.Amount is null or <= 0 or > 100000) errors.Add(row + "enter the amount spent.");
            }
            return list;
        }

        // ── Decisions ──────────────────────────────────────────────────────

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers)]
        public async Task<IActionResult> Approve(int id, decimal? travelApproved, string? remarks)
        {
            // An emptied box must not approve the full claim.
            var unclear = !ModelState.IsValid || (travelApproved == null && Request.Form.ContainsKey(nameof(travelApproved)));
            var error = unclear ? "Enter the approved travel amount, or 0 for none." : await _repo.ApproveAsync(id, travelApproved, Limit(remarks), CurrentUserId);
            return Done(error, "Approved.", id);
        }

        /// <summary>Approves the ticked rows of the list, oldest first, with travel as claimed.</summary>
        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers)]
        public async Task<IActionResult> ApproveSelected(List<int>? ids, string? returnUrl)
        {
            var calls = new List<SupportCall>();
            foreach (var id in (ids ?? new()).Distinct())
                if (await _repo.GetCallAsync(id, null) is { } call) calls.Add(call);
            var problems = new List<string>();
            var approved = 0;
            foreach (var call in calls.OrderBy(c => c.StartAt).ThenBy(c => c.Id))
            {
                if (await _repo.ApproveAsync(call.Id, null, null, CurrentUserId) is { } error) problems.Add(error);
                else approved++;
            }
            if (calls.Count == 0) TempData["Warning"] = "Tick at least one entry that is waiting for approval.";
            else if (problems.Count == 0) TempData["Success"] = $"{approved} {(approved == 1 ? "entry" : "entries")} approved.";
            else TempData["Warning"] = $"{approved} of {calls.Count} approved.<br>" + string.Join("<br>", problems.Distinct().Take(10).Select(WebUtility.HtmlEncode));
            return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers)]
        public async Task<IActionResult> Reject(int id, string? remarks)
        {
            var error = string.IsNullOrWhiteSpace(remarks) ? "Write the reason, so the support person knows what to correct." : await _repo.RejectAsync(id, Limit(remarks)!, CurrentUserId);
            return Done(error, "Rejected. The support person can correct it and submit it again.", id);
        }

        [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = SupportRoles.Managers), RequiresPermission(Permissions.Approve)]
        public async Task<IActionResult> Reopen(int id) => Done(await _repo.ReopenAsync(id, CurrentUserId), "The approval was removed. The entry can be changed again.", id);

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var error = await _repo.DeleteCallAsync(id, CurrentUserId, OwnerId);
            if (error != null) return Done(error, "", id);
            TempData["Success"] = "Entry deleted.";
            return RedirectToAction(nameof(Index));
        }

        private static string? Limit(string? s) => Clean(s) is { } x ? (x.Length <= 400 ? x : x[..400]) : null;

        private IActionResult Done(string? error, string success, int id)
        {
            if (error == null) TempData["Success"] = success;
            else TempData["Error"] = WebUtility.HtmlEncode(error);
            return RedirectToAction(nameof(Details), new { id });
        }

        // ── Data for the form ──────────────────────────────────────────────

        /// <summary>Open tasks of the person, with what the form takes over from them.</summary>
        [HttpGet]
        public async Task<IActionResult> OpenTasks(int userId)
        {
            userId = OwnerId ?? userId;
            var contacts = (await _repo.GetClientsAsync(userId)).ToDictionary(c => c.Id, c => c.Contacts);
            object Link(SupportLink x) => new { number = x.Number, title = x.Title, status = x.Status, linked = x.EnquiryClientId != null };
            return Json((await _repo.GetOpenTasksAsync(userId)).Select(t => new
            {
                id = t.Id, no = t.TaskNo, title = t.Title, type = t.CallType, typeLabel = t.TypeLabel, instructions = t.Instructions,
                clientId = t.EnquiryClientId, client = t.ClientName, city = t.ClientCity, tickets = t.Tickets.Select(Link), tasks = t.Tasks.Select(Link),
                contacts = (contacts.GetValueOrDefault(t.EnquiryClientId) ?? new()).Select(k => new { name = k.Name, role = k.Role, mobile = k.Mobile })
            }));
        }

        [HttpGet]
        public Task<IActionResult> Tickets(int clientId, int userId, string? q) => LinksAsync(_repo.SearchTicketsAsync, clientId, userId, q);

        [HttpGet]
        public Task<IActionResult> Tasks(int clientId, int userId, string? q) => LinksAsync(_repo.SearchTasksAsync, clientId, userId, q);

        private async Task<IActionResult> LinksAsync(Func<int, string?, int, bool, Task<List<SupportLink>>> search, int clientId, int userId, string? q)
        {
            if (!IsAdmin && !await _repo.CanUseClientAsync(CurrentUserId, clientId)) return Json(Array.Empty<object>());
            return Json((await search(clientId, q, OwnerId ?? userId, IsAdmin)).Select(x => new { number = x.Number, title = x.Title, status = x.Status, linked = x.EnquiryClientId != null }));
        }

        /// <summary>What the entry on the screen would be paid, next to the user's other entries of that day.</summary>
        [HttpGet]
        public async Task<IActionResult> PayPreview(int userId, string? type, DateTime? date, TimeSpan? start, int minutes, int? id)
        {
            userId = OwnerId ?? userId;
            if (!SupportCallTypes.IsValid(type) || date == null || userId <= 0) return Json(new { });
            var rate = type == SupportCallTypes.Visit ? (await _repo.GetTermAsync(userId, type!, date.Value))?.TravelRatePerKm : null;
            if (minutes is <= 0 or > 1440) return Json(new { rate });
            var pay = await _repo.PreviewPayAsync(userId, type!, date.Value.Date + (start ?? TimeSpan.Zero), minutes, id);
            return Json(new { rate, text = pay.Note == SupportPayCalculator.NotSetUp ? pay.Note : $"{SupportText.Money(pay.Amount)} ({pay.Note})" });
        }

        /// <summary>A travel bill, for the person who uploaded it and for administrators.</summary>
        [HttpGet]
        public async Task<IActionResult> Bill(int id)
        {
            var file = await _repo.GetFileAsync(id);
            if (file == null || await _repo.GetCallAsync(file.SupportCallId, OwnerId) == null || _files.Find(file.StoredName) is not { } found) return NotFound();
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(found.Path, found.ContentType);   // pictures and PDFs open in the browser
        }
    }
}
