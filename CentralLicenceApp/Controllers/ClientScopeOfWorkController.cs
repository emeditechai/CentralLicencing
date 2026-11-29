using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using CentralLicenceApp.Filters;
using CentralLicenceApp.Helpers;
using CentralLicenceApp.Services;
using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>
    /// Business Unit › Client Scope of Work Agreement. Access per role comes from the dynamic
    /// permission system (seeded for Administrator, Staff, Finance – same as Quotations).
    /// </summary>
    [Authorize]
    public class ClientScopeOfWorkController : Controller
    {
        private readonly IClientScopeOfWorkRepository _repo;
        private readonly IPartyMasterRepository _partyRepo;
        private readonly IUserRepository _userRepo;
        private readonly UploadedImageStore _images;
        private readonly IScopeOfWorkShareRepository _shareRepo;
        private readonly IScopeOfWorkShareService _shareService;

        public ClientScopeOfWorkController(IClientScopeOfWorkRepository repo, IPartyMasterRepository partyRepo,
                                           IUserRepository userRepo, IWebHostEnvironment env,
                                           IScopeOfWorkShareRepository shareRepo, IScopeOfWorkShareService shareService)
        {
            _repo = repo;
            _partyRepo = partyRepo;
            _userRepo = userRepo;
            _shareRepo = shareRepo;
            _shareService = shareService;
            // Header / footer / pictures: JPG, JPEG or PNG only.
            _images = new UploadedImageStore(env, "scope-of-work", ".jpg", ".jpeg", ".png");
        }

        private int? CurrentUserId =>
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        // GET /ClientScopeOfWork
        public async Task<IActionResult> Index(string? search, int? partyId)
        {
            ViewBag.Search = search;
            ViewBag.PartyId = partyId;
            var parties = (await _partyRepo.GetAllAsync()).OrderBy(p => p.PartyName).ToList();
            ViewBag.Parties = parties;
            ViewBag.PartyContacts = parties.ToDictionary(p => p.Id, p => (p.Email, p.Mobile, p.ContactPerson));
            var list = await _repo.GetAllAsync(search, partyId);
            ViewBag.LatestShares = await _shareRepo.GetLatestByScopeOfWorkAsync(list.Select(s => s.Id));
            return View(list);
        }

        // GET /ClientScopeOfWork/Print/5  (A4 print preview; ?autoprint=true opens the print dialog)
        public async Task<IActionResult> Print(int id, bool autoprint = false)
        {
            var sow = await _repo.GetByIdAsync(id);
            if (sow == null) return NotFound();
            return View(new ScopeOfWorkDocumentModel { Sow = sow, AutoPrint = autoprint });
        }

        // GET /ClientScopeOfWork/Links/5  (history of links sent to the client)
        public async Task<IActionResult> Links(int id)
        {
            var sow = await _repo.GetByIdAsync(id);
            if (sow == null) return NotFound();
            ViewBag.Shares = await _shareRepo.GetForScopeOfWorkAsync(id);
            var party = await _partyRepo.GetByIdAsync(sow.PartyId);
            ViewBag.PartyEmail = party?.Email;
            ViewBag.PartyMobile = party?.Mobile;
            ViewBag.PartyContact = party?.ContactPerson;
            return View(sow);
        }

        // POST /ClientScopeOfWork/SendToClient  (secure link by email and/or WhatsApp)
        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> SendToClient(int id, int? quotationId, string? recipientName, string? email, string? mobile,
                                                      bool viaEmail, bool viaWhatsApp, string? returnUrl)
        {
            IActionResult Back() => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Links), new { id });

            var sow = await _repo.GetByIdAsync(id);
            if (sow == null) return NotFound();
            if (!sow.IsActive) { TempData["Error"] = "This scope of work is inactive. Activate it before sending."; return Back(); }

            email = email?.Trim();
            mobile = mobile?.Trim();
            recipientName = string.IsNullOrWhiteSpace(recipientName) ? sow.PartyName ?? "Client" : recipientName.Trim();
            if (!viaEmail && !viaWhatsApp) { TempData["Error"] = "Choose email, WhatsApp or both."; return Back(); }
            if (viaEmail && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email ?? ""))
            { TempData["Error"] = "Enter a valid client email address."; return Back(); }
            var mobileDigits = new string((mobile ?? "").Where(char.IsDigit).ToArray());
            if (viaWhatsApp && (mobileDigits.Length < 10 || mobileDigits.Length > 15))
            { TempData["Error"] = "Enter a valid client WhatsApp number (10 digits, or the full international number)."; return Back(); }
            // The OTP goes to every contact on the link, so keep both when provided.
            if (!viaEmail && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email ?? "")) email = null;
            if (!viaWhatsApp && (mobileDigits.Length < 10 || mobileDigits.Length > 15)) mobile = null;

            if (quotationId.HasValue)
            {
                // Only reference a quotation that really uses this agreement.
                if (!await _repo.IsLinkedToQuotationAsync(id, quotationId.Value)) quotationId = null;
            }

            var baseUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            var result = await _shareService.SendLinkAsync(sow, quotationId, recipientName, email, mobile, viaEmail, viaWhatsApp,
                baseUrl, CurrentUserId, User.Identity?.Name);

            var parts = new System.Collections.Generic.List<string>();
            if (result.EmailQueued) parts.Add($"email to <strong>{System.Net.WebUtility.HtmlEncode(email)}</strong> is being delivered");
            if (viaWhatsApp) parts.Add(result.WhatsAppSent
                ? $"WhatsApp sent to <strong>{System.Net.WebUtility.HtmlEncode(mobile)}</strong>"
                : $"WhatsApp failed ({System.Net.WebUtility.HtmlEncode(result.WhatsAppError)})");
            var msg = "Secure link created: " + string.Join("; ", parts) + ". Any earlier unsigned link for this agreement no longer works.";
            if (viaWhatsApp && !result.WhatsAppSent && !result.EmailQueued) TempData["Error"] = msg; else TempData["Success"] = msg;
            return Back();
        }

        // POST /ClientScopeOfWork/CancelLink
        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> CancelLink(int shareId)
        {
            var share = await _shareRepo.GetByIdAsync(shareId);
            if (share == null) return NotFound();
            if (await _shareRepo.RevokeAsync(shareId, CurrentUserId))
                TempData["Success"] = "Link cancelled. The client can no longer open it.";
            else
                TempData["Error"] = share.IsSigned ? "A signed agreement can't be cancelled." : "This link is no longer active.";
            return RedirectToAction(nameof(Links), new { id = share.ScopeOfWorkId });
        }

        // GET /ClientScopeOfWork/SignedCopy?shareId=7  (complete agreement with the client's acceptance and signature)
        public async Task<IActionResult> SignedCopy(int shareId, bool autoprint = false, string? returnUrl = null)
        {
            var share = await _shareRepo.GetByIdAsync(shareId);
            if (share == null) return NotFound();
            var sow = await _repo.GetByIdAsync(share.ScopeOfWorkId);
            if (sow == null) return NotFound();
            return View("Print", new ScopeOfWorkDocumentModel
            {
                Sow = sow,
                Share = share,
                ClientSignatureDataUri = _shareService.SignatureDataUri(share.SignatureFile),
                AutoPrint = autoprint,
                BackUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Action(nameof(Links), new { id = sow.Id })
            });
        }

        // GET /ClientScopeOfWork/SignedPdf?shareId=7
        public async Task<IActionResult> SignedPdf(int shareId)
        {
            var share = await _shareRepo.GetByIdAsync(shareId);
            var path = _shareService.SignedPdfPath(share?.SignedPdfFile);
            if (share == null || !share.IsSigned || path == null) return NotFound();
            var name = $"ScopeOfWork_{share.SnapshotName}_Signed.pdf";
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            return PhysicalFile(path, "application/pdf", name);
        }

        // GET /ClientScopeOfWork/Create
        public async Task<IActionResult> Create(int? partyId)
        {
            await LoadLookupsAsync(null);
            return View("Form", new ClientScopeOfWorkFormViewModel { PartyId = partyId });
        }

        // POST /ClientScopeOfWork/Create
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Create(ClientScopeOfWorkFormViewModel vm)
        {
            vm.Id = 0;
            vm.HeaderImagePath = vm.FooterImagePath = null; // never trust posted paths
            if (!await ValidateAsync(vm, currentPartyId: null)) { await LoadLookupsAsync(null); return View("Form", vm); }

            var sow = ToEntity(vm);
            sow.HeaderImagePath = await _images.SaveAsync(vm.HeaderImageFile);
            sow.FooterImagePath = await _images.SaveAsync(vm.FooterImageFile);
            sow.CreatedBy = CurrentUserId;
            var id = await _repo.CreateAsync(sow);

            TempData["Success"] = $"Scope of work <strong>{System.Net.WebUtility.HtmlEncode(sow.AgreementName)}</strong> created.";
            return RedirectToAction(nameof(Index));
        }

        // GET /ClientScopeOfWork/Edit/5
        public async Task<IActionResult> Edit(int id)
        {
            var sow = await _repo.GetByIdAsync(id);
            if (sow == null) return NotFound();
            await LoadLookupsAsync(sow.PartyId);
            ViewBag.PendingRevision = await PendingRevisionAsync(id);
            return View("Form", new ClientScopeOfWorkFormViewModel
            {
                Id                      = sow.Id,
                AgreementName           = sow.AgreementName,
                PartyId                 = sow.PartyId,
                ImplementationStartDate = sow.ImplementationStartDate,
                ImplementationEndDate   = sow.ImplementationEndDate,
                GoLiveDate              = sow.GoLiveDate,
                AgreementContent        = sow.AgreementContent,
                IsActive                = sow.IsActive,
                SignatoryUserIds        = sow.SignatoryUserIds,
                HeaderImagePath         = sow.HeaderImagePath,
                FooterImagePath         = sow.FooterImagePath
            });
        }

        // POST /ClientScopeOfWork/Edit/5
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Edit(int id, ClientScopeOfWorkFormViewModel vm)
        {
            if (id != vm.Id || id <= 0) return BadRequest();
            var existing = await _repo.GetByIdAsync(id);
            if (existing == null) return NotFound();

            vm.HeaderImagePath = existing.HeaderImagePath;
            vm.FooterImagePath = existing.FooterImagePath;
            if (!await ValidateAsync(vm, existing.PartyId))
            {
                await LoadLookupsAsync(existing.PartyId);
                ViewBag.PendingRevision = await PendingRevisionAsync(id);
                return View("Form", vm);
            }

            var sow = ToEntity(vm);
            sow.Id = id;
            sow.HeaderImagePath = await _images.ReplaceAsync(existing.HeaderImagePath, vm.HeaderImageFile, vm.RemoveHeaderImage);
            sow.FooterImagePath = await _images.ReplaceAsync(existing.FooterImagePath, vm.FooterImageFile, vm.RemoveFooterImage);
            sow.UpdatedBy = CurrentUserId;
            await _repo.UpdateAsync(sow);

            if (await PendingRevisionAsync(id) != null)
            {
                TempData["Success"] = "Scope of work updated. Now send the revised version to the client for acceptance and signature.";
                return RedirectToAction(nameof(Links), new { id });
            }
            TempData["Success"] = "Scope of work updated.";
            return RedirectToAction(nameof(Index));
        }

        // POST /ClientScopeOfWork/Delete
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var existing = await _repo.GetByIdAsync(id);
            var linked = existing == null ? 0 : await _repo.CountLinkedQuotationsAsync(id);
            var sentLinks = existing == null ? 0 : await _shareRepo.CountForScopeOfWorkAsync(id);
            if (sentLinks > 0)
            {
                TempData["Error"] = "This scope of work has been sent to the client, so it is kept as a record and can't be deleted. Mark it inactive instead.";
                return RedirectToAction(nameof(Index));
            }
            if (linked > 0)
            {
                TempData["Error"] = $"This scope of work can't be deleted because {linked} quotation(s) use it. Unlink it from those quotations first, or mark it inactive.";
                return RedirectToAction(nameof(Index));
            }
            if (existing != null && await _repo.DeleteAsync(id))
            {
                _images.Delete(existing.HeaderImagePath);
                _images.Delete(existing.FooterImagePath);
                TempData["Success"] = "Scope of work deleted.";
            }
            else
                TempData["Error"] = "The selected scope of work was not found or could not be deleted.";
            return RedirectToAction(nameof(Index));
        }

        // POST /ClientScopeOfWork/UploadImage  (pictures inserted in the rich text box)
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> UploadImage(IFormFile? file)
        {
            var error = _images.Check(file);
            if (error != null) return BadRequest(new { error });
            return Json(new { url = await _images.SaveAsync(file) });
        }

        // ── helpers ────────────────────────────────────────────────────────

        /// <summary>The latest link, if the client sent it back for changes (waiting for a revised version).</summary>
        private async Task<ScopeOfWorkShare?> PendingRevisionAsync(int id) =>
            (await _shareRepo.GetForScopeOfWorkAsync(id)).FirstOrDefault() is { IsRevisionRequested: true } s ? s : null;

        private static ClientScopeOfWork ToEntity(ClientScopeOfWorkFormViewModel vm) => new()
        {
            AgreementName           = vm.AgreementName.Trim(),
            PartyId                 = vm.PartyId!.Value,
            ImplementationStartDate = vm.ImplementationStartDate?.Date,
            ImplementationEndDate   = vm.ImplementationEndDate?.Date,
            GoLiveDate              = vm.GoLiveDate?.Date,
            AgreementContent        = vm.AgreementContent!.Trim(),
            IsActive                = vm.IsActive,
            SignatoryUserIds        = vm.SignatoryUserIds
        };

        /// <summary>Active clients, plus the current one when editing (even if it was deactivated).</summary>
        private async Task LoadLookupsAsync(int? currentPartyId)
        {
            var parties = (await _partyRepo.GetAllAsync())
                .Where(p => p.IsActive || p.Id == currentPartyId)
                .OrderBy(p => p.PartyName)
                .ToList();
            ViewBag.Parties = parties;
            ViewBag.SignatoryUsers = (await _userRepo.GetSignatoryUsersAsync()).ToList();
            ViewBag.ImageAccept = _images.AcceptAttribute;
            ViewBag.ImageTypes = _images.AllowedText;
        }

        private async Task<bool> ValidateAsync(ClientScopeOfWorkFormViewModel vm, int? currentPartyId)
        {
            // Client must exist and be active (an existing agreement may keep its now-inactive client).
            if (vm.PartyId is > 0)
            {
                var party = await _partyRepo.GetByIdAsync(vm.PartyId.Value);
                if (party == null || (!party.IsActive && party.Id != currentPartyId))
                    ModelState.AddModelError(nameof(vm.PartyId), "Select a valid, active client.");
            }

            if (vm.ImplementationStartDate.HasValue && vm.ImplementationEndDate.HasValue
                && vm.ImplementationEndDate.Value.Date < vm.ImplementationStartDate.Value.Date)
                ModelState.AddModelError(nameof(vm.ImplementationEndDate), "Implementation end date can't be before the start date.");

            if (vm.ImplementationStartDate.HasValue && vm.GoLiveDate.HasValue
                && vm.GoLiveDate.Value.Date < vm.ImplementationStartDate.Value.Date)
                ModelState.AddModelError(nameof(vm.GoLiveDate), "Go-live date can't be before the implementation start date.");

            var hasImage = vm.AgreementContent?.Contains("<img", StringComparison.OrdinalIgnoreCase) == true;
            if (!hasImage && string.IsNullOrWhiteSpace(HtmlText.ToPlainText(vm.AgreementContent)))
                ModelState.AddModelError(nameof(vm.AgreementContent), "Agreement content is required.");

            vm.SignatoryUserIds = (vm.SignatoryUserIds ?? new()).Distinct().ToList();
            if (vm.SignatoryUserIds.Count > ClientScopeOfWork.MaxSignatories)
                ModelState.AddModelError(nameof(vm.SignatoryUserIds), $"Select at most {ClientScopeOfWork.MaxSignatories} signatories.");
            else if (vm.SignatoryUserIds.Count > 0)
            {
                var allowed = (await _userRepo.GetSignatoryUsersAsync()).Select(u => u.Id).ToHashSet();
                if (vm.SignatoryUserIds.Any(uid => !allowed.Contains(uid)))
                    ModelState.AddModelError(nameof(vm.SignatoryUserIds), "Only active core members with a digital signature can be signatories.");
            }

            foreach (var (file, field, label) in new[]
                     {
                         (vm.HeaderImageFile, nameof(vm.HeaderImageFile), "Header"),
                         (vm.FooterImageFile, nameof(vm.FooterImageFile), "Footer")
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
