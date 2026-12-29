using ArBS.Core;

var failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
    if (!ok) failures++;
}

Database NewDb(GstMode mode, string siteState = "29")
{
    var db = new Database();
    db.Practice = new Practice { Name = "Studio Demo", Architect = "A. Demo", CoaNumber = "CA/0000/00000", GstMode = mode, Gstin = "29ABCDE1234F1Z5", StateCode = "29" };
    var c = new Client { Name = "Sample Client", Address = "Sample Road" };
    db.Clients.Add(c);
    db.Projects.Add(new Project { ClientId = c.Id, Title = "Residence", SiteStateCode = siteState, Category = "Individual house", FeePercent = 7.5m, CostOfWorks = 1_00_00_000m });
    return db;
}

Invoice Bill(Database db, decimal amount, string? stage = null) => new()
{
    ClientId = db.Clients[0].Id, ProjectId = db.Projects[0].Id, Date = new DateTime(2026, 12, 29),
    Lines = [new InvoiceLine { Description = "Fee", Amount = amount, StageKey = stage }],
};

// GST in the three modes
var reg = NewDb(GstMode.Regular);
var a = Bill(reg, 100000);
Check("regular invoice issues", Billing.Issue(reg, a) is null);
Check("regular intra-state: 9% + 9%", a is { Cgst: 9000, Sgst: 9000, Igst: 0, Total: 118000 });
Check("numbering follows the financial year", a.Number == "ARB/26-27/001");
var b = Bill(reg, 1000);
Billing.Issue(reg, b);
Check("numbers are consecutive", b.Number == "ARB/26-27/002");
var early = Bill(reg, 10);
early.Date = new DateTime(2026, 12, 1);
Check("back-dating past the last invoice is refused", Billing.Issue(reg, early) is not null);
var next = Bill(reg, 10);
next.Date = new DateTime(2025, 4, 1);
Billing.Issue(reg, next);
Check("new financial year restarts at 001", next.Number == "ARB/25-26/001");

var other = NewDb(GstMode.Regular, "27");
var o = Bill(other, 100000);
Billing.Issue(other, o);
Check("site in another state: IGST", o is { Igst: 18000, Cgst: 0, Total: 118000, PlaceOfSupply: "27" });

var comp = NewDb(GstMode.Composition);
var cm = Bill(comp, 100000);
Billing.Issue(comp, cm);
Check("composition charges no tax", cm is { Cgst: 0, Sgst: 0, Total: 100000 });
Check("composition tax is 6% of turnover", Reports.Year(comp, 2026).CompositionTax == 6000);
Check("composition bill says Bill of Supply and carries the declaration",
    Documents.Invoice(comp, cm) is var text && text.Contains("BILL OF SUPPLY") && text.Contains("not eligible to collect tax"));
var compOut = NewDb(GstMode.Composition, "27");
Check("composition cannot bill inter-state", Billing.Issue(compOut, Bill(compOut, 10)) is not null);

var none = NewDb(GstMode.Unregistered);
var n = Bill(none, 100000);
Billing.Issue(none, n);
Check("unregistered charges no tax and shows no GSTIN", n.Total == 100000 && !Documents.Invoice(none, n).Contains("GSTIN"));

var pureDb = NewDb(GstMode.Regular);
var pure = Bill(pureDb, 1000);
pure.Lines.Add(new InvoiceLine { Description = "Statutory fee paid for client", Amount = 500, PureAgent = true });
Billing.Issue(pureDb, pure);
Check("pure agent amount is not taxed", pure is { Taxable: 1000, NonTaxable: 500, Total: 1680 });

// Bill formats and proforma
var fmt = NewDb(GstMode.Regular);
var ti = Bill(fmt, 100.05m); ti.Lines.Add(new InvoiceLine { Description = "Second", Amount = 100.05m });
Billing.Issue(fmt, ti);
var taxText = Documents.Invoice(fmt, ti);
Check("tax invoice has SAC, CGST and SGST columns and reverse charge", taxText.Contains("SAC") && taxText.Contains("CGST 9%") && taxText.Contains("reverse charge"));
var unreg = Documents.Invoice(none, n);
Check("non-GST bill is on the letterhead", unreg.Contains("# Studio Demo") && unreg.Contains("Yours faithfully") && unreg.Contains("HSN/SAC") && unreg.Contains("Type of income: Professional fees") && !unreg.Contains("CGST"));
Check("composition bill has its own format", text.Contains("Details of recipient") && !text.Contains("Yours faithfully") && !text.Contains("CGST"));
none.Practice.Letterhead = LetterheadStyle.PrePrinted;
Check("pre-printed paper leaves space instead of a heading", Documents.Invoice(none, n) is var blank && blank.Contains("@space 40") && !blank.Contains("# Studio Demo"));

