using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CentralLicenceApp.Models
{
    /// <summary>
    /// Structured Scope of Work built from the eMeditechPlus SOW template (SOW_Template_eMeditechPlus.docx).
    /// Stored as JSON on ClientScopeOfWork.SowTemplateData; the agreement HTML (AgreementContent) is generated
    /// from it on the server by <see cref="CentralLicenceApp.Services.SowTemplateRenderer"/>, so print, PDF,
    /// client portal and e-signing use the same document as before.
    /// </summary>
    public class SowTemplateData
    {
        public const int MaxRows = 100;
        public const int MaxJsonLength = 1_000_000;

        // ── Document control ──
        public string? DocumentId { get; set; }
        public string? ProjectName { get; set; }
        public string? Version { get; set; } = "0.1";
        public string? Status { get; set; } = "Draft";
        public string? Classification { get; set; } = "Confidential";
        public string? PreparedBy { get; set; }
        public string? DistributionList { get; set; }
        public bool ShowVersionHistory { get; set; } = true;
        /// <summary>Captured automatically on save (see SowVersioning); never edited in the form.</summary>
        public List<SowVersionRow> VersionHistory { get; set; } = new();
        public bool ShowApprovals { get; set; } = true;
        public List<SowApprovalRow> Approvals { get; set; } = new();

        // ── 1. Introduction ──
        public string? ContractReference { get; set; }
        public string? PrevailingDocument { get; set; } = "the Master Services Agreement";
        public string? Background { get; set; }
        public List<string> Objectives { get; set; } = new();

        // ── 2. Products and modules ──
        public List<SowProduct> Products { get; set; } = new();
        public string? ProductIntegration { get; set; }
        public List<SowIntegration> Integrations { get; set; } = new();
        public string? DeploymentModel { get; set; } = "Cloud hosted by eMeditechPlus";
        public string? ProductVersion { get; set; }

        // ── 3. Scope of services ──
        public List<SowService> Services { get; set; } = new();
        public List<string> OutOfScope { get; set; } = new();
        public bool ShowDemoCrs { get; set; } = true;
        public List<SowDemoCr> DemoCrs { get; set; } = new();
        public string? DemoDate { get; set; }
        public string? DemoLocation { get; set; }
        public string? DemoAttendees { get; set; }

        // ── 4. Delivery approach ──
        public List<SowPhase> Phases { get; set; } = new();
        public string? Methodology { get; set; }

        // ── 5. Deliverables ──
        public int? ReviewDays { get; set; } = 5;
        public int? ReviewCycles { get; set; } = 2;
        public List<SowDeliverable> Deliverables { get; set; } = new();

        // ── 6. Roles, responsibilities and governance ──
        public List<SowGovernance> Governance { get; set; } = new();
        public int? EscalationL1Days { get; set; } = 2;
        public int? EscalationL2Days { get; set; } = 3;
        public int? EscalationL3Days { get; set; } = 5;
        public List<string> ClientResponsibilities { get; set; } = new();

        // ── 7. Requirements and change management ──
        public int? CrImpactDays { get; set; } = 5;
        public bool ShowCrLog { get; set; } = true;
        public List<SowCrLog> CrLog { get; set; } = new();

        // ── 8. Data security and compliance ──
        public string? BackupFrequency { get; set; } = "Daily";
        public int? BackupRetentionDays { get; set; } = 30;
        public string? RestoreTestFrequency { get; set; } = "quarter";
        public int? BreachNotifyHours { get; set; } = 24;
        public string? ExitDataFormat { get; set; } = "SQL backup / CSV / Excel";
        public int? ExitDays { get; set; } = 15;
        public List<SowCompliance> Compliance { get; set; } = new();

        // ── 9. Commercials, warranty and support ──
        public List<SowFee> Fees { get; set; } = new();
        public decimal? GstPercent { get; set; } = 18;
        public List<SowPaymentMilestone> PaymentMilestones { get; set; } = new();
        public int? PaymentDays { get; set; } = 15;
        public decimal? CrRatePerDay { get; set; }
        public string? TravelTerms { get; set; } = "reimbursed at actuals";
        public int? WarrantyDays { get; set; } = 90;
        public List<SowSla> Sla { get; set; } = new();
        public string? SupportChannels { get; set; } = "Helpdesk portal / email / phone / WhatsApp number";
        public string? SlaReporting { get; set; } = "monthly";

        // ── 10. Acceptance and sign-off ──
        public bool ShowSignOffTable { get; set; } = true;
        public string? ProviderSignName { get; set; }
        public string? ProviderDesignation { get; set; } = "Designated Partner";
        public string? ProviderPlace { get; set; } = "Kolkata";
        public string? ClientSignName { get; set; }
        public string? ClientDesignation { get; set; }
        public string? ClientPlace { get; set; }
        public List<string> Annexures { get; set; } = new();

        /// <summary>Optional free text (rich text editor) printed as "Additional terms" before the sign-off.</summary>
        public string? AdditionalTermsHtml { get; set; }

        // ── JSON ──
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };

        public string ToJson() => JsonSerializer.Serialize(this, JsonOpts);

        /// <summary>Parses stored/posted JSON; null when empty or invalid.</summary>
        public static SowTemplateData? FromJson(string? json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonLength) return null;
            try { return JsonSerializer.Deserialize<SowTemplateData>(json, JsonOpts)?.Normalise(); }
            catch (JsonException) { return null; }
        }

        /// <summary>Drops empty rows, trims text and caps list sizes (posted data is never trusted).</summary>
        public SowTemplateData Normalise()
        {
            static List<T> Cap<T>(List<T>? l, Func<T, bool> keep) => (l ?? new()).Where(x => x != null && keep(x)).Take(MaxRows).ToList();
            static List<string> Lines(List<string>? l) => (l ?? new()).Select(s => s?.Trim() ?? "").Where(s => s.Length > 0).Take(MaxRows).ToList();
            static bool Any(params string?[] v) => v.Any(s => !string.IsNullOrWhiteSpace(s));

            // Newest rows are kept when the history is long.
            VersionHistory = (VersionHistory ?? new()).Where(r => r != null && Any(r.Version, r.Date, r.Author, r.ChangeSummary, r.ReviewedBy)).TakeLast(MaxRows).ToList();
            Approvals = Cap(Approvals, r => Any(r.Role, r.Name, r.Organisation));
            Objectives = Lines(Objectives);
            Products = Cap(Products, p => Any(p.Name));
            foreach (var p in Products) p.Modules = Cap(p.Modules, m => Any(m.Name));
            Integrations = Cap(Integrations, r => Any(r.Integration, r.Purpose, r.Responsibility));
            Services = Cap(Services, r => Any(r.Service, r.Description));
            OutOfScope = Lines(OutOfScope);
            DemoCrs = Cap(DemoCrs, r => Any(r.Requirement, r.Module));
            Phases = Cap(Phases, r => Any(r.Phase, r.Activities));
            Deliverables = Cap(Deliverables, r => Any(r.Deliverable));
            Governance = Cap(Governance, r => Any(r.Forum));
            ClientResponsibilities = Lines(ClientResponsibilities);
            CrLog = Cap(CrLog, r => Any(r.Description));
            Compliance = Cap(Compliance, r => Any(r.Law));
            Fees = Cap(Fees, r => Any(r.Item));
            PaymentMilestones = Cap(PaymentMilestones, r => Any(r.Milestone, r.Trigger) || r.Percent.HasValue);
            Sla = Cap(Sla, r => Any(r.Severity));
            Annexures = Lines(Annexures);
            return this;
        }

        public decimal FeesSubTotal => Fees.Sum(f => f.Amount ?? 0);
        public decimal FeesGst => Math.Round(FeesSubTotal * (GstPercent ?? 0) / 100m, 2);
        public decimal FeesTotal => FeesSubTotal + FeesGst;

        /// <summary>The template with its standard rows filled in, ready to be adjusted per client.</summary>
        public static SowTemplateData CreateDefault()
        {
            static SowModule[] M(params string[] names) => names.Select(n => new SowModule { Name = n, Selected = true }).ToArray();
            return new SowTemplateData
            {
                Approvals =
                {
                    new() { Role = "Delivery Head", Organisation = "eMeditechPlus LLP" },
                    new() { Role = "QA Lead", Organisation = "eMeditechPlus LLP" },
                    new() { Role = "Client POC", Organisation = "{Client}" }
                },
                Objectives = { "Run all patient registration, billing and reporting on the eMeditechPlus platform" },
                Products =
                {
                    new() { Name = "ePathoPlus", For = "Pathology labs, diagnostic centres", Modules = M(
                        "Registration and billing", "Sample collection and barcode tracking", "Test and profile masters",
                        "Result entry and validation", "Report formats and digital signature", "Report delivery (SMS / WhatsApp / portal)",
                        "Referral doctor and commission", "Multi-branch and collection centres", "MIS reports").ToList() },
                    new() { Name = "eClinicPlus", For = "Clinics, polyclinics, doctors", Modules = M(
                        "Appointments and queue", "Patient registration and history (EMR)", "Digital prescription and templates",
                        "OPD billing", "Teleconsultation", "Patient reminders", "MIS reports").ToList() },
                    new() { Name = "ePharmaPlus", For = "Retail and hospital pharmacies", Modules = M(
                        "GST billing and barcode", "Purchase and supplier management", "Batch and expiry tracking",
                        "Stock and re-order alerts", "Returns", "GST and sales reports").ToList() },
                    new() { Name = "eCare360Plus", For = "Hospitals, nursing homes (IPD)", Modules = M(
                        "Admission, transfer, discharge", "Bed and ward management", "Doctor orders and nursing notes",
                        "Medicine and consumable indents", "IPD billing, advances, packages", "Discharge summary",
                        "TPA / insurance billing", "MIS reports").ToList() }
                },
                Integrations =
                {
                    new() { Integration = "SMS / WhatsApp gateway", Purpose = "Reports and reminders", Responsibility = "Client account / eMeditechPlus" }
                },
                Services =
                {
                    new() { Code = "S1", Service = "Requirement study", Description = "Site visit or workshop to capture workflows, report formats and masters; output is the signed Requirement Specification", Effort = "2 days" },
                    new() { Code = "S2", Service = "Installation / provisioning", Description = "Set up the cloud tenant or on-premise server, database and client machines", Effort = "1 site" },
                    new() { Code = "S3", Service = "Configuration", Description = "Masters (tests, doctors, items, tariffs, users, roles), print formats, workflows", Effort = "As per Requirement Specification" },
                    new() { Code = "S4", Service = "Customisation", Description = "Only the items listed in Annexure A with estimated effort", Effort = "" },
                    new() { Code = "S5", Service = "Data migration", Description = "Import of patients / items / opening stock / balances from the source system, in the agreed template", Effort = "" },
                    new() { Code = "S6", Service = "Integration", Description = "Third-party integrations ticked in Section 2.2", Effort = "" },
                    new() { Code = "S7", Service = "Training", Description = "Role-wise training for front office, technicians, doctors, pharmacists, nurses, admin plus a train-the-trainer session", Effort = "" },
                    new() { Code = "S8", Service = "UAT support", Description = "Help the client run UAT and fix defects found", Effort = "" },
                    new() { Code = "S9", Service = "Go-live support", Description = "On-site or remote presence on go-live day", Effort = "1 day" },
                    new() { Code = "S10", Service = "Hypercare", Description = "Priority support after go-live", Effort = "30 days" },
                    new() { Code = "S11", Service = "Annual maintenance and support", Description = "Bug fixes, product updates and helpdesk as per Section 10", Effort = "12 months" }
                },
                OutOfScope =
                {
                    "Hardware, networking, UPS, printers, barcode printers, biometric devices and internet connectivity",
                    "Third-party licences (operating system, SQL Server, antivirus, SMS / WhatsApp credits, payment gateway fees)",
                    "Customisations not listed in Annexure A",
                    "Migration of data beyond the agreed record count, period or template, and cleansing of the client's legacy data",
                    "Integration with analysers, devices or systems not listed in Section 2.2",
                    "Training of new staff after the training phase is closed",
                    "Statutory registrations and licences of the client (NABL, ABDM facility registration, drug licence, GST)",
                    "Any work at sites not listed in Section 2"
                },
                Phases =
                {
                    new() { Phase = "P0 Initiation", Activities = "Kick-off, team allocation, project plan, communication plan", Entry = "SOW and PO signed", Exit = "Project plan baselined (M0)", Target = "T0" },
                    new() { Phase = "P1 Requirements", Activities = "Workshops, gap analysis, report format collection", Entry = "M0", Exit = "Requirement Specification and gap list signed (M1)", Target = "T0 + 2 weeks" },
                    new() { Phase = "P2 Design and build", Activities = "Configuration, customisation design and build, unit testing, code review", Entry = "M1", Exit = "Build released to QA; design document and unit test results approved (M2)", Target = "T0 + 4 weeks" },
                    new() { Phase = "P3 Testing", Activities = "System and integration testing, regression, data migration trial run", Entry = "M2", Exit = "Test summary report: zero open Critical or High defects (M3)", Target = "T0 + 6 weeks" },
                    new() { Phase = "P4 UAT and training", Activities = "Client UAT on the staging environment, user training", Entry = "M3 and training environment ready", Exit = "UAT sign-off and training attendance records (M4)", Target = "T0 + 7 weeks" },
                    new() { Phase = "P5 Go-live", Activities = "Final data migration, cut-over, go-live", Entry = "M4 and go-live readiness checklist complete", Exit = "Live operations confirmed by the client (M5)", Target = "{GoLiveDate}" },
                    new() { Phase = "P6 Hypercare and closure", Activities = "Priority support, issue stabilisation, handover to support", Entry = "M5", Exit = "Project closure report and lessons learnt (M6)", Target = "M5 + 30 days" }
                },
                Methodology = "Agile with two-week sprints",
                Deliverables =
                {
                    new() { Code = "D1", Deliverable = "Requirement Specification and gap analysis", Format = "PDF", Phase = "P1", Acceptance = "Every requirement has a unique ID; formats attached; signed by client process owners", Approver = "Client Sponsor" },
                    new() { Code = "D2", Deliverable = "Design document (customisations only)", Format = "PDF", Phase = "P2", Acceptance = "Traces to requirement IDs; reviewed by eMeditechPlus architect", Approver = "Client PM" },
                    new() { Code = "D3", Deliverable = "Configured and customised application on staging", Format = "URL / build", Phase = "P2", Acceptance = "Build number recorded; release notes provided", Approver = "eMeditechPlus QA" },
                    new() { Code = "D4", Deliverable = "Test plan, test cases and test summary report", Format = "XLSX / PDF", Phase = "P3", Acceptance = "100% of requirements covered by test cases; zero open Critical or High defects", Approver = "Client PM" },
                    new() { Code = "D5", Deliverable = "Requirements Traceability Matrix (RTM)", Format = "XLSX", Phase = "P1–P4", Acceptance = "Every requirement traced to design, test case and UAT result", Approver = "Client PM" },
                    new() { Code = "D6", Deliverable = "Data migration report", Format = "XLSX / PDF", Phase = "P3, P5", Acceptance = "Record counts reconciled source to target; sample verified by client", Approver = "Client data owner" },
                    new() { Code = "D7", Deliverable = "User manuals and training material", Format = "PDF / video", Phase = "P4", Acceptance = "Role-wise; matches the configured screens", Approver = "Client PM" },
                    new() { Code = "D8", Deliverable = "Training attendance and feedback", Format = "PDF", Phase = "P4", Acceptance = "All named users trained; average feedback ≥ 4/5", Approver = "Client HR / PM" },
                    new() { Code = "D9", Deliverable = "UAT sign-off certificate", Format = "PDF", Phase = "P4", Acceptance = "All UAT cases passed or accepted with a workaround", Approver = "Client Sponsor" },
                    new() { Code = "D10", Deliverable = "Go-live certificate", Format = "PDF", Phase = "P5", Acceptance = "Live transactions completed on the production system", Approver = "Client Sponsor" },
                    new() { Code = "D11", Deliverable = "Project closure report", Format = "PDF", Phase = "P6", Acceptance = "Open issues handed to support; lessons learnt recorded", Approver = "Both sponsors" }
                },
                Governance =
                {
                    new() { Forum = "Status report", Frequency = "Weekly", Participants = "eMeditechPlus PM → Client Coordinator", Output = "Progress vs plan, milestones, open issues, risks, CR status" },
                    new() { Forum = "Project review meeting", Frequency = "Weekly / fortnightly", Participants = "Both PMs, key users", Output = "Minutes of meeting with action items, owner and due date" },
                    new() { Forum = "Steering committee", Frequency = "Monthly and at each milestone", Participants = "Both sponsors, PMs", Output = "Decisions, escalations, milestone sign-offs" }
                },
                Compliance =
                {
                    new() { Law = "Digital Personal Data Protection Act, 2023 and rules made under it", RelevantTo = "All products", How = "Consent capture, purpose limitation, access controls, breach notification support" },
                    new() { Law = "Information Technology Act, 2000 and related rules", RelevantTo = "All products", How = "Reasonable security practices, audit logs" },
                    new() { Law = "ABDM Health Data Management Policy", RelevantTo = "Products with ABDM integration", How = "ABHA creation / linking, consent-based record sharing", Included = false },
                    new() { Law = "Telemedicine Practice Guidelines", RelevantTo = "eClinicPlus teleconsultation", How = "Consent, prescription formats, record retention", Included = false },
                    new() { Law = "Drugs and Cosmetics Act and rules", RelevantTo = "ePharmaPlus", How = "Batch, expiry, scheduled-drug sale registers", Included = false },
                    new() { Law = "GST law (invoicing, e-invoice where applicable)", RelevantTo = "All billing modules", How = "GST-compliant invoices and returns data" },
                    new() { Law = "NABL documentation requirements", RelevantTo = "ePathoPlus", How = "Report formats, result validation and audit trail to support the client's accreditation", Included = false }
                },
                Fees =
                {
                    new() { Item = "Product licence / subscription", Basis = "Per year", Quantity = 1 },
                    new() { Item = "Implementation services (S1–S3, S5, S7–S10)", Basis = "Fixed", Quantity = 1 },
                    new() { Item = "Customisation (Annexure A)", Basis = "Fixed / per person-day" },
                    new() { Item = "Integrations (S6)", Basis = "Per interface" },
                    new() { Item = "Annual maintenance and support (from year 2)", Basis = "Per year", Quantity = 1 }
                },
                PaymentMilestones =
                {
                    new() { Milestone = "Advance", Percent = 40, Trigger = "SOW and PO signed" },
                    new() { Milestone = "M1", Percent = 20, Trigger = "Requirement Specification signed" },
                    new() { Milestone = "M4", Percent = 20, Trigger = "UAT sign-off" },
                    new() { Milestone = "M5", Percent = 20, Trigger = "Go-live" }
                },
                Sla =
                {
                    new() { Severity = "Critical", Meaning = "System down or billing / reporting stopped for all users", Response = "1 hour", Resolution = "4 hours", Hours = "24 × 7" },
                    new() { Severity = "High", Meaning = "A key function fails with no workaround", Response = "2 hours", Resolution = "1 working day", Hours = "Business hours" },
                    new() { Severity = "Medium", Meaning = "A function fails but a workaround exists", Response = "4 hours", Resolution = "3 working days", Hours = "Business hours" },
                    new() { Severity = "Low", Meaning = "Cosmetic issue, query or enhancement", Response = "1 working day", Resolution = "Next release", Hours = "Business hours" }
                },
                Annexures =
                {
                    "[A] Customisation list with effort", "[B] Hardware and network specification", "[C] Data migration templates",
                    "[D] Training plan", "[E] Change Request form", "[F] Demonstration minutes"
                }
            };
        }
    }

    public class SowVersionRow { public string? Version { get; set; } public string? Date { get; set; } public string? Author { get; set; } public string? ChangeSummary { get; set; } public string? ReviewedBy { get; set; } }
    public class SowApprovalRow { public string? Role { get; set; } public string? Name { get; set; } public string? Organisation { get; set; } public string? Date { get; set; } }
    public class SowModule { public string? Name { get; set; } public bool Selected { get; set; } }
    public class SowProduct
    {
        public string? Name { get; set; }
        public string? For { get; set; }
        public bool Selected { get; set; }
        public int? Users { get; set; }
        public int? Branches { get; set; }
        public List<SowModule> Modules { get; set; } = new();
    }
    public class SowIntegration { public string? Integration { get; set; } public string? Purpose { get; set; } public string? Responsibility { get; set; } }
    public class SowService { public string? Code { get; set; } public string? Service { get; set; } public string? Description { get; set; } public string? Effort { get; set; } public bool Included { get; set; } = true; }
    public class SowDemoCr
    {
        public string? No { get; set; }
        public string? RaisedOn { get; set; }
        public string? RaisedBy { get; set; }
        public string? Module { get; set; }
        public string? Requirement { get; set; }
        /// <summary>One of <see cref="Decisions"/>.</summary>
        public string? Decision { get; set; }
        public decimal? Effort { get; set; }
        public decimal? Cost { get; set; }
        public string? DeliveryDate { get; set; }
        public string? Milestone { get; set; }

        public static readonly string[] Decisions = { "In scope – no extra cost", "Chargeable CR", "Future product release", "Not accepted" };
    }
    public class SowPhase { public string? Phase { get; set; } public string? Activities { get; set; } public string? Entry { get; set; } public string? Exit { get; set; } public string? Target { get; set; } }
    public class SowDeliverable { public string? Code { get; set; } public string? Deliverable { get; set; } public string? Format { get; set; } public string? Phase { get; set; } public string? Acceptance { get; set; } public string? Approver { get; set; } public bool Included { get; set; } = true; }
    public class SowGovernance { public string? Forum { get; set; } public string? Frequency { get; set; } public string? Participants { get; set; } public string? Output { get; set; } }
    public class SowCrLog
    {
        public string? No { get; set; }
        public string? Date { get; set; }
        public string? RaisedBy { get; set; }
        public string? Description { get; set; }
        public decimal? Effort { get; set; }
        public decimal? Cost { get; set; }
        public string? ScheduleImpact { get; set; }
        public string? Status { get; set; }
        public string? ApprovedBy { get; set; }

        public static readonly string[] Statuses = { "Open", "Approved", "Rejected", "Closed" };
    }
    public class SowCompliance { public string? Law { get; set; } public string? RelevantTo { get; set; } public string? How { get; set; } public bool Included { get; set; } = true; }
    public class SowFee
    {
        public string? Item { get; set; }
        public string? Basis { get; set; }
        public decimal? Quantity { get; set; }
        public decimal? Rate { get; set; }
        /// <summary>Quantity × rate (null when either is missing).</summary>
        [JsonIgnore] public decimal? Amount => Quantity.HasValue && Rate.HasValue ? Math.Round(Quantity.Value * Rate.Value, 2) : null;
    }
    public class SowPaymentMilestone { public string? Milestone { get; set; } public decimal? Percent { get; set; } public string? Trigger { get; set; } }
    public class SowSla { public string? Severity { get; set; } public string? Meaning { get; set; } public string? Response { get; set; } public string? Resolution { get; set; } public string? Hours { get; set; } }
}
