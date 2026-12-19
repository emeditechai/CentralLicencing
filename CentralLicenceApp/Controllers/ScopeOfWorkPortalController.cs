using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using CentralLicenceApp.Repositories;
using CentralLicenceApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace CentralLicenceApp.Controllers
{
    /// <summary>
    /// Public client portal for a Scope of Work link: /sow/{token}.
    /// Flow: open link → OTP to email + WhatsApp → read agreement → agree + sign → signed PDF to everyone.
    /// No login; access is the secret link plus a one-time code. Every step re-checks the link on the server.
    /// </summary>
    [AllowAnonymous]
    [CentralLicenceApp.Filters.SkipDynamicAuthorization] // public page: not a menu item, so no role permission applies
    [Route("sow/{token}")]
    public class ScopeOfWorkPortalController : Controller
    {
        private const int SessionMinutes = 30;
        private const int MaxUploadBytes = 2 * 1024 * 1024;
        private const int MaxTypedPngBytes = 400 * 1024;
        private static readonly Regex TokenPattern = new("^[A-Za-z0-9_-]{40,64}$", RegexOptions.Compiled);

        private readonly IScopeOfWorkShareRepository _shares;
        private readonly IClientScopeOfWorkRepository _sows;
        private readonly IScopeOfWorkShareService _service;
        private readonly IDocumentPdfService _pdf;
        private readonly ITimeLimitedDataProtector _protector;
        private readonly ILogger<ScopeOfWorkPortalController> _logger;

        public ScopeOfWorkPortalController(IScopeOfWorkShareRepository shares, IClientScopeOfWorkRepository sows,
            IScopeOfWorkShareService service, IDocumentPdfService pdf, IDataProtectionProvider dp,
            ILogger<ScopeOfWorkPortalController> logger)
        {
            _shares = shares;
            _sows = sows;
            _service = service;
            _pdf = pdf;
            _protector = dp.CreateProtector("ScopeOfWorkPortal.Session.v1").ToTimeLimitedDataProtector();
            _logger = logger;
        }

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            // The token is in the URL: keep it out of referrers, caches and search engines.
            var h = Response.Headers;
            h["Referrer-Policy"] = "no-referrer";
            h["Cache-Control"] = "no-store, no-cache, must-revalidate";
            h["Pragma"] = "no-cache";
            h["X-Robots-Tag"] = "noindex, nofollow";
            h["X-Content-Type-Options"] = "nosniff";
            base.OnActionExecuting(context);
        }

        // GET /sow/{token}
        [HttpGet("")]
        public async Task<IActionResult> Index(string token)
        {
            var share = await LoadAsync(token);
            if (share == null) return LinkUnavailable();
            if (HasSession(share)) return RedirectToAction(nameof(Document), new { token });
            if (!share.IsSigned && !share.IsOpen) return LinkUnavailable(share);

            // Not marked "Opened" here: WhatsApp link previews and email scanners also fetch this URL.
            return View("Index", await BuildGateModelAsync(share, token));
        }

        // POST /sow/{token}/otp
        [HttpPost("otp"), ValidateAntiForgeryToken]
        public async Task<IActionResult> SendOtp(string token)
        {
            var share = await LoadAsync(token);
            if (share == null || (!share.IsSigned && !share.IsOpen)) return LinkUnavailable(share);

            await _shares.MarkViewedAsync(share.Id); // a person asked for the code: the client really opened it
            var result = await _service.SendOtpAsync(share);
            if (result.Blocked != null)
                TempData["PortalError"] = result.Blocked;
            else if (!result.Sent)
                TempData["PortalError"] = "We couldn't send the code right now. Please try again in a minute or contact the sender.";
            else
            {
                var where = new[]
                {
                    result.EmailSent ? _service.MaskEmail(share.RecipientEmail) : null,
                    result.WhatsAppSent ? "WhatsApp " + _service.MaskMobile(share.RecipientMobile) : null
                }.Where(x => !string.IsNullOrEmpty(x));
                TempData["PortalInfo"] = $"We sent a 6-digit code to {string.Join(" and ", where)}. It is valid for {ScopeOfWorkShareService.OtpValidMinutes} minutes.";
                TempData["OtpSent"] = true;
            }
            return RedirectToAction(nameof(Index), new { token });
        }

        // POST /sow/{token}/verify
        [HttpPost("verify"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Verify(string token, string? otp)
        {
            var share = await LoadAsync(token);
            if (share == null || (!share.IsSigned && !share.IsOpen)) return LinkUnavailable(share);

            var result = await _service.VerifyOtpAsync(share, otp);
            switch (result)
            {
                case OtpVerifyResult.Ok:
                    SetSession(share);
                    return RedirectToAction(nameof(Document), new { token });
                case OtpVerifyResult.Expired:
                    TempData["PortalError"] = "This code has expired. Please request a new one.";
                    break;
                case OtpVerifyResult.TooManyAttempts:
                    TempData["PortalError"] = "Too many incorrect attempts. Please request a new code.";
                    break;
                case OtpVerifyResult.NotRequested:
                    TempData["PortalError"] = "Please request a code first.";
                    break;
                default:
                    TempData["PortalError"] = "That code is not correct. Please check and try again.";
                    TempData["OtpSent"] = true;
                    break;
            }
            return RedirectToAction(nameof(Index), new { token });
        }

        // GET /sow/{token}/document
        [HttpGet("document")]
        public async Task<IActionResult> Document(string token)
        {
            var share = await LoadAsync(token);
            if (share == null) return LinkUnavailable();
            if (!HasSession(share)) return RedirectToAction(nameof(Index), new { token });
            if (!share.IsSigned && !share.IsOpen) { ClearSession(share); return LinkUnavailable(share); }

            var sow = await _sows.GetByIdAsync(share.ScopeOfWorkId);
            if (sow == null) return LinkUnavailable();

            ViewBag.Token = token;
            return View("Document", new ScopeOfWorkDocumentModel
            {
                Sow = sow,
                Share = share,
                ClientSignatureDataUri = share.IsSigned ? _service.SignatureDataUri(share.SignatureFile) : null,
                HideToolbar = true
            });
        }

        // POST /sow/{token}/sign
        [HttpPost("sign"), ValidateAntiForgeryToken]
        [RequestSizeLimit(4 * 1024 * 1024)]
        public async Task<IActionResult> Sign(string token, bool agree, string? signerName, string? signerDesignation,
                                              string? signatureMethod, IFormFile? signatureFile, string? typedSignature)
        {
            var share = await LoadAsync(token);
            if (share == null) return LinkUnavailable();
            if (!HasSession(share)) return RedirectToAction(nameof(Index), new { token });
            if (share.IsSigned) return RedirectToAction(nameof(Document), new { token });
            if (!share.IsOpen) { ClearSession(share); return LinkUnavailable(share); }

            // ── Validation (all mandatory) ──
            signerName = Regex.Replace(signerName ?? "", @"\s+", " ").Trim();
            signerDesignation = Regex.Replace(signerDesignation ?? "", @"\s+", " ").Trim();
            string? error = null;
            if (!agree) error = "Please confirm that you have read and agree to the Scope of Work.";
            else if (signerName.Length < 2 || signerName.Length > 100) error = "Enter your full name (2–100 characters).";
            else if (signerDesignation.Length > 100) error = "Designation can be at most 100 characters.";

            byte[]? sigBytes = null;
            string sigExt = ".png";
            var method = signatureMethod == "Typed" ? "Typed" : signatureMethod == "Upload" ? "Upload" : null;
            if (error == null)
            {
                if (method == "Upload")
                    (sigBytes, sigExt, error) = await ReadUploadedSignatureAsync(signatureFile);
                else if (method == "Typed")
                    (sigBytes, error) = ReadTypedSignature(typedSignature);
                else
                    error = "Please add your signature: upload an image or choose a style for your typed name.";
            }

            if (error != null)
            {
                TempData["PortalError"] = error;
                TempData["SignerName"] = signerName;
                TempData["SignerDesignation"] = signerDesignation;
                return RedirectToAction(nameof(Document), new { token });
            }

            // ── Save ──
            share.SignerName = signerName;
            share.SignerDesignation = string.IsNullOrEmpty(signerDesignation) ? null : signerDesignation;
            share.SignatureMethod = method;
            share.SignatureFile = await _service.SaveSignatureAsync(sigBytes!, sigExt);
            share.SignerIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var ua = Request.Headers.UserAgent.ToString();
            share.SignerUserAgent = ua.Length > 500 ? ua[..500] : ua;

            if (!await _shares.SignAsync(share))
            {
                // Signed in another tab, or cancelled/expired a moment ago.
                return RedirectToAction(nameof(Document), new { token });
            }

            // ── Signed PDF + copies to client and signatories ──
            var signed = (await _shares.GetByIdAsync(share.Id))!;
            var sow = (await _sows.GetByIdAsync(signed.ScopeOfWorkId))!;
            try
            {
                var pdf = await _pdf.RenderScopeOfWorkPdfAsync(new ScopeOfWorkDocumentModel
                {
                    Sow = sow,
                    Share = signed,
                    ClientSignatureDataUri = _service.SignatureDataUri(signed.SignatureFile)
                });
                var file = await _service.SaveSignedPdfAsync(signed.Id, pdf);
                await _shares.SetSignedPdfAsync(signed.Id, file);
                signed.SignedPdfFile = file;
                _service.QueueSignedCopy(signed, sow, pdf, SafePdfName(signed.SnapshotName));
            }
            catch (Exception ex)
            {
                // The signature is saved; staff can still open the signed copy. Log so the PDF/copies can be re-sent.
                _logger.LogError(ex, "Signed PDF generation/distribution failed for scope of work share {ShareId}", signed.Id);
            }

            TempData["PortalSigned"] = true;
            return RedirectToAction(nameof(Document), new { token });
        }

        // POST /sow/{token}/revise  (send the agreement back to the provider with comments instead of signing)
        [HttpPost("revise"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Revise(string token, string? requestedBy, string? comments)
        {
            var share = await LoadAsync(token);
            if (share == null) return LinkUnavailable();
            if (!HasSession(share)) return RedirectToAction(nameof(Index), new { token });
            if (share.IsSigned) return RedirectToAction(nameof(Document), new { token });
            if (!share.IsOpen) { ClearSession(share); return LinkUnavailable(share); }

            requestedBy = Regex.Replace(requestedBy ?? "", @"\s+", " ").Trim();
            comments = (comments ?? "").Replace("\r\n", "\n").Trim();
            string? error = null;
            if (requestedBy.Length < 2 || requestedBy.Length > 100) error = "Enter your full name (2–100 characters).";
            else if (comments.Length < 10) error = "Please describe the changes you need (at least 10 characters).";
            else if (comments.Length > 2000) error = "Comments can be at most 2000 characters.";
            if (error != null)
            {
                TempData["PortalError"] = error;
                TempData["ReviseName"] = requestedBy;
                TempData["ReviseComments"] = comments;
                TempData["ReviseOpen"] = true;
                return RedirectToAction(nameof(Document), new { token });
            }

            if (await _shares.RequestRevisionAsync(share.Id, requestedBy, comments))
            {
                var updated = (await _shares.GetByIdAsync(share.Id))!;
                var sow = await _sows.GetByIdAsync(updated.ScopeOfWorkId);
                if (sow != null)
                {
                    var linksUrl = updated.QuotationId.HasValue
                        ? $"{Request.Scheme}://{Request.Host}{Request.PathBase}/Quotation/Details/{updated.QuotationId}#scope-of-work"
                        : $"{Request.Scheme}://{Request.Host}{Request.PathBase}/ClientScopeOfWork/Links/{sow.Id}";
                    _service.QueueRevisionRequested(updated, sow, linksUrl);
                }
                TempData["PortalRevisionSent"] = true;
            }
            ClearSession(share);
            return RedirectToAction(nameof(Index), new { token });
        }

        // GET /sow/{token}/pdf
        [HttpGet("pdf")]
        public async Task<IActionResult> Pdf(string token)
        {
            var share = await LoadAsync(token);
            if (share == null || !HasSession(share)) return RedirectToAction(nameof(Index), new { token });
            var path = _service.SignedPdfPath(share.SignedPdfFile);
            if (!share.IsSigned || path == null) return NotFound();
            return PhysicalFile(path, "application/pdf", SafePdfName(share.SnapshotName));
        }

        // ── helpers ────────────────────────────────────────────────────────

        private async Task<ScopeOfWorkShare?> LoadAsync(string? token)
        {
            if (string.IsNullOrEmpty(token) || !TokenPattern.IsMatch(token)) return null;
            return await _shares.GetByTokenHashAsync(_service.HashToken(token));
        }

        private async Task<PortalGateModel> BuildGateModelAsync(ScopeOfWorkShare share, string token)
        {
            var sow = await _sows.GetByIdAsync(share.ScopeOfWorkId);
            return new PortalGateModel
            {
                Token = token,
                Title = share.SnapshotName,
                ClientName = sow?.PartyName,
                IsSigned = share.IsSigned,
                MaskedEmail = _service.MaskEmail(share.RecipientEmail),
                MaskedMobile = _service.MaskMobile(share.RecipientMobile),
                OtpRequested = TempData.Peek("OtpSent") is true || (share.OtpExpiresAt.HasValue && share.OtpExpiresAt > DateTime.Now),
                ResendInSeconds = share.OtpLastSentAt.HasValue
                    ? Math.Max(0, ScopeOfWorkShareService.OtpResendSeconds - (int)(DateTime.Now - share.OtpLastSentAt.Value).TotalSeconds)
                    : 0,
                HeaderImagePath = sow?.HeaderImagePath
            };
        }

        private IActionResult LinkUnavailable(ScopeOfWorkShare? share = null)
        {
            Response.StatusCode = share == null ? StatusCodes.Status404NotFound
                                : share.IsRevisionRequested ? StatusCodes.Status200OK : StatusCodes.Status410Gone;
            ViewBag.Reason = share == null ? "invalid" : share.IsRevisionRequested ? "revision" : share.IsRevoked ? "revoked" : share.IsExpired ? "expired" : "invalid";
            ViewBag.Share = share;
            ViewBag.JustSent = TempData["PortalRevisionSent"] is true;
            return View("Unavailable");
        }

        private string CookieName(ScopeOfWorkShare s) => $"sow_{s.Id}";

        private void SetSession(ScopeOfWorkShare share)
        {
            var value = _protector.Protect($"{share.Id}:{share.TokenHash}", TimeSpan.FromMinutes(SessionMinutes));
            Response.Cookies.Append(CookieName(share), value, new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = "/sow",
                IsEssential = true,
                MaxAge = TimeSpan.FromMinutes(SessionMinutes)
            });
        }

        private bool HasSession(ScopeOfWorkShare share)
        {
            if (!Request.Cookies.TryGetValue(CookieName(share), out var raw) || string.IsNullOrEmpty(raw)) return false;
            try { return _protector.Unprotect(raw) == $"{share.Id}:{share.TokenHash}"; }
            catch { return false; }
        }

        private void ClearSession(ScopeOfWorkShare share) =>
            Response.Cookies.Delete(CookieName(share), new CookieOptions { Path = "/sow" });

        internal static async Task<(byte[]? Bytes, string Ext, string? Error)> ReadUploadedSignatureAsync(IFormFile? file)
        {
            if (file == null || file.Length == 0) return (null, "", "Choose a signature image to upload.");
            if (file.Length > MaxUploadBytes) return (null, "", "Signature image must be 2 MB or smaller.");
            var ext = System.IO.Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg")) return (null, "", "Signature must be a PNG or JPG image.");

            await using var ms = new System.IO.MemoryStream();
            await file.CopyToAsync(ms);
            var bytes = ms.ToArray();
            var isPng = bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
            var isJpg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
            if (!isPng && !isJpg) return (null, "", "The signature file is not a valid image.");
            return (bytes, isPng ? ".png" : ".jpg", null);
        }

        internal static (byte[]? Bytes, string? Error) ReadTypedSignature(string? dataUrl)
        {
            const string prefix = "data:image/png;base64,";
            if (string.IsNullOrEmpty(dataUrl) || !dataUrl.StartsWith(prefix, StringComparison.Ordinal))
                return (null, "Type your name and choose a signature style.");
            try
            {
                var bytes = Convert.FromBase64String(dataUrl[prefix.Length..]);
                if (bytes.Length > MaxTypedPngBytes) return (null, "The signature is too large. Please choose a style again.");
                if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
                    return (null, "The signature could not be read. Please choose a style again.");
                return (bytes, null);
            }
            catch (FormatException)
            {
                return (null, "The signature could not be read. Please choose a style again.");
            }
        }

        private static string SafePdfName(string title)
        {
            var name = $"ScopeOfWork_{title}_Signed.pdf";
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            return name.Replace(' ', '_');
        }
    }

    public class PortalGateModel
    {
        public string Token { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? ClientName { get; set; }
        public bool IsSigned { get; set; }
        public string MaskedEmail { get; set; } = string.Empty;
        public string MaskedMobile { get; set; } = string.Empty;
        public bool OtpRequested { get; set; }
        public int ResendInSeconds { get; set; }
        public string? HeaderImagePath { get; set; }
    }
}
