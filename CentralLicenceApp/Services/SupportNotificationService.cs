using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using CentralLicenceApp.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CentralLicenceApp.Services
{
    /// <summary>
    /// WhatsApp and email messages of Support Calls &amp; Visits. Sent in the background after saving, on an own DI scope;
    /// a failed message never affects the saved record. Results are in the WhatsApp and email logs.
    /// </summary>
    public interface ISupportNotificationService
    {
        /// <summary>Tells the support person about a task that is new for them.</summary>
        void QueueTaskAssigned(int taskId, string? requestBaseUrl);
        /// <summary>Tells the core members and whoever assigned the task, except the person who submitted it.</summary>
        void QueueCallSubmitted(int callId, int submittedByUserId, bool again, string? requestBaseUrl);
    }

    public class SupportNotificationService : ISupportNotificationService
    {
        public const string EmailType = "Support Visit / Call";   // the email service does not copy these to WhatsApp
        public const string ModuleCode = "SUPPORT";

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _config;
        private readonly ILogger<SupportNotificationService> _logger;

        public SupportNotificationService(IServiceScopeFactory scopeFactory, IConfiguration config, ILogger<SupportNotificationService> logger)
        {
            _scopeFactory = scopeFactory;
            _config = config;
            _logger = logger;
        }

        public void QueueTaskAssigned(int taskId, string? requestBaseUrl) => Run($"task {taskId}", async sp =>
        {
            var repo = sp.GetRequiredService<ISupportRepository>();
            var t = await repo.GetTaskAsync(taskId, null);
            if (t is not { IsOpen: true }) return;
            var to = await repo.GetNotifyPersonAsync(t.AssignedToUserId);
            if (to == null) return;
            await SendAsync(sp, new[] { to }, taskId, new Message(
                $"New support task {t.TaskNo}: {t.ClientName}", "A support task has been assigned to you.",
                new()
                {
                    ("Client", t.ClientCity == null ? t.ClientName : $"{t.ClientName}, {t.ClientCity}"), ("Support type", t.TypeLabel), ("Priority", t.PriorityName),
                    ("Due", t.DueDate?.ToString("dd MMM yyyy")), ("To do", t.Title), ("Instructions", t.Instructions),
                    ("Tickets", Numbers(t.Tickets)), ("Daily tasks", Numbers(t.Tasks)), ("Assigned by", t.CreatedByName)
                },
                $"/SupportTask/Details/{taskId}"), requestBaseUrl);
        });

        public void QueueCallSubmitted(int callId, int submittedByUserId, bool again, string? requestBaseUrl) => Run($"entry {callId}", async sp =>
        {
            var repo = sp.GetRequiredService<ISupportRepository>();
            var c = await repo.GetCallAsync(callId, null);
            if (c == null) return;
            var people = await repo.GetCallNotifyPeopleAsync(callId, submittedByUserId);
            var what = c.CallType == SupportCallTypes.Visit ? "visit" : "call";
            await SendAsync(sp, people, callId, new Message(
                $"Support {what} {c.CallNo} {(again ? "submitted again" : "submitted")}: {c.ClientName}", $"{c.UserName}'s {what} is waiting for approval.",
                new()
                {
                    ("Client", c.ClientName), ("Support person", c.UserName), ("When", $"{c.StartAt:dd MMM yyyy}, {c.When}"), ("Time", SupportText.Hours(c.Minutes)),
                    ("Task", c.SupportTaskNo == null ? null : $"{c.SupportTaskNo} {c.SupportTaskTitle}{(c.CompletesTask ? " (work finished)" : "")}"),
                    ("Spoke with", c.ContactName), ("Work done", c.WorkDone), ("Tickets", Numbers(c.Tickets)), ("Daily tasks", Numbers(c.Tasks)),
                    ("Travel claimed", c.TravelClaimed > 0 ? SupportText.Money(c.TravelClaimed) : null)
                },
                $"/SupportCall/Details/{callId}"), requestBaseUrl);
        });

        private sealed record Message(string Title, string Intro, List<(string Label, string? Value)> Lines, string Path);

        private static string? Numbers(IEnumerable<SupportLink> links) => links.Any() ? string.Join(", ", links.Select(x => x.Number)) : null;

        private void Run(string what, Func<IServiceProvider, Task> work) => _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                await work(scope.ServiceProvider);
            }
            catch (Exception ex) { _logger.LogError(ex, "[Support] Notification failed for {What}", what); }
        });

        private async Task SendAsync(IServiceProvider sp, IReadOnlyCollection<SupportNotifyPerson> people, int refId, Message m, string? requestBaseUrl)
        {
            var whatsApp = sp.GetRequiredService<IWhatsAppService>();
            var email = sp.GetRequiredService<IEmailService>();
            var lines = m.Lines.Where(x => !string.IsNullOrWhiteSpace(x.Value)).Select(x => (x.Label, Value: x.Value!.Trim())).ToList();
            var url = BaseUrl(requestBaseUrl) is { } root ? root + m.Path : null;

            // WhatsApp is slowed down by the provider, so the emails do not wait for it. Two users sharing a number or address get one message.
            async Task WhatsAppAsync()
            {
                foreach (var p in people.Where(p => !string.IsNullOrWhiteSpace(p.PhoneNumber)).DistinctBy(p => Digits(p.PhoneNumber!)))
                    await Safe(p, "WhatsApp", () => whatsApp.SendTextMessageAsync(p.PhoneNumber!, Text(p, m, lines, url), ModuleCode, refId, sentBy: EmailType));
            }
            async Task EmailAsync()
            {
                foreach (var p in people.Where(p => !string.IsNullOrWhiteSpace(p.Email)).DistinctBy(p => p.Email!.Trim().ToLowerInvariant()))
                    await Safe(p, "Email", () => email.SendAsync(p.Email!.Trim(), p.Name, m.Title, Html(p, m, lines, url), EmailType));
            }
            await Task.WhenAll(WhatsAppAsync(), EmailAsync());
        }

        private async Task Safe(SupportNotifyPerson p, string channel, Func<Task> send)
        {
            try { await send(); }
            catch (Exception ex) { _logger.LogError(ex, "[Support] {Channel} to user {UserId} failed", channel, p.Id); }
        }

        private static string Digits(string phone)
        {
            var d = new string(phone.Where(char.IsDigit).ToArray());
            return d.Length > 10 ? d[^10..] : d;
        }

        /// <summary>AppUrl when it is a real address, else the address the page was opened with. A localhost link is useless on a phone, so it is left out.</summary>
        private string? BaseUrl(string? requestBaseUrl) => new[] { _config["AppUrl"], requestBaseUrl }
            .Select(x => x?.Trim().TrimEnd('/'))
            .FirstOrDefault(x => Uri.TryCreate(x, UriKind.Absolute, out var u) && !u.IsLoopback);

        private static string Text(SupportNotifyPerson p, Message m, List<(string Label, string Value)> lines, string? url)
        {
            var s = new StringBuilder($"*{m.Title}*\n\nHello {p.Name},\n{m.Intro}\n");
            foreach (var (label, value) in lines) s.Append($"\n*{label}:* {value}");
            if (url != null && p.CanOpen) s.Append($"\n\nOpen: {url}");
            return s.ToString();
        }

        private static string Html(SupportNotifyPerson p, Message m, List<(string Label, string Value)> lines, string? url)
        {
            static string E(string v) => WebUtility.HtmlEncode(v);
            var rows = string.Concat(lines.Select(x =>
                $"<tr><td style=\"padding:6px 14px 6px 0;color:#64748b;vertical-align:top;white-space:nowrap;\">{E(x.Label)}</td><td style=\"padding:6px 0;white-space:pre-line;\">{E(x.Value)}</td></tr>"));
            var button = url == null || !p.CanOpen ? "" :
                $"<p style=\"margin:22px 0 0;\"><a href=\"{E(url)}\" style=\"background:#180a3c;color:#ffffff;padding:10px 18px;border-radius:8px;text-decoration:none;font-weight:600;display:inline-block;\">Open</a></p>";
            return $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1e293b;max-width:600px;\"><h2 style=\"font-size:18px;margin:0 0 14px;\">{E(m.Title)}</h2>"
                 + $"<p style=\"margin:0 0 4px;\">Hello {E(p.Name)},</p><p style=\"margin:0 0 14px;\">{E(m.Intro)}</p><table style=\"border-collapse:collapse;font-size:14px;\">{rows}</table>{button}</div>";
        }
    }
}
