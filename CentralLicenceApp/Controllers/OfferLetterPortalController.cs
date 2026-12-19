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
    /// Public candidate portal for an offer / appointment letter link: /offer/{token}. Same flow as the Scope of Work portal:
    /// open link → OTP to email + WhatsApp → read letter → accept + sign → signed PDF to everyone.
    /// No login; access is the secret link plus a one-time code. Every step re-checks the link on the server.
    /// </summary>
    [AllowAnonymous]
    [CentralLicenceApp.Filters.SkipDynamicAuthorization] // public page: not a menu item, so no role permission applies
    [Route("offer/{token}")]
    public class OfferLetterPortalController : Controller
    {
        private const int SessionMinutes = 30;
        private static readonly Regex TokenPattern = new("^[A-Za-z0-9_-]{40,64}$", RegexOptions.Compiled);

        private readonly IOfferLetterRepository _shares;
        private readonly IOfferLetterShareService _service;
        private readonly IScopeOfWorkShareService _masks;   // only for masking email / mobile
        private readonly IDocumentPdfService _pdf;
        private readonly ITimeLimitedDataProtector _protector;
        private readonly ILogger<OfferLetterPortalController> _logger;

        public OfferLetterPortalController(IOfferLetterRepository shares,
            IOfferLetterShareService service, IScopeOfWorkShareService masks, IDocumentPdfService pdf, IDataProtectionProvider dp,
            ILogger<OfferLetterPortalController> logger)
        {
            _shares = shares;
            _service = service;
            _masks = masks;
            _pdf = pdf;
            _protector = dp.CreateProtector("OfferLetterPortal.Session.v1").ToTimeLimitedDataProtector();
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

        // GET /offer/{token}
        [HttpGet("")]
        public async Task<IActionResult> Index(string token)
        {
            var share = await LoadAsync(token);
            if (share == null) return LinkUnavailable();
            if (HasSession(share)) return RedirectToAction(nameof(Document), new { token });
            if (!share.IsSigned && !share.IsOpen) return LinkUnavailable(share);

            // Not marked "Opened" here: WhatsApp link previews and email scanners also fetch this URL.
            return View("Index", BuildGateModel(share, token));
        }

        // POST /offer/{token}/otp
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
                    result.EmailSent ? _masks.MaskEmail(share.RecipientEmail) : null,
                    result.WhatsAppSent ? "WhatsApp " + _masks.MaskMobile(share.RecipientMobile) : null
                }.Where(x => !string.IsNullOrEmpty(x));
                TempData["PortalInfo"] = $"We sent a 6-digit code to {string.Join(" and ", where)}. It is valid for {ScopeOfWorkShareService.OtpValidMinutes} minutes.";
                TempData["OtpSent"] = true;
            }
            return RedirectToAction(nameof(Index), new { token });
        }

        // POST /offer/{token}/verify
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

        // GET /offer/{token}/document
        [HttpGet("document")]
        public async Task<IActionResult> Document(string token)
        {
            var share = await LoadAsync(token);
            if (share == null) return LinkUnavailable();
            if (!HasSession(share)) return RedirectToAction(nameof(Index), new { token });
            if (!share.IsSigned && !share.IsOpen) { ClearSession(share); return LinkUnavailable(share); }

            ViewBag.Token = token;
            return View("Document", new OfferLetterViewModel
            {
                Doc = share.GetDocument(),
                Share = share,
                CandidateSignatureDataUri = share.IsSigned ? _service.SignatureDataUri(share.SignatureFile) : null,
                HideToolbar = true
            });
        }

        // POST /offer/{token}/sign
        [HttpPost("sign"), ValidateAntiForgeryToken]
        [RequestSizeLimit(4 * 1024 * 1024)]
        public async Task<IActionResult> Sign(string token, bool agree, string? signerName,
                                              string? signatureMethod, IFormFile? signatureFile, string? typedSignature)
        {
            var share = await LoadAsync(token);
            if (share == null) return LinkUnavailable();
            if (!HasSession(share)) return RedirectToAction(nameof(Index), new { token });
            if (share.IsSigned) return RedirectToAction(nameof(Document), new { token });
            if (!share.IsOpen) { ClearSession(share); return LinkUnavailable(share); }

            // ── Validation (all mandatory) ──
            signerName = Regex.Replace(signerName ?? "", @"\s+", " ").Trim();
            string? error = null;
            if (!agree) error = "Please confirm that you have read and accept the letter.";
            else if (signerName.Length < 2 || signerName.Length > 100) error = "Enter your full name (2–100 characters).";

            byte[]? sigBytes = null;
            string sigExt = ".png";
            var method = signatureMethod == "Typed" ? "Typed" : signatureMethod == "Upload" ? "Upload" : null;
            if (error == null)
            {
                if (method == "Upload")
                    (sigBytes, sigExt, error) = await ScopeOfWorkPortalController.ReadUploadedSignatureAsync(signatureFile);
                else if (method == "Typed")
                    (sigBytes, error) = ScopeOfWorkPortalController.ReadTypedSignature(typedSignature);
                else
                    error = "Please add your signature: upload an image or choose a style for your typed name.";
            }

            if (error != null)
            {
                TempData["PortalError"] = error;
                TempData["SignerName"] = signerName;
                return RedirectToAction(nameof(Document), new { token });
            }

            // ── Save ──
            share.SignerName = signerName;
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

            // ── Signed PDF + copies to candidate and signatories ──
            var signed = (await _shares.GetShareAsync(share.Id))!;
            try
            {
                var pdf = await _pdf.RenderOfferLetterPdfAsync(new OfferLetterViewModel
                {
                    Doc = signed.GetDocument(),
                    Share = signed,
                    CandidateSignatureDataUri = _service.SignatureDataUri(signed.SignatureFile)
                });
                var file = await _service.SaveSignedPdfAsync(signed.Id, pdf);
                await _shares.SetSignedPdfAsync(signed.Id, file);
                signed.SignedPdfFile = file;
                _service.QueueSignedCopy(signed, pdf, SafePdfName(signed.GetDocument()));
            }
            catch (Exception ex)
            {
                // The signature is saved; staff can still open the signed copy. Log so the PDF/copies can be re-sent.
                _logger.LogError(ex, "Signed PDF generation/distribution failed for offer letter share {ShareId}", signed.Id);
            }

            TempData["PortalSigned"] = true;
            return RedirectToAction(nameof(Document), new { token });
        }

        // POST /offer/{token}/revise  (send the agreement back to the provider with comments instead of signing)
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
                var updated = (await _shares.GetShareAsync(share.Id))!;
                _service.QueueRevisionRequested(updated, $"{Request.Scheme}://{Request.Host}{Request.PathBase}/OfferLetter/Links/{updated.OfferLetterId}");
                TempData["PortalRevisionSent"] = true;
            }
            ClearSession(share);
            return RedirectToAction(nameof(Index), new { token });
        }

        // GET /offer/{token}/pdf
        [HttpGet("pdf")]
        public async Task<IActionResult> Pdf(string token)
        {
            var share = await LoadAsync(token);
            if (share == null || !HasSession(share)) return RedirectToAction(nameof(Index), new { token });
            var path = _service.SignedPdfPath(share.SignedPdfFile);
            if (!share.IsSigned || path == null) return NotFound();
            return PhysicalFile(path, "application/pdf", SafePdfName(share.GetDocument()));
        }

        // ── helpers ────────────────────────────────────────────────────────

        private async Task<OfferLetterShare?> LoadAsync(string? token)
        {
            if (string.IsNullOrEmpty(token) || !TokenPattern.IsMatch(token)) return null;
            return await _shares.GetShareByTokenHashAsync(_service.HashToken(token));
        }

        private PortalGateModel BuildGateModel(OfferLetterShare share, string token)
        {
            var doc = share.GetDocument();
            return new PortalGateModel
            {
                Token = token,
                Title = doc.TypeLabel,
                IsSigned = share.IsSigned,
                MaskedEmail = _masks.MaskEmail(share.RecipientEmail),
                MaskedMobile = _masks.MaskMobile(share.RecipientMobile),
                OtpRequested = TempData.Peek("OtpSent") is true || (share.OtpExpiresAt.HasValue && share.OtpExpiresAt > DateTime.Now),
                ResendInSeconds = share.OtpLastSentAt.HasValue
                    ? Math.Max(0, ScopeOfWorkShareService.OtpResendSeconds - (int)(DateTime.Now - share.OtpLastSentAt.Value).TotalSeconds)
                    : 0
            };
        }

        private IActionResult LinkUnavailable(OfferLetterShare? share = null)
        {
            Response.StatusCode = share == null ? StatusCodes.Status404NotFound
                                : share.IsRevisionRequested ? StatusCodes.Status200OK : StatusCodes.Status410Gone;
            ViewBag.Reason = share == null ? "invalid" : share.IsRevisionRequested ? "revision" : share.IsRevoked ? "revoked" : share.IsExpired ? "expired" : "invalid";
            ViewBag.Share = share;
            ViewBag.JustSent = TempData["PortalRevisionSent"] is true;
            return View("Unavailable");
        }

        private string CookieName(OfferLetterShare s) => $"offer_{s.Id}";

        private void SetSession(OfferLetterShare share)
        {
            var value = _protector.Protect($"{share.Id}:{share.TokenHash}", TimeSpan.FromMinutes(SessionMinutes));
            Response.Cookies.Append(CookieName(share), value, new CookieOptions
            {
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                Path = "/offer",
                IsEssential = true,
                MaxAge = TimeSpan.FromMinutes(SessionMinutes)
            });
        }

        private bool HasSession(OfferLetterShare share)
        {
            if (!Request.Cookies.TryGetValue(CookieName(share), out var raw) || string.IsNullOrEmpty(raw)) return false;
            try { return _protector.Unprotect(raw) == $"{share.Id}:{share.TokenHash}"; }
            catch { return false; }
        }

        private void ClearSession(OfferLetterShare share) =>
            Response.Cookies.Delete(CookieName(share), new CookieOptions { Path = "/offer" });

        internal static string SafePdfName(OfferLetterDocument doc)
        {
            var name = $"{doc.TypeLabel}_{doc.CandidateName}_Signed.pdf";
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
            return name.Replace(' ', '_');
        }
    }
}
