using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using CentralLicenceApp.Helpers;
using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>Administration › Authorized Signatory Letter Master. Administrators only.</summary>
    [Authorize(Roles = "Administrator")]
    public class AuthorizedSignatoryLetterController : Controller
    {
        private readonly IAuthorizedSignatoryLetterRepository _repo;
        private readonly IUserRepository _userRepo;
        private readonly UploadedImageStore _images;

        public AuthorizedSignatoryLetterController(IAuthorizedSignatoryLetterRepository repo, IUserRepository userRepo, IWebHostEnvironment env)
        {
            _repo = repo;
            _userRepo = userRepo;
            _images = new UploadedImageStore(env, "signatory-letters");
        }

        private int? CurrentUserId =>
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        // GET /AuthorizedSignatoryLetter
        public async Task<IActionResult> Index(string? search)
        {
            ViewBag.Search = search;
            var list = await _repo.GetAllAsync(search);
            ViewBag.LinkedQuotations = await _repo.GetLinkedQuotationsAsync(list.Select(l => l.Id));
            return View(list);
        }

        // GET /AuthorizedSignatoryLetter/Print/5  (A4 print preview; ?autoprint=true opens the print dialog)
        public async Task<IActionResult> Print(int id, bool autoprint = false)
        {
            var letter = await _repo.GetByIdAsync(id);
            if (letter == null) return NotFound();
            ViewBag.AutoPrint = autoprint;
            return View(letter);
        }

        // Old link target; the print preview replaces the details page.
        public IActionResult Details(int id) => RedirectToAction(nameof(Print), new { id });

        // GET /AuthorizedSignatoryLetter/Create
        public async Task<IActionResult> Create()
        {
            await LoadSignatoryUsersAsync();
            return View("Form", new AuthorizedSignatoryLetterFormViewModel());
        }

        // POST /AuthorizedSignatoryLetter/Create
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Create(AuthorizedSignatoryLetterFormViewModel vm)
        {
            vm.Id = 0;
            vm.LetterHeadPath = vm.FooterPath = null; // never trust posted paths on create
            if (!await ValidateAsync(vm)) { await LoadSignatoryUsersAsync(); return View("Form", vm); }

            var letter = new AuthorizedSignatoryLetter
            {
                LetterName       = vm.LetterName.Trim(),
                LetterContent    = vm.LetterContent!.Trim(),
                IsActive         = vm.IsActive,
                SignatoryUserIds = vm.SignatoryUserIds,
                LetterHeadPath   = await _images.SaveAsync(vm.LetterHeadFile),
                FooterPath       = await _images.SaveAsync(vm.FooterFile),
                CreatedBy        = CurrentUserId
            };
            await _repo.CreateAsync(letter);
            TempData["Success"] = $"Authorized signatory letter <strong>{System.Net.WebUtility.HtmlEncode(letter.LetterName)}</strong> created.";
            return RedirectToAction(nameof(Index));
        }

        // GET /AuthorizedSignatoryLetter/Edit/5
        public async Task<IActionResult> Edit(int id)
        {
            var letter = await _repo.GetByIdAsync(id);
            if (letter == null) return NotFound();
            await LoadSignatoryUsersAsync();
            return View("Form", new AuthorizedSignatoryLetterFormViewModel
            {
                Id               = letter.Id,
                LetterName       = letter.LetterName,
                LetterContent    = letter.LetterContent,
                IsActive         = letter.IsActive,
                SignatoryUserIds = letter.SignatoryUserIds,
                LetterHeadPath   = letter.LetterHeadPath,
                FooterPath       = letter.FooterPath
            });
        }

        // POST /AuthorizedSignatoryLetter/Edit/5
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Edit(int id, AuthorizedSignatoryLetterFormViewModel vm)
        {
            if (id != vm.Id || id <= 0) return BadRequest();
            var existing = await _repo.GetByIdAsync(id);
            if (existing == null) return NotFound();

            // Image paths always come from the database, not the form.
            vm.LetterHeadPath = existing.LetterHeadPath;
            vm.FooterPath     = existing.FooterPath;
            if (!await ValidateAsync(vm)) { await LoadSignatoryUsersAsync(); return View("Form", vm); }

            var letterHead = await _images.ReplaceAsync(existing.LetterHeadPath, vm.LetterHeadFile, vm.RemoveLetterHead);
            var footer     = await _images.ReplaceAsync(existing.FooterPath, vm.FooterFile, vm.RemoveFooter);

            await _repo.UpdateAsync(new AuthorizedSignatoryLetter
            {
                Id               = vm.Id,
                LetterName       = vm.LetterName.Trim(),
                LetterContent    = vm.LetterContent!.Trim(),
                IsActive         = vm.IsActive,
                SignatoryUserIds = vm.SignatoryUserIds,
                LetterHeadPath   = letterHead,
                FooterPath       = footer,
                UpdatedBy        = CurrentUserId
            });
            TempData["Success"] = "Authorized signatory letter updated.";
            return RedirectToAction(nameof(Index));
        }

        // POST /AuthorizedSignatoryLetter/Delete
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var existing = await _repo.GetByIdAsync(id);
            var linked = existing == null ? 0 : await _repo.CountLinkedQuotationsAsync(id);
            if (linked > 0)
            {
                TempData["Error"] = $"This letter can't be deleted because {linked} quotation(s) use it. Unlink it from those quotations first, or mark it inactive.";
                return RedirectToAction(nameof(Index));
            }
            if (existing != null && await _repo.DeleteAsync(id))
            {
                _images.Delete(existing.LetterHeadPath);
                _images.Delete(existing.FooterPath);
                TempData["Success"] = "Authorized signatory letter deleted.";
            }
            else
                TempData["Error"] = "The selected letter was not found or could not be deleted.";
            return RedirectToAction(nameof(Index));
        }

        // POST /AuthorizedSignatoryLetter/UploadImage  (pictures inserted in the rich text box)
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> UploadImage(IFormFile? file)
        {
            var error = _images.Check(file);
            if (error != null) return BadRequest(new { error });
            return Json(new { url = await _images.SaveAsync(file) });
        }

        // ── helpers ────────────────────────────────────────────────────────

        private async Task LoadSignatoryUsersAsync() =>
            ViewBag.SignatoryUsers = (await _userRepo.GetSignatoryUsersAsync()).ToList();

        private async Task<bool> ValidateAsync(AuthorizedSignatoryLetterFormViewModel vm)
        {
            // Quill submits "<p></p>" for an empty editor, so check the text, not the raw HTML.
            // A letter that is only a picture still counts as content.
            var hasImage = vm.LetterContent?.Contains("<img", StringComparison.OrdinalIgnoreCase) == true;
            if (!hasImage && string.IsNullOrWhiteSpace(HtmlText.ToPlainText(vm.LetterContent)))
                ModelState.AddModelError(nameof(vm.LetterContent), "Letter content is required.");

            if (!string.IsNullOrWhiteSpace(vm.LetterName)
                && await _repo.IsNameExistsAsync(vm.LetterName, vm.IsNew ? null : vm.Id))
                ModelState.AddModelError(nameof(vm.LetterName), "A letter with this name already exists.");

            vm.SignatoryUserIds = (vm.SignatoryUserIds ?? new()).Distinct().ToList();
            if (vm.SignatoryUserIds.Count > AuthorizedSignatoryLetter.MaxSignatories)
                ModelState.AddModelError(nameof(vm.SignatoryUserIds), $"Select at most {AuthorizedSignatoryLetter.MaxSignatories} signatories.");
            else if (vm.SignatoryUserIds.Count > 0)
            {
                var allowed = (await _userRepo.GetSignatoryUsersAsync()).Select(u => u.Id).ToHashSet();
                if (vm.SignatoryUserIds.Any(uid => !allowed.Contains(uid)))
                    ModelState.AddModelError(nameof(vm.SignatoryUserIds), "Only active core members with a digital signature can be signatories.");
            }

            foreach (var (file, field, label) in new[]
                     {
                         (vm.LetterHeadFile, nameof(vm.LetterHeadFile), "Letter head"),
                         (vm.FooterFile, nameof(vm.FooterFile), "Footer")
                     })
            {
                if (file == null || file.Length == 0) continue;
                var error = _images.Check(file);
                if (error != null) ModelState.AddModelError(field, $"{label}: {error}");
            }

            return ModelState.IsValid;
        }
    }
}