var pf = NewDb(GstMode.Regular);
var draft = Bill(pf, 75000, "1");
Check("proforma saves", Billing.IssueProforma(pf, draft) is null && draft.Number == "PI/26-27/001");
Check("proforma is not billed or taxed", pf.Invoices.Count == 0 && Coa.Billed(pf, pf.Projects[0].Id, true) == 0 && Reports.Year(pf, 2026).Billed == 0);
Check("proforma says it is not a tax invoice", Documents.Proforma(pf, draft).Contains("not a tax invoice"));
var (convertError, raised) = Billing.Convert(pf, draft, new DateTime(2026, 12, 29));
Check("proforma converts to an invoice", convertError is null && raised!.Number == "ARB/26-27/001" && raised.Total == 88500);
Check("cannot convert twice", Billing.Convert(pf, draft, new DateTime(2026, 12, 29)).Error is not null);

// Settings changed later must not alter an issued invoice
reg.Practice.GstMode = GstMode.Unregistered;
Check("issued invoice keeps its tax", a is { GstMode: GstMode.Regular, Total: 118000 } && Documents.Invoice(reg, a).Contains("TAX INVOICE"));

// COA stages on a fee of 7,50,000
var db = NewDb(GstMode.Unregistered);
var p = db.Projects[0];
Stage S(string key) => Coa.Stages.Single(s => s.Key == key);
Check("fee is 7.5% of cost", p.TotalFee == 750000);
Check("retainer is the higher of 20,000 and 5%", Coa.Due(db, p, S("R")) == 37500 && Coa.Retainer(100000) == 20000);
void Stage(string key) => Billing.Issue(db, Bill(db, Coa.Due(db, p, S(key)), key));
Stage("R");
Check("stage 1 is 10%, retainer held back", Coa.Due(db, p, S("1")) == 75000);
Stage("1");
Check("stage 2 is 20% less stage 1", Coa.Due(db, p, S("2")) == 75000);
Stage("2");
Check("a skipped stage is included in the next", Coa.Due(db, p, S("4")) == 750000 * 0.45m - 150000);
Stage("6b-VC");
Check("last stage sets off the retainer", Coa.Due(db, p, S("7")) == 750000 - 37500 - 675000);
Stage("7");
Check("all stages add up to the fee", Coa.Billed(db, p.Id, true) == 750000);
var lastInvoice = db.Invoices[^1];
Billing.Cancel(db, lastInvoice);
Check("cancelling frees the stage", Coa.Due(db, p, S("7")) == 37500 && !Coa.IsBilled(db, p.Id, "7"));
var reissue = Bill(db, 37500, "7");
Billing.Issue(db, reissue);
Check("cancelled number is not reused", reissue.Number != lastInvoice.Number);

// Receipts
var first = db.Invoices[0];
db.Receipts.Add(new Receipt { InvoiceId = first.Id, Amount = first.Total - 3750, Tds = 3750 });
Check("receipt plus TDS settles the invoice", Billing.Outstanding(db, first) == 0);
Check("cannot cancel a paid invoice", Billing.Cancel(db, first) is not null);

// Words and formatting
Check("words", Money.InWords(1234567.50m) == "Rupees Twelve Lakh Thirty Four Thousand Five Hundred Sixty Seven and Fifty Paise Only");
Check("crores", Money.InWords(10000000) == "Rupees One Crore Only");
Check("Indian grouping", Money.Format(1234567) == "12,34,567.00");

// Documents
var agreement = Documents.Agreement(db, p, DateTime.Today);
Check("agreement has fee and stages", agreement.Contains("7,50,000.00") && agreement.Contains("Stage 6b: Virtual completion"));
foreach (var kind in Documents.LetterKinds)
    Check("letter template: " + kind, Documents.Draft(db, kind, db.Clients[0], p).Body.Length > 0);

