using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Services
{
    /// <summary>What the save knows besides the SOW data itself.</summary>
    /// <param name="Author">Name of the user saving.</param>
    /// <param name="Note">Optional change summary typed by the user; otherwise one is generated.</param>
    /// <param name="IsNew">First save of the agreement.</param>
    /// <param name="DetailsChanged">Changed name, client, dates or signatories (outside the template data).</param>
    public record SowVersionContext(string Author, DateTime Today, string? Note, bool IsNew, bool DetailsChanged);

    /// <summary>
    /// Version history of a template-based Scope of Work, captured automatically on save (never typed by hand):
    /// each save that changes something adds a row — version, date, author, change summary, reviewed by —
    /// in the format of the template's "Version history" table.
    /// </summary>
    public static class SowVersioning
    {
        // Section of the template each property belongs to (for the generated change summary).
        private static readonly (string Section, string[] Props)[] Sections =
        {
            ("Document control", new[] { "DocumentId", "ProjectName", "Classification", "PreparedBy", "DistributionList", "ShowVersionHistory", "ShowApprovals", "Approvals" }),
            ("1. Introduction", new[] { "ContractReference", "PrevailingDocument", "Background", "Objectives" }),
            ("2. Products and modules", new[] { "Products", "ProductIntegration", "Integrations", "DeploymentModel", "ProductVersion" }),
            ("3. Scope of services", new[] { "Services", "OutOfScope", "ShowDemoCrs", "DemoCrs", "DemoDate", "DemoLocation", "DemoAttendees" }),
            ("4. Phases and milestones", new[] { "Phases", "Methodology" }),
            ("5. Deliverables", new[] { "ReviewDays", "ReviewCycles", "Deliverables" }),
            ("6. Governance", new[] { "Governance", "EscalationL1Days", "EscalationL2Days", "EscalationL3Days", "ClientResponsibilities" }),
            ("7. Change management", new[] { "CrImpactDays", "ShowCrLog", "CrLog" }),
            ("9. Data security", new[] { "BackupFrequency", "BackupRetentionDays", "RestoreTestFrequency", "BreachNotifyHours", "ExitDataFormat", "ExitDays", "Compliance" }),
            ("10. Commercials", new[] { "Fees", "GstPercent", "PaymentMilestones", "PaymentDays", "CrRatePerDay", "TravelTerms", "WarrantyDays", "Sla", "SupportChannels", "SlaReporting" }),
            ("11. Sign-off", new[] { "ShowSignOffTable", "ProviderSignName", "ProviderDesignation", "ProviderPlace", "ClientSignName", "ClientDesignation", "ClientPlace", "Annexures" }),
            ("Additional terms", new[] { "AdditionalTermsHtml" })
        };

        /// <summary>
        /// Replaces the posted history with the saved one (<paramref name="previous"/>) and, when something changed,
        /// appends the row for this save and sets <see cref="SowTemplateData.Version"/> to it.
        /// Version: the one typed in Document control if it is higher than the last; 1.0 when first Baselined;
        /// otherwise the last + 0.1. A save that changes nothing adds no row.
        /// </summary>
        public static void Record(SowTemplateData data, SowTemplateData? previous, string? previousStatus, SowVersionContext ctx)
        {
            // Saved history only (posted rows are ignored); drop the template's blank placeholder rows.
            var history = (previous?.VersionHistory ?? new())
                .Where(r => !string.IsNullOrWhiteSpace(r.Date) || !string.IsNullOrWhiteSpace(r.Author))
                .ToList();
            data.VersionHistory = history;

            var status = data.Status?.Trim() ?? "";
            var statusChanged = previous != null && !string.Equals(status, previousStatus?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);
            var changedSections = previous == null ? new List<string>() : ChangedSections(previous, data);
            var note = string.IsNullOrWhiteSpace(ctx.Note) ? null : ctx.Note.Trim();
            var lastVersion = history.LastOrDefault()?.Version ?? previous?.Version;

            var changed = ctx.IsNew || previous == null || ctx.DetailsChanged || statusChanged || changedSections.Count > 0 || note != null;
            if (!changed) { data.Version = lastVersion ?? data.Version; return; }

            // Version for this save.
            var requested = data.Version?.Trim();
            string next;
            if (history.Count == 0)
                next = Parse(requested).HasValue ? requested! : "0.1";
            else if (Parse(requested) is { } r && Parse(lastVersion) is { } l && r > l)
                next = requested!;
            else if (statusChanged && status.Equals("Baselined", StringComparison.OrdinalIgnoreCase) && (Parse(lastVersion) ?? 0) < 1)
                next = "1.0";
            else
                next = ((Parse(lastVersion) ?? 0) + 0.1m).ToString("0.0", CultureInfo.InvariantCulture);

            // Change summary: the user's note, else generated (template wording for the first and baselined rows).
            string summary;
            if (note != null) summary = note;
            else if (ctx.IsNew) summary = "Initial draft";
            else if (previous == null) summary = "Converted to the eMeditechPlus SOW template";
            else
            {
                var parts = new List<string>();
                if (statusChanged)
                    parts.Add(status.ToLowerInvariant() switch
                    {
                        "baselined"    => "Baselined after client sign-off",
                        "approved"     => "Approved after internal review",
                        "under review" => "Sent for internal review",
                        _              => $"Status changed to {status}"
                    });
                if (ctx.DetailsChanged) changedSections.Insert(0, "Agreement details");
                if (changedSections.Count > 0) parts.Add("Updated " + string.Join(", ", changedSections));
                summary = parts.Count > 0 ? string.Join("; ", parts) : "Updated";
            }

            // Approving or baselining is the review step: the person saving it is the reviewer.
            var reviewedBy = statusChanged && (status.Equals("Approved", StringComparison.OrdinalIgnoreCase) || status.Equals("Baselined", StringComparison.OrdinalIgnoreCase))
                ? ctx.Author : null;

            history.Add(new SowVersionRow
            {
                Version = next,
                Date = ctx.Today.ToString("yyyy-MM-dd"),
                Author = ctx.Author,
                ChangeSummary = summary,
                ReviewedBy = reviewedBy
            });
            if (history.Count > SowTemplateData.MaxRows) history.RemoveRange(0, history.Count - SowTemplateData.MaxRows);
            data.Version = next;
        }

        private static List<string> ChangedSections(SowTemplateData before, SowTemplateData after)
        {
            var list = new List<string>();
            foreach (var (section, props) in Sections)
                if (props.Any(p => Value(before, p) != Value(after, p))) list.Add(section);
            return list;
        }

        private static string Value(SowTemplateData d, string prop)
        {
            var v = typeof(SowTemplateData).GetProperty(prop, BindingFlags.Public | BindingFlags.Instance)?.GetValue(d);
            if (v is string s) return string.IsNullOrWhiteSpace(s) ? "" : s.Trim();
            return v == null ? "" : JsonSerializer.Serialize(v);
        }

        private static decimal? Parse(string? v) =>
            decimal.TryParse(v?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
