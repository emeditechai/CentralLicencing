using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CentralLicenceApp.Helpers;
using CentralLicenceApp.Models;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CentralLicenceApp.Services
{
    /// <summary>
    /// Sends campaigns in the background: picks up "Send now" (Queued) and due "Scheduled" campaigns, sends to each
    /// pending recipient (email and/or WhatsApp), records every result, and finishes the campaign. Campaigns left in
    /// "Sending" (e.g. app restart) are resumed — only recipients still Pending are sent, so nobody gets it twice.
    /// </summary>
    public class CampaignDispatcher : BackgroundService
    {
        public const string EmailType = "Campaign";
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);
        private const int BatchSize = 25;
        private const int MaxTextLength = 3500;

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<CampaignDispatcher> _logger;

        public CampaignDispatcher(IServiceScopeFactory scopeFactory, ILogger<CampaignDispatcher> logger)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // Let startup scripts (tables) run first.
            try { await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken); } catch (OperationCanceledException) { return; }

            var resumeChecked = false;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var repo = scope.ServiceProvider.GetRequiredService<ICampaignRepository>();

                    var ids = await repo.ClaimDueAsync(DateTime.Now);
                    if (!resumeChecked) { ids = ids.Union(await repo.GetSendingAsync()).ToList(); resumeChecked = true; }

                    foreach (var id in ids)
                    {
                        if (stoppingToken.IsCancellationRequested) break;
                        await SendCampaignAsync(scope.ServiceProvider, id, stoppingToken);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    // e.g. tables not created yet on a fresh database: try again next round.
                    _logger.LogWarning(ex, "Campaign dispatcher round failed");
                }

                try { await Task.Delay(Interval, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        private async Task SendCampaignAsync(IServiceProvider sp, int campaignId, CancellationToken ct)
        {
            var repo = sp.GetRequiredService<ICampaignRepository>();
            var svc = sp.GetRequiredService<ICampaignService>();
            var email = sp.GetRequiredService<IEmailService>();
            var whatsApp = sp.GetRequiredService<IWhatsAppService>();
            var env = sp.GetRequiredService<IWebHostEnvironment>();
            var company = (await sp.GetRequiredService<ICompanySettingsRepository>().GetParentCompanyAsync())?.CompanyName ?? "Our team";

            var c = await repo.GetCampaignAsync(campaignId);
            if (c == null || c.Status != CampaignStatuses.Sending) return;
            _logger.LogInformation("Campaign {CampaignId} ({Name}) sending to {Count} recipient(s)", c.Id, c.Name, c.PendingCount);

            // Image: attached to emails; uploaded once for WhatsApp.
            byte[]? imageBytes = null;
            string? imageName = null, imageUrl = null;
            var imageUploadTried = false;
            if (WebFile.Exists(env, c.ImagePath))
            {
                var file = Path.Combine(env.WebRootPath, c.ImagePath!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                imageBytes = await File.ReadAllBytesAsync(file, ct);
                imageName = "image" + Path.GetExtension(file).ToLowerInvariant();
            }
            var baseUrl = (c.BaseUrl ?? string.Empty).TrimEnd('/');

            while (!ct.IsCancellationRequested)
            {
                var batch = await repo.GetPendingRecipientsAsync(c.Id, BatchSize);
                if (batch.Count == 0) break;

                foreach (var r in batch)
                {
                    var emailStatus = r.EmailStatus;
                    var waStatus = r.WhatsAppStatus;
                    var errors = new System.Collections.Generic.List<string>();

                    if (r.EmailStatus == DeliveryStatuses.Pending)
                    {
                        try
                        {
                            var subject = svc.Personalise(string.IsNullOrWhiteSpace(c.Subject) ? c.Name : c.Subject, r, html: false);
                            var unsub = $"{baseUrl}/campaign/unsubscribe?t={WebUtility.UrlEncode(svc.UnsubscribeToken("Email", r.Email!.ToLowerInvariant(), c.Id))}";
                            var body = c.BodyIsHtml
                                ? CustomEmailHtml(company, svc.Personalise(c.BodyHtml, r, html: true), unsub)
                                : EmailHtml(company, svc.Personalise(HtmlText.ForPrint(c.BodyHtml), r, html: true), unsub, imageBytes != null);
                            if (imageBytes != null)
                                await email.SendWithAttachmentAsync(r.Email!, r.Name ?? r.Email!, subject, body, imageBytes, imageName!, EmailType);
                            else
                                await email.SendAsync(r.Email!, r.Name ?? r.Email!, subject, body, EmailType);
                            emailStatus = DeliveryStatuses.Sent;   // handed to the mail server; SMTP failures are in Email Logs
                        }
                        catch (Exception ex) { emailStatus = DeliveryStatuses.Failed; errors.Add("Email: " + ex.Message); }
                    }

                    if (r.WhatsAppStatus == DeliveryStatuses.Pending)
                    {
                        try
                        {
                            if (imageBytes != null && imageUrl == null && !imageUploadTried)
                            {
                                imageUploadTried = true;
                                imageUrl = await whatsApp.UploadMediaAsync(imageBytes, imageName!.EndsWith(".png") ? "image/png" : "image/jpeg", ct);
                            }
                            var unsub = $"{baseUrl}/campaign/unsubscribe?t={WebUtility.UrlEncode(svc.UnsubscribeToken("WhatsApp", r.Mobile!, c.Id))}";
                            var text = WhatsAppText(company, svc.Personalise(HtmlText.ToWhatsApp(UnsubscribeToken.Replace(c.BodyHtml, "")), r, html: false), unsub);
                            if (imageBytes != null && imageUrl == null)
                                throw new InvalidOperationException("The picture could not be uploaded to WhatsApp.");
                            // Picture goes as a WhatsApp image (shown inline) with the message as its caption.
                            var res = await whatsApp.SendTextMessageAsync(r.Mobile!, text, "CAMPAIGN", c.Id,
                                sentBy: c.CreatedByName, ct: ct, imageUrl: imageUrl);
                            waStatus = res.Success ? DeliveryStatuses.Sent : DeliveryStatuses.Failed;
                            if (!res.Success) errors.Add("WhatsApp: " + res.ErrorMessage);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException) { waStatus = DeliveryStatuses.Failed; errors.Add("WhatsApp: " + ex.Message); }
                    }

                    var error = errors.Count > 0 ? string.Join(" | ", errors) : (r.Error?.StartsWith("Skipped") == true ? r.Error : null);
                    await repo.UpdateRecipientAsync(r.Id, emailStatus, waStatus, error, DateTime.Now);
                }
            }

            if (!ct.IsCancellationRequested)
            {
                await repo.CompleteAsync(c.Id, DateTime.Now);
                _logger.LogInformation("Campaign {CampaignId} finished", c.Id);
            }
        }

        private static readonly Regex UnsubscribeToken = new(@"\{\{\s*Unsubscribe\s*\}\}", RegexOptions.IgnoreCase);

        private static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

        private static string EmailHtml(string company, string bodyHtml, string unsubscribeUrl, bool hasImage) => $@"
<div style='font-family:Segoe UI,Arial,sans-serif;background:#f1f5f9;padding:24px;'>
  <div style='max-width:600px;margin:0 auto;background:#ffffff;border-radius:12px;overflow:hidden;border:1px solid #e2e8f0;'>
    <div style='background:linear-gradient(90deg,#4c1d95,#6d28d9);color:#ffffff;padding:16px 24px;font-weight:700;font-size:16px;'>{Enc(company)}</div>
    <div style='padding:24px;color:#1e293b;font-size:14px;line-height:1.6;'>{bodyHtml}
      {(hasImage ? "<p style='color:#64748b;font-size:12px;margin-top:16px;'>📎 Picture attached.</p>" : "")}
    </div>
    <div style='padding:14px 24px;background:#f8fafc;color:#94a3b8;font-size:11px;line-height:1.6;'>
      You are receiving this from {Enc(company)}. <a href='{Enc(unsubscribeUrl)}' style='color:#6d28d9;'>Unsubscribe</a> from these emails.<br/>
      This is an automated message. Please do not reply to this email.
    </div>
  </div>
</div>";

        /// <summary>
        /// A message designed in HTML is sent as written. {{Unsubscribe}} in it becomes the opt-out link;
        /// without it a small unsubscribe footer is added (inside &lt;body&gt; when the HTML is a full page).
        /// </summary>
        private static string CustomEmailHtml(string company, string html, string unsubscribeUrl)
        {
            var link = Enc(unsubscribeUrl);
            if (UnsubscribeToken.IsMatch(html)) return UnsubscribeToken.Replace(html, link);
            var footer = $@"<div style='font-family:Segoe UI,Arial,sans-serif;max-width:600px;margin:16px auto 0;padding:12px 16px;color:#94a3b8;font-size:11px;line-height:1.6;text-align:center;'>
  You are receiving this from {Enc(company)}. <a href='{link}' style='color:#6d28d9;'>Unsubscribe</a> from these emails.<br/>This is an automated message. Please do not reply to this email.</div>";
            var i = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return i >= 0 ? html.Insert(i, footer) : html + footer;
        }

        private static string WhatsAppText(string company, string body, string unsubscribeUrl)
        {
            var text = body.Trim();
            if (text.Length > MaxTextLength) text = text[..MaxTextLength].TrimEnd() + "…";
            var name = company.Replace("*", "").Trim();
            return $"*{name.ToUpperInvariant()}*\n━━━━━━━━━━━━\n\n{text}\n\n━━━━━━━━━━━━\n_To stop these messages, open:_\n{unsubscribeUrl}";
        }
    }
}
