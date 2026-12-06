using System;
using System.Collections.Generic;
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
        private readonly IQuotationRepository _quotationRepo;
        private readonly IAuthorizedSignatoryLetterRepository _letterRepo;

        public ClientScopeOfWorkController(IClientScopeOfWorkRepository repo, IPartyMasterRepository partyRepo,
                                           IUserRepository userRepo, IWebHostEnvironment env,
                                           IScopeOfWorkShareRepository shareRepo, IScopeOfWorkShareService shareService,
                                           IQuotationRepository quotationRepo, IAuthorizedSignatoryLetterRepository letterRepo)
        {
            _quotationRepo = quotationRepo;
            _letterRepo = letterRepo;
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
            var list = await _repo.GetAllAsync(search, partyId);
            // Each quotation has its own flow: summarise the latest link of every flow per agreement.
            ViewBag.LinkedQuotations = await _repo.GetLinkedQuotationsAsync(list.Select(s => s.Id));
            ViewBag.FlowsBySow = (await _shareRepo.GetLatestPerFlowAsync(list.Select(s => s.Id)))
                .GroupBy(s => s.ScopeOfWorkId).ToDictionary(g => g.Key, g => g.ToList());
            return View(list);
        }

        // GET /ClientScopeOfWork/Print/5  (A4 print preview; ?autoprint=true opens the print dialog)
        public async Task<IActionResult> Print(int id, bool autoprint = false)
        {
            var sow = await _repo.GetByIdAsync(id);
            if (sow == null) return NotFound();
            return View(new ScopeOfWorkDocumentModel { Sow = sow, AutoPrint = autoprint });
        }

        // GET /ClientScopeOfWork/Links/5[?quotationId=3]  (links sent to the client; one quotation's flow, or all flows)
        public async Task<IActionResult> Links(int id, int? quotationId)
        {
            var sow = await _repo.GetByIdAsync(id);
            if (sow == null) return NotFound();
            ViewBag.QuotationId = quotationId;
            if (quotationId.HasValue && await _quotationRepo.GetByIdAsync(quotationId.Value) is { } flowQ)
                ViewBag.QuotationLetterName = flowQ.AuthorizedSignatoryLetterId.HasValue ? flowQ.SignatoryLetterName : null;
            ViewBag.Shares = quotationId.HasValue
                ? await _shareRepo.GetForFlowAsync(id, quotationId)
                : await _shareRepo.GetForScopeOfWorkAsync(id);
            ViewBag.QuotationNo = quotationId.HasValue
                ? (await _shareRepo.GetForFlowAsync(id, quotationId)).FirstOrDefault()?.QuotationNo
                  ?? await _repo.GetQuotationNoAsync(quotationId.Value)
                : null;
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
                                                      bool viaEmail, bool viaWhatsApp, string? returnUrl,
                                                      bool includeQuotation = false, bool includeLetter = false)
        {
            IActionResult Back() => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Links), new { id, quotationId });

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
            // ── Optional merged documents (only from a quotation that uses this agreement) ──
            Quotation? mergeQuotation = null;
            LetterSnapshot? mergeLetter = null;
            if ((includeQuotation || includeLetter) && !quotationId.HasValue)
            { TempData["Error"] = "The quotation and letter can only be merged when sending from a quotation."; return Back(); }
            if (quotationId.HasValue && (includeQuotation || includeLetter))
            {
                var q = await _quotationRepo.GetByIdAsync(quotationId.Value);
                if (q == null || q.IsCancelled) { TempData["Error"] = "The quotation was not found or is cancelled."; return Back(); }
                if (includeQuotation) mergeQuotation = q;
                if (includeLetter)
                {
                    var letter = q.AuthorizedSignatoryLetterId.HasValue ? await _letterRepo.GetByIdAsync(q.AuthorizedSignatoryLetterId.Value) : null;
                    if (letter == null) { TempData["Error"] = "This quotation has no Authorized Signatory Letter bound, so it can't be merged."; return Back(); }
                    mergeLetter = new LetterSnapshot
                    {
                        Id = letter.Id,
                        LetterName = letter.LetterName,
                        LetterContent = letter.LetterContent,
                        Signatories = letter.Signatories
                            .Select(u => new UserMaster { Id = u.Id, FullName = u.FullName, Username = u.Username, DigitalSignaturePath = u.DigitalSignaturePath })
                            .ToList()
                    };
                }
            }

            var result = await _shareService.SendLinkAsync(sow, quotationId, recipientName, email, mobile, viaEmail, viaWhatsApp,
                baseUrl, CurrentUserId, User.Identity?.Name, mergeQuotation, mergeLetter);

            var parts = new System.Collections.Generic.List<string>();
            if (result.EmailQueued) parts.Add($"email to <strong>{System.Net.WebUtility.HtmlEncode(email)}</strong> is being delivered");
            if (viaWhatsApp) parts.Add(result.WhatsAppSent
                ? $"WhatsApp sent to <strong>{System.Net.WebUtility.HtmlEncode(mobile)}</strong>"
                : $"WhatsApp failed ({System.Net.WebUtility.HtmlEncode(result.WhatsAppError)})");
            var contents = string.Join(" + ", new[] { mergeQuotation != null ? "Quotation" : null, "Scope of Work", mergeLetter != null ? "Letter" : null }.Where(x => x != null));
            var msg = $"Secure link created ({contents}): " + string.Join("; ", parts) + ". Any earlier unsigned link for this quotation no longer works.";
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
            return RedirectToAction(nameof(Links), new { id = share.ScopeOfWorkId, quotationId = share.QuotationId });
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
                BackUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : Url.Action(nameof(Links), new { id = sow.Id, quotationId = share.QuotationId })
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
        public async Task<IActionResult> Create(int? partyId, int? quotationId, int? copyFromId)
        {
            var vm = new ClientScopeOfWorkFormViewModel { PartyId = partyId, UseTemplate = true };
            var template = SowTemplateData.CreateDefault();
            if (copyFromId.HasValue && await _repo.GetByIdAsync(copyFromId.Value) is { } src)
            {
                // Start from an existing agreement: text, signatories and header/footer; dates stay empty (project-specific).
                vm.CopyFromId        = src.Id;
                vm.AgreementName     = $"{src.AgreementName} (copy)";
                vm.AgreementContent  = src.AgreementContent;
                vm.SignatoryUserIds  = src.SignatoryUserIds;
                vm.HeaderImagePath   = src.HeaderImagePath;   // preview only; the file is duplicated on save
                vm.FooterImagePath   = src.FooterImagePath;
                vm.HeaderWidthPct    = src.HeaderWidthPct ?? 100;
                vm.HeaderHeightMm    = src.HeaderHeightMm;
                vm.HeaderStretch     = src.HeaderStretch;
                vm.FooterWidthPct    = src.FooterWidthPct ?? 100;
                vm.FooterHeightMm    = src.FooterHeightMm;
                vm.FooterStretch     = src.FooterStretch;
                vm.WatermarkText     = src.WatermarkText;
                vm.WatermarkOpacity  = src.WatermarkOpacity ?? Watermark.DefaultOpacity;
                vm.PartyId         ??= src.PartyId;
                vm.UseTemplate       = src.IsTemplateBased;
                if (SowTemplateData.FromJson(src.SowTemplateData) is { } srcData)
                {
                    // Project-specific values start empty again; the rest of the structure is reused.
                    srcData.DocumentId = null;
                    srcData.VersionHistory.Clear();     // a copy starts its own history at 0.1
                    srcData.Version = "0.1";
                    srcData.Status = "Draft";
                    srcData.DemoCrs.Clear();
                    srcData.CrLog.Clear();
                    template = srcData;
                    vm.AgreementContent = srcData.AdditionalTermsHtml;
                }
                ViewBag.CopiedFrom   = $"{src.AgreementName} – {src.PartyName}";
            }
            if (quotationId.HasValue && await _repo.GetQuotationForSowAsync(quotationId.Value) is { } q)
            {
                // New scope of work for a specific quotation: same client, linked automatically after saving.
                vm.PartyId = q.PartyId;
                vm.ForQuotationId = q.Id;
                ViewBag.ForQuotationNo = q.QuotationNo;
                if (!copyFromId.HasValue) await PrefillFromQuotationAsync(template, q.Id);
            }
            if (!copyFromId.HasValue && vm.PartyId is > 0 && await _partyRepo.GetByIdAsync(vm.PartyId.Value) is { } party)
                PrefillFromParty(template, party);
            vm.SowTemplateJson = template.ToJson();
            await LoadLookupsAsync(null);
            ViewBag.CopySources = await _repo.GetAllAsync(null, null);
            return View("Form", vm);
        }

        // POST /ClientScopeOfWork/Create
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Create(ClientScopeOfWorkFormViewModel vm)
        {
            vm.Id = 0;
            vm.HeaderImagePath = vm.FooterImagePath = null; // never trust posted paths
            if (!await ValidateAsync(vm, currentPartyId: null))
            {
                await LoadLookupsAsync(null);
                if (vm.ForQuotationId.HasValue) ViewBag.ForQuotationNo = await _repo.GetQuotationNoAsync(vm.ForQuotationId.Value);
                ViewBag.CopySources = await _repo.GetAllAsync(null, null);
                if (vm.CopyFromId.HasValue && await _repo.GetByIdAsync(vm.CopyFromId.Value) is { } copySrc)
                {
                    vm.HeaderImagePath = copySrc.HeaderImagePath; vm.FooterImagePath = copySrc.FooterImagePath;
                    ViewBag.CopiedFrom = $"{copySrc.AgreementName} – {copySrc.PartyName}";
                }
                return View("Form", vm);
            }

            var sow = ToEntity(vm);
            var templateData = await ApplyTemplateAsync(sow, vm, existing: null);
            sow.HeaderImagePath = await _images.SaveAsync(vm.HeaderImageFile);
            sow.FooterImagePath = await _images.SaveAsync(vm.FooterImageFile);
            if (vm.CopyFromId.HasValue && await _repo.GetByIdAsync(vm.CopyFromId.Value) is { } src)
            {
                // Copied header/footer (unless replaced or removed): duplicate the files, never share them.
                if (sow.HeaderImagePath == null && !vm.RemoveHeaderImage) sow.HeaderImagePath = await _images.CopyAsync(src.HeaderImagePath);
                if (sow.FooterImagePath == null && !vm.RemoveFooterImage) sow.FooterImagePath = await _images.CopyAsync(src.FooterImagePath);
            }
            sow.CreatedBy = CurrentUserId;
            var id = await _repo.CreateAsync(sow);
            if (templateData != null && string.IsNullOrWhiteSpace(templateData.DocumentId))
            {
                // The document ID uses the new record number, so fill it in now that it exists.
                templateData.DocumentId = SowTemplateRenderer.DefaultDocumentId(sow.PartyName ?? "", id, DateTime.Today);
                await _repo.UpdateGeneratedContentAsync(id, RenderTemplate(templateData, sow), templateData.ToJson());
            }

            if (vm.ForQuotationId.HasValue)
            {
                if (await _repo.LinkToQuotationIfFreeAsync(id, vm.ForQuotationId.Value, sow.PartyId))
                {
                    TempData["Success"] = $"Scope of work <strong>{System.Net.WebUtility.HtmlEncode(sow.AgreementName)}</strong> created and linked to this quotation.";
                    return Redirect(Url.Action("Details", "Quotation", new { id = vm.ForQuotationId.Value }) + "#scope-of-work");
                }
                TempData["Warning"] = $"Scope of work <strong>{System.Net.WebUtility.HtmlEncode(sow.AgreementName)}</strong> created, but it was not linked: the quotation already has a scope of work, is cancelled, or is for a different client.";
                return Redirect(Url.Action("Details", "Quotation", new { id = vm.ForQuotationId.Value }) + "#scope-of-work");
            }

            TempData["Success"] = $"Scope of work <strong>{System.Net.WebUtility.HtmlEncode(sow.AgreementName)}</strong> created.";
            return RedirectToAction(nameof(Index));
        }

        // GET /ClientScopeOfWork/Edit/5
        public async Task<IActionResult> Edit(int id)
        {
            var sow = await _repo.GetByIdAsync(id);
            if (sow == null) return NotFound();
            await LoadLookupsAsync(sow.PartyId);
            ViewBag.PendingRevisions = await PendingRevisionsAsync(id);
            var data = SowTemplateData.FromJson(sow.SowTemplateData);
            return View("Form", new ClientScopeOfWorkFormViewModel
            {
                UseTemplate             = data != null,
                SowTemplateJson         = (data ?? DefaultTemplateFor(sow)).ToJson(),
                Id                      = sow.Id,
                AgreementName           = sow.AgreementName,
                PartyId                 = sow.PartyId,
                ImplementationStartDate = sow.ImplementationStartDate,
                ImplementationEndDate   = sow.ImplementationEndDate,
                GoLiveDate              = sow.GoLiveDate,
                AgreementContent        = data != null ? data.AdditionalTermsHtml : sow.AgreementContent,
                IsActive                = sow.IsActive,
                SignatoryUserIds        = sow.SignatoryUserIds,
                HeaderImagePath         = sow.HeaderImagePath,
                FooterImagePath         = sow.FooterImagePath,
                HeaderWidthPct          = sow.HeaderWidthPct ?? 100,
                HeaderHeightMm          = sow.HeaderHeightMm,
                HeaderStretch           = sow.HeaderStretch,
                FooterWidthPct          = sow.FooterWidthPct ?? 100,
                FooterHeightMm          = sow.FooterHeightMm,
                FooterStretch           = sow.FooterStretch,
                WatermarkText           = sow.WatermarkText,
                WatermarkOpacity        = sow.WatermarkOpacity ?? Watermark.DefaultOpacity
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
                ViewBag.PendingRevisions = await PendingRevisionsAsync(id);
                return View("Form", vm);
            }

            var sow = ToEntity(vm);
            sow.Id = id;
            await ApplyTemplateAsync(sow, vm, existing);
            sow.HeaderImagePath = await _images.ReplaceAsync(existing.HeaderImagePath, vm.HeaderImageFile, vm.RemoveHeaderImage);
            sow.FooterImagePath = await _images.ReplaceAsync(existing.FooterImagePath, vm.FooterImageFile, vm.RemoveFooterImage);
            sow.UpdatedBy = CurrentUserId;
            await _repo.UpdateAsync(sow);

            var pending = await PendingRevisionsAsync(id);
            if (pending.Count > 0)
            {
                TempData["Success"] = "Scope of work updated. Now send the revised version to the client for acceptance and signature.";
                // One quotation waiting → go to its flow; several → show all flows.
                return RedirectToAction(nameof(Links), new { id, quotationId = pending.Count == 1 ? pending[0].QuotationId : null });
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

        // POST /ClientScopeOfWork/PreviewTemplate  (renders the template-based agreement body without saving)
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(2 * 1024 * 1024)]
        public async Task<IActionResult> PreviewTemplate(ClientScopeOfWorkFormViewModel vm)
        {
            var data = SowTemplateData.FromJson(vm.SowTemplateJson);
            if (data == null) return BadRequest(new { error = "The scope of work data could not be read." });
            data.AdditionalTermsHtml = NullIfBlank(vm.AgreementContent);
            var partyName = vm.PartyId is > 0 ? (await _partyRepo.GetByIdAsync(vm.PartyId.Value))?.PartyName : null;
            var sow = new ClientScopeOfWork
            {
                Id = vm.Id, PartyName = partyName ?? "[Client name]", AgreementName = vm.AgreementName ?? "", PartyId = vm.PartyId ?? 0,
                ImplementationStartDate = vm.ImplementationStartDate, ImplementationEndDate = vm.ImplementationEndDate, GoLiveDate = vm.GoLiveDate,
                SignatoryUserIds = (vm.SignatoryUserIds ?? new()).Distinct().ToList()
            };
            if (string.IsNullOrWhiteSpace(data.DocumentId) && vm.Id > 0)
                data.DocumentId = SowTemplateRenderer.DefaultDocumentId(sow.PartyName, vm.Id, DateTime.Today);
            // Show the version-history row this save would add, exactly as it will be recorded.
            var existing = vm.Id > 0 ? await _repo.GetByIdAsync(vm.Id) : null;
            await RecordVersionAsync(data, sow, vm, existing);
            return Content(RenderTemplate(data, sow), "text/html");
        }

        // ── helpers ────────────────────────────────────────────────────────

        private static string? NullIfBlank(string? html)
        {
            var hasImage = html?.Contains("<img", StringComparison.OrdinalIgnoreCase) == true;
            return !hasImage && string.IsNullOrWhiteSpace(HtmlText.ToPlainText(html)) ? null : html!.Trim();
        }

        private static string RenderTemplate(SowTemplateData data, ClientScopeOfWork sow) =>
            SowTemplateRenderer.Render(data, new SowRenderContext(
                sow.PartyName ?? "", sow.ImplementationStartDate, sow.ImplementationEndDate, sow.GoLiveDate, null));

        /// <summary>
        /// Template mode: stores the structured data and replaces AgreementContent with the generated document
        /// (the rich text box holds the optional additional terms). Free-text mode: clears the template data.
        /// </summary>
        private async Task<SowTemplateData?> ApplyTemplateAsync(ClientScopeOfWork sow, ClientScopeOfWorkFormViewModel vm, ClientScopeOfWork? existing)
        {
            if (!vm.UseTemplate) { sow.SowTemplateData = null; return null; }
            var data = SowTemplateData.FromJson(vm.SowTemplateJson)!;   // validated in ValidateAsync
            data.AdditionalTermsHtml = NullIfBlank(vm.AgreementContent);
            sow.PartyName = (await _partyRepo.GetByIdAsync(sow.PartyId))?.PartyName ?? "";
            if (existing != null && string.IsNullOrWhiteSpace(data.DocumentId))
                data.DocumentId = SowTemplateRenderer.DefaultDocumentId(sow.PartyName, existing.Id, DateTime.Today);
            await RecordVersionAsync(data, sow, vm, existing);
            sow.SowTemplateData = data.ToJson();
            sow.AgreementContent = RenderTemplate(data, sow);
            return data;
        }

        /// <summary>
        /// Version history is captured here, never taken from the form: the saved history plus a row for this save
        /// (when something changed), authored by the current user.
        /// </summary>
        private async Task RecordVersionAsync(SowTemplateData data, ClientScopeOfWork sow, ClientScopeOfWorkFormViewModel vm, ClientScopeOfWork? existing)
        {
            var previous = existing == null ? null : SowTemplateData.FromJson(existing.SowTemplateData);
            var me = CurrentUserId is int uid ? await _userRepo.GetByIdAsync(uid) : null;
            var author = me == null ? (User.Identity?.Name ?? "System") : (string.IsNullOrWhiteSpace(me.FullName) ? me.Username : me.FullName!.Trim());
            var detailsChanged = existing != null && (
                existing.AgreementName.Trim() != (sow.AgreementName ?? "").Trim() ||
                existing.PartyId != sow.PartyId ||
                existing.ImplementationStartDate?.Date != sow.ImplementationStartDate?.Date ||
                existing.ImplementationEndDate?.Date != sow.ImplementationEndDate?.Date ||
                existing.GoLiveDate?.Date != sow.GoLiveDate?.Date ||
                !existing.SignatoryUserIds.SequenceEqual(sow.SignatoryUserIds));
            SowVersioning.Record(data, previous, previous?.Status,
                new SowVersionContext(author, DateTime.Today, vm.VersionNote, IsNew: existing == null, DetailsChanged: detailsChanged));
        }

        /// <summary>Template for an existing free-text agreement that is switched to the template.</summary>
        private static SowTemplateData DefaultTemplateFor(ClientScopeOfWork sow)
        {
            var t = SowTemplateData.CreateDefault();
            t.ProjectName = sow.AgreementName;
            return t;
        }

        private static void PrefillFromParty(SowTemplateData t, PartyMaster party)
        {
            if (string.IsNullOrWhiteSpace(party.ContactPerson)) return;
            t.ClientSignName ??= party.ContactPerson;
            foreach (var a in t.Approvals.Where(a => a.Role == "Client POC" && string.IsNullOrWhiteSpace(a.Name)))
                a.Name = party.ContactPerson;
        }

        /// <summary>Fees (9.1) from the quotation lines: amount after discount, before GST.</summary>
        private async Task PrefillFromQuotationAsync(SowTemplateData t, int quotationId)
        {
            var q = await _quotationRepo.GetByIdAsync(quotationId);
            if (q == null || q.Lines.Count == 0) return;
            t.Fees = q.Lines.OrderBy(l => l.SNo).Select(l => new SowFee
            {
                Item     = string.IsNullOrWhiteSpace(l.PlanName) ? l.ItemDescription : $"{l.ItemDescription} – {l.PlanName}",
                Basis    = l.BillingFrequency ?? l.Type ?? "One-time",
                Quantity = l.Qty,
                Rate     = l.Qty > 0 ? Math.Round(l.Amount / l.Qty, 2) : l.Amount
            }).ToList();
            var gst = q.Lines.Select(l => l.GstPercent).Distinct().ToList();
            if (gst.Count == 1) t.GstPercent = gst[0];
        }

        /// <summary>For each quotation flow of the agreement, its latest link if the client sent it back for changes.</summary>
        private async Task<List<ScopeOfWorkShare>> PendingRevisionsAsync(int id) =>
            (await _shareRepo.GetForScopeOfWorkAsync(id))
                .GroupBy(s => s.QuotationId)
                .Select(g => g.First())               // newest first → latest of each flow
                .Where(s => s.IsRevisionRequested)
                .ToList();

        private static ClientScopeOfWork ToEntity(ClientScopeOfWorkFormViewModel vm) => new()
        {
            AgreementName           = vm.AgreementName.Trim(),
            PartyId                 = vm.PartyId!.Value,
            ImplementationStartDate = vm.ImplementationStartDate?.Date,
            ImplementationEndDate   = vm.ImplementationEndDate?.Date,
            GoLiveDate              = vm.GoLiveDate?.Date,
            AgreementContent        = vm.AgreementContent?.Trim() ?? "",
            IsActive                = vm.IsActive,
            SignatoryUserIds        = vm.SignatoryUserIds,
            HeaderWidthPct          = vm.HeaderWidthPct is null or 100 ? null : vm.HeaderWidthPct,
            HeaderHeightMm          = vm.HeaderHeightMm,
            HeaderStretch           = vm.HeaderHeightMm.HasValue && vm.HeaderStretch,
            FooterWidthPct          = vm.FooterWidthPct is null or 100 ? null : vm.FooterWidthPct,
            FooterHeightMm          = vm.FooterHeightMm,
            FooterStretch           = vm.FooterHeightMm.HasValue && vm.FooterStretch,
            WatermarkText           = string.IsNullOrWhiteSpace(vm.WatermarkText) ? null : vm.WatermarkText.Trim(),
            WatermarkOpacity        = string.IsNullOrWhiteSpace(vm.WatermarkText) ? null : vm.WatermarkOpacity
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
            // Suggestions for "Prepared by", authors, reviewers and approvers in the SOW template: active staff.
            ViewBag.SowPeople = (await _userRepo.GetAllAsync())
                .Where(u => u.IsActive && (u.IsEmployee || u.IsCoreMember))
                .Select(u => (Name: string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName!.Trim(), u.DesignationName))
                .DistinctBy(u => u.Name)
                .OrderBy(u => u.Name)
                .ToList();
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

            if (vm.UseTemplate)
            {
                var data = SowTemplateData.FromJson(vm.SowTemplateJson);
                if (data == null)
                    ModelState.AddModelError(nameof(vm.SowTemplateJson), "The scope of work sections could not be read. Reload the page and try again.");
                else
                {
                    if (!data.Products.Any(p => p.Selected))
                        ModelState.AddModelError(nameof(vm.SowTemplateJson), "Section 2: select at least one product in scope.");
                    if (!data.Services.Any(x => x.Included))
                        ModelState.AddModelError(nameof(vm.SowTemplateJson), "Section 3: include at least one service.");
                    if (data.PaymentMilestones.Count > 0 && data.PaymentMilestones.Sum(m => m.Percent ?? 0) != 100)
                        ModelState.AddModelError(nameof(vm.SowTemplateJson), $"Section 10.2: payment milestones must add up to 100% (now {data.PaymentMilestones.Sum(m => m.Percent ?? 0):0.##}%).");
                    if (data.Fees.Any(f => f.Quantity < 0 || f.Rate < 0) || data.GstPercent is < 0 or > 100)
                        ModelState.AddModelError(nameof(vm.SowTemplateJson), "Section 10.1: quantities, rates and GST can't be negative.");
                    // Re-show the cleaned data if the form comes back with errors.
                    vm.SowTemplateJson = data.ToJson();
                }
            }
            else
            {
                var hasImage = vm.AgreementContent?.Contains("<img", StringComparison.OrdinalIgnoreCase) == true;
                if (!hasImage && string.IsNullOrWhiteSpace(HtmlText.ToPlainText(vm.AgreementContent)))
                    ModelState.AddModelError(nameof(vm.AgreementContent), "Agreement content is required.");
            }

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