// Bank statement: a generated PDF with headings, a wrapped narration and an opening balance
string Pdf(bool newestFirst)
{
    var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
    var font = builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
    var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
    void At(double x, double y, string s) => page.AddText(s, 9, new UglyToad.PdfPig.Core.PdfPoint(x, y), font);
    void Header() { At(40, 760, "Date"); At(110, 760, "Narration"); At(300, 760, "Withdrawal"); At(380, 760, "Deposit"); At(470, 760, "Balance"); }
    Header();
    At(110, 745, "Opening Balance"); At(470, 745, "10,000.00");
    var rows = new[] { ("01/12/2026", "NEFT SAMPLE CLIENT", "", "82,500.00", "92,500.00"), ("03/12/2026", "UPI SAMPLE PRINTS", "1,180.00", "", "91,320.00"), ("05/12/2026", "ATM CASH", "2,000.00", "", "89,320.00") };
    var y = 725.0;
    foreach (var (date, what, dr, cr, bal) in newestFirst ? rows.Reverse().ToArray() : rows)
    {
        At(40, y, date); At(110, y, what); if (dr.Length > 0) At(300, y, dr); if (cr.Length > 0) At(380, y, cr); At(470, y, bal);
        At(110, y - 11, "REF SAMPLE");
        y -= 40;
    }
    var file = Path.Combine(Path.GetTempPath(), "arbs-stmt-" + Guid.NewGuid().ToString("N") + ".pdf");
    File.WriteAllBytes(file, builder.Build());
    return file;
}
foreach (var newest in new[] { false, true })
{
    var file = Pdf(newest);
    var lines = Statement.Read(file);
    File.Delete(file);
    var order = newest ? "newest first" : "oldest first";
    Check($"statement {order}: three lines with directions proved by balance",
        lines.Count == 3 && lines.All(l => l.Checked) && lines.Count(l => l.Credit) == 1 && lines.Sum(l => l.Amount) == 85680);
    Check($"statement {order}: wrapped narration is joined", lines.All(l => l.Narration.EndsWith("REF SAMPLE")));
}
// Narration wrapped above the date row, and Credit printed before Debit
List<PdfWord> Words(params (string Text, double Left, double Y)[] items) => items.Select(i => new PdfWord(i.Text, i.Left, i.Left + 30, i.Y, 1)).ToList();
var above = Statement.Parse(Words(("Date", 20, 690), ("Credit", 400, 690), ("Debit", 470, 690), ("Balance", 540, 690),
    ("FIRST/ONE", 60, 670), ("01-12-26", 20, 667), ("-", 400, 667), ("100.00", 470, 667), ("900.00", 560, 667),
    ("SECOND/TWO", 60, 652), ("02-12-26", 20, 649), ("50.00", 400, 649), ("-", 470, 649), ("950.00", 560, 649)));
Check("narration above the date row stays with its own line", above is [{ Narration: "FIRST/ONE", Credit: false }, { Narration: "SECOND/TWO", Credit: true }]);

var totals = Statement.Parse(Words(("Date", 20, 690), ("Withdrawal", 300, 690), ("Deposit", 400, 690), ("Balance", 540, 690),
    ("01-12-2026", 20, 667), ("100.00", 400, 667), ("1,100.00", 540, 667),
    ("Total", 200, 640), ("Debits:", 240, 640), ("0.00", 300, 640), ("Opening", 400, 640), ("Balance:", 440, 640), ("1,000.00", 540, 640), ("Cr", 580, 640)));
Check("an opening balance printed after the entries proves them", totals is [{ Checked: true, Credit: true }]);

var noBalance = Statement.Parse([new("12-12-2026", 0, 50, 700, 1), new("FEE", 60, 80, 700, 1), new("500.00", 300, 340, 700, 1), new("Cr", 345, 355, 700, 1)]);
Check("Cr marker gives direction when there is no balance", noBalance is [{ Credit: true, Checked: false, Amount: 500 }]);

var bank = NewDb(GstMode.Regular);
var billed = Bill(bank, 75000); billed.Date = new DateTime(2026, 11, 1); Billing.Issue(bank, billed);
bank.Expenses.Add(new Expense { Date = new DateTime(2026, 12, 2), Amount = 1180, Vendor = "Prints" });
var stmt = new List<BankLine> { new() { Date = new DateTime(2026, 12, 1), Amount = 81000, Credit = true, Balance = 91000 }, new() { Date = new DateTime(2026, 12, 3), Amount = 1180, Balance = 89820 } };
Check("import adds lines", Reconcile.Add(bank, stmt, "Sample") == 2);
Check("importing again adds nothing", Reconcile.Add(bank, stmt.Select(l => new BankLine { Date = l.Date, Amount = l.Amount, Credit = l.Credit, Balance = l.Balance }), "Sample") == 0);
Check("credit short by 10% TDS suggests the invoice", Reconcile.InvoiceSuggestions(bank, bank.BankLines[0]) is [{ Tds: 7500 }]);
Check("exact expense auto matches", Reconcile.AutoMatch(bank) == 1 && Reconcile.IsSettled(bank, bank.BankLines[1]));
bank.Expenses.Clear();
Check("deleting the entry reopens the line", !Reconcile.IsSettled(bank, bank.BankLines[1]));
Check("report lists open items", Reconcile.Report(bank, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31)).Contains("Open: 2."));

