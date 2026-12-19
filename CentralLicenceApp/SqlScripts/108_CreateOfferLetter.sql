-- ============================================================
-- 108 – Business Unit › Offer & Appointment Letters: letters issued to candidates (an accepted offer
-- can be converted to an appointment letter), reusable templates and
-- secure signing links (OTP + e-signature, same flow as Scope of Work). Idempotent.
-- Starter templates are added only when the template table is first created.
-- ============================================================

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'OfferLetterTemplate')
BEGIN
    CREATE TABLE dbo.OfferLetterTemplate
    (
        Id               INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        LetterType       NVARCHAR(20)   NOT NULL CHECK (LetterType IN (N'Offer', N'Appointment')),
        TemplateName     NVARCHAR(150)  NOT NULL,
        Title            NVARCHAR(200)  NOT NULL,
        LetterContent    NVARCHAR(MAX)  NOT NULL,      -- rich text with {{Field}} / {{Field|default}} placeholders
        SignatoryIds     NVARCHAR(100)  NULL,          -- user ids in print order, e.g. 3,7
        HeaderImagePath  NVARCHAR(500)  NULL,
        FooterImagePath  NVARCHAR(500)  NULL,
        HeaderWidthPct   INT            NULL,
        HeaderHeightMm   INT            NULL,
        HeaderStretch    BIT            NOT NULL DEFAULT(0),
        FooterWidthPct   INT            NULL,
        FooterHeightMm   INT            NULL,
        FooterStretch    BIT            NOT NULL DEFAULT(0),
        WatermarkText    NVARCHAR(60)   NULL,
        WatermarkOpacity INT            NULL,
        IsActive         BIT            NOT NULL DEFAULT(1),
        CreatedBy        INT            NULL,
        CreatedAt        DATETIME       NOT NULL DEFAULT(GETDATE()),
        UpdatedBy        INT            NULL,
        UpdatedAt        DATETIME       NULL,
        CONSTRAINT UQ_OfferLetterTemplate_Name UNIQUE (LetterType, TemplateName)
    );

    INSERT INTO dbo.OfferLetterTemplate (LetterType, TemplateName, Title, LetterContent) VALUES (N'Appointment', N'Contractual Support Executive', N'Appointment Letter – {{Position}}',
        N'<p>Date: {{Letter Date}}</p><p><br></p><p>To,</p><p><strong>{{Candidate Name}}</strong></p><p>{{Candidate Address}}</p><p>{{Phone / Email}}</p><p><br></p><p><strong>Subject: Appointment as {{Position}}</strong></p><p><br></p><p>Dear {{Candidate Name}},</p><p>We are pleased to appoint you as a <strong>{{Position}}</strong> (contractual basis) with {{Company Name}}. This is a contract-based engagement, starting on {{Joining Date}}. Please read the terms below carefully.</p><h3>1. Role</h3><p>You will give technical and service support to the Company''s clients. This includes visiting client premises and attending support calls from home for the tickets assigned to you.</p><h3>2. Working Hours</h3><ul><li>The minimum working time is {{Minimum Hours Per Day|5}} hours per day.</li><li>You may be asked to work {{Extra Hours|1}} extra hour beyond the minimum when needed.</li><li>Work beyond the extended hour will be paid at about ₹{{Extra Hour Rate|50}} per extra hour.</li><li>On the same day, you may be asked to visit more than one client premises.</li></ul><h3>3. Travel Allowance (TA)</h3><p>Travel Allowance (TA) will be paid separately. It will be based on the distance you travel for client visits.</p><h3>4. Payment for Calls from Home</h3><ul><li>You may be asked to attend calls from home for tickets assigned to you.</li><li>You will be paid ₹{{Payment Per Call Ticket|50}} per call ticket.</li><li>This payment is made only when the ticket is closed from the client''s end.</li></ul><h3>5. No Fixed Allowance</h3><p>There is no fixed allowance or fixed salary. Your earnings will come only from the hourly visit payment, the call ticket payment and the TA described above.</p><h3>6. Confidentiality</h3><p>You must not share any confidential data of the Company with the client or any other person. You must also keep the data of clients safe and private.</p><h3>7. Training</h3><p>The Company will provide the training you need to do this work.</p><h3>8. Lead Generation</h3><p>If you bring a business lead to {{Company Name}}, the Company will pay you the necessary payout after payment realization from the respective client.</p><h3>9. Nature of Engagement</h3><p>This is a contractual engagement only. It does not create an employer-employee relationship. It does not include insurance, provident fund or any other compliance or statutory benefits.</p><h3>10. Contract Period and Renewal</h3><p>This contract is for an initial period of {{Contract Period|six months}}. It will be renewed every six months, based on your performance. After two half-yearly renewals, the contract will be renewed yearly.</p><h3>11. Termination</h3><p>Either party may end this contract by giving reasonable notice. Payments due for work completed up to that date will be settled.</p><p><br></p><p>We hope for a long-lasting relationship.</p><p>Please sign below to confirm that you have read, understood and accepted these terms.</p>');
    INSERT INTO dbo.OfferLetterTemplate (LetterType, TemplateName, Title, LetterContent) VALUES (N'Appointment', N'Contractual Sales Executive', N'Appointment Letter – {{Position}}',
        N'<p>Date: {{Letter Date}}</p><p><br></p><p>To,</p><p><strong>{{Candidate Name}}</strong></p><p>{{Candidate Address}}</p><p>{{Phone / Email}}</p><p><br></p><p><strong>Subject: Appointment as {{Position}}</strong></p><p><br></p><p>Dear {{Candidate Name}},</p><p>We are pleased to appoint you as a <strong>{{Position}}</strong> (contractual basis) with {{Company Name}}, starting on {{Joining Date}}. Please read the terms below carefully.</p><h3>1. Role</h3><p>You will find and follow up business leads, give product demonstrations and support the Company''s sales in {{Sales Territory}}.</p><h3>2. Working Arrangement</h3><ul><li>You will report to {{Reporting Manager}}.</li><li>You will share a regular update of your visits, leads and follow-ups.</li><li>You may be asked to visit client premises for meetings and demonstrations.</li></ul><h3>3. Commission</h3><ul><li>You will be paid a commission of {{Commission Percent}}% of the invoice value, before taxes, for business closed through you.</li><li>Commission is paid only after payment realization from the respective client.</li></ul><h3>4. Travel Allowance (TA)</h3><p>Travel Allowance (TA) for approved client visits will be paid separately, based on the distance you travel.</p><h3>5. No Fixed Salary</h3><p>There is no fixed allowance or fixed salary. Your earnings will come only from the commission and the TA described above.</p><h3>6. Confidentiality</h3><p>You must not share price lists, client details or any other confidential data of the Company with any other person. You must also keep the data of clients safe and private.</p><h3>7. Nature of Engagement</h3><p>This is a contractual engagement only. It does not create an employer-employee relationship.</p><h3>8. Contract Period and Renewal</h3><p>This contract is for an initial period of {{Contract Period|six months}}. It may be renewed, based on your performance.</p><h3>9. Termination</h3><p>Either party may end this contract by giving {{Notice Period}} notice. Commission due on payments realized up to that date will be settled.</p><p><br></p><p>We hope for a long-lasting relationship.</p><p>Please sign below to confirm that you have read, understood and accepted these terms.</p>');
    INSERT INTO dbo.OfferLetterTemplate (LetterType, TemplateName, Title, LetterContent) VALUES (N'Offer', N'Internship Offer', N'Internship Offer Letter',
        N'<p>Date: {{Letter Date}}</p><p><br></p><p>To,</p><p><strong>{{Candidate Name}}</strong></p><p>{{Candidate Address}}</p><p>{{Phone / Email}}</p><p><br></p><p><strong>Subject: Offer of Internship – {{Position}}</strong></p><p><br></p><p>Dear {{Candidate Name}},</p><p>We are pleased to offer you an internship as <strong>{{Position}}</strong> with {{Company Name}}. Please read the terms below carefully.</p><h3>1. Internship Period</h3><p>Your internship will start on {{Joining Date}} and continue for {{Internship Duration}}.</p><h3>2. Place and Hours</h3><ul><li>Place of work: {{Work Location}}.</li><li>Working hours: {{Working Hours}}.</li></ul><h3>3. Learning and Work</h3><p>You will work under the guidance of {{Reporting Manager}}. The Company will provide the training you need and review your progress regularly.</p><h3>4. Stipend</h3><p>You will be paid a stipend of ₹{{Monthly Stipend}} per month.</p><h3>5. Confidentiality</h3><p>You must not share any confidential data of the Company or its clients with any other person, during or after the internship.</p><h3>6. Company Property</h3><p>All work you create during the internship belongs to the Company. You must return all Company property when the internship ends.</p><h3>7. Certificate</h3><p>An internship certificate will be given after you complete the internship successfully.</p><h3>8. No Promise of Employment</h3><p>This internship does not guarantee a job with the Company after it ends.</p><h3>9. Ending the Internship</h3><p>Either party may end this internship by giving {{Notice Period}} notice.</p><p><br></p><p>We hope for a long-lasting relationship.</p><p>Please sign below to confirm that you have read, understood and accepted these terms.</p>');
    INSERT INTO dbo.OfferLetterTemplate (LetterType, TemplateName, Title, LetterContent) VALUES (N'Offer', N'Contractual Engagement Offer', N'Offer Letter – {{Position}}',
        N'<p>Date: {{Letter Date}}</p><p><br></p><p>To,</p><p><strong>{{Candidate Name}}</strong></p><p>{{Candidate Address}}</p><p>{{Phone / Email}}</p><p><br></p><p><strong>Subject: Offer of Contractual Engagement – {{Position}}</strong></p><p><br></p><p>Dear {{Candidate Name}},</p><p>Further to your application and our discussions, we are pleased to offer you a contractual engagement as <strong>{{Position}}</strong> with {{Company Name}}. The main terms are given below.</p><h3>1. Offer Details</h3><ul><li>Position: {{Position}}</li><li>Proposed joining date: {{Joining Date}}</li><li>Place of work: {{Work Location}}</li><li>Contract period: {{Contract Period|six months}}</li></ul><h3>2. Payment</h3><p>{{Payment Terms}}</p><h3>3. Nature of Engagement</h3><p>This is an offer of contractual engagement only. It does not create an employer-employee relationship.</p><h3>4. Documents Required</h3><ul><li>Identity and address proof</li><li>Education certificates</li><li>Bank account details</li><li>One recent passport-size photograph</li></ul><p><br></p><p>This offer is valid until {{Offer Valid Until}}. A detailed appointment letter will be issued after you accept this offer.</p><p>Please sign below to confirm that you have read and accepted this offer.</p>');
    INSERT INTO dbo.OfferLetterTemplate (LetterType, TemplateName, Title, LetterContent) VALUES (N'Offer', N'Full-Time Employment Offer', N'Offer Letter – {{Position}}',
        N'<p>Date: {{Letter Date}}</p><p><br></p><p>To,</p><p><strong>{{Candidate Name}}</strong></p><p>{{Candidate Address}}</p><p>{{Phone / Email}}</p><p><br></p><p><strong>Subject: Offer of Employment – {{Position}}</strong></p><p><br></p><p>Dear {{Candidate Name}},</p><p>Further to your application and our discussions, we are pleased to offer you employment as <strong>{{Position}}</strong> with {{Company Name}}. The main terms are given below.</p><h3>1. Offer Details</h3><ul><li>Position: {{Position}}</li><li>Department: {{Department}}</li><li>Proposed joining date: {{Joining Date}}</li><li>Place of work: {{Work Location}}</li><li>Reporting to: {{Reporting Manager}}</li></ul><h3>2. Salary</h3><p>Your gross salary will be ₹{{Monthly Gross Salary}} per month, subject to applicable deductions.</p><h3>3. Probation</h3><p>You will be on probation for {{Probation Period}} from your date of joining.</p><h3>4. Documents Required</h3><ul><li>Identity and address proof</li><li>Education certificates</li><li>Relieving letter and last salary slip from your previous employer, if any</li><li>Bank account details</li><li>Two recent passport-size photographs</li></ul><h3>5. Verification</h3><p>This offer depends on checking the documents and information you have given us.</p><p><br></p><p>This offer is valid until {{Offer Valid Until}}. A detailed appointment letter will be issued after you accept this offer.</p><p>Please sign below to confirm that you have read and accepted this offer.</p>');
    INSERT INTO dbo.OfferLetterTemplate (LetterType, TemplateName, Title, LetterContent) VALUES (N'Appointment', N'Full-Time Employee', N'Appointment Letter – {{Position}}',
        N'<p>Date: {{Letter Date}}</p><p><br></p><p>To,</p><p><strong>{{Candidate Name}}</strong></p><p>{{Candidate Address}}</p><p>{{Phone / Email}}</p><p><br></p><p><strong>Subject: Appointment as {{Position}}</strong></p><p><br></p><p>Dear {{Candidate Name}},</p><p>With reference to our offer letter {{Offer Letter No}} dated {{Offer Date}} and your acceptance, we are pleased to appoint you as <strong>{{Position}}</strong> with {{Company Name}} on the following terms.</p><h3>1. Date of Joining</h3><ul><li>Your appointment takes effect from {{Joining Date}}.</li><li>Please report to {{Reporting Manager}} at {{Work Location}} at {{Reporting Time|10:00 AM}}.</li></ul><h3>2. Position and Duties</h3><p>You will work as {{Position}} in the {{Department}} department. The Company may give you other related duties when needed.</p><h3>3. Salary</h3><p>Your gross salary will be ₹{{Monthly Gross Salary}} per month, subject to applicable deductions. The salary break-up will be shared with you separately.</p><h3>4. Probation and Confirmation</h3><p>You will be on probation for {{Probation Period}} from your date of joining. Your employment will be confirmed in writing after a satisfactory review.</p><h3>5. Working Hours</h3><p>Your working hours will be {{Working Hours}}.</p><h3>6. Leave and Benefits</h3><p>Leave, holidays and statutory benefits will be as per Company policy and applicable law.</p><h3>7. Place of Work and Transfer</h3><p>Your place of work will be {{Work Location}}. You may be asked to visit client premises or work at another Company location when needed.</p><h3>8. Confidentiality</h3><p>You must not share any confidential data of the Company or its clients with any other person, during or after your employment.</p><h3>9. Company Property</h3><p>You must take care of all Company property given to you and return it when your employment ends.</p><h3>10. Other Employment</h3><p>You must not take up any other paid work during your employment without written approval from the Company.</p><h3>11. Notice Period</h3><p>Either party may end this employment by giving {{Notice Period}} written notice.</p><h3>12. Company Rules</h3><p>You must follow the rules and policies of the Company, as updated from time to time.</p><p><br></p><p>We welcome you to {{Company Name}} and look forward to a long and successful association.</p><p>Please sign below to confirm that you have read, understood and accepted these terms.</p>');
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'OfferLetter')
BEGIN
    CREATE TABLE dbo.OfferLetter
    (
        Id               INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        LetterType       NVARCHAR(20)   NOT NULL CHECK (LetterType IN (N'Offer', N'Appointment')),
        SourceLetterId   INT            NULL,          -- appointment letter: the accepted offer it was converted from
        TemplateId       INT            NULL,
        CandidateName    NVARCHAR(150)  NOT NULL,
        CandidateAddress NVARCHAR(500)  NULL,
        CandidateEmail   NVARCHAR(256)  NULL,
        CandidateMobile  NVARCHAR(30)   NULL,
        Position         NVARCHAR(150)  NOT NULL,
        LetterDate       DATE           NOT NULL,
        JoiningDate      DATE           NULL,
        FieldValuesJson  NVARCHAR(MAX)  NULL,          -- values of the letter's own fields
        Title            NVARCHAR(200)  NOT NULL,
        LetterContent    NVARCHAR(MAX)  NOT NULL,      -- rich text with {{Field}} / {{Field|default}} placeholders
        SignatoryIds     NVARCHAR(100)  NULL,          -- user ids in print order, e.g. 3,7
        HeaderImagePath  NVARCHAR(500)  NULL,
        FooterImagePath  NVARCHAR(500)  NULL,
        HeaderWidthPct   INT            NULL,
        HeaderHeightMm   INT            NULL,
        HeaderStretch    BIT            NOT NULL DEFAULT(0),
        FooterWidthPct   INT            NULL,
        FooterHeightMm   INT            NULL,
        FooterStretch    BIT            NOT NULL DEFAULT(0),
        WatermarkText    NVARCHAR(60)   NULL,
        WatermarkOpacity INT            NULL,
        CreatedBy        INT            NULL,
        CreatedAt        DATETIME       NOT NULL DEFAULT(GETDATE()),
        UpdatedBy        INT            NULL,
        UpdatedAt        DATETIME       NULL,
        CONSTRAINT FK_OfferLetter_Template FOREIGN KEY (TemplateId) REFERENCES dbo.OfferLetterTemplate(Id) ON DELETE SET NULL,
        CONSTRAINT FK_OfferLetter_Source FOREIGN KEY (SourceLetterId) REFERENCES dbo.OfferLetter(Id)
    );
    -- An offer is converted to one appointment letter only.
    CREATE UNIQUE INDEX UX_OfferLetter_Source ON dbo.OfferLetter(SourceLetterId) WHERE SourceLetterId IS NOT NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'OfferLetterShare')
