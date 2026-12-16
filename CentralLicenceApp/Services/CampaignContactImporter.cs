using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CentralLicenceApp.Models;
using ClosedXML.Excel;

namespace CentralLicenceApp.Services
{
    /// <summary>
    /// Reads a contact list from Excel (.xlsx) or CSV. Columns (header row, matched loosely, any order):
    /// Contact name*, Contact Mobile Number*, Contact email, Address, Pincode, Company name.
    /// Validates each row; a mobile number repeated inside the file is rejected (unique by mobile).
    /// </summary>
    public static class CampaignContactImporter
    {
        public const int MaxRows = 5000;
        public const long MaxBytes = 5 * 1024 * 1024;
        public static readonly string[] Headers = { "Contact name", "Contact Mobile Number", "Contact email", "Address", "Pincode", "Company name" };

        private static readonly Dictionary<string, string> HeaderMap = new()
        {
            ["contactname"] = "name", ["name"] = "name", ["fullname"] = "name", ["contactperson"] = "name",
            ["contactmobilenumber"] = "mobile", ["contactmobile"] = "mobile", ["mobilenumber"] = "mobile", ["mobile"] = "mobile",
            ["mobileno"] = "mobile", ["phone"] = "mobile", ["phonenumber"] = "mobile", ["whatsapp"] = "mobile", ["whatsappnumber"] = "mobile",
            ["contactemail"] = "email", ["email"] = "email", ["emailid"] = "email", ["emailaddress"] = "email",
            ["address"] = "address", ["adress"] = "address", ["contactaddress"] = "address",
            ["pincode"] = "pincode", ["pin"] = "pincode", ["zip"] = "pincode", ["zipcode"] = "pincode", ["postalcode"] = "pincode", ["postcode"] = "pincode",
            ["companyname"] = "company", ["company"] = "company", ["organisation"] = "company", ["organization"] = "company",
        };

        public sealed class Row
        {
            public int RowNumber { get; set; }
            public string Name { get; set; } = "";
            public string Mobile { get; set; } = "";
            public string? Email { get; set; }
            public string? Address { get; set; }
            public string? Pincode { get; set; }
            public string? Company { get; set; }
        }

