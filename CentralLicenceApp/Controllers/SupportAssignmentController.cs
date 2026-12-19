using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>Business Unit › Support Calls &amp; Visits › Client Assignment: which enquiry clients each support user looks after.</summary>
    [Authorize(Roles = SupportRoles.Managers)]
    public class SupportAssignmentController : Controller
    {
        private readonly ISupportRepository _repo;
        public SupportAssignmentController(ISupportRepository repo) => _repo = repo;

        private int CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        public async Task<IActionResult> Index()
        {
            ViewBag.Clients = await _repo.GetClientNamesByUserAsync();
            return View((await _repo.GetUsersAsync()).Where(u => u.CanLog).ToList());
        }

        public async Task<IActionResult> Edit(int id)
        {
            var user = await _repo.GetUserAsync(id);
            if (user?.CanLog != true) return NotFound();
            return View(new SupportAssignmentViewModel { User = user, Clients = await _repo.GetClientChoicesAsync(id) });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, List<int>? clientIds)
        {
            var user = await _repo.GetUserAsync(id);
            if (user?.CanLog != true) return NotFound();
            var (added, removed, error) = await _repo.SaveClientsAsync(id, (clientIds ?? new()).Distinct().ToList(), CurrentUserId);
            if (error != null)
            {
                TempData["Error"] = System.Net.WebUtility.HtmlEncode(error);
                return RedirectToAction(nameof(Edit), new { id });
            }
            TempData["Success"] = added + removed == 0 ? "No changes were made."
                : $"Saved for <strong>{System.Net.WebUtility.HtmlEncode(user.Name)}</strong>: {added} added, {removed} removed.";
            return RedirectToAction(nameof(Index));
        }
    }
}
