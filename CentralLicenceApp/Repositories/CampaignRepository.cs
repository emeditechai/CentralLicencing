using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CentralLicenceApp.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CentralLicenceApp.Repositories
{
    public interface ICampaignRepository
    {
        Task EnsureSchemaAsync();

        // Templates
        Task<List<CampaignTemplate>> GetTemplatesAsync(bool activeOnly = false);
        Task<CampaignTemplate?> GetTemplateAsync(int id);
        Task<bool> TemplateNameExistsAsync(string name, int? excludeId = null);
        Task<int> CreateTemplateAsync(CampaignTemplate t);
        Task UpdateTemplateAsync(CampaignTemplate t);
        Task<bool> DeleteTemplateAsync(int id);

        // Audience
        Task<List<CampaignAudienceMember>> GetAudienceAsync(string audience, IReadOnlyCollection<int>? onlyIds);
        Task<List<CampaignPickItem>> GetPickListAsync(string audience);
        Task<(HashSet<string> Emails, HashSet<string> Mobiles)> GetOptOutsAsync();
        Task AddOptOutAsync(string channel, string address, int? campaignId);

        // Imported contacts (unique by mobile)
        /// <summary>Insert new contacts, update existing ones (same mobile), in one transaction. Returns ids + counts.</summary>
        Task<(List<int> Ids, int Created, int Updated)> UpsertContactsAsync(IEnumerable<Services.CampaignContactImporter.Row> rows, int? userId);
        Task<List<CampaignContact>> GetContactsAsync(string? search);
        Task<bool> DeleteContactAsync(int id);

        // Campaigns
        Task<int> CreateCampaignAsync(Campaign c, IEnumerable<CampaignRecipient> recipients);
        Task<List<Campaign>> GetCampaignsAsync();
        Task<Campaign?> GetCampaignAsync(int id);
        Task<List<CampaignRecipient>> GetRecipientsAsync(int campaignId);
        Task<bool> CancelAsync(int id, int? userId);

        // Background sender
        /// <summary>Atomically moves due campaigns (Queued, or Scheduled whose time has come) to Sending and returns their ids.</summary>
        Task<List<int>> ClaimDueAsync(DateTime now);
        /// <summary>Campaigns left in Sending (e.g. after a restart).</summary>
        Task<List<int>> GetSendingAsync();
        Task<List<CampaignRecipient>> GetPendingRecipientsAsync(int campaignId, int take);
        Task UpdateRecipientAsync(long id, string emailStatus, string whatsAppStatus, string? error, DateTime sentAt);
        Task CompleteAsync(int id, DateTime now);
    }

    public class CampaignRepository : ICampaignRepository
    {
        private readonly string _cs;
        public CampaignRepository(string connectionString) => _cs = connectionString;
        private SqlConnection Conn() => new(_cs);

        public async Task EnsureSchemaAsync()
        {
            using var conn = Conn();
            foreach (var script in new[] { "105_CreateCampaignTables.sql", "106_CampaignContacts.sql", "107_CampaignHtmlBody.sql" })
            {
                var path = Helpers.SqlScriptPath.Resolve(script);
                if (!File.Exists(path)) continue;
                var sql = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n");
                foreach (var batch in sql.Split("\nGO\n", StringSplitOptions.RemoveEmptyEntries))
                    if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
            }
        }

        public async Task<(List<int> Ids, int Created, int Updated)> UpsertContactsAsync(IEnumerable<Services.CampaignContactImporter.Row> rows, int? userId)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var ids = new List<int>();
            int created = 0, updated = 0;
            foreach (var r in rows)
            {
                // Same mobile = same person: refresh details (blank optional values keep what was stored).
                var id = await conn.ExecuteScalarAsync<int?>(@"
                    UPDATE CampaignContact WITH (UPDLOCK, SERIALIZABLE)
                    SET ContactName = @Name,
                        Email = COALESCE(@Email, Email), Address = COALESCE(@Address, Address),
                        Pincode = COALESCE(@Pincode, Pincode), CompanyName = COALESCE(@Company, CompanyName),
                        IsActive = 1, UpdatedBy = @userId, UpdatedAt = GETDATE()
                    OUTPUT inserted.Id
                    WHERE Mobile = @Mobile",
                    new { r.Name, r.Mobile, r.Email, r.Address, r.Pincode, r.Company, userId }, tx);
                if (id.HasValue) { updated++; ids.Add(id.Value); continue; }

                id = await conn.ExecuteScalarAsync<int>(@"
                    INSERT INTO CampaignContact (ContactName, Mobile, Email, Address, Pincode, CompanyName, IsActive, CreatedBy, CreatedAt)
                    OUTPUT inserted.Id
                    VALUES (@Name, @Mobile, @Email, @Address, @Pincode, @Company, 1, @userId, GETDATE())",
                    new { r.Name, r.Mobile, r.Email, r.Address, r.Pincode, r.Company, userId }, tx);
                created++; ids.Add(id.Value);
            }
            tx.Commit();
            return (ids, created, updated);
        }

        public async Task<List<CampaignContact>> GetContactsAsync(string? search)
        {
            using var conn = Conn();
            var sql = "SELECT * FROM CampaignContact";
            if (!string.IsNullOrWhiteSpace(search))
                sql += " WHERE ContactName LIKE @s OR Mobile LIKE @s OR Email LIKE @s OR CompanyName LIKE @s OR Pincode LIKE @s";
            return (await conn.QueryAsync<CampaignContact>(sql + " ORDER BY ContactName", new { s = $"%{search?.Trim()}%" })).ToList();
        }

        public async Task<bool> DeleteContactAsync(int id)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync("DELETE FROM CampaignContact WHERE Id = @id", new { id }) > 0;
        }

        // ── Templates ──────────────────────────────────────────────────────

        public async Task<List<CampaignTemplate>> GetTemplatesAsync(bool activeOnly = false)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<CampaignTemplate>(@"
                SELECT t.*, (SELECT COUNT(*) FROM Campaign c WHERE c.TemplateId = t.Id) AS CampaignCount
                FROM CampaignTemplate t " + (activeOnly ? "WHERE t.IsActive = 1 " : "") + "ORDER BY t.Name")).ToList();
        }

        public async Task<CampaignTemplate?> GetTemplateAsync(int id)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<CampaignTemplate>(@"
                SELECT t.*, (SELECT COUNT(*) FROM Campaign c WHERE c.TemplateId = t.Id) AS CampaignCount
                FROM CampaignTemplate t WHERE t.Id = @id", new { id });
        }

        public async Task<bool> TemplateNameExistsAsync(string name, int? excludeId = null)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM CampaignTemplate WHERE Name = @name AND (@excludeId IS NULL OR Id <> @excludeId)",
                new { name = name.Trim(), excludeId }) > 0;
        }

        public async Task<int> CreateTemplateAsync(CampaignTemplate t)
        {
            using var conn = Conn();
            return await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO CampaignTemplate (Name, Subject, BodyHtml, BodyIsHtml, ImagePath, IsActive, CreatedBy, CreatedAt)
                VALUES (@Name, @Subject, @BodyHtml, @BodyIsHtml, @ImagePath, @IsActive, @CreatedBy, GETDATE());
                SELECT CAST(SCOPE_IDENTITY() AS INT);", t);
        }

        public async Task UpdateTemplateAsync(CampaignTemplate t)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                UPDATE CampaignTemplate SET Name = @Name, Subject = @Subject, BodyHtml = @BodyHtml, BodyIsHtml = @BodyIsHtml, ImagePath = @ImagePath,
                       IsActive = @IsActive, UpdatedBy = @UpdatedBy, UpdatedAt = GETDATE()
                WHERE Id = @Id", t);
        }

        public async Task<bool> DeleteTemplateAsync(int id)
        {
            using var conn = Conn();
            // Campaigns keep their own frozen copy; just detach them first.
            await conn.ExecuteAsync("UPDATE Campaign SET TemplateId = NULL WHERE TemplateId = @id", new { id });
            return await conn.ExecuteAsync("DELETE FROM CampaignTemplate WHERE Id = @id", new { id }) > 0;
        }

        // ── Audience ───────────────────────────────────────────────────────

        public async Task<List<CampaignAudienceMember>> GetAudienceAsync(string audience, IReadOnlyCollection<int>? onlyIds)
        {
            using var conn = Conn();
            var ids = onlyIds?.Distinct().ToList();
            if (audience == CampaignAudiences.ImportedContacts)
            {
                return (await conn.QueryAsync<CampaignAudienceMember>(@"
                    SELECT N'Contact' AS RecipientType, c.Id AS RefId, c.Id AS GroupId,
                           c.ContactName AS Name, c.CompanyName AS Company, c.Email, c.Mobile, CAST(0 AS BIT) AS WhatsAppOptOut
                    FROM CampaignContact c
                    WHERE c.IsActive = 1" + (ids != null ? " AND c.Id IN @ids" : "") + " ORDER BY c.ContactName",
                    new { ids })).ToList();
            }
            if (audience == CampaignAudiences.Users)
            {
                return (await conn.QueryAsync<CampaignAudienceMember>(@"
                    SELECT N'User' AS RecipientType, u.Id AS RefId, u.Id AS GroupId,
                           ISNULL(NULLIF(u.FullName, N''), u.Username) AS Name, NULL AS Company,
                           u.Email, u.PhoneNumber AS Mobile, CAST(0 AS BIT) AS WhatsAppOptOut
                    FROM UserMaster u
                    WHERE u.IsActive = 1" + (ids != null ? " AND u.Id IN @ids" : "") + " ORDER BY Name",
                    new { ids })).ToList();
            }
            return (await conn.QueryAsync<CampaignAudienceMember>(@"
                SELECT N'EnquiryContact' AS RecipientType, c.Id AS RefId, ec.Id AS GroupId,
                       c.Name, ec.CompanyName AS Company, c.Email,
                       COALESCE(NULLIF(c.WhatsApp, N''), c.Mobile) AS Mobile, c.WhatsAppOptOut
                FROM EnquiryClientContact c
                INNER JOIN EnquiryClient ec ON ec.Id = c.EnquiryClientId
                WHERE ec.IsActive = 1" + (ids != null ? " AND ec.Id IN @ids" : "") + " ORDER BY ec.CompanyName, c.IsPrimary DESC, c.Name",
                new { ids })).ToList();
        }

        public async Task<List<CampaignPickItem>> GetPickListAsync(string audience)
        {
            using var conn = Conn();
            if (audience == CampaignAudiences.ImportedContacts)
                return (await conn.QueryAsync<CampaignPickItem>(@"
                    SELECT Id, ContactName AS Label,
                           CONCAT(Mobile, ISNULL(N' · ' + NULLIF(CompanyName, N''), N''), ISNULL(N' · ' + NULLIF(Email, N''), N''), ISNULL(N' · PIN ' + NULLIF(Pincode, N''), N'')) AS Sub
                    FROM CampaignContact WHERE IsActive = 1 ORDER BY ContactName")).ToList();
            if (audience == CampaignAudiences.Users)
                return (await conn.QueryAsync<CampaignPickItem>(@"
                    SELECT Id, ISNULL(NULLIF(FullName, N''), Username) AS Label, Email AS Sub
                    FROM UserMaster WHERE IsActive = 1 ORDER BY Label")).ToList();
            return (await conn.QueryAsync<CampaignPickItem>(@"
                SELECT ec.Id, ec.CompanyName AS Label,
                       CONCAT(ISNULL(ec.ClientCode + N' · ', N''), (SELECT COUNT(*) FROM EnquiryClientContact c WHERE c.EnquiryClientId = ec.Id), N' contact(s)') AS Sub
                FROM EnquiryClient ec WHERE ec.IsActive = 1 ORDER BY ec.CompanyName")).ToList();
        }

        public async Task<(HashSet<string> Emails, HashSet<string> Mobiles)> GetOptOutsAsync()
        {
            using var conn = Conn();
            var rows = (await conn.QueryAsync<(string Channel, string Address)>("SELECT Channel, Address FROM CampaignOptOut")).ToList();
            return (rows.Where(r => r.Channel == "Email").Select(r => r.Address).ToHashSet(StringComparer.OrdinalIgnoreCase),
                    rows.Where(r => r.Channel == "WhatsApp").Select(r => r.Address).ToHashSet());
        }

        public async Task AddOptOutAsync(string channel, string address, int? campaignId)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                IF NOT EXISTS (SELECT 1 FROM CampaignOptOut WHERE Channel = @channel AND Address = @address)
                    INSERT INTO CampaignOptOut (Channel, Address, CampaignId) VALUES (@channel, @address, @campaignId)",
                new { channel, address, campaignId });
        }

        // ── Campaigns ──────────────────────────────────────────────────────

        public async Task<int> CreateCampaignAsync(Campaign c, IEnumerable<CampaignRecipient> recipients)
        {
            using var conn = Conn();
            await conn.OpenAsync();
            using var tx = conn.BeginTransaction();
            var list = recipients.ToList();
            c.TotalRecipients = list.Count;
            var id = await conn.ExecuteScalarAsync<int>(@"
                INSERT INTO Campaign (Name, TemplateId, Subject, BodyHtml, BodyIsHtml, ImagePath, Channel, Audience, SelectionMode, Status,
                                      ScheduledAt, BaseUrl, TotalRecipients, CreatedBy, CreatedByName, CreatedAt)
                VALUES (@Name, @TemplateId, @Subject, @BodyHtml, @BodyIsHtml, @ImagePath, @Channel, @Audience, @SelectionMode, @Status,
                        @ScheduledAt, @BaseUrl, @TotalRecipients, @CreatedBy, @CreatedByName, GETDATE());
                SELECT CAST(SCOPE_IDENTITY() AS INT);", c, tx);
            foreach (var r in list) r.CampaignId = id;
            await conn.ExecuteAsync(@"
                INSERT INTO CampaignRecipient (CampaignId, RecipientType, RefId, Name, Company, Email, Mobile, EmailStatus, WhatsAppStatus, Error)
                VALUES (@CampaignId, @RecipientType, @RefId, @Name, @Company, @Email, @Mobile, @EmailStatus, @WhatsAppStatus, @Error)", list, tx);
            tx.Commit();
            return id;
        }

        private const string CampaignSelect = @"
            SELECT c.*, t.Name AS TemplateName,
                   ISNULL(a.SentCount, 0) AS SentCount, ISNULL(a.FailedCount, 0) AS FailedCount,
                   ISNULL(a.SkippedCount, 0) AS SkippedCount, ISNULL(a.PendingCount, 0) AS PendingCount
            FROM Campaign c
            LEFT JOIN CampaignTemplate t ON t.Id = c.TemplateId
            OUTER APPLY (
                SELECT SUM(CASE WHEN r.EmailStatus = N'Sent' OR r.WhatsAppStatus = N'Sent' THEN 1 ELSE 0 END) AS SentCount,
                       SUM(CASE WHEN (r.EmailStatus = N'Failed' OR r.WhatsAppStatus = N'Failed')
                                 AND r.EmailStatus <> N'Sent' AND r.WhatsAppStatus <> N'Sent' THEN 1 ELSE 0 END) AS FailedCount,
                       SUM(CASE WHEN r.EmailStatus IN (N'Skipped', N'NotApplicable') AND r.WhatsAppStatus IN (N'Skipped', N'NotApplicable') THEN 1 ELSE 0 END) AS SkippedCount,
                       SUM(CASE WHEN r.EmailStatus = N'Pending' OR r.WhatsAppStatus = N'Pending' THEN 1 ELSE 0 END) AS PendingCount
                FROM CampaignRecipient r WHERE r.CampaignId = c.Id) a";

        public async Task<List<Campaign>> GetCampaignsAsync()
        {
            using var conn = Conn();
            return (await conn.QueryAsync<Campaign>(CampaignSelect + " ORDER BY c.CreatedAt DESC")).ToList();
        }

        public async Task<Campaign?> GetCampaignAsync(int id)
        {
            using var conn = Conn();
            return await conn.QuerySingleOrDefaultAsync<Campaign>(CampaignSelect + " WHERE c.Id = @id", new { id });
        }

        public async Task<List<CampaignRecipient>> GetRecipientsAsync(int campaignId)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<CampaignRecipient>(
                "SELECT * FROM CampaignRecipient WHERE CampaignId = @campaignId ORDER BY Company, Name", new { campaignId })).ToList();
        }

        public async Task<bool> CancelAsync(int id, int? userId)
        {
            using var conn = Conn();
            return await conn.ExecuteAsync(@"
                UPDATE Campaign SET Status = N'Cancelled', CancelledBy = @userId, CancelledAt = @now
                WHERE Id = @id AND Status IN (N'Queued', N'Scheduled')", new { id, userId, now = DateTime.Now }) > 0;
        }

        // ── Background sender ──────────────────────────────────────────────

        public async Task<List<int>> ClaimDueAsync(DateTime now)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<int>(@"
                UPDATE Campaign SET Status = N'Sending', StartedAt = @now
                OUTPUT inserted.Id
                WHERE Status = N'Queued' OR (Status = N'Scheduled' AND ScheduledAt <= @now)", new { now })).ToList();
        }

        public async Task<List<int>> GetSendingAsync()
        {
            using var conn = Conn();
            return (await conn.QueryAsync<int>("SELECT Id FROM Campaign WHERE Status = N'Sending'")).ToList();
        }

        public async Task<List<CampaignRecipient>> GetPendingRecipientsAsync(int campaignId, int take)
        {
            using var conn = Conn();
            return (await conn.QueryAsync<CampaignRecipient>(@"
                SELECT TOP (@take) * FROM CampaignRecipient
                WHERE CampaignId = @campaignId AND (EmailStatus = N'Pending' OR WhatsAppStatus = N'Pending')
                ORDER BY Id", new { campaignId, take })).ToList();
        }

        public async Task UpdateRecipientAsync(long id, string emailStatus, string whatsAppStatus, string? error, DateTime sentAt)
        {
            using var conn = Conn();
            await conn.ExecuteAsync(@"
                UPDATE CampaignRecipient SET EmailStatus = @emailStatus, WhatsAppStatus = @whatsAppStatus,
                       Error = @error, SentAt = @sentAt WHERE Id = @id",
                new { id, emailStatus, whatsAppStatus, error = error?.Length > 1000 ? error[..1000] : error, sentAt });
        }

        public async Task CompleteAsync(int id, DateTime now)
        {
            using var conn = Conn();
            // Failed only when nothing at all could be delivered.
            await conn.ExecuteAsync(@"
                UPDATE c SET Status = CASE WHEN EXISTS (SELECT 1 FROM CampaignRecipient r WHERE r.CampaignId = c.Id AND (r.EmailStatus = N'Sent' OR r.WhatsAppStatus = N'Sent'))
                                           OR NOT EXISTS (SELECT 1 FROM CampaignRecipient r WHERE r.CampaignId = c.Id AND (r.EmailStatus = N'Failed' OR r.WhatsAppStatus = N'Failed'))
                                      THEN N'Sent' ELSE N'Failed' END,
                       CompletedAt = @now
                FROM Campaign c WHERE c.Id = @id AND c.Status = N'Sending'", new { id, now });
        }
    }
}
