using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Services
{
    /// <summary>Values from the agreement itself that the template fills in.</summary>
    public record SowRenderContext(string ClientName, DateTime? StartDate, DateTime? EndDate, DateTime? GoLiveDate, string? DocumentIdFallback);

    /// <summary>
    /// Builds the Scope of Work HTML from <see cref="SowTemplateData"/> exactly in the order, wording, section
    /// numbering and table layout (column widths) of the eMeditechPlus SOW template (SOW_Template_eMeditechPlus.docx).
    /// The output is wrapped in <c>div.sowt</c>; the print styles for it (fonts, navy table headers, borders)
    /// are in _ScopeOfWorkDocumentStyles.
    /// All text is HTML-encoded; only the "Additional terms" rich text (Quill output, same trust level as the
    /// free-text agreement) is inserted as HTML.
    /// Tokens usable in any text: {Client}, {Products}, {StartDate}, {EndDate}, {GoLiveDate}.
    /// </summary>
    public static class SowTemplateRenderer
    {
        /// <summary>Marker class of a template-generated agreement (used by the print styles and the print view).</summary>
        public const string RootClass = "sowt";

        private static readonly CultureInfo InCulture = new("en-IN");
        private static readonly string[] NumberWords = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" };

        // Column widths (%) taken from the template's table grids, so the print matches the Word layout.
        private static readonly int[] WDocControl = { 34, 66 };
        private static readonly int[] WVersion = { 15, 20, 14, 32, 19 };
        private static readonly int[] WApprovals = { 24, 15, 26, 19, 16 };
        private static readonly int[] WProducts = { 17, 23, 34, 10, 16 };
        private static readonly int[] WIntegrations = { 29, 34, 37 };
        private static readonly int[] WServices = { 11, 25, 38, 26 };
        private static readonly int[] WDcr = { 9, 12, 13, 15, 12, 9, 8, 12, 10 };
        private static readonly int[] WDecision = { 25, 75 };
        private static readonly int[] WAgreed = { 52, 48 };
        private static readonly int[] WPhases = { 17, 26, 20, 26, 11 };
        private static readonly int[] WDeliverables = { 8, 24, 12, 8, 29, 19 };
        private static readonly int[] WGovernance = { 20, 23, 25, 32 };
        private static readonly int[] WCrLog = { 9, 11, 9, 13, 10, 8, 12, 15, 13 };
        private static readonly int[] WLaws = { 37, 25, 38 };
        private static readonly int[] WFees = { 30, 25, 18, 13, 14 };
        private static readonly int[] WMilestones = { 23, 33, 44 };
        private static readonly int[] WSla = { 22, 20, 29, 29 };
        private static readonly int[] WSignOff = { 63, 37 };

        public static string Render(SowTemplateData d, SowRenderContext ctx)
        {
            var products = d.Products.Where(p => p.Selected).ToList();
            var productNames = products.Count == 0 ? "the eMeditechPlus products" : JoinAnd(products.Select(p => p.Name!.Trim()));
            var tokens = new Dictionary<string, string>
            {
                ["{Client}"]     = ctx.ClientName,
                ["{Products}"]   = productNames,
                ["{StartDate}"]  = Date(ctx.StartDate) ?? "the kick-off date",
                ["{EndDate}"]    = Date(ctx.EndDate) ?? "the implementation end date",
                ["{GoLiveDate}"] = Date(ctx.GoLiveDate) ?? "T0 + [x] weeks"
            };

            // Encodes user text, fills tokens and keeps line breaks.
            string T(string? s)
            {
                if (string.IsNullOrWhiteSpace(s)) return "";
                var text = s.Trim();
                foreach (var (k, v) in tokens) text = text.Replace(k, v, StringComparison.OrdinalIgnoreCase);
                return WebUtility.HtmlEncode(text).Replace("\r\n", "\n").Replace("\n", "<br>");
            }
            string Or(string? s, string fallback) => string.IsNullOrWhiteSpace(s) ? WebUtility.HtmlEncode(fallback) : T(s);
            string N(int? v, int fallback) => (v ?? fallback).ToString(CultureInfo.InvariantCulture);
            string E(string s) => WebUtility.HtmlEncode(s);

            var h = new StringBuilder();
            h.Append($"<div class=\"{RootClass}\">");

            // Paragraph styles of the template: first paragraph after a heading, body text, sub-heading
            // (bold run with space before), compact bullet list.
            void P(string html, string? cls = null) =>
                h.Append(cls == null ? "<p>" : $"<p class=\"{cls}\">").Append(html).Append("</p>");
            void Sub(string boldHtml, string restHtml = "") => P($"<strong>{boldHtml}</strong>{restHtml}", "sh");
            void H1(string text) => h.Append("<h1>").Append(E(text)).Append("</h1>");
            void Ul(IEnumerable<string> html)
            {
                var list = html.Where(i => !string.IsNullOrWhiteSpace(i)).ToList();
                if (list.Count == 0) return;
                h.Append("<ul>");
                foreach (var i in list) h.Append("<li>").Append(i).Append("</li>");
                h.Append("</ul>");
            }
            // Cells are HTML (callers encode with T/E). Header row = navy band as in the template.
            void Table(int[] widths, string[] head, IEnumerable<string[]> rows, string? cls = null)
            {
                h.Append(cls == null ? "<table>" : $"<table class=\"{cls}\">").Append("<colgroup>");
                foreach (var w in widths) h.Append($"<col width=\"{w}%\">");
                h.Append("</colgroup><thead><tr>");
                foreach (var c in head) h.Append("<th>").Append(E(c)).Append("</th>");
                h.Append("</tr></thead><tbody>");
                var any = false;
                foreach (var r in rows)
                {
                    any = true;
                    h.Append("<tr>");
                    foreach (var c in r) h.Append("<td>").Append(c).Append("</td>");
                    h.Append("</tr>");
                }
                if (!any) h.Append($"<tr><td colspan=\"{head.Length}\" class=\"empty\">–</td></tr>");
                h.Append("</tbody></table>");
            }
            string[] Row(params string?[] cells) => cells.Select(c => T(c)).ToArray();

            // ── Document control ──
            H1("Document control");
            var docId = string.IsNullOrWhiteSpace(d.DocumentId) ? ctx.DocumentIdFallback : d.DocumentId;
            Table(WDocControl, new[] { "Field", "Detail" }, new[]
            {
                new[] { "Document ID", T(docId) },
                new[] { "Project name", T(d.ProjectName) },
                new[] { "Client", E(ctx.ClientName) },
                new[] { "Product(s)", E(string.Join(" / ", products.Select(p => p.Name!.Trim()))) },
                new[] { "Version", T(d.Version) },
                new[] { "Status", T(d.Status) },
                new[] { "Classification", T(d.Classification) },
                new[] { "Prepared by", T(d.PreparedBy) }
            });
            if (d.ShowVersionHistory)
            {
                Sub("Version history");
                Table(WVersion, new[] { "Version", "Date", "Author", "Change summary", "Reviewed by" },
                    d.VersionHistory.Select(r => Row(r.Version, DateText(r.Date), r.Author, r.ChangeSummary, r.ReviewedBy)));
            }
            if (d.ShowApprovals)
            {
                Sub("Approvals");
                Table(WApprovals, new[] { "Role", "Name", "Organisation", "Signature", "Date" },
                    d.Approvals.Select(r => Row(r.Role, r.Name, r.Organisation, "", DateText(r.Date))));
            }
            Sub("Distribution list:", " " + Or(d.DistributionList, "The persons named under Approvals above"));

            // ── 1. Introduction ──
            H1("1. Introduction");
            var purpose = $"<strong>1.1 Purpose.</strong> This SOW defines the products, services, deliverables, timelines, responsibilities and acceptance criteria for implementing {E(productNames)} at {E(ctx.ClientName)}.";
            purpose += $" It forms part of the {Or(d.ContractReference, "Master Services Agreement / Purchase Order agreed between the parties")}.";
            purpose += $" If the two conflict, {Or(d.PrevailingDocument, "the Master Services Agreement")} prevails.";
            P(purpose);
            if (!string.IsNullOrWhiteSpace(d.Background)) P("<strong>1.2 Background.</strong> " + T(d.Background));
            if (d.Objectives.Count > 0)
            {
                P("<strong>1.3 Objectives.</strong> By the end of this engagement the client will:");
                Ul(d.Objectives.Select(T));
            }

            // ── 2. Product line and modules in scope ──
            H1("2. Product line and modules in scope");
            Table(WProducts, new[] { "Product", "For", "Core modules in scope", "Users", "Branches / sites" },
                products.Select(p => new[]
                {
                    "<strong>" + T(p.Name) + "</strong>",
                    T(p.For),
                    p.Modules.Any(m => m.Selected)
                        ? string.Join(" · ", p.Modules.Where(m => m.Selected).Select(m => "☑ " + T(m.Name)))
                        : "All standard modules",
                    p.Users?.ToString(InCulture) ?? "",
                    p.Branches?.ToString(InCulture) ?? ""
                }));
            // 2.1: as typed, otherwise stated from the products in scope.
            var integration = !string.IsNullOrWhiteSpace(d.ProductIntegration) ? T(d.ProductIntegration)
                : products.Count > 1 ? $"{E(productNames)} share a single patient master and billing."
                : "Not applicable – a single product is in scope.";
            Sub("2.1 Integration between products.", " " + integration);
            P("<strong>2.2 Third-party integrations in scope</strong>");
            Table(WIntegrations, new[] { "Integration", "Purpose", "Responsibility for third-party access and cost" },
                d.Integrations.Select(r => Row(r.Integration, r.Purpose, r.Responsibility)));
            Sub("2.3 Deployment model:", $" {Or(d.DeploymentModel, "Cloud hosted by eMeditechPlus")}." +
                (string.IsNullOrWhiteSpace(d.ProductVersion) ? "" : $" <strong>Version:</strong> {T(d.ProductVersion)}."));

            // ── 3. Scope of services ──
            H1("3. Scope of services");
            P("<strong>3.1 In scope</strong>");
            Table(WServices, new[] { "#", "Service", "Description", "Effort / quantity" },
                d.Services.Where(s => s.Included).Select(s => Row(s.Code, s.Service, s.Description, s.Effort)));
            if (d.OutOfScope.Count > 0)
            {
                Sub("3.2 Out of scope", " (available through a Change Request)");
                Ul(d.OutOfScope.Select(T));
            }
            if (d.ShowDemoCrs)
            {
                P("<strong>3.3 Change requests raised during product demonstration</strong>");
                P("During the product demonstration, the client may ask for changes or additions to the standard Product. Every such request is recorded below, with a decision, cost and committed delivery date agreed by both parties. This list is frozen when the SOW is signed.");
                Table(WDcr, new[] { "DCR No.", "Raised on / by", "Product / module", "Requirement", "Decision", "Effort (person-days)", "Cost (₹)", "Committed delivery date", "Release / milestone" },
                    d.DemoCrs.Select((r, i) => Row(
                        string.IsNullOrWhiteSpace(r.No) ? $"DCR-{i + 1:000}" : r.No,
                        string.Join(" / ", new[] { DateText(r.RaisedOn), r.RaisedBy }.Where(x => !string.IsNullOrWhiteSpace(x))),
                        r.Module, r.Requirement, r.Decision,
                        r.Effort.HasValue ? Num(r.Effort.Value) : "–",
                        r.Cost.HasValue ? (r.Cost.Value == 0 ? "Nil" : MoneyShort(r.Cost.Value)) : "–",
                        DateText(r.DeliveryDate) is { Length: > 0 } dd ? dd : "–",
                        string.IsNullOrWhiteSpace(r.Milestone) ? "–" : r.Milestone)), "small");
                h.Append("<div class=\"gap\"></div>");
                Table(WDecision, new[] { "Decision", "Meaning" }, new[]
                {
                    Row("In scope – no extra cost", "Included in this SOW's fees; delivered by the committed date and tested like any other requirement"),
                    Row("Chargeable CR", "Delivered at the cost shown, added to Section 10.1 fees and billed with the linked milestone"),
                    Row("Future product release", "Will be built into the standard Product in a later version; no commitment to this project's go-live"),
                    Row("Not accepted", "Will not be delivered, with the reason recorded in the remarks of the demo minutes")
                });
                Sub("Rules for demonstration CRs");
                P("<strong>(a) Written list is final.</strong> Only the requests listed in this table form part of the commitment. Any feature discussed or shown during the demonstration but not listed here is out of scope.");
                P("<strong>(b) Traceability.</strong> Each accepted DCR is given a requirement ID in the Requirement Specification and tracked in the RTM, design, testing and UAT like any other requirement.");
                P("<strong>(c) Linked dates.</strong> Each committed delivery date is tied to a milestone in Section 4. If client inputs, approvals or UAT are delayed, the date moves by the same period.");
                P("<strong>(d) After signing.</strong> Any new request raised after the SOW is signed follows the Change Request process in Section 7.2.");
                var demoDate = DateText(d.DemoDate);
                if (demoDate.Length > 0 || !string.IsNullOrWhiteSpace(d.DemoLocation) || !string.IsNullOrWhiteSpace(d.DemoAttendees))
                {
                    var demo = "<strong>Demo record:</strong> Demonstration held" +
                               (demoDate.Length > 0 ? $" on {E(demoDate)}" : "") +
                               (string.IsNullOrWhiteSpace(d.DemoLocation) ? "" : $" at {T(d.DemoLocation)}") +
                               (string.IsNullOrWhiteSpace(d.DemoAttendees) ? "" : $", attended by {T(d.DemoAttendees)}") + ".";
                    var minutes = d.Annexures.FirstOrDefault(a => a.Contains("minutes", StringComparison.OrdinalIgnoreCase));
                    if (minutes != null) demo += $" Demo minutes are attached as Annexure {E(AnnexureLetter(minutes))}.";
                    P(demo);
                }
                Table(WAgreed, new[] { "Agreed for eMeditechPlus LLP", $"Agreed for {ctx.ClientName}" }, new[]
                {
                    new[] { "Name: " + T(d.ProviderSignName), "Name: " + T(d.ClientSignName) },
                    new[] { "Signature:", "Signature:" },
                    new[] { "Date:", "Date:" }
                }, "sign");
            }

            // ── 4. Delivery approach, phases and milestones ──
            H1("4. Delivery approach, phases and milestones");
            P("The project follows the eMeditechPlus standard delivery process. A phase starts only when its entry criteria are met. It closes only when its exit criteria are met and the milestone is signed off. Dates are relative to the kick-off date (T0).");
            var keyDates = new List<string>();
            if (ctx.StartDate.HasValue) keyDates.Add($"<strong>Kick-off (T0):</strong> {Date(ctx.StartDate)}");
            if (ctx.EndDate.HasValue) keyDates.Add($"<strong>Proposed implementation end:</strong> {Date(ctx.EndDate)}");
            if (ctx.GoLiveDate.HasValue) keyDates.Add($"<strong>Proposed go-live:</strong> {Date(ctx.GoLiveDate)}");
            if (keyDates.Count > 0) P(string.Join(" · ", keyDates));
            Table(WPhases, new[] { "Phase", "Key activities", "Entry criteria", "Exit criteria (milestone)", "Target date" },
                d.Phases.Select(r => Row(r.Phase, r.Activities, r.Entry, r.Exit, DateText(r.Target))));
            Sub("Development methodology:", $" {Or(d.Methodology, "Iterative / Agile with two-week sprints")} for customisation; standard configuration for product features. Customisations follow the eMeditechPlus coding standards, peer code review and unit testing before release to QA.");

            // ── 5. Deliverables and acceptance criteria ──
            H1("5. Deliverables and acceptance criteria");
            P($"The client reviews each deliverable within {N(d.ReviewDays, 5)} working days of receipt. If no written comments arrive in that time, the deliverable is deemed accepted. Each deliverable allows up to {Words(d.ReviewCycles ?? 2)} review cycles. Further cycles are handled as a Change Request.");
            Table(WDeliverables, new[] { "ID", "Deliverable", "Format", "Phase", "Acceptance criteria", "Approver" },
                d.Deliverables.Where(x => x.Included).Select(r => Row(r.Code, r.Deliverable, r.Format, r.Phase, r.Acceptance, r.Approver)));

            // ── 6. Roles, responsibilities and governance ──
            H1("6. Roles, responsibilities and governance");
            Sub("6.1 Governance and reporting");
            Table(WGovernance, new[] { "Forum", "Frequency", "Participants", "Output" },
                d.Governance.Select(r => Row(r.Forum, r.Frequency, r.Participants, r.Output)));
            if (d.ClientResponsibilities.Count > 0)
            {
                Sub("6.2 Client responsibilities.", $" {E(ctx.ClientName)} will:");
                Ul(d.ClientResponsibilities.Select(T));
            }
            Sub("6.4 Escalation matrix:", $" Level 1: Project Managers (within {N(d.EscalationL1Days, 2)} working days) → Level 2: Delivery Head and Client Coordinator ({N(d.EscalationL2Days, 3)} days) → Level 3: Project Sponsors ({N(d.EscalationL3Days, 5)} days).");

            // ── 7. Requirements and change management ──
            H1("7. Requirements and change management");
            P("<strong>7.1 Requirements management.</strong> Every requirement gets a unique ID (e.g. REQ-LAB-012) in the Requirement Specification. It is traced through design, build, test cases and UAT in the Requirements Traceability Matrix. Once signed, the Requirement Specification is the baseline. Any new or changed requirement is a Change Request.");
            P("<strong>7.2 Change Request process</strong>");
            Ul(new[]
            {
                "Either party raises a CR in the standard CR form: description, reason, priority and requester.",
                $"eMeditechPlus assesses the impact on scope, effort, cost, schedule, quality and risk within {N(d.CrImpactDays, 5)} working days.",
                "The Client Sponsor approves or rejects the CR in writing.",
                "Approved CRs update the baseline: Requirement Specification, RTM, project plan and, if needed, the commercials.",
                "Work starts only after written approval. All CRs are tracked in the CR log."
            });
            if (d.ShowCrLog)
                Table(WCrLog, new[] { "CR No.", "Date", "Raised by", "Description", "Effort (person-days)", "Cost (₹)", "Schedule impact", "Status", "Approved by" },
                    d.CrLog.Select((r, i) => Row(
                        string.IsNullOrWhiteSpace(r.No) ? $"CR-{i + 1:000}" : r.No, DateText(r.Date), r.RaisedBy, r.Description,
                        r.Effort.HasValue ? Num(r.Effort.Value) : "", r.Cost.HasValue ? MoneyShort(r.Cost.Value) : "", r.ScheduleImpact, r.Status, r.ApprovedBy)), "small");

            // ── 9. Data security and regulatory compliance (numbered 9.x in the template) ──
            H1("9. Data security and regulatory compliance");
            P("<strong>9.1 Data ownership.</strong> All patient, clinical, financial and operational data entered in the Product belongs to the client. eMeditechPlus processes it only to deliver the services in this SOW, as the client's data processor.");
            P("<strong>9.2 Security controls provided by eMeditechPlus</strong>");
            Ul(new[]
            {
                "Role-based access control, unique user IDs and password policy",
                "Audit trail of create, edit and delete actions on clinical and billing records",
                "Encryption of data in transit (HTTPS / TLS) and of backups",
                $"{Or(d.BackupFrequency, "Daily")} automated backups with {N(d.BackupRetentionDays, 30)}-day retention, and a restore test every {Or(d.RestoreTestFrequency, "quarter")} (cloud deployments)",
                "Access to production data by eMeditechPlus staff only for support, logged and with client approval",
                "Confidentiality undertakings signed by all project staff"
            });
            P("<strong>9.3 Applicable laws and guidelines.</strong> The Product and services are designed to support the client's compliance with the following. The client remains responsible for its own statutory compliance and registrations.");
            Table(WLaws, new[] { "Law / guideline", "Relevant to", "How the SOW addresses it" },
                d.Compliance.Where(c => c.Included).Select(r => Row(r.Law, r.RelevantTo, r.How)));
            Sub("9.4 Data breach.", $" eMeditechPlus will inform the client within {N(d.BreachNotifyHours, 24)} hours of becoming aware of a personal data breach affecting the client's data, and will cooperate in notifying authorities and affected persons as the law requires.");
            P($"<strong>9.5 Exit and data return.</strong> On termination, eMeditechPlus will provide a full export of the client's data in {Or(d.ExitDataFormat, "SQL backup / CSV / Excel")} format within {N(d.ExitDays, 15)} days. It will then delete the client's data from its systems and confirm deletion in writing, unless the law requires retention.");

            // ── 10. Commercials, warranty and support ──
            H1("10. Commercials, warranty and support");
            P("<strong>10.1 Fees</strong> (exclusive of GST at the applicable rate)");
            var feeRows = d.Fees.Select(f => new[]
            {
                T(f.Item), T(f.Basis),
                f.Quantity.HasValue ? Num(f.Quantity.Value) : "",
                f.Rate.HasValue ? Money(f.Rate.Value) : "",
                f.Amount.HasValue ? Money(f.Amount.Value) : ""
            }).ToList();
            if (d.GstPercent is > 0)
            {
                feeRows.Add(new[] { "Sub-total", "", "", "", Money(d.FeesSubTotal) });
                feeRows.Add(new[] { $"GST @ {Num(d.GstPercent.Value)}%", "", "", "", Money(d.FeesGst) });
                feeRows.Add(new[] { "<strong>Total</strong>", "", "", "", "<strong>" + Money(d.FeesTotal) + "</strong>" });
            }
            else feeRows.Add(new[] { "<strong>Total</strong>", "", "", "", "<strong>" + Money(d.FeesSubTotal) + "</strong>" });
            Table(WFees, new[] { "Item", "Basis", "Quantity", "Rate (₹)", "Amount (₹)" }, feeRows, "fees");
            Sub("10.2 Payment milestones");
            Table(WMilestones, new[] { "Milestone", "% of one-time fees", "Trigger" },
                d.PaymentMilestones.Select(r => Row(r.Milestone, r.Percent.HasValue ? Num(r.Percent.Value) + "%" : "", r.Trigger)));
            var pay = $"Invoices are payable within {N(d.PaymentDays, 15)} days of the invoice date. Additional work through approved CRs is billed at " +
                      (d.CrRatePerDay.HasValue ? $"₹ {Money(d.CrRatePerDay.Value)} per person-day." : "the per person-day rate agreed in the CR.") +
                      $" Out-of-station travel and stay, if any, are {Or(d.TravelTerms, "reimbursed at actuals")}.";
            P(pay, "sh");
            P($"<strong>10.3 Warranty.</strong> For {N(d.WarrantyDays, 90)} days from go-live, eMeditechPlus will fix at no cost any defect where the Product does not work as described in the signed Requirement Specification. The warranty does not cover issues caused by client hardware, network, unauthorised changes or misuse.");
            P("<strong>10.4 Support and service levels</strong>");
            Table(WSla, new[] { "Severity", "Response time", "Resolution / workaround target", "Support hours" },
                d.Sla.Select(r => new[]
                {
                    "<strong>" + T(r.Severity) + "</strong>" + (string.IsNullOrWhiteSpace(r.Meaning) ? "" : "<div class=\"note\">" + T(r.Meaning) + "</div>"),
                    T(r.Response), T(r.Resolution), T(r.Hours)
                }));
            Sub("Support channels:", $" {Or(d.SupportChannels, "Helpdesk portal / email / phone / WhatsApp number")}. Each ticket gets a ticket ID. SLA performance is reported {Or(d.SlaReporting, "monthly")}.");

            // ── Additional terms (free text, optional) ──
            if (!string.IsNullOrWhiteSpace(Helpers.HtmlText.ToPlainText(d.AdditionalTermsHtml)) ||
                d.AdditionalTermsHtml?.Contains("<img", StringComparison.OrdinalIgnoreCase) == true)
            {
                H1("Additional terms");
                h.Append("<div class=\"extra\">").Append(d.AdditionalTermsHtml).Append("</div>");
            }

            // ── 11. Acceptance and sign-off ──
            H1("11. Acceptance and sign-off");
            P("By signing below, both parties agree to the scope, deliverables, timelines and terms in this SOW. On signing, this version becomes the baseline. It can be changed only through the Change Request process in Section 7.");
            if (d.ShowSignOffTable)
                Table(WSignOff, new[] { "For eMeditechPlus LLP", $"For {ctx.ClientName}" }, new[]
                {
                    new[] { "Name: " + T(d.ProviderSignName), "Name: " + T(d.ClientSignName) },
                    new[] { "Designation: " + T(d.ProviderDesignation), "Designation: " + T(d.ClientDesignation) },
                    new[] { "Signature:", "Signature:" },
                    new[] { "Date:", "Date:" },
                    new[] { "Place: " + T(d.ProviderPlace), "Place: " + T(d.ClientPlace) }
                }, "sign");
            if (d.Annexures.Count > 0)
                Sub("Annexures to attach:", " " + string.Join(" · ", d.Annexures.Select(T)));

            h.Append("</div>");
            return h.ToString();
        }

        /// <summary>Document ID used when none is entered: SOW-[client code]-[year]-[NNN].</summary>
        public static string DefaultDocumentId(string clientName, int sowId, DateTime when)
        {
            var words = clientName.Split(new[] { ' ', '-', '.', ',', '&', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
                                  .Where(w => !new[] { "PVT", "LTD", "LIMITED", "PRIVATE", "LLP", "THE", "AND" }.Contains(w.ToUpperInvariant()))
                                  .ToList();
            var code = words.Count switch
            {
                0 => "CLIENT",
                1 => new string(words[0].Where(char.IsLetterOrDigit).Take(4).ToArray()),
                _ => new string(words.Select(w => w[0]).Where(char.IsLetterOrDigit).Take(5).ToArray())
            };
            if (code.Length == 0) code = "CLIENT";
            return $"SOW-{code.ToUpperInvariant()}-{when:yyyy}-{sowId:000}";
        }

        /// <summary>
        /// Running footer of the template, "eMeditechPlus LLP | [Document ID] | [Classification]", read from the
        /// Document control table of generated HTML (so a frozen copy on a client link keeps its own values).
        /// Null when the HTML was not built from the template. Returned text is plain (decoded).
        /// </summary>
        public static string? FooterTextFromHtml(string? html)
        {
            if (html == null || !html.Contains($"class=\"{RootClass}\"")) return null;
            string? Cell(string field)
            {
                var m = System.Text.RegularExpressions.Regex.Match(html, $"<td>{field}</td><td>(.*?)</td>");
                return m.Success ? WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, "<[^>]+>", " ")).Trim() : null;
            }
            var parts = new[] { "eMeditechPlus LLP", Cell("Document ID"), Cell("Classification") };
            return string.Join(" | ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        }

        private static string? Date(DateTime? d) => d?.ToString("dd-MM-yyyy");

        /// <summary>ISO dates from date inputs (yyyy-MM-dd) shown as dd-MM-yyyy; any other text unchanged.</summary>
        private static string DateText(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            return DateTime.TryParseExact(s.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.ToString("dd-MM-yyyy") : s.Trim();
        }

        /// <summary>"[F] Demonstration minutes" → "F".</summary>
        private static string AnnexureLetter(string annexure)
        {
            var a = annexure.Trim();
            if (a.StartsWith("[") && a.IndexOf(']') > 1) return a[1..a.IndexOf(']')];
            return a.Split(' ', '–', '-', '.')[0];
        }

        private static string Words(int n) => n >= 0 && n < NumberWords.Length ? NumberWords[n] : n.ToString(CultureInfo.InvariantCulture);
        private static string Money(decimal v) => v.ToString("#,##,##0.00", InCulture);
        /// <summary>Whole rupees without decimals (narrow DCR / CR columns), otherwise 2 decimals.</summary>
        private static string MoneyShort(decimal v) => v == Math.Round(v) ? v.ToString("#,##,##0", InCulture) : Money(v);
        private static string Num(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static string JoinAnd(IEnumerable<string> items)
        {
            var l = items.ToList();
            return l.Count <= 1 ? string.Join("", l) : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1];
        }
    }
}
