-- ============================================================
-- 100 – Client Scope of Work: header / footer image size on the A4 page.
-- Width in % of page width (NULL = 100), height in mm (NULL = automatic, keeps proportions),
-- Stretch = fill the box exactly (otherwise the image fits inside it without distortion). Idempotent.
-- ============================================================
IF COL_LENGTH('dbo.ClientScopeOfWork', 'HeaderWidthPct') IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD HeaderWidthPct INT NULL;
GO
IF COL_LENGTH('dbo.ClientScopeOfWork', 'HeaderHeightMm') IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD HeaderHeightMm INT NULL;
GO
IF COL_LENGTH('dbo.ClientScopeOfWork', 'HeaderStretch')  IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD HeaderStretch BIT NOT NULL CONSTRAINT DF_CSOW_HeaderStretch DEFAULT(0);
GO
IF COL_LENGTH('dbo.ClientScopeOfWork', 'FooterWidthPct') IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD FooterWidthPct INT NULL;
GO
IF COL_LENGTH('dbo.ClientScopeOfWork', 'FooterHeightMm') IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD FooterHeightMm INT NULL;
GO
IF COL_LENGTH('dbo.ClientScopeOfWork', 'FooterStretch')  IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD FooterStretch BIT NOT NULL CONSTRAINT DF_CSOW_FooterStretch DEFAULT(0);
GO

-- Optional watermark text printed diagonally across the body of every page (NULL = none).
IF COL_LENGTH('dbo.ClientScopeOfWork', 'WatermarkText') IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD WatermarkText NVARCHAR(60) NULL;
GO
IF COL_LENGTH('dbo.ClientScopeOfWork', 'WatermarkOpacity') IS NULL ALTER TABLE dbo.ClientScopeOfWork ADD WatermarkOpacity INT NULL;
GO
