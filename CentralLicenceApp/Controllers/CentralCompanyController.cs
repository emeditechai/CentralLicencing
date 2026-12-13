using CentralLicenceApp.Filters;
using CentralLicenceApp.Models;
using CentralLicenceApp.Repositories;
using CentralLicenceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>
    /// Licences › Central Company: Central_Company / Central_Users. Administrators only.
    /// Editable: API URL and Web URL (central only – the application's next "Push to Central" may overwrite the Web URL),
    /// and Valid From / Valid To (application CompanyMaster first, then central).
    /// </summary>
    [Authorize(Roles = "Administrator")]
    public class CentralCompanyController : Controller
    {
        private readonly ICentralCompanyRepository _repo;
        private readonly ILogger<CentralCompanyController> _logger;
        private readonly IApplicationCompanyValidityService _appValidity;

        public CentralCompanyController(ICentralCompanyRepository repo, ILogger<CentralCompanyController> logger,
                                        IApplicationCompanyValidityService appValidity)
        {
            _repo = repo;
            _logger = logger;
            _appValidity = appValidity;
        }

        public async Task<IActionResult> Index(string? search)
        {
            ViewBag.Search = search;
            return View(await _repo.GetCompaniesAsync(search));
        }

        public async Task<IActionResult> Details(int id, string? search)
        {
            var company = await _repo.GetCompanyAsync(id);
            if (company == null) return NotFound();
            ViewBag.Search = search;
            ViewBag.Users = await _repo.GetCompanyUsersAsync(id, search);
            ViewBag.ChangeLog = await _repo.GetChangeLogAsync(id);
            return View(company);
        }

        // POST /CentralCompany/EditUrls/5  — central only
        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> EditUrls(int id, string? apiUrl, string? webUrl)
        {
            var company = await _repo.GetCompanyAsync(id);
            if (company == null) return NotFound();

            var api = NormalizeUrl(apiUrl, lowerCase: false, out var apiError);
            var web = NormalizeUrl(webUrl, lowerCase: true, out var webError);   // same form the application pushes
            if (apiError != null || webError != null)
            {
                TempData["Error"] = string.Join(" ", new[] { apiError == null ? null : "API URL: " + apiError, webError == null ? null : "Web URL: " + webError }
                    .Where(x => x != null));
                return RedirectToAction(nameof(Details), new { id });
            }
            if (api == company.ApiUrl && web == company.WebUrl)
            {
                TempData["Warning"] = "No change: the URLs are the same as before.";
                return RedirectToAction(nameof(Details), new { id });
            }

            await _repo.UpdateUrlsAsync(id, api, web, User.Identity?.Name);
            _logger.LogInformation("Central_Company {CompanyId} URLs changed by {User}", id, User.Identity?.Name);
            TempData["Success"] = "API URL and Web URL updated in the central register."
                + (web != company.WebUrl ? " Note: the application's next “Push to Central” may replace the Web URL with its own address." : "");
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST /CentralCompany/EditValidity/5  — application database first, then central
        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> EditValidity(int id, DateTime? validFrom, DateTime? validTo)
        {
            var company = await _repo.GetCompanyAsync(id);
            if (company == null) return NotFound();
            IActionResult Back() => RedirectToAction(nameof(Details), new { id });

            if (validFrom == null || validTo == null) { TempData["Error"] = "Valid From and Valid To are both required."; return Back(); }
            var from = validFrom.Value.Date; var to = validTo.Value.Date;
            if (to < from) { TempData["Error"] = "Valid To can't be before Valid From."; return Back(); }
            if (from.Year < 2000 || to.Year > 2100) { TempData["Error"] = "Enter dates between the years 2000 and 2100."; return Back(); }
            if (from == company.ValidFrom?.Date && to == company.ValidTo?.Date) { TempData["Warning"] = "No change: the dates are the same as before."; return Back(); }

            // 1) Application database (it enforces sign-in). Nothing central changes if this fails.
            var cs = await _repo.GetDecryptedConnectionStringAsync(id);
            var app = await _appValidity.UpdateAsync(cs, company.ApplicationCompanyID, company.CompanyCode, from, to);
            if (!app.Success)
            {
                _logger.LogWarning("Validity of Central_Company {CompanyId} not changed: {Reason}", id, app.Message);
                TempData["Error"] = app.Message;
                return Back();
            }

            // 2) Central register.
            try
            {
                await _repo.UpdateValidityAsync(id, from, to, "Application+Central", User.Identity?.Name);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Validity of Central_Company {CompanyId}: application updated but central update failed", id);
                TempData["Error"] = $"The application now has {from:dd MMM yyyy} – {to:dd MMM yyyy}, but the central register could not be updated. "
                                  + "Save the same dates again to bring the central register in line.";
                return Back();
            }

            _logger.LogInformation("Validity of Central_Company {CompanyId} set to {From:yyyy-MM-dd}..{To:yyyy-MM-dd} by {User} (app was {OldFrom:yyyy-MM-dd}..{OldTo:yyyy-MM-dd})",
                id, from, to, User.Identity?.Name, app.OldFrom, app.OldTo);
            TempData["Success"] = $"Validity set to <strong>{from:dd MMM yyyy} – {to:dd MMM yyyy}</strong> in the application and the central register. "
                                + "Users already signed in to the application may need to sign in again for it to apply.";
            return Back();
        }

        /// <summary>Empty → null. Otherwise an absolute http(s) URL, max 500 chars, no trailing slash.</summary>
        private static string? NormalizeUrl(string? raw, bool lowerCase, out string? error)
        {
            error = null;
            var v = raw?.Trim();
            if (string.IsNullOrEmpty(v)) return null;
            if (lowerCase) v = v.ToLowerInvariant();
            v = v.TrimEnd('/');
            if (v.Length > 500) { error = "at most 500 characters."; return null; }
            if (!Uri.TryCreate(v, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
            { error = "enter a full address starting with http:// or https://."; return null; }
            return v;
        }

        // Returns the decrypted connection string on request only, so it is never in the page source or browser cache.
        [HttpPost, ValidateAntiForgeryToken]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> ConnectionString(int id)
        {
            if (await _repo.GetCompanyAsync(id) == null) return NotFound();
            var value = await _repo.GetDecryptedConnectionStringAsync(id);
            _logger.LogInformation("Decrypted connection string of Central_Company {CompanyId} viewed by {User}", id, User.Identity?.Name);
            return Json(new { success = true, value = string.IsNullOrWhiteSpace(value) ? null : value });
        }

        public async Task<IActionResult> UserDetails(long id)
        {
            var user = await _repo.GetUserAsync(id);
            if (user == null) return NotFound();
            return View(user);
        }
    }
}
