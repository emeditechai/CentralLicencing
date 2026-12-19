using System;
using System.Collections.Generic;
using System.Linq;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Services
{
    /// <summary>One entry of a day, as the calculation needs it.</summary>
    public record SupportPayItem(int Id, DateTime StartAt, int Minutes, DateTime? ApprovedAt = null);

    public record SupportPayResult(int Id, decimal Amount, string Note);

    /// <summary>
    /// Works out what each visit / phone call is paid. Hourly pay counted per day is a pay for the whole day: the first entry gets
    /// the "first N hours" amount and later entries only what they add, so the entries of a day always add up to the day's pay.
    /// </summary>
    public static class SupportPayCalculator
    {
        public const string NotSetUp = "Pay is not set up for this date";

        /// <summary>Pay for this many minutes in total.</summary>
        public static decimal HourlyPay(SupportPayTerm term, int minutes)
        {
            if (minutes <= 0) return 0m;
            var baseMinutes = term.BaseMinutes;
            var pay = baseMinutes == 0 ? 0m
                : minutes < baseMinutes && term.ShortRule == SupportShortRule.Share ? term.BaseAmount * minutes / baseMinutes
                : term.BaseAmount;
            var extraHours = Math.Max(0, minutes - baseMinutes) / 60m;
            extraHours = term.ExtraRule switch
            {
                SupportExtraRule.Started => Math.Ceiling(extraHours),
                SupportExtraRule.Completed => Math.Floor(extraHours),
                _ => extraHours
            };
            return Math.Round(pay + extraHours * term.ExtraHourRate, 2, MidpointRounding.AwayFromZero);
        }

        /// <param name="term">The setup valid on that day, or null when there is none.</param>
        /// <param name="day">Every entry of one user, one type and one day that counts (not rejected, not deleted).</param>
        public static List<SupportPayResult> Calculate(SupportPayTerm? term, IEnumerable<SupportPayItem> day)
        {
            // Approved entries come first, in the order they were approved, so a new entry never changes an approved amount.
            var items = day.OrderBy(i => i.ApprovedAt == null).ThenBy(i => i.ApprovedAt).ThenBy(i => i.StartAt).ThenBy(i => i.Id).ToList();
            if (term == null) return items.Select(i => new SupportPayResult(i.Id, 0m, NotSetUp)).ToList();

            var one = term.CallType == SupportCallTypes.Phone ? "phone call" : "visit";
            if (term.PayBasis == SupportPayBasis.None) return items.Select(i => new SupportPayResult(i.Id, 0m, $"No pay for a {one}")).ToList();
            if (term.PayBasis == SupportPayBasis.PerCall) return items.Select(i => new SupportPayResult(i.Id, term.PerCallAmount, $"Fixed amount per {one}")).ToList();

            var results = new List<SupportPayResult>();
            var earlier = 0;   // minutes of the day already counted
            foreach (var item in items)
            {
                var before = term.HoursPer == SupportHoursPer.Day ? earlier : 0;
                results.Add(new SupportPayResult(item.Id, HourlyPay(term, before + item.Minutes) - HourlyPay(term, before), Note(term, before, item.Minutes)));
                earlier += item.Minutes;
            }
            return results;
        }

        private static string Note(SupportPayTerm term, int before, int minutes)
        {
            var baseMinutes = term.BaseMinutes;
            var inBase = Math.Max(0, Math.Min(before + minutes, baseMinutes) - before);
            var extra = minutes - inBase;
            var parts = new List<string>();
            if (inBase > 0)
            {
                var first = SupportText.Hours(baseMinutes);
                if (term.ShortRule == SupportShortRule.Share)
                    parts.Add($"{(inBase == baseMinutes ? $"First {first}" : $"{SupportText.Hours(inBase)} of the first {first}")}: {SupportText.Money(HourlyPay(term, before + inBase) - HourlyPay(term, before))}");
                else if (before > 0)
                    parts.Add($"{SupportText.Hours(inBase)} within the day's first {first}, already paid");
                else
                    parts.Add($"{(extra > 0 || minutes == baseMinutes ? "First" : "Up to")} {first}: {SupportText.Money(term.BaseAmount)}");
            }
            if (extra > 0)
            {
                var amount = SupportText.Money(HourlyPay(term, before + minutes) - HourlyPay(term, before + inBase));
                parts.Add(baseMinutes > 0 ? $"{SupportText.Hours(extra)} extra: {amount}" : $"{SupportText.Hours(extra)} at {SupportText.Money(term.ExtraHourRate)} an hour: {amount}");
            }
            return string.Join(" + ", parts);
        }
    }
}