// Lump sum with an own payment schedule
var ls = NewDb(GstMode.Unregistered);
var lp = ls.Projects[0];
lp.LumpSumFee = 300000;
var (plan, planError) = Schedule.Parse("Advance = 50,000\nDrawings = 50%\nCompletion = 100000", 300000, true, []);
Check("schedule mixes amounts and percentages", planError is null && plan.Count == 3);
Check("schedule must add up to the fee", Schedule.Parse("Advance = 10%", 300000, true, []).Error is not null);
Check("rupee amounts need a lump sum", Schedule.Parse("All = 300000", 300000, false, []).Error is not null);
lp.Schedule = plan;
Stage Part(int i) => Coa.StagesFor(lp)[i];
void Raise(int i) => Billing.Issue(ls, Bill(ls, Coa.Due(ls, lp, Part(i)), Part(i).Key));
Check("first instalment is the advance", Coa.Due(ls, lp, Part(0)) == 50000);
Raise(0);
Check("second is half the fee", Coa.Due(ls, lp, Part(1)) == 150000);
Raise(1);
var sheet = Documents.PaymentSchedule(ls, lp);
Check("schedule shows invoices raised and what is left", sheet.Contains("ARB/26-27/001") && sheet.Contains("ARB/26-27/002") && sheet.Contains("To be raised") && sheet.Contains("yet to be invoiced: ₹1,00,000.00"));
Raise(2);
Check("instalments add up to the lump sum", Coa.Billed(ls, lp.Id, true) == 300000);
Check("unchanged names keep their keys", Schedule.Parse(Schedule.Text(plan), 300000, true, plan).List.Select(m => m.Key).SequenceEqual(plan.Select(m => m.Key)));
Check("agreement and proposal use the own schedule", Documents.Agreement(ls, lp, DateTime.Today).Contains("Drawings") && !Documents.Agreement(ls, lp, DateTime.Today).Contains("Retainer on appointment") && Documents.Draft(ls, "Fee proposal", ls.Clients[0], lp).Body.Contains("Advance: ₹50,000.00"));

// Other income: rent, commission, interest
var inc = NewDb(GstMode.Regular);
var tenant = new Client { Name = "Sample Tenant Ltd", Gstin = "29AAAAA0000A1Z5", Address = "Sample Street" };
var family = new Client { Name = "Sample Family" };
inc.Clients.AddRange([tenant, family]);
IncomeSource Src(IncomeKind kind, Client c, decimal amount) { var x = new IncomeSource { Kind = kind, Name = kind.ToString(), ClientId = c.Id, Amount = amount, Sac = Income.DefaultSac(kind), TdsPercent = Income.DefaultTds(kind), StateCode = "29" }; inc.Sources.Add(x); return x; }
var house = Src(IncomeKind.ResidentialRent, family, 20000);
var officialHouse = Src(IncomeKind.ResidentialRent, tenant, 30000);
var shop = Src(IncomeKind.CommercialRent, tenant, 100000);
Check("house rent to a family is exempt, to a registered tenant reverse charge", Income.SupplyOf(inc, house) == Supply.Exempt && Income.SupplyOf(inc, officialHouse) == Supply.ReverseCharge);
var when = new DateTime(2026, 12, 5);
var (_, shopBill) = Income.Bill(inc, shop, when, 100000, "Rent");
Check("registered landlord charges GST on commercial rent", shopBill is { Total: 118000, Sac: "997212", RcmTax: 0 });
var (_, rcmBill) = Income.Bill(inc, officialHouse, when, 30000, "Rent");
Check("reverse charge bill collects no tax and states it", rcmBill is { Total: 30000, RcmTax: 5400, Cgst: 0 } && Documents.Invoice(inc, rcmBill).Contains("reverse charge: Yes"));
var (_, exemptBill) = Income.Bill(inc, house, when, 20000, "Rent");
Check("exempt rent is a bill of supply without the composition line", exemptBill is { Total: 20000 } && Documents.Invoice(inc, exemptBill) is var ex && ex.Contains("BILL OF SUPPLY") && !ex.Contains("Composition"));
inc.Practice.GstMode = GstMode.Unregistered;
Check("unregistered landlord, registered tenant: reverse charge on commercial rent", Income.SupplyOf(inc, shop) == Supply.ReverseCharge);
inc.Practice.GstMode = GstMode.Regular;
var fd = Src(IncomeKind.Interest, family, 10000);
var (value, deducted) = Tds.FromNet(9000, 10);
Check("TDS worked back from the bank amount", value == 10000 && deducted == 1000 && Tds.FromNet(99000, 1) == (100000m, 1000m));
Income.Record(inc, fd, when, value, deducted, "Bank transfer", "");
var credit = new BankLine { Date = when, Amount = 9000, Credit = true };
inc.BankLines.Add(credit);
Check("recorded income is matched in the bank", Reconcile.AutoMatch(inc) == 1 && credit.Match == BankMatch.Income);
var paidLess = new BankLine { Date = when, Amount = 117000, Credit = true };
Check("1% TDS explains a short payment", Reconcile.InvoiceSuggestions(inc, paidLess) is [{ Tds: 1000 }] && Reconcile.InvoiceSuggestions(inc, paidLess, 10).Count == 0);
Check("chosen rate offers a part payment", Reconcile.PartPayments(inc, new BankLine { Date = when, Amount = 50000, Credit = true }, 10) is [{ Tds: 4630 }]);
var statement = Income.Statement(inc, 2026);
Check("income statement covers each source with SAC", statement.Contains("Commercial rent") && statement.Contains("Residential house rent") && statement.Contains("Interest") && statement.Contains("997113"));
Check("year figures include income without a bill", Reports.Year(inc, 2026) is { OtherIncome: 160000, Tds: 1000, Received: 9000 });