BEGIN
    CREATE TABLE dbo.OfferLetterShare
    (
        Id                  INT            NOT NULL IDENTITY(1,1) PRIMARY KEY,
        OfferLetterId       INT            NOT NULL,
        TokenHash           CHAR(64)       NOT NULL,   -- only the hash; the token itself is only in the link
        Status              NVARCHAR(20)   NOT NULL DEFAULT(N'Sent'),  -- Sent | Viewed | Signed | Revoked | RevisionRequested
        RecipientName       NVARCHAR(150)  NULL,
        RecipientEmail      NVARCHAR(256)  NULL,
        RecipientMobile     NVARCHAR(30)   NULL,
        SentViaEmail        BIT            NOT NULL DEFAULT(0),
        SentViaWhatsApp     BIT            NOT NULL DEFAULT(0),
        SentBy              INT            NULL,
        SentAt              DATETIME       NOT NULL,
        ExpiresAt           DATETIME       NOT NULL,
        SnapshotJson        NVARCHAR(MAX)  NOT NULL,   -- the complete letter exactly as sent
        ContentHash         CHAR(64)       NOT NULL,
        OtpHash             CHAR(64)       NULL,
        OtpExpiresAt        DATETIME       NULL,
        OtpAttempts         INT            NOT NULL DEFAULT(0),
        OtpLastSentAt       DATETIME       NULL,
        OtpSendCountDay     INT            NOT NULL DEFAULT(0),
        OtpSendDay          DATE           NULL,
        FirstViewedAt       DATETIME       NULL,
        VerifiedAt          DATETIME       NULL,
        SignedAt            DATETIME       NULL,
        SignerName          NVARCHAR(150)  NULL,
        SignatureMethod     NVARCHAR(20)   NULL,       -- Upload | Typed
        SignatureFile       NVARCHAR(260)  NULL,
        SignerIp            NVARCHAR(64)   NULL,
        SignerUserAgent     NVARCHAR(500)  NULL,
        SignedPdfFile       NVARCHAR(260)  NULL,
        RevokedAt           DATETIME       NULL,
        RevokedBy           INT            NULL,
        RevisionRequestedAt DATETIME       NULL,
        RevisionRequestedBy NVARCHAR(150)  NULL,
        RevisionComments    NVARCHAR(2000) NULL,
        CONSTRAINT FK_OfferLetterShare_Letter FOREIGN KEY (OfferLetterId) REFERENCES dbo.OfferLetter(Id)
    );
    CREATE UNIQUE INDEX UX_OfferLetterShare_TokenHash ON dbo.OfferLetterShare(TokenHash);
    CREATE INDEX IX_OfferLetterShare_Letter ON dbo.OfferLetterShare(OfferLetterId, Id DESC);
