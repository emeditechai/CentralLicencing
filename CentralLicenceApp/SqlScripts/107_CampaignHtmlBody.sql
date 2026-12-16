-- ============================================================
-- 107 – Campaign › message written as raw HTML (instead of the rich-text editor).
-- BodyIsHtml = 1: the email is sent exactly as designed; WhatsApp gets the HTML converted
-- to WhatsApp formatting (*bold*, _italic_, ~strike~, lists, links). Idempotent.
-- ============================================================

IF COL_LENGTH('dbo.CampaignTemplate', 'BodyIsHtml') IS NULL
    ALTER TABLE dbo.CampaignTemplate ADD BodyIsHtml BIT NOT NULL CONSTRAINT DF_CampaignTemplate_BodyIsHtml DEFAULT(0);
GO

IF COL_LENGTH('dbo.Campaign', 'BodyIsHtml') IS NULL
    ALTER TABLE dbo.Campaign ADD BodyIsHtml BIT NOT NULL CONSTRAINT DF_Campaign_BodyIsHtml DEFAULT(0);
GO