        /// <summary>Valid rows plus per-row errors; <paramref name="fatal"/> is set when the file can't be read at all.</summary>
        public static (List<Row> Rows, List<ContactImportError> Errors, int Total) Parse(Stream stream, string fileName, out string? fatal)
        {
            fatal = null;
            List<string[]> raw;
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            try
            {
                raw = ext switch
                {
                    ".xlsx" => ReadXlsx(stream),
                    ".csv" => ReadCsv(stream),
                    _ => throw new InvalidDataException("Upload an Excel (.xlsx) or CSV file.")
                };
            }
            catch (InvalidDataException ex) { fatal = ex.Message; return (new(), new(), 0); }
            catch (Exception) { fatal = "The file could not be read. Save it as Excel (.xlsx) or CSV and try again."; return (new(), new(), 0); }

            if (raw.Count == 0) { fatal = "The file is empty."; return (new(), new(), 0); }

            // Header row → column index per field
            var map = new Dictionary<string, int>();
            for (var i = 0; i < raw[0].Length; i++)
            {
                var key = Regex.Replace(raw[0][i] ?? "", "[^a-zA-Z]", "").ToLowerInvariant();
                if (HeaderMap.TryGetValue(key, out var field) && !map.ContainsKey(field)) map[field] = i;
            }
            if (!map.ContainsKey("name") || !map.ContainsKey("mobile"))
            {
                fatal = "The first row must have the column headings. \"Contact name\" and \"Contact Mobile Number\" are required. Download the template for the exact format.";
                return (new(), new(), 0);
            }

            var dataRows = raw.Skip(1).Select((cells, i) => (cells, rowNo: i + 2))
                              .Where(r => r.cells.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
            if (dataRows.Count > MaxRows) { fatal = $"The file has {dataRows.Count} rows. Import at most {MaxRows} at a time."; return (new(), new(), dataRows.Count); }

            string? Cell(string[] cells, string field) =>
                map.TryGetValue(field, out var idx) && idx < cells.Length ? Clean(cells[idx]) : null;

            var rows = new List<Row>();
            var errors = new List<ContactImportError>();
            var seen = new Dictionary<string, int>();   // mobile → first row number
            var emailCheck = new EmailAddressAttribute();

            foreach (var (cells, rowNo) in dataRows)
            {
                var name = Cell(cells, "name");
                var mobileRaw = Cell(cells, "mobile");
                var mobile = NormalizeMobile(mobileRaw);
                var email = Cell(cells, "email");
                var pincode = Cell(cells, "pincode");
                var problems = new List<string>();

                if (string.IsNullOrWhiteSpace(name)) problems.Add("Contact name is required");
                else if (name.Length > 150) problems.Add("Contact name is longer than 150 characters");
                if (string.IsNullOrWhiteSpace(mobileRaw)) problems.Add("Contact mobile number is required");
                else if (mobile.Length < 10 || mobile.Length > 15) problems.Add("Mobile number must have 10–15 digits");
                if (!string.IsNullOrEmpty(email) && (email.Length > 256 || !emailCheck.IsValid(email))) problems.Add("Email is not valid");
                if (!string.IsNullOrEmpty(pincode) && !Regex.IsMatch(pincode, "^[A-Za-z0-9 -]{3,10}$")) problems.Add("Pincode is not valid");
                var address = Cell(cells, "address");
                if (address?.Length > 500) problems.Add("Address is longer than 500 characters");
                var company = Cell(cells, "company");
                if (company?.Length > 200) problems.Add("Company name is longer than 200 characters");

                if (problems.Count == 0 && seen.TryGetValue(mobile, out var firstRow))
                    problems.Add($"Mobile number repeats row {firstRow} (must be unique)");

                if (problems.Count > 0)
                {
                    errors.Add(new ContactImportError { Row = rowNo, Name = name, Mobile = mobileRaw, Message = string.Join("; ", problems) });
                    continue;
                }
                seen[mobile] = rowNo;
                rows.Add(new Row { RowNumber = rowNo, Name = name!, Mobile = mobile, Email = email, Address = address, Pincode = pincode, Company = company });
            }
            return (rows, errors, dataRows.Count);
        }

        /// <summary>Excel template with the expected headings and one example row.</summary>
        public static byte[] BuildTemplate()
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Contacts");
            for (var i = 0; i < Headers.Length; i++)
            {
                var c = ws.Cell(1, i + 1);
                c.Value = Headers[i] + (i < 2 ? " *" : "");
                c.Style.Font.Bold = true;
                c.Style.Fill.BackgroundColor = XLColor.FromHtml("#EDE9FE");
            }
            ws.Cell(2, 1).Value = "Rahul Sharma";
            ws.Cell(2, 2).SetValue("9876543210");
            ws.Cell(2, 3).Value = "rahul@example.com";
            ws.Cell(2, 4).Value = "12 Park Street, Kolkata";
            ws.Cell(2, 5).SetValue("700016");
            ws.Cell(2, 6).Value = "Acme Hospital";
            ws.Column(2).Style.NumberFormat.Format = "@";   // keep mobile numbers as text
            ws.Column(5).Style.NumberFormat.Format = "@";
            ws.Columns().AdjustToContents();
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        /// <summary>
        /// One form per number so "unique by mobile" really holds: digits only, and an Indian number written as
        /// 0XXXXXXXXXX or 91XXXXXXXXXX (e.g. "+91 98765 43210") is stored as its 10 digits. Other countries keep all digits.
        /// </summary>
        public static string NormalizeMobile(string? raw)
        {
            var d = new string((raw ?? string.Empty).Where(char.IsDigit).ToArray());
            if (d.Length == 11 && d[0] == '0') return d[1..];
            if (d.Length == 12 && d.StartsWith("91")) return d[2..];
            return d;
        }

        private static string? Clean(string? v)
        {
            var s = v?.Replace(' ', ' ').Trim();
            return string.IsNullOrEmpty(s) ? null : Regex.Replace(s, @"\s+", " ");
        }

        private static List<string[]> ReadXlsx(Stream stream)
        {
            using var wb = new XLWorkbook(stream);
            var ws = wb.Worksheets.First();
            var used = ws.RangeUsed();
            if (used == null) return new();
            var lastCol = used.LastColumn().ColumnNumber();
            var result = new List<string[]>();
            foreach (var row in ws.RowsUsed())
            {
                var cells = new string[lastCol];
                for (var c = 1; c <= lastCol; c++)
                {
                    var cell = row.Cell(c);
                    // Numbers (mobile / pincode typed as numbers) without decimals or exponent formatting.
                    cells[c - 1] = cell.DataType == XLDataType.Number
                        ? Math.Round(cell.GetDouble()).ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                        : cell.GetString();
                }
                result.Add(cells);
            }
            return result;
        }

        private static List<string[]> ReadCsv(Stream stream)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            var rows = new List<string[]>();
            var field = new StringBuilder();
            var row = new List<string>();
            var inQuotes = false;
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (inQuotes)
                {
                    if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else if (ch == '"') inQuotes = false;
                    else field.Append(ch);
                }
                else if (ch == '"') inQuotes = true;
                else if (ch == ',') { row.Add(field.ToString()); field.Clear(); }
                else if (ch == '\n' || ch == '\r')
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString()); field.Clear();
                    rows.Add(row.ToArray()); row.Clear();
                }
                else field.Append(ch);
            }
            if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row.ToArray()); }
            return rows;
        }
    }
}
