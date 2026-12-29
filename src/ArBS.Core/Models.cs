namespace ArBS.Core;

public enum GstMode { Unregistered, Composition, Regular }
public enum InvoiceStatus { Issued, Cancelled }
public enum LetterheadStyle { Typed, Image, PrePrinted }

public abstract class Entity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
}

public class Practice
{
    public string Name { get; set; } = "";
    public string Architect { get; set; } = "";
    public string CoaNumber { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Pan { get; set; } = "";
    public string City { get; set; } = "";
    public string Pin { get; set; } = "";
    public string StateCode { get; set; } = "29";
    public GstMode GstMode { get; set; } = GstMode.Unregistered;
    public string Gstin { get; set; } = "";
    public decimal GstRate { get; set; } = 18m;
    public decimal CompositionRate { get; set; } = 6m;
    public string Sac { get; set; } = "998321";
    public AccountingBasis Basis { get; set; }
    public Features Uses { get; set; } = new();
    /// <summary>Letter of undertaking number, for exports and SEZ supplies without tax.</summary>
    public string Lut { get; set; } = "";
    public string InvoicePrefix { get; set; } = "ARB";
    public string BankDetails { get; set; } = "";
    public string Upi { get; set; } = "";
    public string DefaultBankAccountId { get; set; } = "";
    /// <summary>File name of the practice's logo inside the data folder.</summary>
    public string LogoImage { get; set; } = "";
    public LetterheadStyle Letterhead { get; set; } = LetterheadStyle.Typed;
    /// <summary>File name of the letterhead picture inside the data folder.</summary>
    public string LetterheadImage { get; set; } = "";
    public int LetterheadHeightMm { get; set; } = 40;
    public LetterDesign Design { get; set; } = new();
}

public class Client : Entity
{
    public string Name { get; set; } = "";
    public string ContactPerson { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Pan { get; set; } = "";
    public string Gstin { get; set; } = "";
    public string StateCode { get; set; } = "29";
    /// <summary>The client's TDS account number, as 26AS names the deductor.</summary>
    public string Tan { get; set; } = "";
    /// <summary>For a client outside India; blank otherwise.</summary>
    public string Country { get; set; } = "";
    /// <summary>Town and PIN code, which an e-invoice needs.</summary>
    public string City { get; set; } = "";
    public string Pin { get; set; } = "";
    /// <summary>What this client pays for; null is professional fees.</summary>
    public IncomeKind? IncomeType { get; set; }
    /// <summary>The HSN/SAC code for this client's bills; blank takes the usual code of the type of income.</summary>
    public string Sac { get; set; } = "";
}

public class Project : Entity
{
    public string ClientId { get; set; } = "";
    public string Title { get; set; } = "";
    public string SiteAddress { get; set; } = "";
    public string SiteStateCode { get; set; } = "29";
    public string Category { get; set; } = "";
    public decimal CostOfWorks { get; set; }
    public decimal FeePercent { get; set; }
    /// <summary>When above zero, used as the fee instead of percentage of cost.</summary>
    public decimal LumpSumFee { get; set; }
    public decimal DocumentationPercent { get; set; } = 10m;
    public DateTime StartDate { get; set; } = DateTime.Today;
    /// <summary>The practice's own payment schedule. Empty means the COA stages.</summary>
    public List<Milestone> Schedule { get; set; } = [];
    public string Status { get; set; } = "Active";
    public decimal TotalFee => LumpSumFee > 0 ? LumpSumFee : Money.Round(CostOfWorks * FeePercent / 100m);
}

public class Milestone
{
    public string Key { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public decimal Value { get; set; }
    /// <summary>Value is a share of the fee; otherwise it is an amount in rupees.</summary>
    public bool IsPercent { get; set; } = true;
}

public class InvoiceLine
{
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    /// <summary>Expense recovered at actuals as a pure agent: no GST on it.</summary>
    public bool PureAgent { get; set; }
    /// <summary>Set when the line bills a COA stage.</summary>
    public string? StageKey { get; set; }
}

public class Invoice : Entity
{
    public string Number { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Today;
    public string ClientId { get; set; } = "";
    public string? ProjectId { get; set; }
    public List<InvoiceLine> Lines { get; set; } = [];
    public string Notes { get; set; } = "";
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Issued;
    /// <summary>On a proforma: the invoice raised from it.</summary>
    public string? ConvertedTo { get; set; }
    /// <summary>On a credit note: the invoice it reduces.</summary>
    public string? CreditFor { get; set; }
    /// <summary>On a debit note: the invoice it adds to.</summary>
    public string? DebitFor { get; set; }
    /// <summary>Set on a bill for rent, commission or other income.</summary>
    public string? IncomeSourceId { get; set; }
    /// <summary>The type of income taken from the client when the bill was issued, where it has no income source.</summary>
    public IncomeKind? Kind { get; set; }
    /// <summary>The project's fee terms as they stood when a stage was billed, so that a reprint does not change.</summary>
    public string FeeBasis { get; set; } = "";
    public decimal FeeTotal { get; set; }
    public decimal FeeBefore { get; set; }
    public Supply Supply { get; set; }
    /// <summary>Blank means the practice's own SAC.</summary>
    public string Sac { get; set; } = "";
    /// <summary>GST the recipient pays under reverse charge; not part of the total.</summary>
    public decimal RcmTax { get; set; }
    /// <summary>A zero-rated supply on which IGST is paid, not made under a letter of undertaking.</summary>
    public bool WithTax { get; set; }
    /// <summary>A credit note issued too late to reduce the tax.</summary>
    public bool NoTaxAdjust { get; set; }
    /// <summary>Given by the Invoice Registration Portal for an e-invoice.</summary>
    public string Irn { get; set; } = "";
    public string AckNo { get; set; } = "";
    public DateTime? AckDate { get; set; }
    public string SignedQr { get; set; } = "";
    /// <summary>Account printed on the bill; blank for the default, or <see cref="BankAccounts.None"/>.</summary>
    public string BankAccountId { get; set; } = "";
    /// <summary>Whether the UPI QR code fills in the amount due.</summary>
    public bool QrAmount { get; set; } = true;

    // Tax as it stood on the date of issue. Later settings changes never alter these.
    public GstMode GstMode { get; set; }
    public string PlaceOfSupply { get; set; } = "";
    public decimal GstRate { get; set; }
    public decimal Taxable { get; set; }
    public decimal NonTaxable { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal RoundOff { get; set; }
    public decimal Total { get; set; }
}

public class Receipt : Entity
{
    public string InvoiceId { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Today;
    public decimal Amount { get; set; }
    public decimal Tds { get; set; }
    /// <summary>GST held back by a government client (section 51).</summary>
    public decimal GstTds { get; set; }
    public string Mode { get; set; } = "Bank transfer";
    public string Reference { get; set; } = "";
    public string Voucher { get; set; } = "";
    /// <summary>The advance this receipt draws on.</summary>
    public string AdvanceId { get; set; } = "";
}

public enum CreditUse { Common, TaxableOnly, ExemptOnly }

public class Expense : Entity
{
    public DateTime Date { get; set; } = DateTime.Today;
    public string Category { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    /// <summary>GST included in Amount.</summary>
    public decimal GstPaid { get; set; }
    /// <summary>What left the bank, where TDS or deductions make it differ from the cost.</summary>
    public decimal? BankAmount { get; set; }
    /// <summary>Whether input tax credit is claimed. Fixed when first saved.</summary>
    public bool? Itc { get; set; }
    public string SupplierGstin { get; set; } = "";
    /// <summary>For a self-invoice and payment voucher.</summary>
    public string SupplierAddress { get; set; } = "";
    public string Sac { get; set; } = "";
    public string SupplierInvoice { get; set; } = "";
    /// <summary>The practice pays the GST itself; Amount is then without tax.</summary>
    public bool ReverseCharge { get; set; }
    public decimal RcmTax { get; set; }
    public string SelfInvoice { get; set; } = "";
    /// <summary>Bought from another State or abroad: IGST. Also known from the supplier's GSTIN.</summary>
    public bool InterState { get; set; }
    /// <summary>GST on it is blocked from credit (section 17(5)).</summary>
    public bool Blocked { get; set; }
    /// <summary>The GST scheme in force when entered.</summary>
    public GstMode? GstStatus { get; set; }
    /// <summary>What the purchase is used for, which decides how much of its credit is kept.</summary>
    public CreditUse Use { get; set; }
    /// <summary>The supplier is still to be paid.</summary>
    public bool Unpaid { get; set; }
    /// <summary>When it was paid, if later than the date of the bill.</summary>
    public DateTime? PaidLater { get; set; }
    /// <summary>File name of the scanned bill, in the attachments folder.</summary>
    public string Attachment { get; set; } = "";
    public string Voucher { get; set; } = "";
    public string? ProjectId { get; set; }
    public string Mode { get; set; } = "UPI";
    public bool Billable { get; set; }
}

public class Appointment : Entity
{
    public DateTime When { get; set; } = DateTime.Today.AddHours(11);
    public string ClientId { get; set; } = "";
    public string? ProjectId { get; set; }
    public string Purpose { get; set; } = "";
    public string Venue { get; set; } = "";
    public string Status { get; set; } = "Scheduled";
    public string Notes { get; set; } = "";
}

public class Letter : Entity
{
    public DateTime Date { get; set; } = DateTime.Today;
    public string Kind { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string? ProjectId { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
}

public class Database
{
    public int Version { get; set; } = 1;
    public Practice Practice { get; set; } = new();
    public List<BankAccount> BankAccounts { get; set; } = [];
    public List<Employee> Employees { get; set; } = [];
    public List<Salary> Salaries { get; set; } = [];
    public List<Consultant> Consultants { get; set; } = [];
    public List<ConsultantFee> ConsultantFees { get; set; } = [];
    public SecuritySettings Security { get; set; } = new();
    public BackupSettings Backups { get; set; } = new();
    public List<LedgerAccount> Accounts { get; set; } = [];
    public List<JournalEntry> Journals { get; set; } = [];
    public List<Asset> Assets { get; set; } = [];
    public List<Challan> Challans { get; set; } = [];
    public List<Advance> Advances { get; set; } = [];
    /// <summary>Entries dated on or before this cannot be added, changed or deleted.</summary>
    public DateTime? LockedUpTo { get; set; }
    public ReminderSettings Reminding { get; set; } = new();
    public List<Reminder> Reminders { get; set; } = [];
    public List<string> DoneReminders { get; set; } = [];
    public List<Client> Clients { get; set; } = [];
    public List<Project> Projects { get; set; } = [];
    public List<Invoice> Invoices { get; set; } = [];
    public List<Invoice> Proformas { get; set; } = [];
    public List<Invoice> CreditNotes { get; set; } = [];
    public List<AuditEntry> Log { get; set; } = [];
    public List<Receipt> Receipts { get; set; } = [];
    public List<Expense> Expenses { get; set; } = [];
    public List<Appointment> Appointments { get; set; } = [];
    public List<Letter> Letters { get; set; } = [];
    public List<BankLine> BankLines { get; set; } = [];
    public List<IncomeSource> Sources { get; set; } = [];
    public List<IncomeEntry> Incomes { get; set; } = [];
    public List<TdsCredit> TdsCredits { get; set; } = [];
    public IncomeSource? Source(string? id) => Sources.FirstOrDefault(s => s.Id == id);

    public Client? Client(string? id) => Clients.FirstOrDefault(c => c.Id == id);
    public Project? Project(string? id) => Projects.FirstOrDefault(p => p.Id == id);
    public Invoice? Invoice(string? id) => Invoices.FirstOrDefault(i => i.Id == id);
}
