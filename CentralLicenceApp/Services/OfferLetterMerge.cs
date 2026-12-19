using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CentralLicenceApp.Helpers;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Services
{
    /// <summary>
    /// Fills {{Field}} / {{Field|default}} placeholders in an offer letter. Standard fields come from the letter's own
    /// columns; any other name is a custom field whose value is entered on the form. Names ignore case, spaces and punctuation.
    /// </summary>
    public static class OfferLetterMerge
    {
        private static readonly Regex Placeholder = new(@"\{\{([^{}<>]{1,200})\}\}", RegexOptions.Compiled);

        /// <summary>Standard fields offered as buttons on the form.</summary>
        public static readonly string[] StandardFields =
        {
            "Candidate Name", "Candidate Address", "Phone / Email", "Candidate Phone", "Candidate Email",
            "Position", "Letter Date", "Joining Date", "Letter No", "Company Name", "Company Address",
            "Offer Letter No", "Offer Date", "Offer Accepted On"
        };

        /// <summary>Other spellings people use in their own letters.</summary>
        private static readonly Dictionary<string, string> Aliases = new()
        {
            ["name"] = "candidatename", ["nameofappointee"] = "candidatename", ["nameofcandidate"] = "candidatename",
            ["address"] = "candidateaddress", ["phone"] = "candidatephone", ["mobile"] = "candidatephone",
            ["email"] = "candidateemail", ["date"] = "letterdate", ["ddmmyyyy"] = "letterdate", ["designation"] = "position"
        };

        /// <summary>Every name the form must not ask for (standard fields and their aliases), normalised.</summary>
        public static IEnumerable<string> ReservedKeys(bool fromOffer) => StandardFields
            .Where(f => fromOffer || !f.StartsWith("Offer ")).Select(Normalize).Concat(Aliases.Keys);   // no linked offer → its number/dates are typed in

        public static string Normalize(string name) =>
            Regex.Replace(WebUtility.HtmlDecode(name).ToLowerInvariant(), @"[^\p{L}\p{N}]", "");

        public static Dictionary<string, string> ParseValues(string? json)
        {
            var result = new Dictionary<string, string>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            try
            {
                foreach (var kv in JsonSerializer.Deserialize<Dictionary<string, string?>>(json) ?? new())
                {
                    var key = Normalize(kv.Key);
                    if (key.Length > 0) result[key] = (kv.Value ?? "").Trim();
                }
            }
            catch (JsonException) { /* unreadable → treated as not filled in */ }
            return result;
        }

        public static OfferLetterDocument Build(OfferLetter letter, CompanySetting? company, IEnumerable<OfferLetterSignatory> signatories, out List<string> missing)
        {
            var companyName = company?.CompanyName ?? "";
            var companyAddress = company == null ? "" : string.Join(", ", new[] { company.Address, company.City, company.State }
                .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim())) + (string.IsNullOrWhiteSpace(company.Pincode) ? "" : " " + company.Pincode.Trim());
            string D(DateTime? d) => d?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";
            var standard = new Dictionary<string, string>
            {
                ["candidatename"] = letter.CandidateName, ["candidateaddress"] = letter.CandidateAddress ?? "",
                ["candidatephone"] = letter.CandidateMobile ?? "", ["candidateemail"] = letter.CandidateEmail ?? "",
                ["phoneemail"] = string.Join(" / ", new[] { letter.CandidateMobile, letter.CandidateEmail }.Where(x => !string.IsNullOrWhiteSpace(x))),
                ["position"] = letter.Position, ["letterdate"] = D(letter.LetterDate), ["joiningdate"] = D(letter.JoiningDate),
                ["letterno"] = letter.LetterNo, ["companyname"] = companyName, ["companyaddress"] = companyAddress,
                ["offerletterno"] = letter.SourceLetterNo ?? "", ["offerdate"] = D(letter.SourceLetterDate), ["offeracceptedon"] = D(letter.SourceSignedAt)
            };
            var custom = ParseValues(letter.FieldValuesJson);
            var notFilled = new List<string>();

            string Fill(string text, bool html) => Placeholder.Replace(text, m =>
            {
                var raw = WebUtility.HtmlDecode(m.Groups[1].Value).Replace('\u00A0', ' ');
                var bar = raw.IndexOf('|');
                var name = (bar < 0 ? raw : raw[..bar]).Trim();
                var key = Normalize(name);
                if (key.Length == 0) return m.Value;
                if (Aliases.TryGetValue(key, out var real)) key = real;
                // Standard value, else the one typed on the form, else the default written in the letter.
                if (!standard.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                    if (!custom.TryGetValue(key, out value))
                        value = bar < 0 ? "" : raw[(bar + 1)..].Trim();
                if (string.IsNullOrWhiteSpace(value))
                {
                    if (!notFilled.Contains(name, StringComparer.OrdinalIgnoreCase)) notFilled.Add(name);
                    return html ? $"<mark class=\"missing\">[{WebUtility.HtmlEncode(name)}]</mark>" : $"[{name}]";
                }
                return html ? WebUtility.HtmlEncode(value.Trim()).Replace("\r", "").Replace("\n", "<br>") : value.Trim();
            });

            var title = Fill(letter.Title, html: false);
            var content = Fill(letter.LetterContent, html: true);
            // A placeholder that is broken (e.g. half of it is bold) can't be filled: report it instead of printing it.
            if (HtmlText.ToPlainText(content).Contains("{{") || title.Contains("{{")) notFilled.Add("a field that could not be read (retype it as {{Field Name}})");
            missing = notFilled;

            return new OfferLetterDocument
            {
                LetterNo = letter.LetterNo, LetterType = letter.LetterType, Title = title, ContentHtml = content, CandidateName = letter.CandidateName, Position = letter.Position,
                CompanyName = companyName, CompanyAddress = companyAddress,
                HeaderImagePath = letter.HeaderImagePath, FooterImagePath = letter.FooterImagePath,
                HeaderImgStyle = ImageSize.Css(letter.HeaderWidthPct, letter.HeaderHeightMm, letter.HeaderStretch, ImageSize.HeaderMaxAutoMm),
                FooterImgStyle = ImageSize.Css(letter.FooterWidthPct, letter.FooterHeightMm, letter.FooterStretch, ImageSize.FooterMaxAutoMm),
                FooterWidthPct = letter.FooterWidthPct, FooterHeightMm = letter.FooterHeightMm,
                WatermarkCss = Watermark.Css(letter.WatermarkText, letter.WatermarkOpacity),
                Signatories = signatories.ToList()
            };
        }
    }
}
