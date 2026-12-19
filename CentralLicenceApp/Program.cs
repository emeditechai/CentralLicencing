using CentralLicenceApp.Repositories;
using CentralLicenceApp.Services;
using CentralLicenceApp.Hubs;
using CentralLicenceApp.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using System.Security.Claims;

// Offline tooling: emit dynamic-auth seed SQL scripts and exit (no app startup, no DB).
//   dotnet run -- emit-auth-sql [outputDir]
if (args.Length > 0 && args[0] == "emit-auth-sql")
{
    var outDir = args.Length > 1 ? args[1] : System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "SqlScripts");
    outDir = System.IO.Path.GetFullPath(outDir);
    CentralLicenceApp.Services.DynamicAuthSeeder.EmitSqlScripts(outDir);
    Console.WriteLine($"Auth seed SQL written to: {outDir}");
    return;
}

var builder = WebApplication.CreateBuilder(args);

var connStr = builder.Configuration.GetConnectionString("DefaultConnection")!;

// Add services to the container.
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<CentralLicenceApp.Filters.DynamicPageAuthorizationFilter>();
});
builder.Services.AddMemoryCache();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});
builder.Services.AddSignalR();
builder.Services.AddHttpContextAccessor();
builder.Services.Configure<PushNotificationSettings>(builder.Configuration.GetSection("PushNotifications"));

