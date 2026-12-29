namespace ArBS.Core;

public enum AccountingBasis { Mercantile, Cash }

public enum AccountGroup { ProfessionalIncome, HouseProperty, OtherSources, Expense, HouseExpense, Asset, Liability, Capital }

/// <summary>An account the user adds for journal entries, such as a loan.</summary>
public class LedgerAccount : Entity
{
    public string Name { get; set; } = "";
    public AccountGroup Group { get; set; }
}

/// <summary>A journal voucher: opening balances, provisions, write-offs, loans and corrections.</summary>
public class JournalEntry : Entity
{
    public DateTime Date { get; set; } = DateTime.Today;
    public string Number { get; set; } = "";
    public string Debit { get; set; } = "";
    public string Credit { get; set; } = "";
    public decimal Amount { get; set; }
    public string Narration { get; set; } = "";
}

public class Asset : Entity
{
    /// <summary>GST claimed as credit on buying it; not part of Cost.</summary>
    public decimal Gst { get; set; }
    public string SupplierGstin { get; set; } = "";
    public string SupplierInvoice { get; set; } = "";
    public bool InterState { get; set; }
    /// <summary>What the asset is used for, which decides how its credit is spread.</summary>
    public CreditUse Use { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public string Name { get; set; } = "";
    public decimal Cost { get; set; }
    /// <summary>Written down value rate a year, as for the income tax block.</summary>
    public decimal Rate { get; set; } = 15m;
    public string Mode { get; set; } = "Bank transfer";
}

/// <summary>A tax or provident fund payment, or the filing of a return (with no amount).</summary>
public class Challan : Entity
{
    public DateTime Date { get; set; } = DateTime.Today;
    public string Kind { get; set; } = "";
    public string Period { get; set; } = "";
    public decimal Amount { get; set; }
    public string Reference { get; set; } = "";
    public string Mode { get; set; } = "Bank transfer";
}

/// <summary>Money a client pays before a bill: a receipt voucher, with its GST for a regular taxpayer.</summary>
public class Advance : Entity
{
    public string PlaceOfSupply { get; set; } = "";
    public string RefundNumber { get; set; } = "";
    public GstMode? GstStatus { get; set; }
    public string Number { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Today;
    public string ClientId { get; set; } = "";
    public string? ProjectId { get; set; }
    public decimal Amount { get; set; }
    /// <summary>GST contained in Amount.</summary>
    public decimal Gst { get; set; }
    public decimal GstRate { get; set; }
    public bool InterState { get; set; }
    public string Mode { get; set; } = "Bank transfer";
    public DateTime? RefundedOn { get; set; }
}

/// <summary>What the practice uses. Switching one off hides it and stops its calculations; entries already made stay.</summary>
public class Features
{
    public bool Proforma { get; set; } = true;
    public bool CreditNotes { get; set; } = true;
    public bool Appointments { get; set; } = true;
    public bool Letters { get; set; } = true;
    public bool Reminders { get; set; } = true;
    public bool TdsReceivable { get; set; } = true;
    public bool BankReconciliation { get; set; } = true;
    public bool Journal { get; set; } = true;
    public bool TaxPayments { get; set; } = true;
    public bool GstReturns { get; set; } = true;
    public bool EInvoice { get; set; } = true;
    public bool Payroll { get; set; } = true;
    public bool Consultants { get; set; } = true;
    public bool OtherIncome { get; set; } = true;
    public bool Advances { get; set; } = true;
    public bool Assets { get; set; } = true;
    public bool ReverseCharge { get; set; } = true;
    public bool Tds { get; set; } = true;
    public bool Pf { get; set; }
    public bool Esi { get; set; }
    public bool ProfessionalTax { get; set; }

    // Rates and limits, editable as they change. Confirm them with your accountant.
    public decimal PfRate { get; set; } = 12m;
    public decimal EmployerPfRate { get; set; } = 12m;
    public decimal PfCeiling { get; set; } = 15000m;
    public decimal EsiRate { get; set; } = 0.75m;
    public decimal EmployerEsiRate { get; set; } = 3.25m;
    public decimal EsiLimit { get; set; } = 21000m;
    public decimal ProfessionalTaxAmount { get; set; } = 200m;
    public decimal ProfessionalTaxFrom { get; set; } = 25000m;
    public decimal ConsultantTdsRate { get; set; } = 10m;
    public decimal ConsultantTdsAbove { get; set; } = 50000m;
}
