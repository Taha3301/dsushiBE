using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SushiBE.Models;
using SushiBE.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SushiBE.Services
{
    public interface IInvoicePdfService
    {
        Task<string> GeneratePdfAsync(Invoice invoice, Order order, Customer customer);
        Task<string?> GeneratePdfByInvoiceIdAsync(Guid invoiceId);
    }

    public class InvoicePdfService : IInvoicePdfService
    {
        private readonly IWebHostEnvironment _env;
        private readonly SushiDbContext _db;
        private readonly ILogger<InvoicePdfService> _logger;

        public InvoicePdfService(IWebHostEnvironment env, SushiDbContext db, ILogger<InvoicePdfService> logger)
        {
            _env = env;
            _db = db;   
            _logger = logger;
        }

        // Public: generate PDF when caller already has models
        public async Task<string> GeneratePdfAsync(Invoice invoice, Order order, Customer customer)
        {
            _logger.LogInformation("Starting PDF generation for invoice {InvoiceId} / {InvoiceNumber}", invoice.InvoiceId, invoice.InvoiceNumber);

            // Ensure folder
            var invoicesFolder = Path.Combine(_env.ContentRootPath, "invoices");
            if (!Directory.Exists(invoicesFolder))
                Directory.CreateDirectory(invoicesFolder);

            // Clean file name
            var safeNumber = string.Join("_", invoice.InvoiceNumber.Split(Path.GetInvalidFileNameChars()));
            var fileName = $"{safeNumber}_{invoice.InvoiceId}.pdf";
            var filePath = Path.Combine(invoicesFolder, fileName);

            // Default TVA (tax) rate used for rows without per-item tax
            const decimal defaultTvaRate = 19m;

            // Calculate taxes and totals per item
            var taxesPerItem = (order?.Items ?? Enumerable.Empty<OrderItem>())
                .Select(item => new
                {
                    Item = item,
                    Base = item.Price * item.Quantity,
                    TVA = Math.Round(item.Price * item.Quantity * defaultTvaRate / 100m, 2)
                })
                .ToList();

            var total = taxesPerItem.Sum(x => x.Base + x.TVA);

            // Build document
            var document = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(30);
                    page.PageColor(Colors.White);
                    page.DefaultTextStyle(x => x.FontSize(11).FontColor(Colors.Black));

                    page.Header()
                        .Height(80)
                        .Row(row =>
                        {
                            // Left: logo / company (French labels)
                            row.RelativeItem().Column(col =>
                            {
                                col.Item().AlignLeft().Text("SushiBE").FontSize(20).Bold();
                                col.Item().Text("Delicious Sushi Co.").FontSize(10);
                                col.Item().Text("123 Sushi Street").FontSize(9);
                                col.Item().Text("City, Country").FontSize(9);
                                col.Item().Text("support@example.com").FontSize(9);
                            });

                            // Right: invoice metadata in French; removed Invoice ID and Order ID
                            row.ConstantItem(220).Column(col =>
                            {
                                col.Item().AlignRight().Text($"FACTURE").FontSize(18).Bold();
                                col.Item().AlignRight().Text($"N° facture : {invoice.InvoiceNumber}").FontSize(10);
                                col.Item().AlignRight().Text($"Date : {invoice.InvoiceDate:dd/MM/yyyy}").FontSize(9);
                                // Invoice ID and Order ID intentionally removed per request
                            });
                        });

                    page.Content()
                        .Column(col =>
                        {
                            // Billing / customer (French)
                            col.Item().PaddingVertical(10).Row(r =>
                            {
                                r.RelativeItem().Column(c =>
                                {
                                    c.Item().AlignLeft().Text(customer?.Name ?? "Client").FontSize(12).Bold();
                                    // Matricule fiscal line removed per request
                                    if (!string.IsNullOrEmpty(customer?.Address)) c.Item().AlignLeft().Text($"Adresse : {customer.Address}").FontSize(9);
                                    if (!string.IsNullOrEmpty(customer?.Phone)) c.Item().AlignLeft().Text($"Téléphone : {customer.Phone}").FontSize(9);
                                });

                                // right side reserved (kept empty for layout consistency)
                                r.ConstantItem(220).Column(c =>
                                {
                                    // Optionally place other metadata here if needed
                                });
                            });

                        // Items table header and content (French headers)
                        col.Item().PaddingTop(8).Element(e =>
                        {
                            e.Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.ConstantColumn(36);   // N°
                                    columns.RelativeColumn(6);    // Désignation / Description
                                    columns.ConstantColumn(40);   // Qte
                                    columns.ConstantColumn(40);   // TVA %
                                    columns.ConstantColumn(80);   // Prix (unit)
                                    columns.ConstantColumn(90);   // Total TTC
                                });

                                // Table header (French)
                                table.Header(header =>
                                {
                                    header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).Padding(6).Text("N°").Bold();
                                    header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).Padding(6).Text("Désignation").Bold();
                                    header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).Padding(6).AlignRight().Text("Qte").Bold();
                                    header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).Padding(6).AlignRight().Text("TVA").Bold();
                                    header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).Padding(6).AlignRight().Text("Prix").Bold();
                                    header.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).Padding(6).AlignRight().Text("Total TTC").Bold();
                                });

                                // Rows
                                int idx = 1;
                                foreach (var li in taxesPerItem)
                                {
                                    var item = li.Item;
                                    var lineTotalTtc = Math.Round(li.Base + li.TVA, 2);
                                    table.Cell().Padding(6).Text(idx.ToString());
                                    table.Cell().Padding(6).Text(item.Product?.Name ?? item.ProductId.ToString());
                                    table.Cell().Padding(6).AlignRight().Text(item.Quantity.ToString());
                                    table.Cell().Padding(6).AlignRight().Text($"{defaultTvaRate:0}%");
                                    table.Cell().Padding(6).AlignRight().Text($"{item.Price:F2} TND");
                                    table.Cell().Padding(6).AlignRight().Text($"{lineTotalTtc:F2} TND");
                                    idx++;
                                }

                                // Fill remaining rows visually (so table looks like the sample)
                                int minRows = 12;
                                for (int rfill = idx; rfill <= minRows; rfill++)
                                {
                                    table.Cell().Padding(6).Text(" ");
                                    table.Cell().Padding(6).Text(" ");
                                    table.Cell().Padding(6).Text(" ");
                                    table.Cell().Padding(6).Text(" ");
                                    table.Cell().Padding(6).Text(" ");
                                    table.Cell().Padding(6).Text(" ");
                                }

                                // Footer row showing totals aligned to the right of the table (French)
                                table.Footer(footer =>
                                {
                                    footer.Cell().ColumnSpan(5).Padding(6).AlignRight().Text("Total TTC :");
                                    footer.Cell().Padding(6).AlignRight().Text($"{total:F2} TND").Bold();
                                });
                            });
                        });

                        // Totals block (French labels)
                        col.Item().PaddingTop(10).AlignRight().Column(c =>
                        {
                            var subtotal = order?.Items?.Sum(it => it.Price * it.Quantity) ?? 0m;
                            var tax = Math.Round(taxesPerItem.Sum(x => x.TVA), 2);
                            var totalAmount = Math.Round(subtotal + tax, 2);

                            c.Item().Row(r =>
                            {
                                r.RelativeItem().Text("Total HT :");
                                r.ConstantItem(120).AlignRight().Text($"{subtotal:F2} TND");
                            });

                            c.Item().Row(r =>
                            {
                                r.RelativeItem().Text("TVA :");
                                r.ConstantItem(120).AlignRight().Text($"{tax:F2} TND");
                            });

                            c.Item().PaddingTop(4).Row(r =>
                            {
                                r.RelativeItem().Text("Total TTC :").FontSize(12).Bold();
                                r.ConstantItem(120).AlignRight().Text($"{totalAmount:F2} TND").FontSize(12).Bold();
                            });
                        });

                        // Notes / footer area in French
                        col.Item().PaddingTop(20).Text(text =>
                        {
                            text.Span("Remarques : ").Bold();
                            text.Span("Merci pour votre achat. Pour toute question contactez-nous.").FontSize(10);
                        });
                    });

                    // Footer: small French text
                    page.Footer()
                        .AlignCenter()
                        .Text(x =>
                        {
                            x.Span("SushiBE - ").FontSize(9);
                            x.Span("www.sushibe.example").Underline().FontSize(9);
                        });
                });
            });

            // Generate PDF into memory (GeneratePdf is synchronous void)
            using var ms = new MemoryStream();
            document.GeneratePdf(ms); // synchronous void method
            ms.Seek(0, SeekOrigin.Begin);

            // Write file to disk asynchronously
            await using (var fileStream = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await ms.CopyToAsync(fileStream);
            }

            var relativeUrl = $"/invoices/{fileName}";

            _logger.LogInformation("Invoice PDF written to {FilePath}; returning relative URL {RelativeUrl}", filePath, relativeUrl);

            return relativeUrl;
        }

        // New: load invoice + related data and generate the PDF file
        public async Task<string?> GeneratePdfByInvoiceIdAsync(Guid invoiceId)
        {
            _logger.LogInformation("GeneratePdfByInvoiceIdAsync called for {InvoiceId}", invoiceId);

            var invoice = await _db.Invoices
                .Include(i => i.Order)
                    .ThenInclude(o => o.Items)
                        .ThenInclude(oi => oi.Product)
                .Include(i => i.Customer)
                .FirstOrDefaultAsync(i => i.InvoiceId == invoiceId);

            if (invoice == null)
            {
                _logger.LogWarning("Invoice not found: {InvoiceId}", invoiceId);
                return null;
            }

            var order = invoice.Order;
            var customer = invoice.Customer;

            var pdfUrl = await GeneratePdfAsync(invoice, order!, customer!);

            // update invoice record with PdfUrl if not already set or changed
            if (invoice.PdfUrl != pdfUrl)
            {
                invoice.PdfUrl = pdfUrl;
                await _db.SaveChangesAsync();
                _logger.LogInformation("Updated Invoice.PdfUrl in DB for {InvoiceId} => {PdfUrl}", invoiceId, pdfUrl);
            }

            return pdfUrl;
        }
    }
}