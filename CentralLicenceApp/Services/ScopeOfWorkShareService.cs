using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CentralLicenceApp.Services
{
    public interface IScopeOfWorkShareService
    {
        /// <summary>Creates a secure link (freezing the agreement text) and sends it by email and/or WhatsApp.</summary>
        /// <param name="mergeQuotation">Quotation to merge before the scope of work (frozen into the link), or null.</param>
        /// <param name="mergeLetter">Authorized Signatory Letter to merge after the scope of work (frozen), or null.</param>
        Task<ShareSendResult> SendLinkAsync(ClientScopeOfWork sow, int? quotationId, string recipientName,
            string? email, string? mobile, bool viaEmail, bool viaWhatsApp, string baseUrl, int? userId, string? sentByName,
            Quotation? mergeQuotation = null, LetterSnapshot? mergeLetter = null);

        /// <summary>Generates one OTP and sends the same code to the share's email and WhatsApp.</summary>
        Task<OtpSendResult> SendOtpAsync(ScopeOfWorkShare share);

        Task<OtpVerifyResult> VerifyOtpAsync(ScopeOfWorkShare share, string? code);

        /// <summary>Saves a signature image (PNG/JPG bytes, already validated) outside wwwroot; returns the file name.</summary>
        Task<string> SaveSignatureAsync(byte[] bytes, string extension);
        /// <summary>data: URI for a stored signature, or null.</summary>
        string? SignatureDataUri(string? fileName);

        /// <summary>Stores the signed PDF; returns the file name.</summary>
        Task<string> SaveSignedPdfAsync(int shareId, byte[] pdf);
        string? SignedPdfPath(string? fileName);

        /// <summary>Background: emails/WhatsApps the signed PDF to the client and to each authorised signatory.</summary>
        void QueueSignedCopy(ScopeOfWorkShare share, ClientScopeOfWork sow, byte[] pdf, string pdfFileName);

        /// <summary>Background: tells the sender and the authorised signatories that the client asked for changes.</summary>
        void QueueRevisionRequested(ScopeOfWorkShare share, ClientScopeOfWork sow, string linksUrl);

        string HashToken(string token);
        string MaskEmail(string? email);
        string MaskMobile(string? mobile);
    }

    public sealed class ShareSendResult
    {
        public int ShareId { get; set; }
        public string Link { get; set; } = string.Empty;
        public bool EmailQueued { get; set; }
        public bool WhatsAppSent { get; set; }
        public string? WhatsAppError { get; set; }
    }

    public sealed class OtpSendResult
    {
        public bool Sent => EmailSent || WhatsAppSent;
        public bool EmailSent { get; set; }
        public bool WhatsAppSent { get; set; }
        public string? WhatsAppError { get; set; }
        /// <summary>Why no OTP was generated (cool-down / daily limit), or null.</summary>
        public string? Blocked { get; set; }
        public int RetryAfterSeconds { get; set; }
    }

    public enum OtpVerifyResult { Ok, Invalid, Expired, TooManyAttempts, NotRequested }

    public class ScopeOfWorkShareService : IScopeOfWorkShareService
    {
        public const int LinkValidDays = 30;
        public const int OtpValidMinutes = 10;
        public const int OtpMaxAttempts = 5;
        public const int OtpResendSeconds = 60;
        public const int OtpMaxPerDay = 10;
        private const string ModuleCode = "SOW";

        // Email types used here; WhatsApp is sent directly, so these are excluded from email→WhatsApp mirroring.
        public const string EmailTypeLink = "Scope of Work Link";
        public const string EmailTypeOtp = "Scope of Work OTP";
        public const string EmailTypeSigned = "Scope of Work Signed";
        public const string EmailTypeRevision = "Scope of Work Revision";

        private readonly IScopeOfWorkShareRepository _repo;
        private readonly IEmailService _email;
        private readonly IWhatsAppService _whatsApp;
        private readonly ICompanySettingsRepository _company;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<ScopeOfWorkShareService> _logger;

        public ScopeOfWorkShareService(IScopeOfWorkShareRepository repo, IEmailService email, IWhatsAppService whatsApp,
            ICompanySettingsRepository company, IServiceScopeFactory scopeFactory, IWebHostEnvironment env,
            ILogger<ScopeOfWorkShareService> logger)
        {
            _repo = repo;
            _email = email;
            _whatsApp = whatsApp;
            _company = company;
            _scopeFactory = scopeFactory;
            _env = env;
            _logger = logger;
        }

        private string SignatureDir => Path.Combine(_env.ContentRootPath, "PdfStore", "ScopeOfWorkSignatures");
        private string SignedPdfDir => Path.Combine(_env.ContentRootPath, "PdfStore", "ScopeOfWork");

        // ── Send link ──────────────────────────────────────────────────────

        public async Task<ShareSendResult> SendLinkAsync(ClientScopeOfWork sow, int? quotationId, string recipientName,
            string? email, string? mobile, bool viaEmail, bool viaWhatsApp, string baseUrl, int? userId, string? sentByName,
            Quotation? mergeQuotation = null, LetterSnapshot? mergeLetter = null)
        {
            var previous = (await _repo.GetForFlowAsync(sow.Id, quotationId)).FirstOrDefault();
            var isRevision = previous?.IsRevisionRequested == true;

            var token = NewToken();
            var share = new ScopeOfWorkShare
            {
                ScopeOfWorkId      = sow.Id,
                QuotationId        = quotationId,
                TokenHash          = HashToken(token),
                RecipientName      = recipientName,
                RecipientEmail     = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
                RecipientMobile    = string.IsNullOrWhiteSpace(mobile) ? null : mobile.Trim(),
                SentViaEmail       = viaEmail,
                SentViaWhatsApp    = viaWhatsApp,
                SentBy             = userId,
                SentAt             = DateTime.Now,
                ExpiresAt          = DateTime.Now.AddDays(LinkValidDays),
                SnapshotName       = sow.AgreementName,
                SnapshotContent    = sow.AgreementContent,
                SnapshotStartDate  = sow.ImplementationStartDate,
                SnapshotEndDate    = sow.ImplementationEndDate,
                SnapshotGoLiveDate = sow.GoLiveDate,
                IncludeQuotation   = mergeQuotation != null,
                IncludeLetter      = mergeLetter != null,
                QuotationSnapshotJson = mergeQuotation == null ? null : System.Text.Json.JsonSerializer.Serialize(mergeQuotation),
                LetterSnapshotJson    = mergeLetter == null ? null : System.Text.Json.JsonSerializer.Serialize(mergeLetter),
            };
            share.ContentHash = ContentFingerprint(share, sow.PartyName);

            // What the client receives, for the messages: "Quotation QT/.., Scope of Work .. and Authorization Letter .."
            var parts = new List<string>();
            if (mergeQuotation != null) parts.Add($"Quotation {mergeQuotation.QuotationNo}");
            parts.Add($"Scope of Work {sow.AgreementName}");
            if (mergeLetter != null) parts.Add($"Authorized Signatory Letter {mergeLetter.LetterName}");
            var docsText = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
            string DocsHtml() => parts.Count == 1
                ? $"the Scope of Work agreement <strong>{Enc(sow.AgreementName)}</strong>"
                : "these documents (one combined document): <strong>" + Enc(docsText) + "</strong>";
            string DocsWa() => parts.Count == 1
                ? $"the Scope of Work agreement {B(sow.AgreementName)}"
                : $"these documents (one combined document): {B(docsText)}";
            var id = await _repo.CreateAsync(share);

            var link = $"{baseUrl.TrimEnd('/')}/sow/{token}";
            var company = await CompanyNameAsync();
            var result = new ShareSendResult { ShareId = id, Link = link };
            var expires = share.ExpiresAt.ToString("dd MMM yyyy");

            if (viaEmail && share.RecipientEmail != null)
            {
                var what = mergeQuotation != null ? $"Quotation {mergeQuotation.QuotationNo} & Scope of Work" : "Scope of Work";
                var subject = isRevision
                    ? $"Revised {what} for your review and signature – {sow.AgreementName}"
                    : $"{what} for your review and signature – {sow.AgreementName}";
                var intro = isRevision
                    ? $"<p><strong>{Enc(company)}</strong> has revised {DocsHtml()} based on your comments. Please review the updated version and sign, or request further changes.</p>"
                    : $"<p><strong>{Enc(company)}</strong> has shared {DocsHtml()} with you for review and signature.</p>";
                var body = EmailShell(company, $@"
                    <p>Dear {Enc(recipientName)},</p>
                    {intro}
                    <p style='margin:24px 0;'><a href='{Enc(link)}' style='background:#4f46e5;color:#fff;padding:12px 22px;border-radius:8px;text-decoration:none;font-weight:600;display:inline-block;'>Review &amp; Sign</a></p>
                    <p style='color:#475569;font-size:13px;'>For your security, a one-time code (OTP) will be sent to this email and to your WhatsApp when you open the link.
                    The link is valid until <strong>{expires}</strong>.</p>
                    <p style='color:#94a3b8;font-size:12px;'>If the button does not work, copy this link into your browser:<br/>{Enc(link)}</p>");
                var to = share.RecipientEmail;
                _ = Task.Run(async () =>
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    try { await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(to, recipientName, subject, body, EmailTypeLink); }
                    catch (Exception ex) { _logger.LogError(ex, "Scope of work link email failed for share {ShareId}", id); }
                });
                result.EmailQueued = true;
            }

            if (viaWhatsApp && share.RecipientMobile != null)
            {
                var intro = isRevision
                    ? $"{B(company)} has revised {DocsWa()} based on your comments. Please review the updated version and sign, or request further changes."
                    : $"{B(company)} has shared {DocsWa()} with you for review and signature.";
                var text = WaCard(company,
                    $"Dear {recipientName},\n\n{intro}\n\n" +
                    $"👉 *Review & Sign* (tap the link):\n\n{link}\n\n" +
                    $"🔒 For your security, a one-time code (OTP) will be sent to your email and WhatsApp when you open the link.\n" +
                    $"📅 Link valid until {B(expires)}");
                var wa = await _whatsApp.SendTextMessageAsync(share.RecipientMobile, text, ModuleCode, id, sentBy: sentByName);
                result.WhatsAppSent = wa.Success;
                result.WhatsAppError = wa.Success ? null : wa.ErrorMessage;
            }

            return result;
        }

        // ── OTP ────────────────────────────────────────────────────────────

        public async Task<OtpSendResult> SendOtpAsync(ScopeOfWorkShare share)
        {
            var now = DateTime.Now;
            if (share.OtpLastSentAt.HasValue)
            {
                var wait = OtpResendSeconds - (int)(now - share.OtpLastSentAt.Value).TotalSeconds;
                if (wait > 0) return new OtpSendResult { Blocked = $"Please wait {wait} seconds before requesting a new code.", RetryAfterSeconds = wait };
            }
            var countToday = share.OtpSendDay?.Date == now.Date ? share.OtpSendCountDay : 0;
            if (countToday >= OtpMaxPerDay)
                return new OtpSendResult { Blocked = "Too many codes requested today. Please try again tomorrow or contact the sender." };

            var otp = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
            await _repo.SaveOtpAsync(share.Id, OtpHash(share, otp), now.AddMinutes(OtpValidMinutes), countToday + 1, now);

            var company = await CompanyNameAsync();
            var result = new OtpSendResult();

            if (!string.IsNullOrWhiteSpace(share.RecipientEmail))
            {
                var body = EmailShell(company, $@"
                    <p>Dear {Enc(share.RecipientName)},</p>
                    <p>Use this code to open the Scope of Work <strong>{Enc(share.SnapshotName)}</strong>:</p>
                    <p style='font-size:30px;font-weight:700;letter-spacing:8px;color:#1e293b;margin:18px 0;'>{otp}</p>
                    <p style='color:#475569;font-size:13px;'>The code is valid for {OtpValidMinutes} minutes. Do not share it with anyone.
                    If you did not request it, you can ignore this email.</p>");
                try
                {
                    await _email.SendAsync(share.RecipientEmail, share.RecipientName ?? share.RecipientEmail,
                        $"{otp} is your verification code – {share.SnapshotName}", body, EmailTypeOtp);
                    result.EmailSent = true; // delivery failures are recorded in Email Logs
                }
                catch (Exception ex) { _logger.LogError(ex, "OTP email failed for share {ShareId}", share.Id); }
            }

            if (!string.IsNullOrWhiteSpace(share.RecipientMobile))
            {
                var text = WaCard(company,
                    $"Dear {share.RecipientName},\n\nUse this code to open the Scope of Work {B(share.SnapshotName)}:\n\n" +
                    $"🔑 *{otp}*\n\n" +
                    $"⏱ Valid for {OtpValidMinutes} minutes.\n" +
                    $"⚠️ Do not share this code with anyone. If you did not request it, you can ignore this message.");
                var wa = await _whatsApp.SendTextMessageAsync(share.RecipientMobile, text, ModuleCode, share.Id, sentBy: "Client portal");
                result.WhatsAppSent = wa.Success;
                result.WhatsAppError = wa.Success ? null : wa.ErrorMessage;
            }

            return result;
        }

        public async Task<OtpVerifyResult> VerifyOtpAsync(ScopeOfWorkShare share, string? code)
        {
            if (string.IsNullOrEmpty(share.OtpHash) || !share.OtpExpiresAt.HasValue) return OtpVerifyResult.NotRequested;
            if (share.OtpAttempts >= OtpMaxAttempts) return OtpVerifyResult.TooManyAttempts;
            if (DateTime.Now > share.OtpExpiresAt.Value) return OtpVerifyResult.Expired;

            var clean = new string((code ?? string.Empty).Where(char.IsDigit).ToArray());
            var ok = clean.Length == 6 && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(OtpHash(share, clean)), Encoding.ASCII.GetBytes(share.OtpHash));

            if (!ok)
            {
                await _repo.IncrementOtpAttemptsAsync(share.Id);
                return share.OtpAttempts + 1 >= OtpMaxAttempts ? OtpVerifyResult.TooManyAttempts : OtpVerifyResult.Invalid;
            }

            await _repo.MarkVerifiedAsync(share.Id);
            return OtpVerifyResult.Ok;
        }

        // ── Files ──────────────────────────────────────────────────────────

        public async Task<string> SaveSignatureAsync(byte[] bytes, string extension)
        {
            Directory.CreateDirectory(SignatureDir);
            var name = $"{Guid.NewGuid():N}{extension}";
            await File.WriteAllBytesAsync(Path.Combine(SignatureDir, name), bytes);
            return name;
        }

        public string? SignatureDataUri(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            var path = Path.Combine(SignatureDir, Path.GetFileName(fileName));
            if (!File.Exists(path)) return null;
            var mime = Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            return $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(path))}";
        }

        public async Task<string> SaveSignedPdfAsync(int shareId, byte[] pdf)
        {
            Directory.CreateDirectory(SignedPdfDir);
            var name = $"ScopeOfWork_Signed_{shareId}_{DateTime.Now:yyyyMMddHHmmss}.pdf";
            await File.WriteAllBytesAsync(Path.Combine(SignedPdfDir, name), pdf);
            return name;
        }

        public string? SignedPdfPath(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            var path = Path.Combine(SignedPdfDir, Path.GetFileName(fileName));
            return File.Exists(path) ? path : null;
        }

        // ── Signed copy distribution ───────────────────────────────────────

        public void QueueSignedCopy(ScopeOfWorkShare share, ClientScopeOfWork sow, byte[] pdf, string pdfFileName)
        {
            _ = Task.Run(async () =>
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var sp = scope.ServiceProvider;
                var email = sp.GetRequiredService<IEmailService>();
                var whatsApp = sp.GetRequiredService<IWhatsAppService>();
                var users = sp.GetRequiredService<IUserRepository>();
                var log = sp.GetRequiredService<ILogger<ScopeOfWorkShareService>>();
                try
                {
                    var company = (await sp.GetRequiredService<ICompanySettingsRepository>().GetParentCompanyAsync())?.CompanyName ?? "Our team";
                    var signedOn = (share.SignedAt ?? DateTime.Now).ToString("dd MMM yyyy, hh:mm tt");
                    var signer = share.SignerName ?? share.RecipientName ?? "Client";

                    string? docUrl = null;
                    async Task<string?> DocUrlAsync() => docUrl ??= await whatsApp.UploadMediaAsync(pdf, "application/pdf");

                    // Client
                    if (!string.IsNullOrWhiteSpace(share.RecipientEmail))
                    {
                        var body = EmailShell(company, $@"
                            <p>Dear {Enc(signer)},</p>
                            <p>Thank you. You signed the Scope of Work <strong>{Enc(share.SnapshotName)}</strong> on <strong>{signedOn}</strong>.</p>
                            <p>The signed copy is attached for your records.</p>");
                        await SafeAsync(log, () => email.SendWithAttachmentAsync(share.RecipientEmail, signer,
                            $"Signed copy – {share.SnapshotName}", body, pdf, pdfFileName, EmailTypeSigned));
                    }
                    if (!string.IsNullOrWhiteSpace(share.RecipientMobile))
                    {
                        var text = WaCard(company,
                            $"Dear {signer},\n\n✅ Thank you. You signed the Scope of Work {B(share.SnapshotName)} on {B(signedOn)}.\n\n" +
                            $"📎 The signed copy is attached for your records.");
                        await SafeAsync(log, async () => await whatsApp.SendTextMessageAsync(share.RecipientMobile, text, ModuleCode, share.Id,
                            await DocUrlAsync(), pdfFileName, "Client portal"));
                    }

                    // Provider: each authorised signatory of the agreement
                    foreach (var sig in sow.Signatories)
                    {
                        var u = await users.GetByIdAsync(sig.Id);
                        if (u == null) continue;
                        var name = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName;
                        if (!string.IsNullOrWhiteSpace(u.Email))
                        {
                            var body = EmailShell(company, $@"
                                <p>Dear {Enc(name)},</p>
                                <p><strong>{Enc(sow.PartyName)}</strong> has signed the Scope of Work <strong>{Enc(share.SnapshotName)}</strong>.</p>
                                <table style='font-size:13px;color:#334155;margin:12px 0;'>
                                  <tr><td style='padding:2px 12px 2px 0;color:#64748b;'>Signed by</td><td>{Enc(signer)}{(string.IsNullOrWhiteSpace(share.SignerDesignation) ? "" : ", " + Enc(share.SignerDesignation))}</td></tr>
                                  <tr><td style='padding:2px 12px 2px 0;color:#64748b;'>Signed on</td><td>{signedOn}</td></tr>
                                  {(share.QuotationNo == null ? "" : $"<tr><td style='padding:2px 12px 2px 0;color:#64748b;'>Quotation</td><td>{Enc(share.QuotationNo)}</td></tr>")}
                                </table>
                                <p>The signed copy is attached. You are receiving this as an authorised signatory.</p>");
                            await SafeAsync(log, () => email.SendWithAttachmentAsync(u.Email, name,
                                $"Signed by client – {share.SnapshotName} ({sow.PartyName})", body, pdf, pdfFileName, EmailTypeSigned));
                        }
                        if (!string.IsNullOrWhiteSpace(u.PhoneNumber))
                        {
                            var text = WaCard(company,
                                $"Dear {name},\n\n✅ {B(sow.PartyName)} has signed the Scope of Work {B(share.SnapshotName)}.\n\n" +
                                $"✍️ Signed by: {signer}{(string.IsNullOrWhiteSpace(share.SignerDesignation) ? "" : ", " + share.SignerDesignation)}\n" +
                                $"📅 Signed on: {signedOn}\n" +
                                (share.QuotationNo == null ? "" : $"🧾 Quotation: {share.QuotationNo}\n") +
                                $"\n📎 The signed copy is attached. You are receiving this as an authorised signatory.");
                            await SafeAsync(log, async () => await whatsApp.SendTextMessageAsync(u.PhoneNumber, text, ModuleCode, share.Id,
                                await DocUrlAsync(), pdfFileName, "Client portal"));
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Sending signed scope of work copies failed for share {ShareId}", share.Id);
                }
            });
        }

        public void QueueRevisionRequested(ScopeOfWorkShare share, ClientScopeOfWork sow, string linksUrl)
        {
            _ = Task.Run(async () =>
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var sp = scope.ServiceProvider;
                var email = sp.GetRequiredService<IEmailService>();
                var whatsApp = sp.GetRequiredService<IWhatsAppService>();
                var users = sp.GetRequiredService<IUserRepository>();
                var log = sp.GetRequiredService<ILogger<ScopeOfWorkShareService>>();
                try
                {
                    var company = (await sp.GetRequiredService<ICompanySettingsRepository>().GetParentCompanyAsync())?.CompanyName ?? "Our team";
                    var when = (share.RevisionRequestedAt ?? DateTime.Now).ToString("dd MMM yyyy, hh:mm tt");
                    var by = share.RevisionRequestedBy ?? share.RecipientName ?? "The client";

                    // Whoever sent the link, plus every authorised signatory (once each).
                    var userIds = sow.Signatories.Select(s => s.Id).ToList();
                    if (share.SentBy.HasValue) userIds.Insert(0, share.SentBy.Value);
                    foreach (var uid in userIds.Distinct())
                    {
                        var u = await users.GetByIdAsync(uid);
                        if (u == null || !u.IsActive) continue;
                        var name = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName;
                        if (!string.IsNullOrWhiteSpace(u.Email))
                        {
                            var body = EmailShell(company, $@"
                                <p>Dear {Enc(name)},</p>
                                <p><strong>{Enc(sow.PartyName)}</strong> has sent the Scope of Work <strong>{Enc(share.SnapshotName)}</strong> back for revision instead of signing.</p>
                                <table style='font-size:13px;color:#334155;margin:12px 0;'>
                                  <tr><td style='padding:2px 12px 2px 0;color:#64748b;'>Requested by</td><td>{Enc(by)}</td></tr>
                                  <tr><td style='padding:2px 12px 2px 0;color:#64748b;'>Requested on</td><td>{when}</td></tr>
                                  {(share.QuotationNo == null ? "" : $"<tr><td style='padding:2px 12px 2px 0;color:#64748b;'>Quotation</td><td>{Enc(share.QuotationNo)}</td></tr>")}
                                </table>
                                <div style='background:#fffbeb;border-left:4px solid #f59e0b;padding:10px 14px;margin:12px 0;white-space:pre-wrap;'>{Enc(share.RevisionComments)}</div>
                                <p>Please update the agreement and send the revised version to the client for acceptance and signature.</p>
                                <p style='margin:20px 0;'><a href='{Enc(linksUrl)}' style='background:#4f46e5;color:#fff;padding:10px 18px;border-radius:8px;text-decoration:none;font-weight:600;'>Open agreement</a></p>");
                            await SafeAsync(log, () => email.SendAsync(u.Email, name,
                                $"Revision requested – {share.SnapshotName} ({sow.PartyName})", body, EmailTypeRevision));
                        }
                        if (!string.IsNullOrWhiteSpace(u.PhoneNumber))
                        {
                            var text = WaCard(company,
                                $"Dear {name},\n\n⚠️ {B(sow.PartyName)} has sent the Scope of Work {B(share.SnapshotName)} back for revision instead of signing.\n\n" +
                                $"👤 Requested by: {by}\n" +
                                $"📅 Requested on: {when}\n" +
                                (share.QuotationNo == null ? "" : $"🧾 Quotation: {share.QuotationNo}\n") +
                                $"\n💬 *Client comments:*\n{Quote(Helpers.HtmlText.Truncate(share.RevisionComments ?? "", 1500))}\n\n" +
                                $"Please update the agreement and send the revised version to the client.\n\n" +
                                $"👉 *Open agreement*\n{linksUrl}");
                            await SafeAsync(log, async () => await whatsApp.SendTextMessageAsync(u.PhoneNumber, text, ModuleCode, share.Id, sentBy: "Client portal"));
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.LogError(ex, "Revision-request notification failed for share {ShareId}", share.Id);
                }
            });
        }

        private static async Task SafeAsync(ILogger log, Func<Task> send)
        {
            try { await send(); }
            catch (Exception ex) { log.LogError(ex, "Scope of work signed-copy delivery failed"); }
        }

        // ── Helpers ────────────────────────────────────────────────────────

        /// <summary>
        /// 256-bit random link code, letters and digits only (64 hex chars). No '_', '-' or '~': WhatsApp treats
        /// those as formatting markers, which can stop the link from being tappable.
        /// </summary>
        internal static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        public string HashToken(string token) => Sha256Hex(token);

        private static string OtpHash(ScopeOfWorkShare share, string otp) => Sha256Hex($"{share.Id}:{share.TokenHash}:{otp}");

        /// <summary>Fingerprint of what the client is asked to sign (shown on the signed copy).</summary>
        private static string ContentFingerprint(ScopeOfWorkShare s, string? partyName) =>
            Sha256Hex(string.Join("\n", s.SnapshotName, partyName,
                s.SnapshotStartDate?.ToString("yyyy-MM-dd"), s.SnapshotEndDate?.ToString("yyyy-MM-dd"),
                s.SnapshotGoLiveDate?.ToString("yyyy-MM-dd"), s.SnapshotContent,
                s.QuotationSnapshotJson ?? "", s.LetterSnapshotJson ?? ""));

        internal static string Sha256Hex(string value) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

        public string MaskEmail(string? email)
        {
            if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) return string.Empty;
            var at = email.IndexOf('@');
            var user = email[..at];
            var shown = user.Length <= 2 ? user[..1] : user[..2];
            return shown + new string('•', Math.Max(2, user.Length - shown.Length)) + email[at..];
        }

        public string MaskMobile(string? mobile)
        {
            var digits = new string((mobile ?? string.Empty).Where(char.IsDigit).ToArray());
            return digits.Length < 4 ? string.Empty : new string('•', Math.Max(4, digits.Length - 4)) + digits[^4..];
        }

        private async Task<string> CompanyNameAsync()
        {
            try { return (await _company.GetParentCompanyAsync())?.CompanyName ?? "Our team"; }
            catch { return "Our team"; }
        }

        internal static string Enc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

        // ── WhatsApp layout (WhatsApp shows plain text with *bold*, _italic_, emoji and clickable links; no HTML or buttons) ──

        private const string WaRule = "━━━━━━━━━━━━";   // short enough not to wrap on a phone

        /// <summary>Same look as the email: company header, body, automated-message footer.</summary>
        internal static string WaCard(string company, string body) =>
            $"*{WaPlain(company).ToUpperInvariant()}*\n{WaRule}\n\n{body.Trim()}\n\n{WaRule}\n_This is an automated message from {WaPlain(company)}._";

        /// <summary>Bold text; formatting characters inside the value are removed so they can't break the layout.</summary>
        internal static string B(string? s) { var v = WaPlain(s); return v.Length == 0 ? "" : $"*{v}*"; }

        private static string WaPlain(string? s) => (s ?? string.Empty).Replace("*", "").Replace("~", "").Replace("`", "").Trim();

        /// <summary>Quote block: every line prefixed with "> ".</summary>
        internal static string Quote(string text) =>
            string.Join("\n", text.Replace("\r\n", "\n").Split('\n').Select(l => "> " + l.TrimEnd()));

        internal static string EmailShell(string company, string inner) => $@"
<div style='font-family:Segoe UI,Arial,sans-serif;background:#f1f5f9;padding:24px;'>
  <div style='max-width:560px;margin:0 auto;background:#ffffff;border-radius:12px;overflow:hidden;border:1px solid #e2e8f0;'>
    <div style='background:#1e293b;color:#ffffff;padding:16px 24px;font-weight:700;font-size:16px;'>{Enc(company)}</div>
    <div style='padding:24px;color:#1e293b;font-size:14px;line-height:1.6;'>{inner}</div>
    <div style='padding:12px 24px;background:#f8fafc;color:#94a3b8;font-size:11px;'>This is an automated message from {Enc(company)}.</div>
  </div>
</div>";
    }
}
