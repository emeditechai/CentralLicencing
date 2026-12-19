using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using CentralLicenceApp.Helpers;
using CentralLicenceApp.Models;
using CentralLicenceApp.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static CentralLicenceApp.Services.ScopeOfWorkShareService;   // same link/OTP rules and message layout as Scope of Work

namespace CentralLicenceApp.Services
{
    public interface IOfferLetterShareService
    {
        /// <summary>Fills the letter's fields; <paramref name="missing"/> style list says which have no value.</summary>
        Task<(OfferLetterDocument Doc, List<string> Missing)> BuildDocumentAsync(OfferLetter letter);
        /// <summary>Freezes the letter, creates a secure link and sends it. Null when the letter is already signed.</summary>
        Task<ShareSendResult?> SendLinkAsync(OfferLetter letter, OfferLetterDocument doc, string recipientName, string? email, string? mobile,
            bool viaEmail, bool viaWhatsApp, string baseUrl, int? userId, string? sentByName);
        Task<OtpSendResult> SendOtpAsync(OfferLetterShare share);
        Task<OtpVerifyResult> VerifyOtpAsync(OfferLetterShare share, string? code);
        Task<string> SaveSignatureAsync(byte[] bytes, string extension);
        string? SignatureDataUri(string? fileName);
        Task<string> SaveSignedPdfAsync(int shareId, byte[] pdf);
        string? SignedPdfPath(string? fileName);
        /// <summary>Background: signed PDF to the candidate, the sender and each signatory.</summary>
        void QueueSignedCopy(OfferLetterShare share, byte[] pdf, string pdfFileName);
        /// <summary>Background: tells the sender and signatories that the candidate asked for changes.</summary>
        void QueueRevisionRequested(OfferLetterShare share, string linksUrl);
        string HashToken(string token);
    }

    public class OfferLetterShareService : IOfferLetterShareService
    {
        private const string ModuleCode = "OFFER";
        public const string EmailTypeLink = "Offer Letter Link";
        public const string EmailTypeOtp = "Offer Letter OTP";
        public const string EmailTypeSigned = "Offer Letter Signed";
        public const string EmailTypeRevision = "Offer Letter Revision";

        private readonly IOfferLetterRepository _repo;
        private readonly IUserRepository _users;
        private readonly IEmailService _email;
        private readonly IWhatsAppService _whatsApp;
        private readonly ICompanySettingsRepository _company;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<OfferLetterShareService> _logger;

        public OfferLetterShareService(IOfferLetterRepository repo, IUserRepository users, IEmailService email, IWhatsAppService whatsApp,
            ICompanySettingsRepository company, IServiceScopeFactory scopeFactory, IWebHostEnvironment env, ILogger<OfferLetterShareService> logger)
        {
            _repo = repo; _users = users; _email = email; _whatsApp = whatsApp;
            _company = company; _scopeFactory = scopeFactory; _env = env; _logger = logger;
        }

        private string SignatureDir => Path.Combine(_env.ContentRootPath, "PdfStore", "OfferLetterSignatures");
        private string SignedPdfDir => Path.Combine(_env.ContentRootPath, "PdfStore", "OfferLetters");

        public async Task<(OfferLetterDocument Doc, List<string> Missing)> BuildDocumentAsync(OfferLetter letter)
        {
            var signatories = new List<OfferLetterSignatory>();
            foreach (var id in letter.GetSignatoryUserIds())
                if (await _users.GetByIdAsync(id) is { } u)
                    signatories.Add(new OfferLetterSignatory { Id = u.Id, Name = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName!, SignaturePath = u.DigitalSignaturePath });
            var doc = OfferLetterMerge.Build(letter, await _company.GetParentCompanyAsync(), signatories, out var missing);
            return (doc, missing);
        }

        // ── Send link ──