// Repositories
builder.Services.AddScoped<IClientLicenseRepository>(_ => new ClientLicenseRepository(connStr));
builder.Services.AddScoped<IClientLicenseAuditLogRepository>(_ => new ClientLicenseAuditLogRepository(connStr));
builder.Services.AddScoped<ILicenseHistoryRepository>(_ => new LicenseHistoryRepository(connStr));
builder.Services.AddScoped<IUserRepository>(_ => new UserRepository(connStr));
builder.Services.AddScoped<IRoleRepository>(_ => new RoleRepository(connStr));
builder.Services.AddScoped<IEmployeeDepartmentRepository>(_ => new EmployeeDepartmentRepository(connStr));
builder.Services.AddScoped<IEmployeeDesignationRepository>(_ => new EmployeeDesignationRepository(connStr));
builder.Services.AddScoped<IEmployeeTypeRepository>(_ => new EmployeeTypeRepository(connStr));
builder.Services.AddScoped<IPricingModelRepository>(_ => new PricingModelRepository(connStr));
builder.Services.AddScoped<IExpenseCategoryRepository>(_ => new ExpenseCategoryRepository(connStr));
builder.Services.AddScoped<ITermsConditionTemplateRepository>(_ => new TermsConditionTemplateRepository(connStr));
// Administration › Authorized Signatory Letter Master
builder.Services.AddScoped<IAuthorizedSignatoryLetterRepository>(_ => new AuthorizedSignatoryLetterRepository(connStr));
// Business Unit › Campaign (templates, send now / scheduled by Email / WhatsApp / both)
builder.Services.AddScoped<ICampaignRepository>(_ => new CampaignRepository(connStr));
builder.Services.AddScoped<ICampaignService, CampaignService>();
builder.Services.AddHostedService<CampaignDispatcher>();
// Business Unit › Client Scope of Work Agreement
builder.Services.AddScoped<IClientScopeOfWorkRepository>(_ => new ClientScopeOfWorkRepository(connStr));
// Scope of Work → client portal (secure link, OTP, e-signature)
builder.Services.AddScoped<IScopeOfWorkShareRepository>(_ => new ScopeOfWorkShareRepository(connStr));
builder.Services.AddScoped<IScopeOfWorkShareService, ScopeOfWorkShareService>();
// Business Unit › Support Calls & Visits (client assignment, pay setup, visit / call log)
builder.Services.AddScoped<ISupportRepository>(_ => new SupportRepository(connStr));
// Business Unit › Offer & Appointment Letters (templates, issue, OTP + e-signature by the candidate)
builder.Services.AddScoped<IOfferLetterRepository>(_ => new OfferLetterRepository(connStr));
builder.Services.AddScoped<IOfferLetterShareService, OfferLetterShareService>();
builder.Services.AddScoped<IProductMasterRepository>(_ => new ProductMasterRepository(connStr));
builder.Services.AddScoped<IProductRateRepository>(_ => new ProductRateRepository(connStr));
builder.Services.AddScoped<IProductRateDiscountRepository>(_ => new ProductRateDiscountRepository(connStr));
builder.Services.AddScoped<IExpenseRequestRepository>(_ => new ExpenseRequestRepository(connStr));
builder.Services.AddScoped<ICompanySettingsRepository>(_ => new CompanySettingsRepository(connStr));
builder.Services.AddScoped<ILocationRepository>(_ => new LocationRepository(connStr));
builder.Services.AddScoped<IMailConfigRepository>(_ => new MailConfigRepository(connStr));
builder.Services.AddScoped<IEmailTemplateRepository>(_ => new EmailTemplateRepository(connStr));
builder.Services.AddScoped<IEmailLogRepository>(_ => new EmailLogRepository(connStr));
builder.Services.AddScoped<IReminderRepository>(_ => new ReminderRepository(connStr));
builder.Services.AddScoped<IClientDetailsRepository>(_ => new ClientDetailsRepository(connStr));
builder.Services.AddScoped<IReportRepository>(_ => new ReportRepository(connStr));
builder.Services.AddScoped<IPartyMasterRepository>(_ => new PartyMasterRepository(connStr));
builder.Services.AddScoped<IQuotationRepository>(_ => new QuotationRepository(connStr));
builder.Services.AddScoped<IInvoiceRepository>(_ => new InvoiceRepository(connStr));
builder.Services.AddScoped<IBankMasterRepository>(_ => new BankMasterRepository(connStr));
builder.Services.AddScoped<IPaymentModeRepository>(_ => new PaymentModeRepository(connStr));
builder.Services.AddScoped<IInvoicePaymentRepository>(_ => new InvoicePaymentRepository(connStr));
builder.Services.AddScoped<IInvoiceRefundRepository>(_ => new InvoiceRefundRepository(connStr));
builder.Services.AddScoped<ICreditNoteRepository>(_ => new CreditNoteRepository(connStr));
builder.Services.AddScoped<ITicketCategoryRepository>(_ => new TicketCategoryRepository(connStr));
builder.Services.AddScoped<ITicketSubCategoryRepository>(_ => new TicketSubCategoryRepository(connStr));
builder.Services.AddScoped<ITicketPriorityRepository>(_ => new TicketPriorityRepository(connStr));
builder.Services.AddScoped<IHelpDeskTicketRepository>(_ => new HelpDeskTicketRepository(connStr));
builder.Services.AddScoped<ITicketReportRepository>(_ => new TicketReportRepository(connStr));
builder.Services.AddScoped<IFinancialYearMasterRepository>(_ => new FinancialYearMasterRepository(connStr));
builder.Services.AddScoped<IDailyTaskLogRepository>(_ => new DailyTaskLogRepository(connStr));
builder.Services.AddScoped<IProjectModuleRepository>(_ => new ProjectModuleRepository(connStr));
builder.Services.AddScoped<ITaskTypeMasterRepository>(_ => new TaskTypeMasterRepository(connStr));
builder.Services.AddScoped<ITaskCategoryMasterRepository>(_ => new TaskCategoryMasterRepository(connStr));
builder.Services.AddScoped<ITaskReportRepository>(_ => new TaskReportRepository(connStr));
builder.Services.AddScoped<IPayoutConfigurationRepository>(_ => new PayoutConfigurationRepository(connStr));
builder.Services.AddScoped<IPayoutBatchRepository>(_ => new PayoutBatchRepository(connStr));
builder.Services.AddScoped<IPayoutReportRepository>(_ => new PayoutReportRepository(connStr));
builder.Services.AddScoped<ISalesCommissionConfigRepository>(_ => new SalesCommissionConfigRepository(connStr));
builder.Services.AddScoped<ISalesInvoiceAssignmentRepository>(_ => new SalesInvoiceAssignmentRepository(connStr));
builder.Services.AddScoped<ISalesCommissionBatchRepository>(_ => new SalesCommissionBatchRepository(connStr));
builder.Services.AddScoped<ISalesCommissionReportRepository>(_ => new SalesCommissionReportRepository(connStr));
builder.Services.AddScoped<IAppUploadRepository>(_ => new AppUploadRepository(connStr));
builder.Services.AddScoped<IMenuRepository>(_ => new MenuRepository(connStr));
builder.Services.AddScoped<IPermissionMasterRepository>(_ => new PermissionMasterRepository(connStr));
builder.Services.AddScoped<IRolePermissionRepository>(_ => new RolePermissionRepository(connStr));
builder.Services.AddScoped<IUserPermissionRepository>(_ => new UserPermissionRepository(connStr));
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<IClientDetailsReportExportService, ClientDetailsReportExportService>();
builder.Services.AddScoped<IExpenseReportExportService, ExpenseReportExportService>();
builder.Services.AddScoped<ISettlementReportExportService, SettlementReportExportService>();
builder.Services.AddScoped<IDailyCollectionExportService, DailyCollectionExportService>();
builder.Services.AddScoped<IClientDueReportExportService, ClientDueReportExportService>();
builder.Services.AddScoped<ITicketReportExportService, TicketReportExportService>();
builder.Services.AddScoped<IUserPushSubscriptionRepository>(_ => new UserPushSubscriptionRepository(connStr));