// TDS receivable against 26AS
var td = NewDb(GstMode.Unregistered);
var tdInv = Bill(td, 100000); tdInv.Date = new DateTime(2026, 4, 5); Billing.Issue(td, tdInv);
td.Receipts.Add(new Receipt { InvoiceId = tdInv.Id, Date = new DateTime(2026, 5, 1), Amount = 45000, Tds = 5000 });
td.Receipts.Add(new Receipt { InvoiceId = tdInv.Id, Date = new DateTime(2027, 1, 10), Amount = 45000, Tds = 5000 });
var party = TdsReport.Parties(td, 2026).Single();
Check("TDS is grouped party-wise by quarter", party is { Q1: 5000, Q4: 5000, Books: 10000, Status: "Not checked" });
TdsReport.SetStatement(td, party.PartyKey, 2026, 5000);
Check("less in 26AS shows as short", TdsReport.Parties(td, 2026).Single() is { Difference: -5000, Status: "Short in 26AS" });
TdsReport.SetStatement(td, party.PartyKey, 2026, 10000);
Check("equal figure matches", TdsReport.Parties(td, 2026).Single().Status == "Matched");
Check("TDS report names the party and nature", TdsReport.Report(td, 2026) is var tr && tr.Contains("Sample Client") && tr.Contains("194J"));

// GST rules
var far = NewDb(GstMode.Composition, "27");
var letFar = Bill(far, 1000); letFar.Supply = Supply.Exempt;
Check("composition cannot make any inter-state supply", Billing.Issue(far, letFar) is not null);
Check("10 lakh limit only in four States", GstRules.RegistrationLimit("14") == 1000000 && GstRules.RegistrationLimit("05") == 2000000);
var copies = Documents.Invoice(fmt, ti);
Check("tax invoice has original and duplicate", copies.Contains("Original for recipient") && copies.Contains("Duplicate for supplier"));
Check("rules page follows the GST status", GstRules.Summary(far, new DateTime(2026, 12, 29)).Contains("30 June") && GstRules.Summary(fmt, new DateTime(2026, 12, 29)).Contains("998321"));