        public async Task<ShareSendResult?> SendLinkAsync(OfferLetter letter, OfferLetterDocument doc, string recipientName, string? email, string? mobile,
            bool viaEmail, bool viaWhatsApp, string baseUrl, int? userId, string? sentByName)
        {
            var isRevision = (await _repo.GetSharesAsync(letter.Id)).FirstOrDefault()?.IsRevisionRequested == true;
            var token = NewToken();
            var json = JsonSerializer.Serialize(doc);
            var share = new OfferLetterShare
            {
                OfferLetterId = letter.Id, TokenHash = HashToken(token), RecipientName = recipientName,
                RecipientEmail = email, RecipientMobile = mobile, SentViaEmail = viaEmail, SentViaWhatsApp = viaWhatsApp,
                SentBy = userId, SentAt = DateTime.Now, ExpiresAt = DateTime.Now.AddDays(LinkValidDays),
                SnapshotJson = json, ContentHash = Sha256Hex(json)
            };
            var created = await _repo.CreateShareAsync(share);
            if (created == null) return null;
            var id = created.Value;

            var link = $"{baseUrl.TrimEnd('/')}/offer/{token}";
            var company = CompanyName(doc);
            var result = new ShareSendResult { ShareId = id, Link = link };
            var expires = share.ExpiresAt.ToString("dd MMM yyyy");
            var kind = doc.TypeLabel;

            if (viaEmail && email != null)
            {
                var subject = $"{(isRevision ? "Revised " : "")}{kind} – {doc.Position} – {company}";
                var intro = isRevision
                    ? $"<strong>{Enc(company)}</strong> has revised your <strong>{kind}</strong> for the position of <strong>{Enc(doc.Position)}</strong> based on your comments. Please review the updated letter and sign, or request further changes."
                    : $"<strong>{Enc(company)}</strong> has issued your <strong>{kind}</strong> for the position of <strong>{Enc(doc.Position)}</strong>. Please review the letter and sign it to accept.";
                var body = EmailShell(company, $@"
                    <p>Dear {Enc(recipientName)},</p>
                    <p>{intro}</p>
                    <p style='margin:24px 0;'><a href='{Enc(link)}' style='background:#4f46e5;color:#fff;padding:12px 22px;border-radius:8px;text-decoration:none;font-weight:600;display:inline-block;'>Review &amp; Sign</a></p>
                    <p style='color:#475569;font-size:13px;'>For your security, a one-time code (OTP) will be sent to you when you open the link.
                    The link is valid until <strong>{expires}</strong>.</p>
                    <p style='color:#94a3b8;font-size:12px;'>If the button does not work, copy this link into your browser:<br/>{Enc(link)}</p>");
                _ = Task.Run(async () =>
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    try { await scope.ServiceProvider.GetRequiredService<IEmailService>().SendAsync(email, recipientName, subject, body, EmailTypeLink); }
                    catch (Exception ex) { _logger.LogError(ex, "Offer letter link email failed for share {ShareId}", id); }
                });
                result.EmailQueued = true;
            }

            if (viaWhatsApp && mobile != null)
            {
                var intro = isRevision
                    ? $"{B(company)} has revised your {kind} for the position of {B(doc.Position)} based on your comments. Please review the updated letter and sign, or request further changes."
                    : $"{B(company)} has issued your {kind} for the position of {B(doc.Position)}. Please review the letter and sign it to accept.";
                var text = WaCard(company,
                    $"Dear {recipientName},\n\n{intro}\n\n👉 *Review & Sign* (tap the link):\n\n{link}\n\n" +
                    $"🔒 For your security, a one-time code (OTP) will be sent to you when you open the link.\n📅 Link valid until {B(expires)}");
                var wa = await _whatsApp.SendTextMessageAsync(mobile, text, ModuleCode, id, sentBy: sentByName);
                result.WhatsAppSent = wa.Success;
                result.WhatsAppError = wa.Success ? null : wa.ErrorMessage;
            }
            return result;
        }

        // ── OTP ──

        public async Task<OtpSendResult> SendOtpAsync(OfferLetterShare share)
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

            var doc = share.GetDocument();
            var company = CompanyName(doc);
            var kind = doc.TypeLabel;
            var result = new OtpSendResult();
            if (!string.IsNullOrWhiteSpace(share.RecipientEmail))
            {
                var body = EmailShell(company, $@"
                    <p>Dear {Enc(share.RecipientName)},</p>
                    <p>Use this code to open your {kind}:</p>
                    <p style='font-size:30px;font-weight:700;letter-spacing:8px;color:#1e293b;margin:18px 0;'>{otp}</p>
                    <p style='color:#475569;font-size:13px;'>The code is valid for {OtpValidMinutes} minutes. Do not share it with anyone.
                    If you did not request it, you can ignore this email.</p>");
                try
                {
                    await _email.SendAsync(share.RecipientEmail, share.RecipientName ?? share.RecipientEmail, $"{otp} is your verification code – {kind}", body, EmailTypeOtp);
                    result.EmailSent = true;
                }
                catch (Exception ex) { _logger.LogError(ex, "OTP email failed for offer letter share {ShareId}", share.Id); }
            }
            if (!string.IsNullOrWhiteSpace(share.RecipientMobile))
            {
                var text = WaCard(company, $"Dear {share.RecipientName},\n\nUse this code to open your {kind}:\n\n🔑 *{otp}*\n\n⏱ Valid for {OtpValidMinutes} minutes.\n" +
                    "⚠️ Do not share this code with anyone. If you did not request it, you can ignore this message.");
                var wa = await _whatsApp.SendTextMessageAsync(share.RecipientMobile, text, ModuleCode, share.Id, sentBy: "Candidate portal");
                result.WhatsAppSent = wa.Success;
                result.WhatsAppError = wa.Success ? null : wa.ErrorMessage;
            }
            return result;
        }

