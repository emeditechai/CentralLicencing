-- ============================================================
-- 101 – Client Scope of Work: structured content built from the eMeditechPlus SOW template.
-- JSON of SowTemplateData; NULL = free-text agreement (AgreementContent typed by hand).
-- AgreementContent still holds the generated HTML, so print / PDF / client portal are unchanged. Idempotent.
-- ============================================================
IF COL_LENGTH('dbo.ClientScopeOfWork', 'SowTemplateData') IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD SowTemplateData NVARCHAR(MAX) NULL;
GO