// Bills as CSV
var bk = NewDb(GstMode.Regular);
var b1 = Bill(bk, 1000); b1.Lines.Add(new InvoiceLine { Description = "Has, comma and \"quote\"\nnew line", Amount = 500 });
Billing.Issue(bk, b1);
bk.Receipts.Add(new Receipt { InvoiceId = b1.Id, Date = b1.Date, Amount = 1620, Tds = 150 });
var csvFile = Path.Combine(Path.GetTempPath(), "arbs-bills-" + Guid.NewGuid().ToString("N") + ".csv");
Store.WriteCsv(csvFile, Bills.Export(bk));
var csvText = File.ReadAllText(csvFile);
File.Delete(csvFile);
var fresh = NewDb(GstMode.Regular);
var read = Bills.Read(fresh, csvText);
Check("exported bills import without errors", read.Errors.Count == 0 && read.Invoices.Count == 1);
Bills.Apply(fresh, read);
var back = fresh.Invoices.Single();
Check("round trip keeps number, lines, tax and payment", back.Number == b1.Number && back.Lines.Count == 2 && back.Total == b1.Total && back.Cgst == b1.Cgst && back.Lines[1].Description == b1.Lines[1].Description && Billing.Outstanding(fresh, back) == 0);
Check("importing again skips", Bills.Read(fresh, csvText) is { Invoices.Count: 0, Skipped.Count: 1 });
Check("a wrong total rejects the file", Bills.Read(fresh, "Number,Date,Client,Description,Amount,Total\nX1,01-04-2026,A,Fee,100,500\n").Errors.Count == 1 && fresh.Clients.All(c => c.Name != "A"));
var template = string.Join("\n", Bills.Template().Select(r => string.Join(",", r)));
Check("the blank template imports", Bills.Read(NewDb(GstMode.Unregistered), template) is { Errors.Count: 0, Invoices.Count: 1, Receipts.Count: 1, NewClients.Count: 1 });

// Account statement as CSV
var sheet1 = Statement.ReadCsv("Account,000\n\nTxn Date,Value Date,Narration,Withdrawal Amt,Deposit Amt,Closing Balance\n05-12-2026,05-12-2026,UPI/SHOP,\"1,000.00\",,\"9,000.00\"\n01-12-2026,01-12-2026,NEFT IN,,\"10,000.00\",\"10,000.00\"\n");
Check("CSV with two columns, newest first", sheet1 is [{ Credit: true, Amount: 10000 }, { Credit: false, Amount: 1000, Checked: true }]);
var sheet2 = Statement.ReadCsv("Date,Description,Amount,Dr/Cr,Balance\n01 Dec 2026,A,500.00,CR,500.00\n02 Dec 2026,B,200.00,DR,300.00\n");
Check("CSV with amount and Cr/Dr", sheet2 is [{ Credit: true }, { Credit: false, Checked: true }]);
var refusedCsv = false; try { Statement.ReadCsv("a,b\n1,2\n"); } catch (FormatException) { refusedCsv = true; }
Check("CSV without headings is refused", refusedCsv);

// Lock and two-step
var rfc = Totp.Base32(System.Text.Encoding.ASCII.GetBytes("12345678901234567890"));
Check("authenticator codes match the RFC 6238 test values", Totp.Code(rfc, 59 / 30) == "287082" && Totp.Code(rfc, 1111111109 / 30) == "081804" && Totp.Code(rfc, 2000000000L / 30) == "279037");
var sec = new SecuritySettings();
var nowUtc = DateTimeOffset.UtcNow;
var codes = Totp.Enable(sec, rfc, 0);
var current = Totp.Code(rfc, Totp.Step(nowUtc));
Check("a code works once", Totp.Verify(sec, current, nowUtc) && !Totp.Verify(sec, current, nowUtc));
Check("a recovery code works once", Totp.Verify(sec, codes[0].ToLower(), nowUtc) && !Totp.Verify(sec, codes[0], nowUtc));
Check("an old code is refused", !Totp.Verify(sec, Totp.Code(rfc, Totp.Step(nowUtc) - 10), nowUtc));