        public async Task<OtpVerifyResult> VerifyOtpAsync(OfferLetterShare share, string? code)
        {
            if (string.IsNullOrEmpty(share.OtpHash) || !share.OtpExpiresAt.HasValue) return OtpVerifyResult.NotRequested;
            if (DateTime.Now > share.OtpExpiresAt.Value) return OtpVerifyResult.Expired;
            // Count the attempt first, so parallel guesses can't get past the limit.
            if (!await _repo.TryUseOtpAttemptAsync(share.Id, OtpMaxAttempts)) return OtpVerifyResult.TooManyAttempts;

            var clean = new string((code ?? "").Where(char.IsAsciiDigit).ToArray());
            var ok = clean.Length == 6 && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(OtpHash(share, clean)), Encoding.ASCII.GetBytes(share.OtpHash));
            if (!ok) return share.OtpAttempts + 1 >= OtpMaxAttempts ? OtpVerifyResult.TooManyAttempts : OtpVerifyResult.Invalid;
            return await _repo.MarkVerifiedAsync(share.Id, share.OtpHash) ? OtpVerifyResult.Ok : OtpVerifyResult.NotRequested;
        }

        private static string OtpHash(OfferLetterShare share, string otp) => Sha256Hex($"offer:{share.Id}:{share.TokenHash}:{otp}");

