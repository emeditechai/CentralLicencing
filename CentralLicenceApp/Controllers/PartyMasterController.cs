using System.Linq;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    [Authorize(Roles = "Administrator")]
    public class PartyMasterController : Controller
    {
        private readonly IPartyMasterRepository _repo;

        public PartyMasterController(IPartyMasterRepository repo)
        {
            _repo = repo;
        }

        public async Task<IActionResult> Index()
        {
            var parties = await _repo.GetAllAsync();
            return View(parties.ToList());
        }

        public async Task<IActionResult> Details(int id)
        {
            var party = await _repo.GetByIdAsync(id);
            if (party == null) return NotFound();
            return View(party);
        }

        // GET /PartyMaster/Create[?enquiryClientId=5]
        // A party is always created from an Enquiry Client (copy-from); ?enquiryClientId pre-fills the form.
        public async Task<IActionResult> Create(int? enquiryClientId)
        {
            var vm = new PartyMasterFormViewModel();
            if (enquiryClientId.HasValue)
            {
                var src = await _repo.GetEnquiryClientAsync(enquiryClientId.Value);
                if (src == null) TempData["Error"] = "That enquiry client was not found.";
                else if (src.UsedByPartyId.HasValue) TempData["Error"] = $"{src.CompanyName} is already used by party \"{src.UsedByPartyName}\". One enquiry client can have only one party.";
                else if (!src.IsActive) TempData["Error"] = $"{src.CompanyName} is inactive. Activate it in Enquiry Clients first.";
                else
                {
                    vm.EnquiryClientId = src.Id;
                    vm.PartyName       = src.CompanyName;
                    vm.ContactPerson   = src.ContactName;
                    vm.Mobile          = src.ContactMobile;
                    vm.Email           = src.ContactEmail;
                    vm.GSTINNo         = src.GSTIN;
                    vm.Address         = src.FullAddress;
                    // PAN is characters 3–12 of a GSTIN
                    if (!string.IsNullOrWhiteSpace(src.GSTIN) && src.GSTIN.Trim().Length == 15) vm.PANNo = src.GSTIN.Trim().Substring(2, 10).ToUpperInvariant();
                }
            }
            await LoadSourcesAsync();
            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(PartyMasterFormViewModel vm)
        {
            // Rule: every new party comes from an Enquiry Client, and an enquiry client has only one party (1:1).
            if (!vm.EnquiryClientId.HasValue)
                ModelState.AddModelError(nameof(vm.EnquiryClientId), "Choose the Enquiry Client this party is created from. Parties can't be created on their own.");
            else
            {
                var src = await _repo.GetEnquiryClientAsync(vm.EnquiryClientId.Value);
                if (src == null)
                    ModelState.AddModelError(nameof(vm.EnquiryClientId), "The selected enquiry client was not found.");
                else if (src.UsedByPartyId.HasValue)
                    ModelState.AddModelError(nameof(vm.EnquiryClientId), $"{src.CompanyName} is already used by party \"{src.UsedByPartyName}\". One enquiry client can have only one party.");
                else if (!src.IsActive)
                    ModelState.AddModelError(nameof(vm.EnquiryClientId), $"{src.CompanyName} is inactive. Activate it in Enquiry Clients first.");
            }
            if (!ModelState.IsValid) { await LoadSourcesAsync(); return View(vm); }

            var party = new PartyMaster
            {
                EnquiryClientId = vm.EnquiryClientId,
                PartyName     = vm.PartyName.Trim(),
                ContactPerson = vm.ContactPerson?.Trim(),
                Mobile        = vm.Mobile?.Trim(),
                Email         = vm.Email?.Trim(),
                Address       = vm.Address?.Trim(),
                GSTINNo       = vm.GSTINNo?.Trim().ToUpperInvariant(),
                PANNo         = vm.PANNo?.Trim().ToUpperInvariant(),
                IsActive      = vm.IsActive
            };

            try
            {
                await _repo.CreateAsync(party);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
            {
                // Unique index UX_PartyMaster_EnquiryClientId: someone created a party from this client at the same moment.
                ModelState.AddModelError(nameof(vm.EnquiryClientId), "This enquiry client was just used for another party. One enquiry client can have only one party.");
                await LoadSourcesAsync();
                return View(vm);
            }
            TempData["Success"] = $"Party <strong>{System.Net.WebUtility.HtmlEncode(party.PartyName)}</strong> created from the enquiry client.";
            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Edit(int id)
        {
            var party = await _repo.GetByIdAsync(id);
            if (party == null) return NotFound();

            var vm = new PartyMasterFormViewModel
            {
                Id            = party.Id,
                PartyName     = party.PartyName,
                ContactPerson = party.ContactPerson,
                Mobile        = party.Mobile,
                Email         = party.Email,
                Address       = party.Address,
                GSTINNo       = party.GSTINNo,
                PANNo         = party.PANNo,
                IsActive      = party.IsActive,
                EnquiryClientId = party.EnquiryClientId
            };
            ViewBag.EnquiryClientName = party.EnquiryClientName;
            ViewBag.EnquiryClientCode = party.EnquiryClientCode;
            if (!party.EnquiryClientId.HasValue) await LoadSourcesAsync();   // older party: offer linking

            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, PartyMasterFormViewModel vm)
        {
            if (id != vm.Id) return BadRequest();
            if (!ModelState.IsValid) return View(vm);

            var party = new PartyMaster
            {
                Id            = vm.Id,
                PartyName     = vm.PartyName.Trim(),
                ContactPerson = vm.ContactPerson?.Trim(),
                Mobile        = vm.Mobile?.Trim(),
                Email         = vm.Email?.Trim(),
                Address       = vm.Address?.Trim(),
                GSTINNo       = vm.GSTINNo?.Trim().ToUpperInvariant(),
                PANNo         = vm.PANNo?.Trim().ToUpperInvariant(),
                IsActive      = vm.IsActive
            };

            await _repo.UpdateAsync(party);
            TempData["Success"] = "Party updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var validation = await _repo.ValidateDeleteAsync(id);
            if (!validation.CanDelete)
            {
                TempData["Error"] = validation.Reason;
                return RedirectToAction(nameof(Index));
            }

            var deleted = await _repo.DeleteAsync(id);
            TempData[deleted ? "Success" : "Error"] = deleted
                ? "Party deleted."
                : "Party not found.";
            return RedirectToAction(nameof(Index));
        }

        // POST /PartyMaster/LinkEnquiryClient/4  — link an older party to an enquiry client (1:1; details are not changed)
        [HttpPost, ValidateAntiForgeryToken]
        [CentralLicenceApp.Filters.RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> LinkEnquiryClient(int id, int? enquiryClientId)
        {
            var party = await _repo.GetByIdAsync(id);
            if (party == null) return NotFound();
            IActionResult Back() => RedirectToAction(nameof(Edit), new { id });

            if (party.EnquiryClientId.HasValue) { TempData["Error"] = "This party is already linked to an enquiry client; the link can't be changed."; return Back(); }
            if (!enquiryClientId.HasValue) { TempData["Error"] = "Choose the enquiry client to link."; return Back(); }

            var src = await _repo.GetEnquiryClientAsync(enquiryClientId.Value);
            if (src == null) { TempData["Error"] = "The selected enquiry client was not found."; return Back(); }
            if (src.UsedByPartyId.HasValue) { TempData["Error"] = $"{src.CompanyName} is already used by party \"{src.UsedByPartyName}\". One enquiry client can have only one party."; return Back(); }
            if (!src.IsActive) { TempData["Error"] = $"{src.CompanyName} is inactive. Activate it in Enquiry Clients first."; return Back(); }

            try
            {
                if (!await _repo.LinkEnquiryClientAsync(id, src.Id))
                { TempData["Error"] = "This party was linked by someone else just now."; return Back(); }
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
            {
                TempData["Error"] = "This enquiry client was just used for another party. One enquiry client can have only one party.";
                return Back();
            }
            TempData["Success"] = $"Party linked to enquiry client <strong>{System.Net.WebUtility.HtmlEncode(src.CompanyName)}</strong>. Party details were not changed.";
            return Back();
        }

        private async Task LoadSourcesAsync() =>
            ViewBag.EnquiryClients = await _repo.GetAvailableEnquiryClientsAsync();
    }
}
