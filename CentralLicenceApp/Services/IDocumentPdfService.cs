using System.Threading.Tasks;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Services
{
    public interface IDocumentPdfService
    {
        /// <summary>
        /// Renders the Invoice/Print view to PDF, saves it under PdfStore/Invoices/ and
        /// returns the raw bytes (for email attachment).
        /// </summary>
        Task<(byte[] Bytes, string SavedPath)> GenerateInvoicePdfAsync(Invoice invoice);

        /// <summary>
        /// Renders the Quotation/Print view to PDF, saves it under PdfStore/Quotations/ and
        /// returns the raw bytes (for email attachment).
        /// </summary>
        Task<(byte[] Bytes, string SavedPath)> GenerateQuotationPdfAsync(Quotation quotation);

        /// <summary>Renders the ClientScopeOfWork/Print view (A4) to PDF bytes. Must run inside a request.</summary>
        Task<byte[]> RenderScopeOfWorkPdfAsync(ScopeOfWorkDocumentModel model);

        /// <summary>Renders the OfferLetter/Print view (A4) to PDF bytes. Must run inside a request.</summary>
        Task<byte[]> RenderOfferLetterPdfAsync(OfferLetterViewModel model);
    }
}
