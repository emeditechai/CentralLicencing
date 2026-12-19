using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Helpers
{
    /// <summary>Turns the ticket / task numbers posted by the support forms into ids, and checks that they fit the client.</summary>
    public static class SupportLinks
    {
        private const int Max = 30;

        public static async Task<List<int>> ResolveAsync(List<string>? numbers, Func<IReadOnlyCollection<string>, Task<List<SupportLink>>> find, string what, int? clientId, List<string> errors)
        {
            var wanted = (numbers ?? new()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (wanted.Count > Max) { errors.Add($"Link at most {Max} {what.ToLowerInvariant()}s."); return new(); }
            var found = await find(wanted);
            foreach (var number in wanted)
            {
                var link = found.FirstOrDefault(x => string.Equals(x.Number, number, StringComparison.OrdinalIgnoreCase));
                if (link == null) errors.Add($"{what} {number} was not found.");
                else if (clientId != null && link.EnquiryClientId != null && link.EnquiryClientId != clientId) errors.Add($"{what} {number} belongs to another client.");
            }
            return found.Select(x => x.Id).ToList();
        }
    }
}