        // ── Files (outside wwwroot) ──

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
            var name = $"Letter_Signed_{shareId}_{DateTime.Now:yyyyMMddHHmmss}.pdf";
            await File.WriteAllBytesAsync(Path.Combine(SignedPdfDir, name), pdf);
            return name;
        }

        public string? SignedPdfPath(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            var path = Path.Combine(SignedPdfDir, Path.GetFileName(fileName));
            return File.Exists(path) ? path : null;
        }

        // ── Notifications ──

        public void QueueSignedCopy(OfferLetterShare share, byte[] pdf, string pdfFileName) => RunInBackground(share, async (email, whatsApp, users) =>
        {
            var doc = share.GetDocument();
            var company = CompanyName(doc);
            var kind = doc.TypeLabel;
            var signedOn = (share.SignedAt ?? DateTime.Now).ToString("dd MMM yyyy, hh:mm tt");
            var signer = share.SignerName ?? doc.CandidateName;
            string? docUrl = null;
            async Task<string?> DocUrlAsync() => docUrl ??= await whatsApp.UploadMediaAsync(pdf, "application/pdf");

            if (!string.IsNullOrWhiteSpace(share.RecipientEmail))
                await SafeAsync(() => email.SendWithAttachmentAsync(share.RecipientEmail, signer, $"Signed copy – {kind} – {doc.Position}", EmailShell(company, $@"
                    <p>Dear {Enc(signer)},</p>
                    <p>Thank you. You accepted and signed your {kind} for the position of <strong>{Enc(doc.Position)}</strong> on <strong>{signedOn}</strong>.</p>
                    <p>The signed copy is attached for your records.</p>"), pdf, pdfFileName, EmailTypeSigned));
            if (!string.IsNullOrWhiteSpace(share.RecipientMobile))
                await SafeAsync(async () => await whatsApp.SendTextMessageAsync(share.RecipientMobile,
                    WaCard(company, $"Dear {signer},\n\n✅ Thank you. You accepted and signed your {kind} for the position of {B(doc.Position)} on {B(signedOn)}.\n\n📎 The signed copy is attached for your records."),
                    ModuleCode, share.Id, await DocUrlAsync(), pdfFileName, "Candidate portal"));

            foreach (var (name, mail, phone) in await StaffAsync(users, share, doc))
            {
                if (mail != null)
                    await SafeAsync(() => email.SendWithAttachmentAsync(mail, name, $"{kind} accepted – {doc.CandidateName} ({doc.Position})", EmailShell(company, $@"
                        <p>Dear {Enc(name)},</p>
                        <p><strong>{Enc(doc.CandidateName)}</strong> has accepted and signed the {kind} <strong>{Enc(doc.LetterNo)}</strong> for the position of <strong>{Enc(doc.Position)}</strong> on {signedOn}.</p>
                        <p>The signed copy is attached.</p>"), pdf, pdfFileName, EmailTypeSigned));
                if (phone != null)
                    await SafeAsync(async () => await whatsApp.SendTextMessageAsync(phone,
                        WaCard(company, $"Dear {name},\n\n✅ {B(doc.CandidateName)} has accepted and signed the {kind} {B(doc.LetterNo)}.\n\n💼 Position: {doc.Position}\n📅 Signed on: {signedOn}\n\n📎 The signed copy is attached."),
                        ModuleCode, share.Id, await DocUrlAsync(), pdfFileName, "Candidate portal"));
            }
        });

        public void QueueRevisionRequested(OfferLetterShare share, string linksUrl) => RunInBackground(share, async (email, whatsApp, users) =>
        {
            var doc = share.GetDocument();
            var company = CompanyName(doc);
            var kind = doc.TypeLabel;
            var when = (share.RevisionRequestedAt ?? DateTime.Now).ToString("dd MMM yyyy, hh:mm tt");
            foreach (var (name, mail, phone) in await StaffAsync(users, share, doc))
            {
                if (mail != null)
                    await SafeAsync(() => email.SendAsync(mail, name, $"Changes requested – {kind} – {doc.CandidateName}", EmailShell(company, $@"
                        <p>Dear {Enc(name)},</p>
                        <p><strong>{Enc(doc.CandidateName)}</strong> has sent the {kind} <strong>{Enc(doc.LetterNo)}</strong> ({Enc(doc.Position)}) back with comments on {when} instead of signing.</p>
                        <div style='background:#fffbeb;border-left:4px solid #f59e0b;padding:10px 14px;margin:12px 0;white-space:pre-wrap;'>{Enc(share.RevisionComments)}</div>
                        <p style='margin:20px 0;'><a href='{Enc(linksUrl)}' style='background:#4f46e5;color:#fff;padding:10px 18px;border-radius:8px;text-decoration:none;font-weight:600;'>Open letter</a></p>"), EmailTypeRevision));
                if (phone != null)
                    await SafeAsync(async () => await whatsApp.SendTextMessageAsync(phone,
                        WaCard(company, $"Dear {name},\n\n⚠️ {B(doc.CandidateName)} has sent the {kind} {B(doc.LetterNo)} back with comments instead of signing.\n\n💼 Position: {doc.Position}\n📅 {when}\n\n" +
                            $"💬 *Comments:*\n{Quote(HtmlText.Truncate(share.RevisionComments ?? "", 1500))}\n\n👉 *Open letter*\n{linksUrl}"),
                        ModuleCode, share.Id, sentBy: "Candidate portal"));
            }
        });

        /// <summary>Whoever sent the link plus every signatory, once each.</summary>
        private static async Task<List<(string Name, string? Email, string? Phone)>> StaffAsync(IUserRepository users, OfferLetterShare share, OfferLetterDocument doc)
        {
            var ids = doc.Signatories.Select(s => s.Id).ToList();
            if (share.SentBy.HasValue) ids.Insert(0, share.SentBy.Value);
            var list = new List<(string, string?, string?)>();
            foreach (var id in ids.Distinct())
                if (await users.GetByIdAsync(id) is { IsActive: true } u)
                    list.Add((string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName!, string.IsNullOrWhiteSpace(u.Email) ? null : u.Email, string.IsNullOrWhiteSpace(u.PhoneNumber) ? null : u.PhoneNumber));
            return list;
        }

        private void RunInBackground(OfferLetterShare share, Func<IEmailService, IWhatsAppService, IUserRepository, Task> work) => _ = Task.Run(async () =>
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var sp = scope.ServiceProvider;
                await work(sp.GetRequiredService<IEmailService>(), sp.GetRequiredService<IWhatsAppService>(), sp.GetRequiredService<IUserRepository>());
            }
            catch (Exception ex) { _logger.LogError(ex, "Offer letter notification failed for share {ShareId}", share.Id); }
        });

        private async Task SafeAsync(Func<Task> send)
        {
            try { await send(); }
            catch (Exception ex) { _logger.LogError(ex, "Offer letter notification could not be delivered"); }
        }

        private static string CompanyName(OfferLetterDocument doc) => string.IsNullOrWhiteSpace(doc.CompanyName) ? "Our team" : doc.CompanyName;
        public string HashToken(string token) => Sha256Hex(token);
    }
}
