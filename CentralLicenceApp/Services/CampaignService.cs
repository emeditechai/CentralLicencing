using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CentralLicenceApp.Helpers;
using CentralLicenceApp.Models;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.DataProtection;

namespace CentralLicenceApp.Services
{
    /// <summary>Who will get a campaign, before it is saved (shown live on the form).</summary>
    public sealed class CampaignAudiencePreview
    {
        public int People { get; set; }
        public int WillReceive { get; set; }
        public int Emails { get; set; }
        public int WhatsApps { get; set; }
        public int NoEmail { get; set; }
        public int NoMobile { get; set; }
        public int OptedOut { get; set; }
        public int Duplicates { get; set; }
        public List<string> SampleNames { get; set; } = new();
    }

    public interface ICampaignService
    {
        /// <summary>Recipients with per-channel status (Pending / Skipped + reason), applying opt-outs and de-duplication.</summary>
        Task<(List<CampaignRecipient> Recipients, CampaignAudiencePreview Preview)> BuildRecipientsAsync(
            string audience, string channel, IReadOnlyCollection<int>? onlyIds);

        string Personalise(string? text, CampaignRecipient r, bool html);
        string UnsubscribeToken(string channel, string address, int campaignId);
        (string Channel, string Address, int CampaignId)? ReadUnsubscribeToken(string token);
        string NormalizeMobile(string? raw);
        bool IsValidEmail(string? email);
    }

    public class CampaignService : ICampaignService
    {
        private readonly ICampaignRepository _repo;
        private readonly IDataProtector _protector;

        public CampaignService(ICampaignRepository repo, IDataProtectionProvider dp)
        {
            _repo = repo;
            _protector = dp.CreateProtector("Campaign.Unsubscribe.v1");
        }

        public async Task<(List<CampaignRecipient> Recipients, CampaignAudiencePreview Preview)> BuildRecipientsAsync(
            string audience, string channel, IReadOnlyCollection<int>? onlyIds)
        {
            var members = await _repo.GetAudienceAsync(audience, onlyIds);
            var (optEmails, optMobiles) = await _repo.GetOptOutsAsync();
            var wantEmail = CampaignChannels.HasEmail(channel);
            var wantWa = CampaignChannels.HasWhatsApp(channel);
            var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenMobiles = new HashSet<string>();
            var preview = new CampaignAudiencePreview { People = members.Count };
            var list = new List<CampaignRecipient>();

            foreach (var m in members)
            {
                var email = m.Email?.Trim();
                var mobile = NormalizeMobile(m.Mobile);
                var reasons = new List<string>();
                var r = new CampaignRecipient
                {
                    RecipientType = m.RecipientType, RefId = m.RefId, Name = m.Name, Company = m.Company,
                    Email = string.IsNullOrEmpty(email) ? null : email, Mobile = string.IsNullOrEmpty(mobile) ? null : mobile,
                    EmailStatus = DeliveryStatuses.NotApplicable, WhatsAppStatus = DeliveryStatuses.NotApplicable
                };

                if (wantEmail)
                {
                    if (!IsValidEmail(email)) { r.EmailStatus = DeliveryStatuses.Skipped; reasons.Add("no valid email"); preview.NoEmail++; }
                    else if (optEmails.Contains(email!)) { r.EmailStatus = DeliveryStatuses.Skipped; reasons.Add("email unsubscribed"); preview.OptedOut++; }
                    else if (!seenEmails.Add(email!)) { r.EmailStatus = DeliveryStatuses.Skipped; reasons.Add("email shared with another person (sent once)"); preview.Duplicates++; }
                    else { r.EmailStatus = DeliveryStatuses.Pending; preview.Emails++; }
                }
                if (wantWa)
                {
                    if (mobile.Length < 10 || mobile.Length > 15) { r.WhatsAppStatus = DeliveryStatuses.Skipped; reasons.Add("no valid WhatsApp number"); preview.NoMobile++; }
                    else if (m.WhatsAppOptOut || optMobiles.Contains(mobile)) { r.WhatsAppStatus = DeliveryStatuses.Skipped; reasons.Add("WhatsApp opted out"); preview.OptedOut++; }
                    else if (!seenMobiles.Add(mobile)) { r.WhatsAppStatus = DeliveryStatuses.Skipped; reasons.Add("number shared with another person (sent once)"); preview.Duplicates++; }
                    else { r.WhatsAppStatus = DeliveryStatuses.Pending; preview.WhatsApps++; }
                }

                r.Error = reasons.Count > 0 ? "Skipped: " + string.Join("; ", reasons) : null;
                if (r.EmailStatus == DeliveryStatuses.Pending || r.WhatsAppStatus == DeliveryStatuses.Pending)
                {
                    preview.WillReceive++;
                    if (preview.SampleNames.Count < 8 && !string.IsNullOrWhiteSpace(r.Name))
                        preview.SampleNames.Add(r.Name + (string.IsNullOrWhiteSpace(r.Company) ? "" : $" ({r.Company})"));
                }
                list.Add(r);
            }
            return (list, preview);
        }

        /// <summary>{{Name}} and {{Company}} → the recipient's values (HTML-encoded in HTML).</summary>
        public string Personalise(string? text, CampaignRecipient r, bool html)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            string V(string? v) => html ? WebUtility.HtmlEncode(v ?? "") : (v ?? "");
            var name = string.IsNullOrWhiteSpace(r.Name) ? "Sir/Madam" : r.Name!.Trim();
            return Regex.Replace(text, @"\{\{\s*(Name|Company)\s*\}\}", m =>
                m.Groups[1].Value.Equals("Name", StringComparison.OrdinalIgnoreCase) ? V(name) : V(r.Company), RegexOptions.IgnoreCase);
        }

        public string UnsubscribeToken(string channel, string address, int campaignId) =>
            _protector.Protect($"{channel}|{address}|{campaignId}");

        public (string Channel, string Address, int CampaignId)? ReadUnsubscribeToken(string token)
        {
            try
            {
                var parts = _protector.Unprotect(token).Split('|');
                if (parts.Length != 3 || (parts[0] != "Email" && parts[0] != "WhatsApp") || !int.TryParse(parts[2], out var cid)) return null;
                return (parts[0], parts[1], cid);
            }
            catch (CryptographicException) { return null; }
        }

        // Same rule as the Excel import, so one person written two ways (+91 / 0 / 10 digits) is sent to once.
        public string NormalizeMobile(string? raw) => CampaignContactImporter.NormalizeMobile(raw);

        public bool IsValidEmail(string? email) =>
            !string.IsNullOrWhiteSpace(email) && email.Length <= 256 && new EmailAddressAttribute().IsValid(email);
    }
}