var lockDir = Path.Combine(Path.GetTempPath(), "arbs-lock-" + Guid.NewGuid().ToString("N"));
var locked = new Store(lockDir);
locked.Db.Clients.Add(new Client { Name = "VisibleName" });
locked.Save(); locked.Save();
locked.SetPassword("correct horse battery");
string All() => string.Concat(Directory.GetFiles(lockDir, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
Check("locking leaves no readable copy, backups included", !All().Contains("VisibleName") && Store.IsLocked(lockDir));
var wrongRefused = false; try { _ = new Store(lockDir, "wrong password"); } catch (System.Security.Cryptography.CryptographicException) { wrongRefused = true; }
var noneRefused = false; try { _ = new Store(lockDir); } catch (System.Security.Cryptography.CryptographicException) { noneRefused = true; }
Check("wrong or missing password is refused", wrongRefused && noneRefused);
var again = new Store(lockDir, "correct horse battery");
Check("right password opens it", again.Db.Clients.Single().Name == "VisibleName" && again.CheckPassword("correct horse battery") && !again.CheckPassword("x"));
again.SetPassword("another long password");
var backup = Directory.GetFiles(Path.Combine(lockDir, "backups")).Single();
Check("changing the password re-locks backups", Vault.Open(File.ReadAllText(backup), "another long password").Text.Contains("VisibleName"));
again.SetPassword(null);
Check("removing the password restores plain files", !Store.IsLocked(lockDir) && File.ReadAllText(backup).Contains("VisibleName"));
Directory.Delete(lockDir, true);

// Due dates
var rd = NewDb(GstMode.Regular);
var today = new DateTime(2026, 12, 29);
var dues = Reminders.Due(rd, today);
Check("monthly GST returns fall due", dues.Any(i => i.Title == "GSTR-1 for December 2026" && i.Date == new DateTime(2027, 1, 11)) && dues.Any(i => i.Date == new DateTime(2027, 1, 20)));
Check("overdue advance tax shows", dues.Any(i => i.Date == new DateTime(2026, 12, 15) && i.When(today) == "14 days overdue"));
rd.DoneReminders.Add(dues.First(i => i.Date == new DateTime(2026, 12, 15)).Key!);
Check("marked done goes away", Reminders.Due(rd, today).All(i => i.Date != new DateTime(2026, 12, 15)));
rd.Reminding.Quarterly = true;
dues = Reminders.Due(rd, today);
Check("quarterly filer in Karnataka gets 13th and 22nd", dues.Any(i => i.Date == new DateTime(2027, 1, 13)) && dues.Any(i => i.Date == new DateTime(2027, 1, 22)));
var cd = NewDb(GstMode.Composition);
Check("composition gets CMP-08 on the 18th", Reminders.Due(cd, today).Any(i => i.Title == "CMP-08 and tax for Oct to Dec 2026" && i.Date == new DateTime(2027, 1, 18)));
Check("GSTR-4 on 30 June", Reminders.Due(cd, new DateTime(2027, 6, 20)).Any(i => i.Title.StartsWith("GSTR-4 for 2026-27")));
cd.Reminders.Add(new Reminder { Title = "Rent", Date = new DateTime(2026, 1, 31), Repeat = Repeat.Monthly });
Check("monthly reminder keeps to the month end", Reminders.Due(cd, today).Any(i => i.Title == "Rent" && i.Date == new DateTime(2026, 12, 31)));
var od = Bill(cd, 1000); od.Date = new DateTime(2026, 12, 1); Billing.Issue(cd, od);
Check("unpaid bill is due after the credit days", Reminders.Due(cd, today).Any(i => i.Kind == "Payment" && i.Date == new DateTime(2026, 12, 16)));

// Filing reports
var fr = NewDb(GstMode.Regular);
var fi = Bill(fr, 1000); fi.Date = new DateTime(2026, 11, 10); Billing.Issue(fr, fi);
var nov = Filing.Report(fr, Period.Month(new DateTime(2026, 11, 1)));
Check("month report has the bill and tax", nov.Contains(fi.Number) && nov.Contains("GSTR-3B") && nov.Contains("| 3.1(a) Taxable supplies | 1,000.00 | 0.00 | 90.00 | 90.00 |"));
Check("other months leave it out", !Filing.Report(fr, Period.Month(new DateTime(2026, 10, 1))).Contains(fi.Number));
Check("quarter and year periods", Period.Quarter(2026, 3).Has(new DateTime(2026, 12, 31)) && Period.Quarter(2026, 4).From == new DateTime(2027, 1, 1) && Period.Year(2026).Has(new DateTime(2027, 3, 31)));
var fc = NewDb(GstMode.Composition); var fci = Bill(fc, 1000); Billing.Issue(fc, fci);
Check("composition report works out 6%", Filing.Report(fc, Period.Year(Billing.FinancialYear(fci.Date))).Contains("Total to pay: " + Money.Rs(60)));

// Bank accounts and QR
var ba = NewDb(GstMode.Unregistered);
ba.BankAccounts.Add(new BankAccount { Id = "a", Label = "First", Number = "111", UpiId = "demo@bank" });
ba.BankAccounts.Add(new BankAccount { Id = "b", Label = "Second", Number = "222" });
var bi = Bill(ba, 1000); Billing.Issue(ba, bi);
var txt = Documents.Invoice(ba, bi);
Check("bill shows the default account and QR", txt.Contains("Account no: 111") && txt.Contains("@qr 24 upi://pay?pa=demo@bank") && txt.Contains("am=1000.00"));
ba.Practice.DefaultBankAccountId = "b";
Check("a new default does not change an old bill", Documents.Invoice(ba, bi).Contains("Account no: 111"));
bi.BankAccountId = "b";
Check("another account can be chosen, without UPI no QR", Documents.Invoice(ba, bi) is var t2 && t2.Contains("Account no: 222") && !t2.Contains("@qr"));
bi.BankAccountId = BankAccounts.None;
Check("bank details can be left off", !Documents.Invoice(ba, bi).Contains("Payment details"));
var old = new Database(); old.Practice.BankDetails = "Old bank"; old.Practice.Upi = "a@b"; BankAccounts.Migrate(old);
Check("earlier bank details become an account", old.BankAccounts.Single() is { Details: "Old bank", UpiId: "a@b" } && old.Practice.BankDetails == "");
var hello = new byte[] { 32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17 };
Check("Reed-Solomon matches the published example", Qr.Ecc(hello, 10).SequenceEqual(new byte[] { 196, 35, 39, 119, 235, 215, 231, 226, 93, 23 }));
Check("QR format words match the standard table", Qr.FormatBits(0) == 0x5412 && Qr.FormatBits(5) == 0x40CE);
foreach (var sample in new[] { "hi", "upi://pay?pa=demo@bank&pn=Studio%20Demo&am=97350.00&cu=INR&tn=ARB%2F26-27%2F001", new string('x', 300) })
    Check($"QR of {sample.Length} characters reads back", QrReader.Read(Qr.Encode(sample)) == sample);

var dir = Path.Combine(Path.GetTempPath(), "arbs-test-" + Guid.NewGuid().ToString("N"));
var store = new Store(dir);
store.Db.Clients.Add(new Client { Name = "Saved" });
store.Save();
store.Save();
Check("data survives a reload", new Store(dir).Db.Clients.Single().Name == "Saved");
Check("daily backup is written", Directory.GetFiles(Path.Combine(dir, "backups")).Length == 1);
File.WriteAllText(store.FilePath, "{ broken");
var refused = false;
try { _ = new Store(dir); } catch (System.Text.Json.JsonException) { refused = true; }
Check("damaged file is refused, not replaced", refused && File.ReadAllText(store.FilePath) == "{ broken");
var csv = Path.Combine(dir, "x.csv");
Store.WriteCsv(csv, [["=1+1", "-5"]]);
Check("CSV neutralises formulas but keeps numbers", File.ReadAllText(csv).Trim().EndsWith("\"'=1+1\",\"-5\""));
Directory.Delete(dir, true);

// Sample data for looking at the screens: dotnet run -- --demo <folder>
if (args is ["--demo", var folder])
{
    var demo = NewDb(GstMode.Regular);
    demo.Practice.Address = "12 Sample Road, Hosapete, Karnataka";
    demo.Practice.BankDetails = "Sample Bank, A/c 000000000000, IFSC XXXX0000000";
    demo.Clients[0].Address = "45 Example Street, Hosapete";
    demo.Projects[0].SiteAddress = "Plot 7, Example Layout, Hosapete";
    var pr = demo.Projects[0];
    var due = Coa.Due(demo, pr, S("1"));
    var inv = Bill(demo, due, "1");
    inv.Lines[0].Description = "Professional fee, Residence. " + S("1").Name;
    inv.Lines.Add(new InvoiceLine { Description = "Documentation and communication charges @ 10%", Amount = due / 10 });
    inv.Date = DateTime.Today;
    Billing.Issue(demo, inv);
    demo.Expenses.Add(new Expense { Category = "Printing and plotting", Vendor = "Sample Prints", Amount = 1180, GstPaid = 180 });
    demo.Appointments.Add(new Appointment { ClientId = demo.Clients[0].Id, Purpose = "Concept design review", When = DateTime.Today.AddDays(2).AddHours(11) });
    var letter = new Letter { Kind = "Fee proposal", ClientId = demo.Clients[0].Id, ProjectId = pr.Id };
    (letter.Subject, letter.Body) = Documents.Draft(demo, letter.Kind, demo.Clients[0], pr);
    demo.Letters.Add(letter);
    var s = new Store(folder);
    s.Db.Practice = demo.Practice;
    s.Db.Clients.AddRange(demo.Clients);
    s.Db.Projects.AddRange(demo.Projects);
    s.Db.Invoices.AddRange(demo.Invoices);
    s.Db.Expenses.AddRange(demo.Expenses);
    s.Db.Appointments.AddRange(demo.Appointments);
    s.Db.Letters.AddRange(demo.Letters);
    s.Save();
    Console.WriteLine("Demo data written.");
}

failures += Extreme.Run();
failures += Sweep.Run();
Console.WriteLine(failures == 0 ? "All tests passed." : $"{failures} test(s) failed.");
return failures == 0 ? 0 : 1;
