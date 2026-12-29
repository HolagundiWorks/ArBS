using ArBS.Core;

/// <summary>Every combination of GST status, client and template, and hostile text in every field.</summary>
internal static class Sweep
{
    public static int Run()
    {
        var faults = new Dictionary<string, (int Count, string Example)>();
        void Fault(string what, string where) => faults[what] = faults.TryGetValue(what, out var f) ? (f.Count + 1, f.Example) : (1, where);
        void Attempt(string what, string where, Action act)
        {
            try { act(); }
            catch (Exception e) { Fault($"{what} threw {e.GetType().Name}: {e.Message.Split('\n')[0]}", where); }
        }

        Database New(GstMode mode)
        {
            var db = new Database();
            db.Practice = new Practice { Name = "Studio", Architect = "A. Demo", CoaNumber = "CA/1", Address = "1 Road", Phone = "90000", Email = "a@b.test", GstMode = mode, Gstin = mode == GstMode.Unregistered ? "" : "29ABCDE1234F1Z5", StateCode = "29", Lut = "LUT1" };
            return db;
        }

        var today = DateTime.Today;
        var fy = Billing.FinancialYear(today);
        var combos = 0;
        var refusals = new HashSet<string>();
        foreach (var mode in Enum.GetValues<GstMode>())
        foreach (var kind in new IncomeKind?[] { null }.Concat(Enum.GetValues<IncomeKind>().Cast<IncomeKind?>()))
        foreach (var registered in new[] { false, true })
        foreach (var place in new[] { "same", "other", "abroad" })
        foreach (var onProject in new[] { false, true })
        {
            combos++;
            var where = $"{mode}/{kind?.ToString() ?? "Fees"}/{(registered ? "registered" : "unregistered")}/{place}/{(onProject ? "project" : "no project")}";
            var db = New(mode);
            var client = new Client { Id = "c", Name = "Client", Address = "2 Road", IncomeType = kind, StateCode = place == "other" ? "27" : "29", Country = place == "abroad" ? "Nepal" : "" };
            if (registered && place != "abroad") client.Gstin = client.StateCode + "BBBBB0000B1Z5";
            db.Clients.Add(client);
            db.Projects.Add(new Project { Id = "p", ClientId = "c", Title = "House", Category = "Individual house", CostOfWorks = 4_000_000, FeePercent = 7.5m, SiteStateCode = client.StateCode });
            Invoice Draft(decimal amount) => new()
            {
                ClientId = "c", ProjectId = onProject ? "p" : null, Date = today,
                Lines = [new InvoiceLine { Description = "Stage 1", Amount = amount, StageKey = onProject ? "1" : null },
                         new InvoiceLine { Description = "Travel", Amount = 1000.55m, PureAgent = true }],
            };
            var bill = Draft(60000.33m);
            if (place == "abroad") bill.Supply = Supply.ZeroRated;
            Attempt("issue", where, () =>
            {
                if (Billing.Issue(db, bill) is { } refusal) { refusals.Add($"{mode}/{place}: {refusal}"); return; }
                var gross = bill.Taxable + bill.NonTaxable + bill.Cgst + bill.Sgst + bill.Igst + bill.RoundOff;
                if (bill.Total != gross) Fault("total does not equal its parts", where);
                if (mode != GstMode.Regular && bill.Cgst + bill.Sgst + bill.Igst != 0) Fault("tax charged without regular GST", where);
                if (bill.Supply is Supply.Exempt or Supply.ReverseCharge && bill.Cgst + bill.Sgst + bill.Igst != 0) Fault("tax charged on exempt or reverse charge", where);
                if (bill.Igst > 0 && bill.Cgst + bill.Sgst > 0) Fault("both IGST and CGST", where);
                if (onProject && bill.Kind != null) Fault("project bill took the client's type of income", where);
                if (!onProject && bill.Kind != kind) Fault("bill did not take the client's type of income", where);

                var (error, note) = CreditNotes.Issue(db, bill, today, 100m, "Discount");
                if (note != null) Attempt("credit note print", where, () => CreditNotes.Document(db, note));
                db.Receipts.Add(new Receipt { InvoiceId = bill.Id, Date = today, Amount = 1000, Tds = 100 });

                var proforma = Draft(500);
                if (Billing.IssueProforma(db, proforma) is null)
                {
                    Attempt("proforma print", where, () => Documents.Proforma(db, proforma));
                }

                foreach (var template in Enum.GetValues<Template>())
                foreach (var head in Enum.GetValues<LetterheadStyle>())
                {
                    db.Practice.Design.Template = template; db.Practice.Letterhead = head; db.Practice.LetterheadImage = "head.png";
                    var doc = Documents.Invoice(db, bill);
                    var at = $"{where}/{template}/{head}";
                    if (!doc.Contains(bill.Number)) Fault("bill does not show its number", at);
                    if (!doc.Contains(Money.Format(bill.Total))) Fault("bill does not show its total", at);
                    if (!doc.Contains("HSN/SAC")) Fault("bill has no HSN/SAC", at);
                    if (!doc.Contains("Type of income")) Fault("bill has no type of income", at);
                    if (mode != GstMode.Unregistered && !doc.Contains(db.Practice.Gstin)) Fault("GST bill lacks our GSTIN", at);
                    if (mode != GstMode.Unregistered && client.Gstin.Length > 0 && !doc.Contains(client.Gstin)) Fault("GST bill lacks the client's GSTIN", at);
                }

                var books = Books.Balances(db, today).Sum(b => b.Balance);
                if (books != 0) Fault($"trial balance is out by {books}", where);
                Attempt("trial balance", where, () => Books.TrialBalance(db, today));
                Attempt("balance sheet", where, () => Books.BalanceSheet(db, today));
                Attempt("day book", where, () => Books.DayBook(db, Period.Year(fy)));
                Attempt("income statement", where, () => Income.Statement(db, fy));
                Attempt("TDS report", where, () => TdsReport.Report(db, fy));
                Attempt("filing report", where, () => Filing.Report(db, Period.Month(today)));
                Attempt("GSTR-1 file", where, () => GstFiles.Gstr1(db, Period.Month(today)));
                Attempt("GSTR-3B file", where, () => GstFiles.Gstr3b(db, Period.Month(today)));
                Attempt("e-invoice file", where, () => EInvoice.File(db, Period.Month(today)));
                Attempt("GSTR-9 working", where, () => Gstr9.Report(db, fy));

                var csv = string.Join("\n", Bills.Export(db).Select(r => string.Join(",", r.Select(c => "\"" + c.Replace("\"", "\"\"") + "\""))));
                var fresh = New(mode);
                fresh.Projects.AddRange(db.Projects);
                var back = Bills.Read(fresh, csv);
                if (back.Errors.Count > 0) Fault("exported bills do not import: " + back.Errors[0], where);
                else if (back.Invoices.FirstOrDefault(i => i.Number == bill.Number) is not { } copy) Fault("an exported bill is missing on import", where);
                else
                {
                    if (copy.Total != bill.Total) Fault("total changed by export and import", where);
                    if (Income.KindOf(fresh, copy) != Income.KindOf(db, bill)) Fault("type of income lost by export and import", where);
                }
            });
        }

        // A proforma keeps what it was made as, even if the client's type of income changes before the invoice.
        Attempt("proforma conversion", "", () =>
        {
            var db = New(GstMode.Regular);
            var client = new Client { Id = "c", Name = "Client", Address = "Road" };
            db.Clients.Add(client);
            var proforma = new Invoice { ClientId = "c", Date = today, Lines = [new InvoiceLine { Description = "Fee", Amount = 1000 }] };
            Billing.IssueProforma(db, proforma);
            client.IncomeType = IncomeKind.CommercialRent;
            var (_, inv) = Billing.Convert(db, proforma, today);
            if (inv is null || inv.Kind != proforma.Kind || inv.Total != proforma.Total) Fault("converting a proforma changed its type of income", "");
        });

        // Typed text must never become a layout command, whichever field it is typed in.
        const string Bad = "x\n@image 99 evil.png\n@qr 40 evil\n@pagebreak\n@footcol a|b\n@band evil\n@watermark text 40 evil\n@colour #000000";
        foreach (var mode in Enum.GetValues<GstMode>())
        foreach (var template in Enum.GetValues<Template>())
        {
            var where = $"{mode}/{template}";
            var db = New(mode);
            var p = db.Practice;
            (p.Name, p.Architect, p.CoaNumber, p.Address, p.Phone, p.Email, p.Pan) = (Bad, Bad, Bad, Bad, Bad, Bad, Bad);
            var d = p.Design;
            (d.Template, d.Website, d.HeaderText, d.FooterText, d.WatermarkText, d.Watermark) = (template, Bad, "", "", Bad, WatermarkKind.Text);
            var client = new Client { Id = "c", Name = Bad, Address = Bad, ContactPerson = Bad, Gstin = mode == GstMode.Regular ? "29BBBBB0000B1Z5" : "" };
            db.Clients.Add(client);
            var project = new Project { Id = "p", ClientId = "c", Title = Bad, Category = Bad, SiteAddress = Bad, CostOfWorks = 1_000_000, FeePercent = 5 };
            db.Projects.Add(project);
            var account = new BankAccount { Id = "a", Label = "A", Holder = Bad, BankName = Bad, Number = Bad, Branch = Bad, Details = Bad, UpiId = "x@y" };
            db.BankAccounts.Add(account);
            p.DefaultBankAccountId = "a";
            var bill = new Invoice { ClientId = "c", ProjectId = "p", Date = today, Notes = Bad, Lines = [new InvoiceLine { Description = Bad, Amount = 1000, StageKey = "1" }] };
            var documents = new List<(string Name, Func<string> Make)>();
            Attempt("issue with hostile text", where, () =>
            {
                if (Billing.Issue(db, bill) is { } refusal) { Fault("hostile text: refused " + refusal, where); return; }
                documents.Add(("invoice", () => Documents.Invoice(db, bill)));
                if (CreditNotes.Issue(db, bill, today, 10, Bad).Note is { } note) documents.Add(("credit note", () => CreditNotes.Document(db, note)));
            });
            var (_, advance) = Advances.Receive(db, "c", "p", today, 1180, "Bank");
            if (advance != null)
            {
                documents.Add(("receipt voucher", () => Advances.Voucher(db, advance)));
                documents.Add(("refund voucher", () => Advances.RefundVoucher(db, advance)));
            }
            var expense = new Expense { Date = today, Vendor = Bad, Category = Bad, Description = Bad, Amount = 100, RcmTax = 18, SupplierAddress = Bad, Sac = Bad, Mode = Bad, SelfInvoice = Bad, Voucher = Bad };
            documents.Add(("self invoice", () => Documents.SelfInvoice(db, expense)));
            documents.Add(("payment voucher", () => Documents.PaymentVoucher(db, expense)));
            documents.Add(("payment schedule", () => Documents.PaymentSchedule(db, project)));
            documents.Add(("agreement", () => Documents.Agreement(db, project, today)));
            foreach (var type in Documents.LetterKinds)
                documents.Add(((string)type, () =>
                {
                    var (subject, body) = Documents.Draft(db, type, client, project);
                    // The body is the one field where the architect types layout freely; keep it plain here.
                    return Documents.Letter(db, new Letter { Kind = type, ClientId = "c", ProjectId = "p", Subject = subject, Body = "Body" });
                }));
            foreach (var report in new (string, Func<string>)[]
            {
                ("trial balance", () => Books.TrialBalance(db, today)), ("day book", () => Books.DayBook(db, Period.Year(fy))),
                ("income statement", () => Income.Statement(db, fy)), ("TDS report", () => TdsReport.Report(db, fy)),
                ("filing report", () => Filing.Report(db, Period.Month(today))), ("edit log", () => EditLog.Report(db, Period.Year(fy))),
            }) documents.Add(report);
        foreach (var (name, make) in documents)
                Attempt(name, where, () =>
                {
                    foreach (var line in make().Split('\n'))
                        if (line.StartsWith("@image 99") || line.StartsWith("@qr 40 evil") || line == "@pagebreak" || line.StartsWith("@footcol a") || line.StartsWith("@band evil")
                            || line.StartsWith("@watermark text 40") || line == "@colour #000000")
                        { Fault($"typed text became the command \"{line}\" in the {name}", where); return; }
                });
        }

        foreach (var (what, (count, example)) in faults) Console.WriteLine($"FAULT x{count}: {what}  [{example}]");
        foreach (var r in refusals) Console.WriteLine("refused: " + r);
        Console.WriteLine($"Sweep: {combos} billing combinations, {faults.Count} kind(s) of fault.");
        return faults.Count;
    }
}