END
GO

IF OBJECT_ID('MenuMaster') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM MenuMaster WHERE ControllerName = N'OfferLetter')
   AND EXISTS (SELECT 1 FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL)
BEGIN
    DECLARE @Bu INT = (SELECT TOP 1 Id FROM MenuMaster WHERE MenuName = N'Business Unit' AND ParentId IS NULL);
    DECLARE @Sort INT = ISNULL((SELECT MAX(SortOrder) FROM MenuMaster WHERE ParentId = @Bu), 0) + 1;
    INSERT INTO MenuMaster (ParentId, MenuName, MenuType, ControllerName, ActionName, IconClass, SortOrder, IsActive)
        VALUES (@Bu, N'Offer & Appointment Letters', N'Link', N'OfferLetter', N'Index', N'bi bi-envelope-paper', @Sort, 1);
    DECLARE @M INT = SCOPE_IDENTITY();

    INSERT INTO MenuPermissionMap (MenuId, PermissionId)
        SELECT @M, Id FROM PermissionMaster WHERE PermissionKey IN (N'View', N'Create', N'Edit', N'Delete', N'Print');

    INSERT INTO RolePermissionMap (RoleId, MenuId, PermissionId)
        SELECT r.Id, @M, p.Id FROM RoleMaster r CROSS JOIN PermissionMaster p
        WHERE r.RoleName = N'Administrator' AND p.PermissionKey IN (N'View', N'Create', N'Edit', N'Delete', N'Print');
END
GO
