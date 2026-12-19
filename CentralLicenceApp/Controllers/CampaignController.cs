using System;
using System.Collections.Generic;
using System.Linq;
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
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>
    /// Business Unit › Campaign: design templates (rich text + image) and send campaigns by Email, WhatsApp or both,
    /// now or at a scheduled time, to Enquiry Client contacts or Users. Sending happens in CampaignDispatcher.
    /// </summary>
    [Authorize(Roles = "Administrator")]
    public class CampaignController : Controller
    {
        private readonly ICampaignRepository _repo;
        private readonly ICampaignService _svc;
        private readonly UploadedImageStore _images;

        public CampaignController(ICampaignRepository repo, ICampaignService svc, IWebHostEnvironment env)
        {
            _repo = repo;
            _svc = svc;
            _images = new UploadedImageStore(env, "campaigns", ".jpg", ".jpeg", ".png");
        }

        private int? CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        // ── Campaigns ──────────────────────────────────────────────────────

        public async Task<IActionResult> Index() => View(await _repo.GetCampaignsAsync());

        public async Task<IActionResult> Details(int id)
        {
            var c = await _repo.GetCampaignAsync(id);
            if (c == null) return NotFound();
            ViewBag.Recipients = await _repo.GetRecipientsAsync(id);
            return View(c);
        }

        public async Task<IActionResult> Create(int? templateId)
        {
            var vm = new CampaignFormViewModel { TemplateId = templateId };
            if (templateId.HasValue && await _repo.GetTemplateAsync(templateId.Value) is { } t)
            {
                vm.Subject = t.Subject;
                vm.BodyHtml = t.BodyHtml;
                vm.BodyIsHtml = t.BodyIsHtml;
            }
            await LoadFormAsync(vm);
            return View(vm);
        }

        // POST /Campaign/StartWithContacts — opens New Campaign with saved contacts already chosen (from the Contacts page)
        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> StartWithContacts(List<int>? contactIds)
        {
            var ids = (contactIds ?? new()).Distinct().ToList();
            if (ids.Count == 0) { TempData["Warning"] = "Select at least one contact."; return RedirectToAction(nameof(Contacts)); }
            var vm = new CampaignFormViewModel
            {
                Audience = CampaignAudiences.ImportedContacts, SelectionMode = "Selected", SelectedIds = ids,
                Channel = CampaignChannels.WhatsApp
            };
            ModelState.Clear();
            await LoadFormAsync(vm);
            return View("Create", vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(8 * 1024 * 1024)]
        public async Task<IActionResult> Create(CampaignFormViewModel vm)
        {
            vm.Name = vm.Name?.Trim() ?? "";
            if (!CampaignChannels.All.Contains(vm.Channel)) ModelState.AddModelError(nameof(vm.Channel), "Choose Email, WhatsApp or both.");
            if (!CampaignAudiences.All.Contains(vm.Audience)) ModelState.AddModelError(nameof(vm.Audience), "Choose who should get the campaign.");
            var selected = vm.SelectionMode == "Selected";
            if (selected && (vm.SelectedIds == null || vm.SelectedIds.Count == 0))
                ModelState.AddModelError(nameof(vm.SelectedIds), "Choose at least one recipient, or select Everyone.");

            var template = vm.TemplateId.HasValue ? await _repo.GetTemplateAsync(vm.TemplateId.Value) : null;
            if (vm.TemplateId.HasValue && template == null) ModelState.AddModelError(nameof(vm.TemplateId), "The selected template was not found.");

            var hasImageSource = (vm.ImageFile?.Length > 0) || (vm.UseTemplateImage && !vm.RemoveImage && !string.IsNullOrEmpty(template?.ImagePath));
            if (string.IsNullOrWhiteSpace(HtmlText.ToPlainText(vm.BodyHtml)) && !hasImageSource)
                ModelState.AddModelError(nameof(vm.BodyHtml), "Write a message or add a picture.");
            if (vm.ImageFile?.Length > 0 && _images.Check(vm.ImageFile) is { } imgErr)
                ModelState.AddModelError(nameof(vm.ImageFile), "Picture: " + imgErr);

            if (vm.SendMode == "Schedule")
            {
                if (!vm.ScheduledAt.HasValue) ModelState.AddModelError(nameof(vm.ScheduledAt), "Choose the date and time to send.");
                else if (vm.ScheduledAt.Value < DateTime.Now.AddMinutes(1)) ModelState.AddModelError(nameof(vm.ScheduledAt), "The scheduled time must be in the future.");
                else if (vm.ScheduledAt.Value > DateTime.Now.AddYears(1)) ModelState.AddModelError(nameof(vm.ScheduledAt), "Schedule at most one year ahead.");
            }

            if (vm.SaveAsTemplate)
            {
                vm.NewTemplateName = vm.NewTemplateName?.Trim();
                if (string.IsNullOrEmpty(vm.NewTemplateName)) ModelState.AddModelError(nameof(vm.NewTemplateName), "Enter a name for the new template.");
                else if (vm.NewTemplateName.Length > 150) ModelState.AddModelError(nameof(vm.NewTemplateName), "Template name can be at most 150 characters.");
                else if (await _repo.TemplateNameExistsAsync(vm.NewTemplateName)) ModelState.AddModelError(nameof(vm.NewTemplateName), "A template with this name already exists.");
            }

            List<CampaignRecipient> recipients = new();
            if (ModelState.IsValid)
            {
                var built = await _svc.BuildRecipientsAsync(vm.Audience, vm.Channel, selected ? vm.SelectedIds : null);
                recipients = built.Recipients;
                if (built.Preview.WillReceive == 0)
                    ModelState.AddModelError("", "Nobody can receive this campaign on the chosen channel (no valid email / WhatsApp number, or everyone opted out).");
            }
            // The form posts in the background: errors go back as data, so the page (and the chosen picture) stays as it is.
            // Reloading the page would empty the picture box and the next attempt would go out without it.
            var inBackground = Request.Headers["X-Requested-With"] == "fetch";
            if (!ModelState.IsValid)
            {
                if (inBackground) return UnprocessableEntity(new { errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Distinct() });
                await LoadFormAsync(vm);
                return View(vm);
            }

            // Own copy of the picture (deleting/replacing a template never affects a sent campaign).
            string? imagePath = null;
            if (vm.ImageFile?.Length > 0) imagePath = await _images.SaveAsync(vm.ImageFile);
            else if (vm.UseTemplateImage && !vm.RemoveImage && template?.ImagePath != null) imagePath = await _images.CopyAsync(template.ImagePath);

            var body = (vm.BodyHtml ?? string.Empty).Trim();
            if (vm.SaveAsTemplate)
            {
                var newTemplateId = await _repo.CreateTemplateAsync(new CampaignTemplate
                {
                    Name = vm.NewTemplateName!, Subject = vm.Subject?.Trim(), BodyHtml = body, BodyIsHtml = vm.BodyIsHtml,
                    ImagePath = await _images.CopyAsync(imagePath), IsActive = true, CreatedBy = CurrentUserId
                });
                vm.TemplateId ??= newTemplateId;
            }

            var campaign = new Campaign
            {
                Name = vm.Name, TemplateId = vm.TemplateId, Subject = vm.Subject?.Trim(), BodyHtml = body, BodyIsHtml = vm.BodyIsHtml, ImagePath = imagePath,
                Channel = vm.Channel, Audience = vm.Audience, SelectionMode = selected ? "Selected" : "All",
                Status = vm.SendMode == "Schedule" ? CampaignStatuses.Scheduled : CampaignStatuses.Queued,
                ScheduledAt = vm.SendMode == "Schedule" ? vm.ScheduledAt : null,
                BaseUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}",
                CreatedBy = CurrentUserId, CreatedByName = User.Identity?.Name
            };
            var id = await _repo.CreateCampaignAsync(campaign, recipients);

            var willGet = recipients.Count(r => r.EmailStatus == DeliveryStatuses.Pending || r.WhatsAppStatus == DeliveryStatuses.Pending);
            TempData["Success"] = campaign.Status == CampaignStatuses.Scheduled
                ? $"Campaign <strong>{System.Net.WebUtility.HtmlEncode(campaign.Name)}</strong> scheduled for {campaign.ScheduledAt:dd MMM yyyy, hh:mm tt} — {willGet} recipient(s)."
                : $"Campaign <strong>{System.Net.WebUtility.HtmlEncode(campaign.Name)}</strong> is being sent to {willGet} recipient(s). This page updates as it goes.";
            if (inBackground) return Json(new { url = Url.Action(nameof(Details), new { id }) });
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST /Campaign/StopCampaign/5 — cancel a campaign that hasn't started sending
        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> StopCampaign(int id)
        {
            if (await _repo.CancelAsync(id, CurrentUserId))
                TempData["Success"] = "Campaign cancelled. Nothing will be sent.";
            else
                TempData["Error"] = "This campaign has already started sending (or is finished) and can't be cancelled.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // GET /Campaign/AudiencePreview — live count on the form (same rules as sending)
        public async Task<IActionResult> AudiencePreview(string audience, string channel, string mode, [FromQuery] List<int>? ids)
        {
            if (!CampaignAudiences.All.Contains(audience) || !CampaignChannels.All.Contains(channel)) return BadRequest();
            var (_, p) = await _svc.BuildRecipientsAsync(audience, channel, mode == "Selected" ? (ids ?? new()) : null);
            return Json(p);
        }

        // GET /Campaign/PickList?audience=Users
        public async Task<IActionResult> PickList(string audience)
        {
            if (!CampaignAudiences.All.Contains(audience)) return BadRequest();
            return Json(await _repo.GetPickListAsync(audience));
        }

        // GET /Campaign/TemplateData/5 — loads a template into the campaign form
        public async Task<IActionResult> TemplateData(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t == null) return NotFound();
            return Json(new { t.Id, t.Name, t.Subject, t.BodyHtml, t.BodyIsHtml, imageUrl = t.ImagePath });
        }

        // POST /Campaign/WhatsAppPreview — the message as WhatsApp will show it (same conversion as sending)
        [HttpPost, ValidateAntiForgeryToken]
        [RequiresPermission(Permissions.View)]
        public IActionResult WhatsAppPreview(string? html) =>
            Json(new { text = HtmlText.ToWhatsApp(html) });

        // ── Imported contacts (Excel / CSV) ────────────────────────────────

        // POST /Campaign/ImportContacts — returns the import summary as JSON (used from the campaign form)
        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> ImportContacts(Microsoft.AspNetCore.Http.IFormFile? file)
        {
            var result = new ContactImportResult();
            if (file == null || file.Length == 0) { result.FatalError = "Choose an Excel (.xlsx) or CSV file."; return Json(result); }
            if (file.Length > CampaignContactImporter.MaxBytes) { result.FatalError = "The file must be 5 MB or smaller."; return Json(result); }

            await using var stream = file.OpenReadStream();
            var (rows, errors, total) = CampaignContactImporter.Parse(stream, file.FileName, out var fatal);
            result.TotalRows = total;
            result.Errors = errors;
            if (fatal != null) { result.FatalError = fatal; return Json(result); }

            if (rows.Count > 0)
            {
                try
                {
                    var (ids, created, updated) = await _repo.UpsertContactsAsync(rows, CurrentUserId);
                    result.ImportedIds = ids; result.Created = created; result.Updated = updated;
                }
                catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
                {
                    // Unique mobile index: someone imported the same number at the same moment. Nothing was saved.
                    result.FatalError = "Another import saved some of these mobile numbers at the same moment. Please import the file again.";
                }
            }
            return Json(result);
        }

        // GET /Campaign/ContactTemplate — Excel template with the expected columns
        public IActionResult ContactTemplate() =>
            File(CampaignContactImporter.BuildTemplate(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Campaign_Contacts_Template.xlsx");

        // GET /Campaign/Contacts — all imported contacts
        public async Task<IActionResult> Contacts(string? search)
        {
            ViewBag.Search = search;
            return View(await _repo.GetContactsAsync(search));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveContact(int id)
        {
            if (await _repo.DeleteContactAsync(id)) TempData["Success"] = "Contact removed from the list.";
            else TempData["Error"] = "Contact not found.";
            return RedirectToAction(nameof(Contacts));
        }

        private async Task LoadFormAsync(CampaignFormViewModel vm)
        {
            ViewBag.Templates = await _repo.GetTemplatesAsync(activeOnly: true);
            ViewBag.Picks = await _repo.GetPickListAsync(vm.Audience);
        }

        // ── Templates ──────────────────────────────────────────────────────

        public async Task<IActionResult> Templates() => View(await _repo.GetTemplatesAsync());

        public IActionResult CreateTemplate() => View("TemplateForm", new CampaignTemplateFormViewModel());

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(8 * 1024 * 1024)]
        public async Task<IActionResult> CreateTemplate(CampaignTemplateFormViewModel vm)
        {
            vm.Id = 0; vm.ImagePath = null;
            if (!await ValidateTemplateAsync(vm)) return View("TemplateForm", vm);
            await _repo.CreateTemplateAsync(new CampaignTemplate
            {
                Name = vm.Name.Trim(), Subject = vm.Subject?.Trim(), BodyHtml = (vm.BodyHtml ?? "").Trim(), BodyIsHtml = vm.BodyIsHtml,
                ImagePath = await _images.SaveAsync(vm.ImageFile), IsActive = vm.IsActive, CreatedBy = CurrentUserId
            });
            TempData["Success"] = $"Template <strong>{System.Net.WebUtility.HtmlEncode(vm.Name.Trim())}</strong> created.";
            return RedirectToAction(nameof(Templates));
        }

        public async Task<IActionResult> EditTemplate(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t == null) return NotFound();
            return View("TemplateForm", new CampaignTemplateFormViewModel
            {
                Id = t.Id, Name = t.Name, Subject = t.Subject, BodyHtml = t.BodyHtml, BodyIsHtml = t.BodyIsHtml, ImagePath = t.ImagePath, IsActive = t.IsActive
            });
        }

        [HttpPost, ValidateAntiForgeryToken]
        [RequestSizeLimit(8 * 1024 * 1024)]
        public async Task<IActionResult> EditTemplate(int id, CampaignTemplateFormViewModel vm)
        {
            var existing = await _repo.GetTemplateAsync(id);
            if (existing == null || id != vm.Id) return NotFound();
            vm.ImagePath = existing.ImagePath;
            if (!await ValidateTemplateAsync(vm)) return View("TemplateForm", vm);
            await _repo.UpdateTemplateAsync(new CampaignTemplate
            {
                Id = id, Name = vm.Name.Trim(), Subject = vm.Subject?.Trim(), BodyHtml = (vm.BodyHtml ?? "").Trim(), BodyIsHtml = vm.BodyIsHtml,
                ImagePath = await _images.ReplaceAsync(existing.ImagePath, vm.ImageFile, vm.RemoveImage),
                IsActive = vm.IsActive, UpdatedBy = CurrentUserId
            });
            TempData["Success"] = "Template updated. Campaigns already sent keep their own copy.";
            return RedirectToAction(nameof(Templates));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteTemplate(int id)
        {
            var t = await _repo.GetTemplateAsync(id);
            if (t != null && await _repo.DeleteTemplateAsync(id))
            {
                _images.Delete(t.ImagePath);
                TempData["Success"] = "Template deleted. Campaigns already created keep their own copy.";
            }
            else TempData["Error"] = "Template not found.";
            return RedirectToAction(nameof(Templates));
        }

        private async Task<bool> ValidateTemplateAsync(CampaignTemplateFormViewModel vm)
        {
            if (!string.IsNullOrWhiteSpace(vm.Name) && await _repo.TemplateNameExistsAsync(vm.Name, vm.IsNew ? null : vm.Id))
                ModelState.AddModelError(nameof(vm.Name), "A template with this name already exists.");
            var willHaveImage = (vm.ImageFile?.Length > 0) || (!vm.RemoveImage && !string.IsNullOrEmpty(vm.ImagePath));
            if (string.IsNullOrWhiteSpace(HtmlText.ToPlainText(vm.BodyHtml)) && !willHaveImage)
                ModelState.AddModelError(nameof(vm.BodyHtml), "Write a message or add a picture.");
            if (vm.ImageFile?.Length > 0 && _images.Check(vm.ImageFile) is { } err)
                ModelState.AddModelError(nameof(vm.ImageFile), "Picture: " + err);
            return ModelState.IsValid;
        }
    }

    /// <summary>Public unsubscribe page for campaign emails / WhatsApp (signed link, no login).</summary>
    [AllowAnonymous]
    [SkipDynamicAuthorization]
    [Route("campaign/unsubscribe")]
    public class CampaignOptOutController : Controller
    {
        private readonly ICampaignService _svc;
        private readonly ICampaignRepository _repo;
        public CampaignOptOutController(ICampaignService svc, ICampaignRepository repo) { _svc = svc; _repo = repo; }

        [HttpGet("")]
        public IActionResult Index(string? t)
        {
            Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            var data = string.IsNullOrEmpty(t) ? null : _svc.ReadUnsubscribeToken(t);
            ViewBag.Token = t;
            ViewBag.Valid = data != null;
            ViewBag.Channel = data?.Channel;
            ViewBag.Address = data == null ? null : Mask(data.Value.Channel, data.Value.Address);
            return View("~/Views/Campaign/Unsubscribe.cshtml");
        }

        [HttpPost(""), ValidateAntiForgeryToken]
        public async Task<IActionResult> Confirm(string? t)
        {
            var data = string.IsNullOrEmpty(t) ? null : _svc.ReadUnsubscribeToken(t);
            if (data == null) return RedirectToAction(nameof(Index));
            await _repo.AddOptOutAsync(data.Value.Channel, data.Value.Address, data.Value.CampaignId);
            ViewBag.Done = true;
            ViewBag.Valid = true;
            ViewBag.Channel = data.Value.Channel;
            ViewBag.Address = Mask(data.Value.Channel, data.Value.Address);
            return View("~/Views/Campaign/Unsubscribe.cshtml");
        }

        private static string Mask(string channel, string address)
        {
            if (channel == "WhatsApp") return address.Length > 4 ? new string('•', address.Length - 4) + address[^4..] : address;
            var at = address.IndexOf('@');
            return at > 2 ? address[..2] + new string('•', at - 2) + address[at..] : address;
        }
    }
}
