using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using CentralLicenceApp.Filters;
using CentralLicenceApp.Models;
using CentralLicenceApp.Models.ViewModels;
using CentralLicenceApp.Repositories;
using CentralLicenceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CentralLicenceApp.Controllers
{
    /// <summary>Business Unit › Support Calls &amp; Visits › Pay Setup: what each support user is paid for visits and for phone calls.</summary>
    [Authorize(Roles = SupportRoles.Managers)]
    public class SupportPayController : Controller
    {
        private readonly ISupportRepository _repo;
        public SupportPayController(ISupportRepository repo) => _repo = repo;

        private int CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        public async Task<IActionResult> Index()
        {
            ViewBag.Terms = (await _repo.GetTermsAsync()).ToLookup(t => (t.UserId, t.CallType));
            return View((await _repo.GetUsersAsync()).Where(u => u.CanLog).ToList());
        }

        public async Task<IActionResult> Edit(int id)
        {
            var user = await _repo.GetUserAsync(id);
            if (user == null) return NotFound();
            var terms = await _repo.GetTermsAsync(id);
            var vm = new SupportPayViewModel { User = user };
            foreach (var type in SupportCallTypes.All)
            {
                var own = terms.Where(t => t.CallType == type).ToList();
                var current = own.FirstOrDefault(t => t.EffectiveFrom <= DateTime.Today);
                var last = await _repo.GetLastApprovedDayAsync(id, type);
                // The first setup starts early enough to cover what is already logged; a change starts today.
                var from = own.Count == 0 ? await _repo.GetFirstUnpricedDayAsync(id, type) ?? DateTime.Today : DateTime.Today;
                if (from > DateTime.Today) from = DateTime.Today;
                if (last >= from) from = last.Value.AddDays(1);
                vm.Types.Add(new SupportPayTermViewModel
                {
                    CallType = type, Terms = own, Current = current, LastApprovedDay = last,
                    Form = Copy(current ?? own.LastOrDefault() ?? new SupportPayTerm { PayBasis = type == SupportCallTypes.Phone ? SupportPayBasis.PerCall : SupportPayBasis.Hourly }, id, type, from)
                });
            }
            return View(vm);
        }

        [HttpPost, ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(SupportPayForm f)
        {
            var errors = new List<string>();
            var term = Read(f, errors);
            if ((await _repo.GetUserAsync(f.UserId))?.CanLog != true) errors.Add("This user no longer has the Support role.");
            if (f.EffectiveFrom == null) errors.Add("Enter the date this pay starts from.");
            else if (f.EffectiveFrom < new DateTime(2020, 1, 1) || f.EffectiveFrom > DateTime.Today.AddYears(2)) errors.Add("Check the start date.");
            if (errors.Count == 0 && !ModelState.IsValid) errors.Add("Some values could not be read. Check the date and the amounts.");
            if (errors.Count == 0 && await _repo.SaveTermAsync(term, CurrentUserId) is { } error) errors.Add(error);
            if (errors.Count > 0) return UnprocessableEntity(new { errors });
            TempData["Success"] = $"{SupportCallTypes.Label(term.CallType)} pay saved from {term.EffectiveFrom:dd MMM yyyy}: {term.Summary}.";
            return Json(new { url = Url.Action(nameof(Edit), new { id = term.UserId }) });
        }

        [HttpPost, ValidateAntiForgeryToken, RequiresPermission(Permissions.Edit)]
        public async Task<IActionResult> DeleteTerm(int id, int userId)
        {
            if (await _repo.DeleteTermAsync(id, CurrentUserId) is { } error) TempData["Error"] = error;
            else TempData["Success"] = "Pay setup deleted.";
            return RedirectToAction(nameof(Edit), new { id = userId });
        }

        /// <summary>Worked examples for the values on the screen, from the same calculation the log uses.</summary>
        [HttpGet]
        public IActionResult Example(SupportPayForm f)
        {
            var errors = new List<string>();
            var term = Read(f, errors);
            if (errors.Count > 0 || term.PayBasis != SupportPayBasis.Hourly) return Json(new { summary = errors.Count > 0 ? "" : term.Summary, lines = Array.Empty<string>() });
            var b = term.BaseMinutes;
            var samples = b == 0 ? new[] { 60, 90, 180 } : new[] { b / 2, b, b + 60, b + 150 };
            var unit = term.HoursPer == SupportHoursPer.Day ? "in a day" : term.CallType == SupportCallTypes.Phone ? "on a call" : "on a visit";
            return Json(new
            {
                summary = term.Summary,
                lines = samples.Where(m => m > 0).Select(m => $"{SupportText.Hours(m)} {unit} = {SupportText.Money(SupportPayCalculator.HourlyPay(term, m))}")
            });
        }

        /// <summary>The setup on the form; values that don't belong to the chosen kind of pay are left out.</summary>
        private static SupportPayTerm Read(SupportPayForm f, List<string> errors)
        {
            var term = new SupportPayTerm { UserId = f.UserId, EffectiveFrom = (f.EffectiveFrom ?? DateTime.Today).Date };
            if (!SupportCallTypes.IsValid(f.CallType) || !SupportPayBasis.All.Contains(f.PayBasis)) { errors.Add("Choose how this is paid."); return term; }
            (term.CallType, term.PayBasis) = (f.CallType!, f.PayBasis!);
            var one = term.CallType == SupportCallTypes.Phone ? "call" : "visit";

            decimal Amount(decimal? value, string what)
            {
                if (value is < 0 or > 1000000) errors.Add($"Check the {what}.");
                return Math.Round(value ?? 0, 2);
            }

            if (term.PayBasis == SupportPayBasis.PerCall)
            {
                term.PerCallAmount = Amount(f.PerCallAmount, $"amount per {one}");
                if (term.PerCallAmount <= 0) errors.Add($"Enter the amount per {one}.");
            }
            else if (term.PayBasis == SupportPayBasis.Hourly)
            {
                term.BaseHours = Math.Round(f.BaseHours ?? 0, 2);
                term.BaseAmount = Amount(f.BaseAmount, "amount for the first hours");
                term.ExtraHourRate = Amount(f.ExtraHourRate, "extra hour rate");
                term.HoursPer = SupportHoursPer.All.Contains(f.HoursPer) ? f.HoursPer! : SupportHoursPer.Day;
                term.ShortRule = SupportShortRule.All.Contains(f.ShortRule) ? f.ShortRule! : SupportShortRule.Full;
                term.ExtraRule = SupportExtraRule.All.Contains(f.ExtraRule) ? f.ExtraRule! : SupportExtraRule.Minute;
                if (term.BaseHours is < 0 or > 24) errors.Add("The first hours must be between 0 and 24.");
                else if (term.BaseHours > 0 && term.BaseAmount <= 0) errors.Add("Enter the amount for the first hours.");
                else if (term.BaseHours == 0 && term.BaseAmount > 0) errors.Add("Enter how many hours the first amount covers.");
                else if (term.BaseHours == 0 && term.ExtraHourRate <= 0) errors.Add("Enter the hours and amounts.");
            }
            if (term.CallType == SupportCallTypes.Visit && f.TravelRatePerKm is > 0) term.TravelRatePerKm = Amount(f.TravelRatePerKm, "rate per km");
            else if (f.TravelRatePerKm is < 0) errors.Add("Check the rate per km.");
            return term;
        }

        private static SupportPayTerm Copy(SupportPayTerm t, int userId, string callType, DateTime from) => new()
        {
            UserId = userId, CallType = callType, EffectiveFrom = from, PayBasis = t.PayBasis, BaseHours = t.BaseHours, BaseAmount = t.BaseAmount, ExtraHourRate = t.ExtraHourRate,
            HoursPer = t.HoursPer, ShortRule = t.ShortRule, ExtraRule = t.ExtraRule, PerCallAmount = t.PerCallAmount, TravelRatePerKm = t.TravelRatePerKm
        };
    }
}