// Email service
builder.Services.AddScoped<IEmailService, SmtpEmailService>();
builder.Services.AddScoped<ITicketEmailService>(sp =>
    new TicketEmailService(
        sp.GetRequiredService<IEmailService>(),
        sp.GetRequiredService<ICompanySettingsRepository>(),
        connStr,
        sp.GetRequiredService<ILogger<TicketEmailService>>()));
builder.Services.AddScoped<ITaskEmailService>(sp =>
    new TaskEmailService(
        sp.GetRequiredService<IEmailService>(),
        sp.GetRequiredService<ICompanySettingsRepository>(),
        connStr,
        sp.GetRequiredService<IConfiguration>(),
        sp.GetRequiredService<IHttpContextAccessor>(),
        sp.GetRequiredService<ILogger<TaskEmailService>>()));
// WhatsApp (WaSender) service; the API token is encrypted with Data Protection,
// so keys are persisted on disk to survive restarts / app-pool recycles.
builder.Services.AddDataProtection()
    .SetApplicationName("CentralLicenceApp")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "DataProtectionKeys")));
builder.Services.AddHttpClient(WhatsAppService.HttpClientName);
builder.Services.AddScoped<IWhatsAppRepository>(_ => new WhatsAppRepository(connStr));
builder.Services.AddScoped<IWhatsAppService, WhatsAppService>();
builder.Services.AddSingleton<IWhatsAppEmailNotifier, WhatsAppEmailNotifier>();
// Licences › Central Company (read-only view of Central_Company / Central_Users)
builder.Services.AddScoped<ICentralCompanyRepository>(_ => new CentralCompanyRepository(connStr));
// Central Company › edit validity: writes Valid From / Valid To to the company's application database (EMR CompanyMaster)
builder.Services.AddScoped<IApplicationCompanyValidityService, ApplicationCompanyValidityService>();

// Client Enquiry module
builder.Services.AddScoped<IEnquiryRepository>(_ => new EnquiryRepository(connStr));
builder.Services.AddSingleton<IEnquiryNotificationService, EnquiryNotificationService>();
builder.Services.AddHostedService<EnquiryReminderService>();
builder.Services.AddSingleton<ISupportNotificationService, SupportNotificationService>();
builder.Services.AddScoped<IViewRenderService, ViewRenderService>();
builder.Services.AddSingleton<IBrowserProvider, BrowserProvider>();
builder.Services.AddScoped<IDocumentPdfService, DocumentPdfService>();
builder.Services.AddScoped<IExpenseBrowserNotificationService, ExpenseBrowserNotificationService>();
builder.Services.AddScoped<ITicketBrowserNotificationService>(sp =>
    new TicketBrowserNotificationService(
        sp.GetRequiredService<IUserPushSubscriptionRepository>(),
        sp.GetRequiredService<IHubContext<TicketNotificationHub>>(),
        sp.GetRequiredService<IOptions<PushNotificationSettings>>(),
        connStr,
        sp.GetRequiredService<ILogger<TicketBrowserNotificationService>>()));
builder.Services.AddTransient<IClaimsTransformation, AdminClaimsTransformation>();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, AdminAuthorizationMiddlewareResultHandler>();
builder.Services.AddSingleton<IUserIdProvider, NameIdentifierUserIdProvider>();

// Background reminder service
builder.Services.AddHostedService<ExpiryReminderService>();

// Cookie Authentication
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath  = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = async context =>
            {
                // Only re-validate against the database every 30 minutes to avoid a DB
                // round-trip on every single request (which was causing slow login / page loads).
                var lastValidated = context.Properties.IssuedUtc;
                if (lastValidated.HasValue &&
                    DateTimeOffset.UtcNow - lastValidated.Value < TimeSpan.FromMinutes(30))
                {
                    return;
                }

                var userIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (!int.TryParse(userIdValue, out var userId))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                var userRepository = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                var user = await userRepository.GetByIdAsync(userId);
                if (user == null || !user.IsActive)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                var activeRoleIdValue = context.Principal?.FindFirstValue("ActiveRoleId");
                if (!int.TryParse(activeRoleIdValue, out var activeRoleId)
                    || !user.AssignedRoleIds.Contains(activeRoleId))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                // Stamp the issue time so the 30-minute window resets.
                context.Properties.IssuedUtc = DateTimeOffset.UtcNow;
                context.ShouldRenew = true;
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole("Administrator"));
    options.AddPolicy("AllUsers",  policy => policy.RequireRole("Administrator", "Staff", "Finance"));
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Register MIME types for mobile app files so static files middleware serves them
var mimeProvider = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
mimeProvider.Mappings[".apk"] = "application/vnd.android.package-archive";
mimeProvider.Mappings[".aab"] = "application/x-authorware-bin";
mimeProvider.Mappings[".ipa"] = "application/octet-stream";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = mimeProvider });

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Dashboard}/{action=Index}/{id?}");

