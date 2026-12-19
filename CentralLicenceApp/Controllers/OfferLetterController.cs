using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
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
    /// Business Unit › Offer &amp; Appointment Letters: write from a template, send for e-signature, track the candidate's reply
    /// and convert an accepted offer to an appointment letter. Role access comes from the dynamic permission system.
    /// </summary>
    [Authorize]
    public class OfferLetterController : Controller
    {
        private readonly IOfferLetterRepository _repo;
        private readonly IOfferLetterShareService _service;
        private readonly IUserRepository _users;
        private readonly UploadedImageStore _images;

        public OfferLetterController(IOfferLetterRepository repo, IOfferLetterShareService service, IUserRepository users, IWebHostEnvironment env)
        {
            _repo = repo;
            _service = service;
            _users = users;
            _images = new UploadedImageStore(env, "offer-letters", ".jpg", ".jpeg", ".png");
        }

        private int? CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        private static string Enc(string? s) => WebUtility.HtmlEncode(s ?? "");
        private static bool IsEmail(string? s) => !string.IsNullOrWhiteSpace(s) && new EmailAddressAttribute().IsValid(s);
        private static bool IsMobile(string? s) => (s ?? "").Count(char.IsAsciiDigit) is >= 10 and <= 15;

        // ── Letters ────────────────────────────────────────────────────────

        public async Task<IActionResult> Index(string? search, string? type)
        {
            type = LetterTypes.IsValid(type) ? type : null;
            ViewBag.Search = search;
            ViewBag.Type = type;
            var list = await _repo.GetLettersAsync(search, type);
            ViewBag.Latest = await _repo.GetLatestSharesAsync(list.Select(l => l.Id));
            return View(list);
        }

        // GET /OfferLetter/Create?type=Offer|Appointment[&templateId=][&sourceId=]   (sourceId = accepted offer to convert)
        public async Task<IActionResult> Create(string? type, int? templateId, int? sourceId)
        {
            var vm = new OfferLetterFormViewModel { LetterType = LetterTypes.IsValid(type) ? type! : LetterTypes.Offer, LetterDate = DateTime.Today };
            if (sourceId.HasValue)
            {
                var (offer, error) = await GetConvertibleOfferAsync(sourceId.Value);
                if (offer == null) { TempData["Error"] = error; return RedirectToAction(nameof(Index)); }
                vm.LetterType = LetterTypes.Appointment;
                vm.SourceLetterId = offer.Id;
                vm.CandidateName = offer.CandidateName;
                vm.CandidateAddress = offer.CandidateAddress;
                vm.CandidateEmail = offer.CandidateEmail;
                vm.CandidateMobile = offer.CandidateMobile;
                vm.Position = offer.Position;
                vm.JoiningDate = offer.JoiningDate;
                vm.FieldValuesJson = offer.FieldValuesJson;   // same field names fill themselves in
                FillContent(vm, offer, withText: false);
            }
            if (templateId.HasValue && await _repo.GetTemplateAsync(templateId.Value) is { } t && t.LetterType == vm.LetterType)
            {
                vm.TemplateId = t.Id;
                var (head, foot) = (vm.HeaderImagePath, vm.FooterImagePath);
                FillContent(vm, t, withText: true);
                vm.HeaderImagePath ??= head;
                vm.FooterImagePath ??= foot;
            }
            return await FormAsync(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Create(OfferLetterFormViewModel vm)
        {
            vm.Id = 0; vm.IsTemplate = false;
            if (!LetterTypes.IsValid(vm.LetterType)) return BadRequest();
            if (vm.SourceLetterId.HasValue)
            {
                var (offer, error) = await GetConvertibleOfferAsync(vm.SourceLetterId.Value);
                if (offer == null) { TempData["Error"] = error; return RedirectToAction(nameof(Index)); }
                vm.LetterType = LetterTypes.Appointment;
            }
            var (header, footer) = await CurrentImagesAsync(vm);
            (vm.HeaderImagePath, vm.FooterImagePath) = (header, footer);
            if (!await ValidateAsync(vm)) return await FormAsync(vm);

            var letter = new OfferLetter { CreatedBy = CurrentUserId, SourceLetterId = vm.SourceLetterId };
            Apply(vm, letter);
            letter.HeaderImagePath = await NewImageAsync(vm.HeaderImageFile, vm.RemoveHeaderImage, header);
            letter.FooterImagePath = await NewImageAsync(vm.FooterImageFile, vm.RemoveFooterImage, footer);
            var id = vm.SourceLetterId.HasValue ? await _repo.TryCreateFromOfferAsync(letter) : await _repo.CreateLetterAsync(letter);
            if (id == null)
            {
                _images.Delete(letter.HeaderImagePath); _images.Delete(letter.FooterImagePath);
                TempData["Error"] = "This offer has already been converted to an appointment letter.";
                return RedirectToAction(nameof(Index));
            }
            TempData["Success"] = $"{letter.TypeLabel} for <strong>{Enc(letter.CandidateName)}</strong> saved. Check the preview, then send it for signature.";
            return RedirectToAction(nameof(Links), new { id });
        }

        public async Task<IActionResult> Edit(int id)
        {
            var letter = await _repo.GetLetterAsync(id);
            if (letter == null) return NotFound();
            var latest = (await _repo.GetSharesAsync(id)).FirstOrDefault();
            if (latest?.IsSigned == true) { TempData["Error"] = "A signed letter can't be changed."; return RedirectToAction(nameof(Links), new { id }); }
            ViewBag.Latest = latest;
            var vm = new OfferLetterFormViewModel
            {
                Id = id, LetterType = letter.LetterType, SourceLetterId = letter.SourceLetterId, TemplateId = letter.TemplateId,
                CandidateName = letter.CandidateName, CandidateAddress = letter.CandidateAddress, CandidateEmail = letter.CandidateEmail,
                CandidateMobile = letter.CandidateMobile, Position = letter.Position, LetterDate = letter.LetterDate,
                JoiningDate = letter.JoiningDate, FieldValuesJson = letter.FieldValuesJson
            };
            FillContent(vm, letter, withText: true);
            return await FormAsync(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Edit(int id, OfferLetterFormViewModel vm)
        {
            var existing = await _repo.GetLetterAsync(id);
            if (existing == null || id != vm.Id) return NotFound();
            var shares = await _repo.GetSharesAsync(id);
            vm.IsTemplate = false;
            vm.LetterType = existing.LetterType;
            vm.SourceLetterId = existing.SourceLetterId;
            vm.TemplateId = existing.TemplateId;
            (vm.HeaderImagePath, vm.FooterImagePath) = (existing.HeaderImagePath, existing.FooterImagePath);
            if (!await ValidateAsync(vm)) { ViewBag.Latest = shares.FirstOrDefault(); return await FormAsync(vm); }

            var (oldHeader, oldFooter) = (existing.HeaderImagePath, existing.FooterImagePath);
            Apply(vm, existing);
            existing.UpdatedBy = CurrentUserId;
            existing.HeaderImagePath = await _images.SaveAsync(vm.HeaderImageFile) ?? (vm.RemoveHeaderImage ? null : oldHeader);
            existing.FooterImagePath = await _images.SaveAsync(vm.FooterImageFile) ?? (vm.RemoveFooterImage ? null : oldFooter);
            if (!await _repo.UpdateLetterAsync(existing))
            {
                if (existing.HeaderImagePath != oldHeader) _images.Delete(existing.HeaderImagePath);
                if (existing.FooterImagePath != oldFooter) _images.Delete(existing.FooterImagePath);
                TempData["Error"] = "The candidate has just signed this letter, so it can't be changed.";
                return RedirectToAction(nameof(Links), new { id });
            }
            // Letters already sent still show the old pictures: only remove them when nothing was sent.
            if (shares.Count == 0)
            {
                if (existing.HeaderImagePath != oldHeader) _images.Delete(oldHeader);
                if (existing.FooterImagePath != oldFooter) _images.Delete(oldFooter);
            }
            TempData["Success"] = shares.FirstOrDefault() switch
            {
                { IsOpen: true } => "Letter updated. The candidate's link still shows the version you sent: send it again to replace it.",
                { IsRevisionRequested: true } => "Letter updated. Now send the revised version to the candidate.",
                _ => "Letter updated."
            };
            return RedirectToAction(nameof(Links), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var letter = await _repo.GetLetterAsync(id);
            if (letter != null && await _repo.DeleteLetterAsync(id))
            {
                _images.Delete(letter.HeaderImagePath);
                _images.Delete(letter.FooterImagePath);
                TempData["Success"] = "Letter deleted.";
            }
            else TempData["Error"] = letter == null ? "Letter not found." : "This letter has been sent to the candidate, so it is kept as a record and can't be deleted.";
            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Print(int id, bool autoprint = false)
        {
            var letter = await _repo.GetLetterAsync(id);
            if (letter == null) return NotFound();
            var (doc, missing) = await _service.BuildDocumentAsync(letter);
            return View(new OfferLetterViewModel { Doc = doc, MissingFields = missing, AutoPrint = autoprint, BackUrl = Url.Action(nameof(Links), new { id }) });
        }

        // POST /OfferLetter/PreviewLetter — the A4 page from what is on the form, without saving
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> PreviewLetter(OfferLetterFormViewModel vm)
        {
            var letter = new OfferLetter { CreatedAt = DateTime.Now };
            if (!vm.IsTemplate && vm.Id > 0 && await _repo.GetLetterAsync(vm.Id) is { } saved) letter = saved;
            else if (vm.SourceLetterId.HasValue && await _repo.GetLetterAsync(vm.SourceLetterId.Value) is { } offer)
            {
                letter.SourceLetterId = offer.Id; letter.SourceCreatedAt = offer.CreatedAt; letter.SourceLetterDate = offer.LetterDate;
                letter.SourceSignedAt = (await _repo.GetSharesAsync(offer.Id)).FirstOrDefault(s => s.IsSigned)?.SignedAt;
            }
            var (header, footer) = await CurrentImagesAsync(vm);
            Apply(vm, letter);
            letter.HeaderImagePath = vm.RemoveHeaderImage ? null : header;
            letter.FooterImagePath = vm.RemoveFooterImage ? null : footer;
            var (doc, missing) = await _service.BuildDocumentAsync(letter);
            return View("Print", new OfferLetterViewModel { Doc = doc, MissingFields = missing, HideToolbar = true });
        }

        // ── Sending and signed copies ──────────────────────────────────────

        // GET /OfferLetter/Links/5 — send for signature, links sent and the candidate's response
        public async Task<IActionResult> Links(int id)
        {
            var letter = await _repo.GetLetterAsync(id);
            if (letter == null) return NotFound();
            ViewBag.Shares = await _repo.GetSharesAsync(id);
            ViewBag.Missing = (await _service.BuildDocumentAsync(letter)).Missing;
            return View(letter);
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> SendToCandidate(int id, string? email, string? mobile, bool viaEmail, bool viaWhatsApp)
        {
            var letter = await _repo.GetLetterAsync(id);
            if (letter == null) return NotFound();
            email = email?.Trim(); mobile = mobile?.Trim();
            var (doc, missing) = await _service.BuildDocumentAsync(letter);
            string? error = null;
            if (!viaEmail && !viaWhatsApp) error = "Choose email, WhatsApp or both.";
            else if (viaEmail && !IsEmail(email)) error = "Enter a valid email address.";
            else if (viaWhatsApp && !IsMobile(mobile)) error = "Enter a valid WhatsApp number (10 digits, or the full international number).";
            else if (missing.Count > 0) error = "Fill in these fields before sending: " + Enc(string.Join(", ", missing)) + ".";
            else if (doc.Signatories.Count == 0) error = "Choose an authorised signatory before sending.";
            if (error != null) { TempData["Error"] = error; return RedirectToAction(nameof(Links), new { id }); }

            // The one-time code goes to every contact on the link: keep both only when valid.
            if (!IsEmail(email)) email = null;
            if (!IsMobile(mobile)) mobile = null;
            var result = await _service.SendLinkAsync(letter, doc, letter.CandidateName, email, mobile, viaEmail, viaWhatsApp,
                $"{Request.Scheme}://{Request.Host}{Request.PathBase}", CurrentUserId, User.Identity?.Name);
            if (result == null) { TempData["Error"] = "This letter is already signed."; return RedirectToAction(nameof(Links), new { id }); }

            var parts = new List<string>();
            if (result.EmailQueued) parts.Add($"email to <strong>{Enc(email)}</strong> is being delivered");
            if (viaWhatsApp) parts.Add(result.WhatsAppSent ? $"WhatsApp sent to <strong>{Enc(mobile)}</strong>" : $"WhatsApp failed ({Enc(result.WhatsAppError)})");
            TempData[result.EmailQueued || result.WhatsAppSent ? "Success" : "Error"] = "Secure link created: " + string.Join("; ", parts) + ". Any earlier unsigned link no longer works.";
            return RedirectToAction(nameof(Links), new { id });
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> CancelLink(int shareId)
        {
            var share = await _repo.GetShareAsync(shareId);
            if (share == null) return NotFound();
            if (await _repo.RevokeAsync(shareId, CurrentUserId)) TempData["Success"] = "Link cancelled. The candidate can no longer open it.";
            else TempData["Error"] = share.IsSigned ? "A signed letter can't be cancelled." : "This link is no longer active.";
            return RedirectToAction(nameof(Links), new { id = share.OfferLetterId });
        }

        // GET /OfferLetter/SentCopy?shareId=7 — the letter exactly as sent (with the signature once signed)
        public async Task<IActionResult> SentCopy(int shareId, bool autoprint = false)
        {
            var share = await _repo.GetShareAsync(shareId);
            if (share == null) return NotFound();
            return View("Print", new OfferLetterViewModel
            {
                Doc = share.GetDocument(), Share = share, CandidateSignatureDataUri = _service.SignatureDataUri(share.SignatureFile),
                AutoPrint = autoprint, BackUrl = Url.Action(nameof(Links), new { id = share.OfferLetterId })
            });
        }

        public async Task<IActionResult> SignedPdf(int shareId)
        {
            var share = await _repo.GetShareAsync(shareId);
            var path = _service.SignedPdfPath(share?.SignedPdfFile);
            if (share == null || !share.IsSigned || path == null) return NotFound();
            return PhysicalFile(path, "application/pdf", OfferLetterPortalController.SafePdfName(share.GetDocument()));
        }

        // ── Templates ──────────────────────────────────────────────────────

        public async Task<IActionResult> Templates() => View(await _repo.GetTemplatesAsync());

        // GET /OfferLetter/TemplateData/5 — loads a template into the letter form
        public async Task<IActionResult> TemplateData(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t == null) return NotFound();
            return Json(new
            {
                t.Title, t.LetterContent, signatoryIds = t.GetSignatoryUserIds(), t.HeaderImagePath, t.FooterImagePath,
                t.HeaderWidthPct, t.HeaderHeightMm, t.HeaderStretch, t.FooterWidthPct, t.FooterHeightMm, t.FooterStretch, t.WatermarkText, t.WatermarkOpacity
            });
        }

        public Task<IActionResult> CreateTemplate(string? type) =>
            FormAsync(new OfferLetterFormViewModel { IsTemplate = true, LetterType = LetterTypes.IsValid(type) ? type! : LetterTypes.Offer });

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> CreateTemplate(OfferLetterFormViewModel vm)
        {
            vm.Id = 0; vm.IsTemplate = true; vm.HeaderImagePath = vm.FooterImagePath = null;
            if (!LetterTypes.IsValid(vm.LetterType)) return BadRequest();
            if (!await ValidateAsync(vm)) return await FormAsync(vm);
            var t = new OfferLetterTemplate { CreatedBy = CurrentUserId, TemplateName = vm.TemplateName!, IsActive = vm.IsActive };
            ApplyContent(vm, t);
            t.HeaderImagePath = await _images.SaveAsync(vm.HeaderImageFile);
            t.FooterImagePath = await _images.SaveAsync(vm.FooterImageFile);
            await _repo.CreateTemplateAsync(t);
            TempData["Success"] = $"Template <strong>{Enc(t.TemplateName)}</strong> created.";
            return RedirectToAction(nameof(Templates));
        }

        public async Task<IActionResult> EditTemplate(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t == null) return NotFound();
            var vm = new OfferLetterFormViewModel { Id = id, IsTemplate = true, LetterType = t.LetterType, TemplateName = t.TemplateName, IsActive = t.IsActive };
            FillContent(vm, t, withText: true);
            return await FormAsync(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> EditTemplate(int id, OfferLetterFormViewModel vm)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t == null || id != vm.Id) return NotFound();
            vm.IsTemplate = true; vm.LetterType = t.LetterType;
            (vm.HeaderImagePath, vm.FooterImagePath) = (t.HeaderImagePath, t.FooterImagePath);
            if (!await ValidateAsync(vm)) return await FormAsync(vm);
            ApplyContent(vm, t);
            t.TemplateName = vm.TemplateName!; t.IsActive = vm.IsActive; t.UpdatedBy = CurrentUserId;
            // Letters have their own copies of the pictures, so replacing these is safe.
            t.HeaderImagePath = await _images.ReplaceAsync(t.HeaderImagePath, vm.HeaderImageFile, vm.RemoveHeaderImage);
            t.FooterImagePath = await _images.ReplaceAsync(t.FooterImagePath, vm.FooterImageFile, vm.RemoveFooterImage);
            await _repo.UpdateTemplateAsync(t);
            TempData["Success"] = "Template updated. Letters already created are not changed.";
            return RedirectToAction(nameof(Templates));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteTemplate(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t != null && await _repo.DeleteTemplateAsync(id))
            {
                _images.Delete(t.HeaderImagePath);
                _images.Delete(t.FooterImagePath);
                TempData["Success"] = "Template deleted. Letters already created are not changed.";
            }
            else TempData["Error"] = "Template not found.";
            return RedirectToAction(nameof(Templates));
        }

        // ── helpers ────────────────────────────────────────────────────────

        private async Task<IActionResult> FormAsync(OfferLetterFormViewModel vm)
        {
            ViewBag.SignatoryUsers = (await _users.GetSignatoryUsersAsync()).ToList();
            ViewBag.Templates = vm.IsTemplate || !vm.IsNew ? new List<OfferLetterTemplate>()
                : (await _repo.GetTemplatesAsync()).Where(t => t.IsActive && t.LetterType == vm.LetterType).ToList();
            if (vm.SourceLetterId.HasValue) ViewBag.SourceOffer = await _repo.GetLetterAsync(vm.SourceLetterId.Value);
            return View("Form", vm);
        }

        /// <summary>An offer can be converted once, after the candidate has signed it.</summary>
        private async Task<(OfferLetter? Offer, string? Error)> GetConvertibleOfferAsync(int id)
        {
            var offer = await _repo.GetLetterAsync(id);
            if (offer == null || offer.LetterType != LetterTypes.Offer) return (null, "Offer letter not found.");
            if (offer.AppointmentLetterId.HasValue) return (null, "This offer has already been converted to an appointment letter.");
            if (!(await _repo.GetSharesAsync(id)).Any(s => s.IsSigned)) return (null, "The candidate must accept and sign the offer before it is converted to an appointment letter.");
            return (offer, null);
        }

        /// <summary>Pictures the form starts from: the saved record, or (new letter) the template's, else the offer's.</summary>
        private async Task<(string? Header, string? Footer)> CurrentImagesAsync(OfferLetterFormViewModel vm)
        {
            if (vm.Id > 0)
            {
                OfferLetterContentBase? saved = vm.IsTemplate ? await _repo.GetTemplateAsync(vm.Id) : await _repo.GetLetterAsync(vm.Id);
                return (saved?.HeaderImagePath, saved?.FooterImagePath);
            }
            if (vm.IsTemplate) return (null, null);
            var t = vm.TemplateId.HasValue ? await _repo.GetTemplateAsync(vm.TemplateId.Value) : null;
            var offer = vm.SourceLetterId.HasValue ? await _repo.GetLetterAsync(vm.SourceLetterId.Value) : null;
            return (t?.HeaderImagePath ?? offer?.HeaderImagePath, t?.FooterImagePath ?? offer?.FooterImagePath);
        }

        /// <summary>New letter: the uploaded picture, else its own copy of the starting one.</summary>
        private async Task<string?> NewImageAsync(IFormFile? file, bool remove, string? startPath) =>
            await _images.SaveAsync(file) ?? (remove ? null : await _images.CopyAsync(startPath));

        private static void FillContent(OfferLetterFormViewModel vm, OfferLetterContentBase c, bool withText)
        {
            if (withText) { vm.Title = c.Title; vm.LetterContent = c.LetterContent; }
            if (c.GetSignatoryUserIds() is { Count: > 0 } ids) vm.SignatoryUserIds = ids;
            vm.HeaderImagePath = c.HeaderImagePath; vm.FooterImagePath = c.FooterImagePath;
            vm.HeaderWidthPct = c.HeaderWidthPct ?? 100; vm.HeaderHeightMm = c.HeaderHeightMm; vm.HeaderStretch = c.HeaderStretch;
            vm.FooterWidthPct = c.FooterWidthPct ?? 100; vm.FooterHeightMm = c.FooterHeightMm; vm.FooterStretch = c.FooterStretch;
            vm.WatermarkText = c.WatermarkText; vm.WatermarkOpacity = c.WatermarkOpacity ?? Watermark.DefaultOpacity;
        }

        private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static void ApplyContent(OfferLetterFormViewModel vm, OfferLetterContentBase c)
        {
            c.LetterType = vm.LetterType;
            c.Title = vm.Title?.Trim() ?? "";
            c.LetterContent = vm.LetterContent?.Trim() ?? "";
            c.SignatoryIds = vm.SignatoryUserIds.Count == 0 ? null : string.Join(",", vm.SignatoryUserIds.Distinct().Take(OfferLetterContentBase.MaxSignatories));
            c.HeaderWidthPct = vm.HeaderWidthPct is null or 100 ? null : vm.HeaderWidthPct;
            c.HeaderHeightMm = vm.HeaderHeightMm; c.HeaderStretch = vm.HeaderHeightMm.HasValue && vm.HeaderStretch;
            c.FooterWidthPct = vm.FooterWidthPct is null or 100 ? null : vm.FooterWidthPct;
            c.FooterHeightMm = vm.FooterHeightMm; c.FooterStretch = vm.FooterHeightMm.HasValue && vm.FooterStretch;
            c.WatermarkText = NullIfBlank(vm.WatermarkText);
            c.WatermarkOpacity = c.WatermarkText == null ? null : vm.WatermarkOpacity;
        }

        private static void Apply(OfferLetterFormViewModel vm, OfferLetter l)
        {
            ApplyContent(vm, l);
            l.TemplateId = vm.TemplateId;
            l.CandidateName = vm.CandidateName?.Trim() ?? "";
            l.CandidateAddress = NullIfBlank(vm.CandidateAddress);
            l.CandidateEmail = NullIfBlank(vm.CandidateEmail);
            l.CandidateMobile = NullIfBlank(vm.CandidateMobile);
            l.Position = vm.Position?.Trim() ?? "";
            l.LetterDate = vm.LetterDate?.Date ?? DateTime.Today;
            l.JoiningDate = vm.JoiningDate?.Date;
            var values = OfferLetterMerge.ParseValues(vm.FieldValuesJson);
            l.FieldValuesJson = values.Count == 0 ? null : JsonSerializer.Serialize(values);
        }

        private async Task<bool> ValidateAsync(OfferLetterFormViewModel vm)
        {
            void Required(string? value, string field, string label, int max)
            {
                if (string.IsNullOrWhiteSpace(value)) ModelState.AddModelError(field, $"{label} is required.");
                else if (value.Trim().Length > max) ModelState.AddModelError(field, $"{label} can be at most {max} characters.");
            }
            Required(vm.Title, nameof(vm.Title), "Letter heading", 200);
            if (string.IsNullOrWhiteSpace(HtmlText.ToPlainText(vm.LetterContent))) ModelState.AddModelError(nameof(vm.LetterContent), "Write or paste the letter.");

            if (vm.IsTemplate)
            {
                vm.TemplateName = vm.TemplateName?.Trim();
                Required(vm.TemplateName, nameof(vm.TemplateName), "Template name", 150);
                if (!string.IsNullOrEmpty(vm.TemplateName) && await _repo.TemplateNameExistsAsync(vm.LetterType, vm.TemplateName, vm.Id))
                    ModelState.AddModelError(nameof(vm.TemplateName), "A template with this name already exists.");
            }
            else
            {
                Required(vm.CandidateName, nameof(vm.CandidateName), "Candidate name", 150);
                Required(vm.Position, nameof(vm.Position), "Position", 150);
                if (!vm.LetterDate.HasValue) ModelState.AddModelError(nameof(vm.LetterDate), "Letter date is required.");
                if (vm.IsAppointment && !vm.JoiningDate.HasValue) ModelState.AddModelError(nameof(vm.JoiningDate), "Joining date is required for an appointment letter.");
                if (vm.CandidateAddress?.Length > 500) ModelState.AddModelError(nameof(vm.CandidateAddress), "Address can be at most 500 characters.");
                if (!string.IsNullOrWhiteSpace(vm.CandidateEmail) && (!IsEmail(vm.CandidateEmail.Trim()) || vm.CandidateEmail.Length > 256)) ModelState.AddModelError(nameof(vm.CandidateEmail), "Enter a valid email address.");
                if (!string.IsNullOrWhiteSpace(vm.CandidateMobile) && (!IsMobile(vm.CandidateMobile) || vm.CandidateMobile.Trim().Length > 30)) ModelState.AddModelError(nameof(vm.CandidateMobile), "Enter a valid mobile number (10 digits, or the full international number).");
                if (vm.TemplateId.HasValue && vm.IsNew && (await _repo.GetTemplateAsync(vm.TemplateId.Value))?.LetterType != vm.LetterType)
                    ModelState.AddModelError(nameof(vm.TemplateId), "The selected template was not found.");
            }

            void Range(int? v, int min, int max, string field, string label) { if (v < min || v > max) ModelState.AddModelError(field, $"{label} must be {min}–{max}."); }
            Range(vm.HeaderWidthPct, ImageSize.MinWidthPct, ImageSize.MaxWidthPct, nameof(vm.HeaderWidthPct), "Header width (%)");
            Range(vm.FooterWidthPct, ImageSize.MinWidthPct, ImageSize.MaxWidthPct, nameof(vm.FooterWidthPct), "Footer width (%)");
            Range(vm.HeaderHeightMm, ImageSize.MinHeightMm, ImageSize.MaxHeaderHeightMm, nameof(vm.HeaderHeightMm), "Header height (mm)");
            Range(vm.FooterHeightMm, ImageSize.MinHeightMm, ImageSize.MaxFooterHeightMm, nameof(vm.FooterHeightMm), "Footer height (mm)");
            if (vm.WatermarkText?.Trim().Length > Watermark.MaxLength) ModelState.AddModelError(nameof(vm.WatermarkText), $"Watermark can be at most {Watermark.MaxLength} characters.");
            if (vm.HeaderImageFile?.Length > 0 && _images.Check(vm.HeaderImageFile) is { } he) ModelState.AddModelError(nameof(vm.HeaderImageFile), "Header: " + he);
            if (vm.FooterImageFile?.Length > 0 && _images.Check(vm.FooterImageFile) is { } fe) ModelState.AddModelError(nameof(vm.FooterImageFile), "Footer: " + fe);

            vm.SignatoryUserIds = (vm.SignatoryUserIds ?? new()).Distinct().ToList();
            if (vm.SignatoryUserIds.Count > OfferLetterContentBase.MaxSignatories)
                ModelState.AddModelError(nameof(vm.SignatoryUserIds), $"Select at most {OfferLetterContentBase.MaxSignatories} signatories.");
            else if (vm.SignatoryUserIds.Count > 0)
            {
                var allowed = (await _users.GetSignatoryUsersAsync()).Select(u => u.Id).ToHashSet();
                if (vm.SignatoryUserIds.Any(u => !allowed.Contains(u))) ModelState.AddModelError(nameof(vm.SignatoryUserIds), "Only active core members with a digital signature can be signatories.");
            }
            return ModelState.IsValid;
        }
    }
}
