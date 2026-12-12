using DocuFlowAI.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DocuFlowAI.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<Article> Articles => Set<Article>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptLine> ReceiptLines => Set<ReceiptLine>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Invoice>().Property(invoice => invoice.Total).HasPrecision(18, 2);
        modelBuilder.Entity<PurchaseOrder>().Property(order => order.ExpectedTotal).HasPrecision(18, 2);
        modelBuilder.Entity<PurchaseOrderLine>().Property(line => line.QuantityOrdered).HasPrecision(18, 3);
        modelBuilder.Entity<PurchaseOrderLine>().Property(line => line.UnitPrice).HasPrecision(18, 4);
        modelBuilder.Entity<PurchaseOrderLine>().Property(line => line.TaxRate).HasPrecision(6, 3);
        modelBuilder.Entity<PurchaseOrderLine>().Property(line => line.NetAmount).HasPrecision(18, 2);
        modelBuilder.Entity<PurchaseOrderLine>().Property(line => line.TaxAmount).HasPrecision(18, 2);
        modelBuilder.Entity<PurchaseOrderLine>().Property(line => line.TotalAmount).HasPrecision(18, 2);
        modelBuilder.Entity<ReceiptLine>().Property(line => line.QuantityReceived).HasPrecision(18, 3);
        modelBuilder.Entity<InvoiceLine>().Property(line => line.Quantity).HasPrecision(18, 3);
        modelBuilder.Entity<InvoiceLine>().Property(line => line.UnitPrice).HasPrecision(18, 4);
        modelBuilder.Entity<InvoiceLine>().Property(line => line.TaxRate).HasPrecision(6, 3);
        modelBuilder.Entity<InvoiceLine>().Property(line => line.NetAmount).HasPrecision(18, 2);
        modelBuilder.Entity<InvoiceLine>().Property(line => line.TaxAmount).HasPrecision(18, 2);
        modelBuilder.Entity<InvoiceLine>().Property(line => line.TotalAmount).HasPrecision(18, 2);

        modelBuilder.Entity<Invoice>().Property(invoice => invoice.CurrencyCode).HasMaxLength(3).HasDefaultValue("EUR");
        modelBuilder.Entity<Invoice>().Property(invoice => invoice.MatchStatus).HasMaxLength(30).HasDefaultValue("Incomplet");
        modelBuilder.Entity<Invoice>().Property(invoice => invoice.DiscrepancyDecisionStatus).HasMaxLength(30).HasDefaultValue("Sans objet");
        modelBuilder.Entity<PurchaseOrder>().Property(order => order.CurrencyCode).HasMaxLength(3).HasDefaultValue("EUR");
        modelBuilder.Entity<Article>().HasIndex(article => article.Reference).IsUnique();
        modelBuilder.Entity<Article>().Property(article => article.DefaultTaxRate).HasPrecision(6, 3);

        modelBuilder.Entity<PurchaseOrder>().HasIndex(order => order.OrderNumber).IsUnique();
        modelBuilder.Entity<Receipt>().HasIndex(receipt => receipt.ReceiptNumber).IsUnique();
        modelBuilder.Entity<ReceiptLine>().HasIndex(line => new { line.ReceiptId, line.PurchaseOrderLineId }).IsUnique();
        modelBuilder.Entity<AuditEvent>().HasIndex(item => item.OccurredAtUtc);
        modelBuilder.Entity<AuditEvent>().HasIndex(item => new { item.EntityType, item.EntityId });

        modelBuilder.Entity<PurchaseOrder>()
            .HasMany(order => order.Invoices)
            .WithOne(invoice => invoice.PurchaseOrder)
            .HasForeignKey(invoice => invoice.PurchaseOrderId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PurchaseOrder>()
            .HasMany(order => order.Lines)
            .WithOne(line => line.PurchaseOrder)
            .HasForeignKey(line => line.PurchaseOrderId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Article>()
            .HasMany<PurchaseOrderLine>()
            .WithOne(line => line.Article)
            .HasForeignKey(line => line.ArticleId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<PurchaseOrder>()
            .HasMany(order => order.Receipts)
            .WithOne(receipt => receipt.PurchaseOrder)
            .HasForeignKey(receipt => receipt.PurchaseOrderId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Receipt>()
            .HasMany(receipt => receipt.Lines)
            .WithOne(line => line.Receipt)
            .HasForeignKey(line => line.ReceiptId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<PurchaseOrderLine>()
            .HasMany(line => line.ReceiptLines)
            .WithOne(receiptLine => receiptLine.PurchaseOrderLine)
            .HasForeignKey(receiptLine => receiptLine.PurchaseOrderLineId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<PurchaseOrderLine>()
            .HasMany(line => line.InvoiceLines)
            .WithOne(invoiceLine => invoiceLine.PurchaseOrderLine)
            .HasForeignKey(invoiceLine => invoiceLine.PurchaseOrderLineId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Invoice>()
            .HasMany(invoice => invoice.Lines)
            .WithOne(line => line.Invoice)
            .HasForeignKey(line => line.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Receipt>()
            .HasOne(receipt => receipt.ReceivedByUser)
            .WithMany(user => user.ReceiptsReceived)
            .HasForeignKey(receipt => receipt.ReceivedByUserId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