app.MapHub<ExpenseNotificationHub>("/hubs/expense-notifications");
app.MapHub<TicketNotificationHub>("/hubs/ticket-notifications");

// Warm up Chromium in the background so the first PDF request is fast.
_ = app.Services.GetRequiredService<IBrowserProvider>().WarmUpAsync();

// Seed database defaults (tables, roles, templates, etc.)
using (var scope = app.Services.CreateScope())
{
    var seeder = new DatabaseSeeder(
        scope.ServiceProvider.GetRequiredService<IConfiguration>(),
        scope.ServiceProvider.GetRequiredService<ILogger<DatabaseSeeder>>());
    await seeder.SeedAsync();

    // NOTE: Dynamic authorization tables/seed data are NOT created at startup.
    // Run the SQL scripts manually in this order before first use:
    //   077_CreateDynamicAuthorizationTables.sql
    //   078_SeedPermissionMaster.sql
    //   079_SeedMenuMaster.sql
    //   080_SeedRolePermissionMap.sql
    // The C# generator that produced 078-080 can be re-run with:
    //   dotnet run -- emit-auth-sql

    // Ensure DailyTaskLog tables exist
    try
    {
        var taskLogRepo = scope.ServiceProvider.GetRequiredService<IDailyTaskLogRepository>();
        await taskLogRepo.EnsureTablesAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "DailyTaskLog table seeding encountered an error (non-blocking).");
    }

    // Ensure Task Report stored procedures exist
    try
    {
        var taskReportRepo = scope.ServiceProvider.GetRequiredService<ITaskReportRepository>();
        await taskReportRepo.EnsureProceduresAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Task Report SP seeding encountered an error (non-blocking).");
    }

    // Ensure Licences › Central Company menu exists
    try
    {
        await scope.ServiceProvider.GetRequiredService<ICentralCompanyRepository>().EnsureMenuAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Central Company menu seeding encountered an error (non-blocking).");
    }

    // Ensure Administration › Authorized Signatory Letter Master table + menu exist
    try
    {
        await scope.ServiceProvider.GetRequiredService<IAuthorizedSignatoryLetterRepository>().EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Authorized Signatory Letter seeding encountered an error (non-blocking).");
    }

    // Business Unit › Campaign tables + menu
    try
    {
        await scope.ServiceProvider.GetRequiredService<ICampaignRepository>().EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Campaign seeding encountered an error (non-blocking).");
    }

    // Party Master ← Enquiry Client link (1:1)
    try
    {
        await scope.ServiceProvider.GetRequiredService<IPartyMasterRepository>().EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Party Master enquiry-client link seeding encountered an error (non-blocking).");
    }

    // Ensure Business Unit › Client Scope of Work Agreement tables + menu exist
    try
    {
        await scope.ServiceProvider.GetRequiredService<IClientScopeOfWorkRepository>().EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Client Scope of Work seeding encountered an error (non-blocking).");
    }

    // Business Unit › Offer & Appointment Letters tables + menu
    try
    {
        await scope.ServiceProvider.GetRequiredService<IOfferLetterRepository>().EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Offer Letter seeding encountered an error (non-blocking).");
    }

    // User Master › Is Contract Support Executive, linked offer letter (needs the letter tables above)
    try
    {
        await scope.ServiceProvider.GetRequiredService<IUserRepository>().EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "User Master column update encountered an error (non-blocking).");
    }

    // Ensure Client Enquiry tables + CRM › Client Enquiry menu exist
    try
    {
        var enquiryRepo = scope.ServiceProvider.GetRequiredService<IEnquiryRepository>();
        await enquiryRepo.EnsureTablesAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Client Enquiry table seeding encountered an error (non-blocking).");
    }

    // Business Unit › Support Calls & Visits: role, tables + menu (needs the enquiry, ticket and task tables above)
    try
    {
        await scope.ServiceProvider.GetRequiredService<ISupportRepository>().EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "Support Calls & Visits seeding encountered an error (non-blocking).");
    }

    // Ensure WhatsApp tables + Administration › WhatsApp Config menu exist
    try
    {
        var whatsAppRepo = scope.ServiceProvider.GetRequiredService<IWhatsAppRepository>();
        await whatsAppRepo.EnsureTablesAsync();
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogWarning(ex, "WhatsApp table seeding encountered an error (non-blocking).");
    }
}

app.Run();
