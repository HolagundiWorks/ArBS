using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArBS.Core;

/// <summary>Hostile and boundary inputs. A case fails when it returns false or throws.</summary>
internal static class Extreme
{
    public static int Run()
    {
        var failures = 0;
        var cases = 0;
        void Try(string name, Func<bool> test)
        {
            cases++;
            try { if (!test()) { failures++; Console.WriteLine("FAIL extreme: " + name); } }
            catch (Exception e) { failures++; Console.WriteLine($"FAIL extreme: {name}: {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
        }
        // True when the call ends normally or with one of the errors its callers handle.
        bool Handled<T1, T2>(Action a) where T1 : Exception where T2 : Exception
        {
            try { a(); return true; }
            catch (T1) { return true; }
            catch (T2) { return true; }
        }

        Database New(GstMode mode = GstMode.Regular)
        {
            var db = new Database();
            db.Practice = new Practice { Name = "S", Architect = "A", GstMode = mode, Gstin = "29ABCDE1234F1Z5" };
            db.Clients.Add(new Client { Name = "C", Id = "c", Address = "Road" });
            return db;
        }
        Invoice Draft(decimal amount, DateTime? date = null) => new()
        {
            ClientId = "c", Date = date ?? new DateTime(2026, 6, 1), Lines = [new InvoiceLine { Description = "Fee", Amount = amount }],
        };

        // Money
        foreach (var v in new[] { 0m, 0.005m, 0.99m, 1m, 99_999.99m, 1_00_00_000m, 999_99_99_999.99m, -5m })
            Try($"words for {v}", () => Money.InWords(v).EndsWith("Only") && !Money.InWords(v).Contains("  "));
        Try("words for the largest decimal does not crash", () => Money.InWords(decimal.MaxValue).Length > 0);
        Try("paise in words", () => Money.InWords(1234.56m) == "Rupees One Thousand Two Hundred Thirty Four and Fifty Six Paise Only");

        // Financial year and numbering
        Try("31 March and 1 April fall in different years", () => Billing.FinancialYear(new DateTime(2027, 3, 31, 23, 59, 59)) == 2026 && Billing.FinancialYear(new DateTime(2027, 4, 1)) == 2027);
        Try("year label across a century", () => Billing.FyLabel(2099) == "2099-00");
        Try("1,200 bills number without clash and stay within 16 characters", () =>
        {
            var db = New(); db.Practice.InvoicePrefix = "ABCDE";
            for (var i = 0; i < 1200; i++) if (Billing.Issue(db, Draft(1)) is { } e) return false;
            return db.Invoices.Select(i => i.Number).Distinct().Count() == 1200 && db.Invoices.All(i => i.Number.Length <= 16);
        });
        Try("an absurd amount is refused, not crashed on", () => Billing.Issue(New(), Draft(decimal.MaxValue / 2)) is not null);
        Try("the largest accepted amount bills correctly", () =>
        {
            var db = New(); var inv = Draft(Billing.MaxAmount);
            return Billing.Issue(db, inv) is null && inv.Total == Billing.MaxAmount * 1.18m && Money.InWords(inv.Total).Length > 0;
        });
        Try("one paisa bills", () => { var db = New(); var inv = Draft(0.01m); return Billing.Issue(db, inv) is null && inv.Total == 0 && inv.RoundOff == -0.01m; });
        Try("CGST and SGST stay equal on odd paise", () => { var db = New(); var inv = Draft(100.05m); Billing.Issue(db, inv); return inv.Cgst == inv.Sgst && inv.Total == inv.Taxable + inv.Cgst + inv.Sgst + inv.RoundOff; });

        // TDS
        foreach (var percent in new[] { -5m, 0m, 0.001m, 99.999m, 100m, 1000m })
            Try($"TDS at {percent}% does not divide by zero", () => Tds.FromNet(1000, percent).Value >= 1000);
        Try("TDS remaining never negative", () => { var db = New(); var inv = Draft(100); Billing.Issue(db, inv); db.Receipts.Add(new Receipt { InvoiceId = inv.Id, Tds = 90 }); return Tds.Remaining(db, inv, 10) == 0; });

        // Dates far out of range
        foreach (var date in new[] { DateTime.MinValue, new DateTime(1900, 1, 1), new DateTime(9999, 12, 31) })
        {
            Try($"reminders with dates in year {date.Year}", () =>
            {
                var db = New();
                foreach (var r in Enum.GetValues<Repeat>()) db.Reminders.Add(new Reminder { Title = "x", Date = date, Repeat = r });
                var inv = Draft(10, date); inv.Number = "Z"; inv.Total = 10; db.Invoices.Add(inv);
                Reminders.Due(db, new DateTime(2026, 12, 29));
                return true;
            });
            Try($"reports with a bill dated {date.Year}", () =>
            {
                var db = New(); var inv = Draft(10, date); inv.Number = "Z"; inv.Total = 10; db.Invoices.Add(inv);
                TdsReport.Report(db, 2026); Income.Statement(db, 2026); Filing.Report(db, Period.Year(2026)); Reports.Year(db, 2026);
                return true;
            });
        }
        Try("a monthly reminder begun long ago still falls due", () =>
        {
            var db = New(); db.Reminding.Statutory = false;
            db.Reminders.Add(new Reminder { Title = "old", Date = new DateTime(1900, 1, 15), Repeat = Repeat.Monthly });
            return Reminders.Due(db, new DateTime(2026, 12, 29)).Any(i => i.Date == new DateTime(2027, 1, 15));
        });
        Try("month and year periods at the calendar's end", () => Period.Month(new DateTime(9999, 12, 5)).To.Day == 31);

        // Bills as CSV
        foreach (var (name, text) in new[]
        {
            ("empty", ""), ("headings only", "Number,Date,Client,Description,Amount\n"), ("junk", "\0\u0001\u0002\n\"\"\"\n,,,,,,,\n"),
            ("unterminated quote", "Number,Date,Client,Description,Amount\n1,01-04-2026,\"A,Fee,100\n"),
            ("short rows", "Number,Date,Client,Description,Amount\n1\n2,01-04-2026\n"),
            ("huge numbers", "Number,Date,Client,Description,Amount,CGST\n1,01-04-2026,A,Fee,79228162514264337593543950335,79228162514264337593543950335\n"),
            ("exponent", "Number,Date,Client,Description,Amount\n1,01-04-2026,A,Fee,1e308\n"),
            ("impossible date", "Number,Date,Client,Description,Amount\n1,31-02-2026,A,Fee,100\n"),
            ("negative", "Number,Date,Client,Description,Amount\n1,01-04-2026,A,Fee,-100\n"),
            ("repeated columns", "Number,Number,Date,Client,Description,Amount,Amount\n1,2,01-04-2026,A,Fee,1,2\n"),
        })
            Try($"bill CSV, {name}: no crash and nothing bad taken", () =>
            {
                var r = Bills.Read(New(), text);
                return r.Invoices.All(i => i.Total >= 0 && i.Total <= Billing.MaxAmount * 2);
            });
        Try("Excel's BOM and capital headings are accepted", () => Bills.Read(New(), "\uFEFFNUMBER,DATE,CLIENT,DESCRIPTION,AMOUNT\r\n1,01-04-2026,A,Fee,100\r\n").Invoices.Count == 1);
        Try("Kannada and Hindi text survives the round trip", () =>
        {
            var db = New(); db.Clients[0].Name = "ಹೊಸಪೇಟೆ वास्तु"; var inv = Draft(10); Billing.Issue(db, inv);
            var path = Path.GetTempFileName();
            Store.WriteCsv(path, Bills.Export(db));
            var back = Bills.Read(New(), File.ReadAllText(path)); File.Delete(path);
            return back.NewClients.Single().Name == db.Clients[0].Name;
        });

        // Bank statements
        var random = new Random(7);
        var noise = new byte[4096]; random.NextBytes(noise);
        foreach (var (name, text) in new[]
        {
            ("empty", ""), ("noise", Encoding.Latin1.GetString(noise)), ("no rows", "Date,Amount\n"),
            ("words for money", "Date,Narration,Withdrawal,Deposit\n01-04-2026,x,abc,\n"),
            ("huge", "Date,Narration,Withdrawal,Deposit\n01-04-2026,x,,79228162514264337593543950335\n"),
            ("huge balance", "Date,Amount,Balance\n01-04-2026,5,79228162514264337593543950335\n02-04-2026,79228162514264337593543950335,1\n"),
        })
            Try($"statement CSV, {name}", () => Handled<FormatException, InvalidDataException>(() => Statement.ReadCsv(text)));
        Try("10,000 line statement imports and matches quickly", () =>
        {
            var sb = new StringBuilder("Date,Narration,Withdrawal,Deposit\n");
            for (var i = 0; i < 10_000; i++) sb.Append($"{new DateTime(2026, 4, 1).AddDays(i % 300):dd-MM-yyyy},row {i},,{i + 1}\n");
            var db = New(); var watch = System.Diagnostics.Stopwatch.StartNew();
            var lines = Statement.ReadCsv(sb.ToString());
            Reconcile.Add(db, lines, "A"); Reconcile.AutoMatch(db); Reconcile.Report(db, new DateTime(2026, 4, 1), new DateTime(2027, 3, 31));
            return db.BankLines.Count == 10_000 && watch.Elapsed.TotalSeconds < 20;
        });
        foreach (var (name, bytes) in new[] { ("empty", Array.Empty<byte>()), ("noise", noise), ("truncated", Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj <<")) })
            Try($"statement PDF, {name}: an ordinary exception", () =>
            {
                var path = Path.GetTempFileName(); File.WriteAllBytes(path, bytes);
                try { Statement.Read(path, ""); } catch (Exception e) when (e is not StackOverflowException) { }
                finally { File.Delete(path); }
                return true;
            });

        // The company file
        var dir = Path.Combine(Path.GetTempPath(), "arbs-x-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "arbs-data.json");
        foreach (var (name, text) in new[]
        {
            ("empty", ""), ("null", "null"), ("an array", "[]"), ("cut off", "{\"Clients\": ["), ("wrong types", "{\"Clients\": 5}"),
            ("null lists", "{\"Practice\":null,\"Clients\":null,\"Invoices\":null,\"BankAccounts\":null,\"Reminding\":null,\"Security\":null}"),
            ("null entries", "{\"Invoices\":[null],\"Clients\":[null]}"),
        })
            Try($"data file, {name}: opens cleanly or is refused", () =>
            {
                File.WriteAllText(file, text);
                try
                {
                    var db = new Store(dir).Db;
                    Reminders.Due(db, DateTime.Today); Reports.Year(db, 2026); Filing.Report(db, Period.Year(2026)); TdsReport.Report(db, 2026);
                    return true;
                }
                catch (Exception e) when (e is JsonException or InvalidDataException) { return true; }
            });
        foreach (var (name, text) in new[]
        {
            ("no fields", "{\"Arbs\":\"locked\"}"), ("cut off", "{\"Arbs\":\"locked\",\"Iterations\":6"),
            ("bad sizes", "{\"Arbs\":\"locked\",\"Iterations\":1,\"Salt\":\"AA==\",\"Nonce\":\"AA==\",\"Tag\":\"AA==\",\"Data\":\"AA==\"}"),
            ("zero rounds", "{\"Arbs\":\"locked\",\"Iterations\":0,\"Salt\":\"AA==\",\"Nonce\":\"AA==\",\"Tag\":\"AA==\",\"Data\":\"AA==\"}"),
        })
            Try($"locked file, {name}: refused with a handled error", () =>
            {
                File.WriteAllText(file, text);
                try { _ = new Store(dir, "password-123"); return false; }
                catch (Exception e) when (e is CryptographicException or JsonException or InvalidDataException) { return true; }
            });
        Try("a tampered locked file is refused", () =>
        {
            File.Delete(file);
            var s = new Store(dir); s.Save(); s.SetPassword("ಪಾಸ್‌ವರ್ಡ್ long one");
            var text = File.ReadAllText(file);
            var at = text.IndexOf("\"Data\":\"") + 12;
            File.WriteAllText(file, text[..at] + (text[at] == 'A' ? 'B' : 'A') + text[(at + 1)..]);
            try { _ = new Store(dir, "ಪಾಸ್‌ವರ್ಡ್ long one"); return false; }
            catch (CryptographicException) { return true; }
        });
        Directory.Delete(dir, true);
        foreach (var code in new[] { "", "      ", "12345", "1234567", "abcdef", "١٢٣٤٥٦", new string('1', 100_000) })
            Try($"authenticator code of {code.Length} odd characters is refused", () => { var s = new SecuritySettings(); Totp.Enable(s, Totp.NewSecret(), 0); return !Totp.Verify(s, code, DateTimeOffset.UtcNow); });

        // QR
        Try("QR reads back at every length up to capacity", () =>
        {
            for (var n = 0; n <= 412; n++)
                if (QrReader.Read(Qr.Encode(new string('a', n))) != new string('a', n)) { Console.WriteLine("  at length " + n); return false; }
            return true;
        });
        Try("QR beyond capacity says so", () => Handled<ArgumentException, ArgumentException>(() => Qr.Encode(new string('a', 5000))));
        Try("UPI link for a very long Kannada name still fits a QR", () =>
        {
            var db = New(GstMode.Unregistered);
            db.BankAccounts.Add(new BankAccount { Id = "a", Label = "x", UpiId = "a@b", Holder = new string('ಅ', 300) });
            var inv = Draft(10); Billing.Issue(db, inv);
            return Qr.Encode(BankAccounts.UpiLink(db, inv)!).Length > 0;
        });

        // Typed text must not turn into layout commands on a bill.
        Try("notes and bank lines cannot inject layout commands", () =>
        {
            var db = New(GstMode.Unregistered);
            db.BankAccounts.Add(new BankAccount { Id = "a", Label = "x", Details = "@pagebreak\n|! a | b" });
            var inv = Draft(10); inv.Notes = "Line one\n@pagebreak\n|x|y|\n# Big"; db.Practice.Name = "N";
            db.Clients[0].Address = "@image 100 secret.png\n| q |";
            Billing.Issue(db, inv);
            var text = Documents.Invoice(db, inv).Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            return !text.Contains("@pagebreak") && !text.Contains("|x|y|") && !text.Any(l => l.StartsWith("@image") || l.StartsWith("# Big") || l.StartsWith("|! a"));
        });
        Try("PDF with no pages or many pages is well formed", () => ArBS.Core.Pdf.FromImages([]).Length > 0 && Encoding.ASCII.GetString(ArBS.Core.Pdf.FromImages(Enumerable.Repeat((1, 1, new byte[] { 1 }), 500).ToList())).EndsWith("%%EOF\n"));

        Try("keywords: all words, or any comma choice", () => Reconcile.HasKeywords("UPI/RAVI KUMAR/fee", "ravi upi") && Reconcile.HasKeywords("NEFT RENT DEC", "upi ravi, rent") && !Reconcile.HasKeywords("UPI/SHOP", "upi ravi") && Reconcile.HasKeywords("x", "") && Reconcile.HasKeywords("x", " , ,"));

        // Payroll and consultants
        Try("salary: figures, expense mark, bank match and removal", () =>
        {
            var db = New(); var e = new Employee { Id = "e", Name = "R", Gross = 30000, Pf = 1800, Tds = 500, EmployerPf = 1800 }; db.Employees.Add(e); db.Practice.Uses.Pf = true;
            var s = Staff.Draft(db, e, new DateTime(2026, 11, 20)); s.PaidOn = new DateTime(2026, 11, 30);
            if (Staff.Check(db, s) is not null || s.Net != 27700 || s.Cost != 31800) return false;
            db.Salaries.Add(s); Staff.Mark(db, s, true); Staff.Mark(db, s, true);
            var line = new BankLine { Date = s.PaidOn, Amount = 27700 };
            if (db.Expenses.Single().Amount != 31800 || Reconcile.Candidates(db, line).Count != 1) return false;
            if (Staff.Check(db, Staff.Draft(db, e, new DateTime(2026, 11, 1))) is null) return false;
            if (!Reminders.Due(db, new DateTime(2026, 12, 1)).Any(i => i.Date == new DateTime(2026, 12, 7) && i.Title.StartsWith("Deposit the TDS"))) return false;
            if (!Filing.Report(db, Period.Month(s.PaidOn)).Contains("Salaries paid") || !Staff.Payslip(db, s).Contains("27,700.00")) return false;
            Staff.Delete(db, s); return db.Expenses.Count == 0 && db.Salaries.Count == 0;
        });
        Try("salary: deductions above pay are refused", () => { var db = New(); db.Employees.Add(new Employee { Id = "e" }); return Staff.Check(db, new Salary { EmployeeId = "e", Gross = 10, Tds = 11 }) is not null; });
        Try("consultant: paid by practice is an expense, by client is not", () =>
        {
            var db = New(); db.Consultants.Add(new Consultant { Id = "k", Name = "K" });
            var fee = new ConsultantFee { ConsultantId = "k", Description = "Structure", Amount = 11800, Gst = 1800, Tds = 1000 };
            db.ConsultantFees.Add(fee); Staff.Post(db, fee);
            if (db.Expenses.Count != 0) return false;
            fee.Paid = true; Staff.Post(db, fee);
            if (db.Expenses.Single() is not { Amount: 11800, BankAmount: 10800, GstPaid: 1800 }) return false;
            fee.PaidBy = PaidBy.Client; Staff.Post(db, fee);
            return db.Expenses.Count == 0 && fee.Tds == 0 && Filing.Report(db, Period.Month(fee.PaidOn)).Contains("Client direct");
        });

        Try("off payroll is an expense only, and stays one", () =>
        {
            var db = New(); var e = new Employee { Id = "e", Name = "Helper", Gross = 9000, Pf = 500, OnRolls = false }; db.Employees.Add(e); db.Practice.Uses.Pf = true;
            var s = Staff.Draft(db, e, new DateTime(2026, 11, 1)); s.PaidOn = new DateTime(2026, 11, 30);
            db.Salaries.Add(s); Staff.Mark(db, s, false);
            var p = Period.Month(s.Month);
            return s.Pf == 0 && db.Expenses.Single() is { Amount: 9000, Category: Staff.WagesCategory } && !Accounts.SalaryRegister(db, p).Contains("Helper")
                && !Filing.Report(db, p).Contains("Salaries paid") && Accounts.IncomeAndExpenditure(db, p).Contains(Staff.WagesCategory);
        });
        Try("client ledger balances to what is outstanding", () =>
        {
            var db = New(); var inv = Draft(1000); Billing.Issue(db, inv);
            db.Receipts.Add(new Receipt { InvoiceId = inv.Id, Date = inv.Date, Amount = 500, Tds = 100 });
            var text = Accounts.Ledger(db, LedgerKind.Client, "c", Period.Year(2026));
            return text.Contains("580.00 Dr") && Accounts.Ledger(db, LedgerKind.Client, "c", Period.Year(2027)).Contains("Opening balance |  |  |  | 580.00 Dr");
        });
        Try("income and expenditure sides agree, with surplus or deficit", () =>
        {
            var db = New(); var inv = Draft(1000); Billing.Issue(db, inv);
            db.Expenses.Add(new Expense { Date = inv.Date, Category = "Rent", Amount = 1500 });
            var deficit = Accounts.IncomeAndExpenditure(db, Period.Year(2026));
            db.Expenses[0].Amount = 400;
            return deficit.Contains("By deficit") && deficit.Contains("|! Total | 1,500.00 | Total | 1,500.00 |") && Accounts.IncomeAndExpenditure(db, Period.Year(2026)).Contains("To surplus");
        });

        Try("credit note reduces dues, turnover and tax; over-credit refused", () =>
        {
            var db = New(); db.Practice.GstMode = GstMode.Regular; db.Practice.Gstin = "29ABCDE1234F1Z5"; var inv = Draft(1000); Billing.Issue(db, inv);
            if (CreditNotes.Issue(db, inv, inv.Date, 1001, "x").Error is null || CreditNotes.Issue(db, inv, inv.Date, 100, " ").Error is null) return false;
            var note = CreditNotes.Issue(db, inv, inv.Date, 400, "scope cut").Note!;
            if (note.Total != 472 || Billing.Outstanding(db, inv) != 708 || Reports.Turnover(db, 2026) != 600 || Billing.Cancel(db, inv) is null) return false;
            CreditNotes.Issue(db, inv, inv.Date, 600, "rest");
            return Billing.Outstanding(db, inv) == 0 && Books.Journal(db).SelectMany(v => v.Postings).Sum(p => p.Debit - p.Credit) == 0
                && CreditNotes.Document(db, note).Contains("Credit Note") && Filing.Report(db, Period.Month(inv.Date)).Contains("Credit notes");
        });
        Try("journal balances, and deposits are not expenses", () =>
        {
            var db = New(); var inv = Draft(1000); Billing.Issue(db, inv);
            db.Receipts.Add(new Receipt { InvoiceId = inv.Id, Date = inv.Date, Amount = 900, Tds = 100, Mode = "Cash" });
            db.Employees.Add(new Employee { Id = "e", Name = "R" });
            var s = new Salary { EmployeeId = "e", Month = new DateTime(inv.Date.Year, inv.Date.Month, 1), PaidOn = inv.Date, Gross = 500, Tds = 50 };
            db.Salaries.Add(s); Staff.Mark(db, s, true);
            db.Expenses.Add(new Expense { Date = inv.Date, Category = "Deposit: TDS", Amount = 50 });
            var fee = new ConsultantFee { ConsultantId = "k", Description = "MEP", Amount = 200, Date = inv.Date }; db.ConsultantFees.Add(fee); Staff.Post(db, fee);
            var all = Books.Journal(db).SelectMany(v => v.Postings).ToList(); var p = Period.Year(2026);
            var ie = Accounts.IncomeAndExpenditure(db, p);
            return all.Sum(x => x.Debit - x.Credit) == 0 && all.Where(x => x.Account == "TDS payable").Sum(x => x.Debit - x.Credit) == 0
                && !ie.Contains("Deposit") && ie.Contains("Consultant fees") && Books.MoneyBook(db, Books.Cash, p).Contains("900.00 Dr")
                && Books.DayBook(db, p).Contains("To ") && Books.TrialBalance(db, p.To).Contains("Sundry creditors");
        });
        Try("edit log keeps old values of changes and deletions, across reopen", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "arbs-log-" + Guid.NewGuid().ToString("N"));
            var store = new Store(dir); var x = new Expense { Vendor = "Old", Amount = 10 };
            store.Db.Expenses.Add(x); store.Save(); store.Save(); x.Vendor = "New"; store.Save(); store.Db.Expenses.Clear(); store.Save();
            var log = new Store(dir).Db.Log; Directory.Delete(dir, true);
            return log.Select(l => l.Action).SequenceEqual(["Added", "Changed", "Deleted"]) && log[1].Detail.Contains("Old") && log[2].Detail.Contains("New");
        });

        Try("dashboard figures: ageing buckets, top heads and scale", () =>
        {
            var db = New(); var inv = Draft(1000); Billing.Issue(db, inv);
            var a = Insights.Ageing(db, inv.Date.AddDays(91));
            for (var i = 0; i < 9; i++) db.Expenses.Add(new Expense { Date = inv.Date, Category = "H" + i, Amount = i + 1 });
            var spend = Insights.Spending(db, Billing.FinancialYear(inv.Date));
            return a[3].Count == 1 && a.Sum(x => x.Value) == Billing.Outstanding(db, inv) && Insights.Ageing(db, inv.Date.AddDays(30))[0].Count == 1
                && spend.Count == 6 && spend.Sum(x => x.Value) == 45 && Insights.Ceiling(0) > 0 && Insights.Ceiling(97350) == 100000 && Insights.Short(250000) == "₹2.5L";
        });

        Try("backup and restore round trip, locked too, and bad zips refused", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "arbs-bk-" + Guid.NewGuid().ToString("N"));
            var data = Path.Combine(root, "data"); var copies = Path.Combine(root, "copies");
            var store = new Store(data); store.Db.Practice.LogoImage = "logo.png"; Directory.CreateDirectory(data); File.WriteAllText(Path.Combine(data, "logo.png"), "x");
            store.Db.Clients.Add(new Client { Name = "Kept" }); store.Save();
            if (Backup.CheckFolder(data, Path.Combine(data, "sub")) is null || Backup.CheckFolder(data, "relative") is null || Backup.CheckFolder(data, copies) is not null) return false;
            var zip = Backup.Create(store, copies, "a.zip"); Backup.Create(store, copies, "a.zip");
            store.Db.Clients.Clear(); store.Save(); File.Delete(Path.Combine(data, "logo.png"));
            var kept = Backup.Restore(zip, data);
            var back = new Store(data).Db.Clients.Single().Name == "Kept" && File.Exists(Path.Combine(data, "logo.png")) && File.Exists(kept);
            var bad = Path.Combine(copies, "bad.zip");
            using (var z = System.IO.Compression.ZipFile.Open(bad, System.IO.Compression.ZipArchiveMode.Create)) { using var w = new StreamWriter(z.CreateEntry("arbs-data.json").Open()); w.Write("not json"); }
            var refused = false; try { Backup.Restore(bad, data); } catch (Exception) { refused = new Store(data).Db.Clients.Count == 1; }
            var locked = new Store(data); locked.SetPassword("correct horse battery"); var secret = Backup.Create(locked, copies, "l.zip"); locked.SetPassword(null);
            Backup.Restore(secret, data); var stays = Store.IsLocked(data) && new Store(data, "correct horse battery").Db.Clients.Count == 1;
            Directory.Delete(root, true);
            return back && refused && stays;
        });

        // Fixes from the accountant-style review.
        Database Regular(out Client client, DateTime? billed = null)
        {
            var db = New();
            client = db.Clients[0];
            var inv = Draft(100000, billed);
            Billing.Issue(db, inv);
            return db;
        }
        bool Tallies(Database db) => Books.Balances(db, DateTime.Today).Sum(x => x.Balance) == 0;

        Try("cash basis counts income when received", () =>
        {
            var db = Regular(out _);
            var accrued = db.Invoices[0].Total;
            var before = Books.Journal(db).Count;
            db.Practice.Basis = AccountingBasis.Cash;
            var none = Books.Journal(db).SelectMany(v => v.Postings).Where(p => Books.Group(db, p.Account) == AccountGroup.ProfessionalIncome).Sum(p => p.Credit);
            db.Receipts.Add(new Receipt { InvoiceId = db.Invoices[0].Id, Date = new DateTime(2026, 7, 1), Amount = accrued / 2 });
            var half = Books.Journal(db).SelectMany(v => v.Postings).Where(p => Books.Group(db, p.Account) == AccountGroup.ProfessionalIncome).Sum(p => p.Credit);
            return before > 0 && none == 0 && half == 50000 && Tallies(db) && Accounts.IncomeAndExpenditure(db, Period.Year(2026)).Contains("cash basis");
        });
        Try("locked period refuses changes and allows later ones", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "arbs-lk-" + Guid.NewGuid().ToString("N"));
            var store = new Store(root);
            store.Db.Expenses.Add(new Expense { Date = new DateTime(2026, 5, 1), Amount = 100, Category = "Rent" });
            store.Db.LockedUpTo = new DateTime(2026, 6, 30);
            store.Db.Expenses.Clear(); store.Db.Expenses.Add(new Expense { Date = new DateTime(2026, 7, 1), Amount = 100, Category = "Rent" });
            store.Save();
            bool Refused(Action<Database> change)
            {
                var s = new Store(root);
                change(s.Db);
                try { s.Save(); return false; } catch (PeriodLockedException) { return true; }
            }
            var added = Refused(d => d.Expenses.Add(new Expense { Date = new DateTime(2026, 6, 1), Amount = 5 }));
            var moved = Refused(d => d.Expenses[0].Date = new DateTime(2026, 6, 1));
            var later = !Refused(d => d.Expenses[0].Amount = 200);
            Directory.Delete(root, true);
            return added && moved && later;
        });
        Try("advance carries GST, sets off against a bill and balances", () =>
        {
            var db = Regular(out var client);
            var (error, advance) = Advances.Receive(db, client.Id, null, new DateTime(2026, 6, 2), 59000, "Bank transfer");
            if (error != null || advance!.Gst != 9000 || advance.Number.Length == 0) return false;
            var bill = db.Invoices[0];
            if (Advances.Adjust(db, advance, bill, new DateTime(2026, 6, 3), 59000) != null) return false;
            var again = Advances.Adjust(db, advance, bill, new DateTime(2026, 6, 3), 1) != null;
            return again && Advances.Left(db, advance) == 0 && Billing.Outstanding(db, bill) == bill.Total - 59000 && Tallies(db)
                && Filing.Report(db, Period.Year(2026)).Contains("| 3.1(a) Taxable supplies | 1,00,000.00 | 0.00 | 9,000.00 | 9,000.00 |") && Advances.Voucher(db, advance).Contains("Receipt Voucher");
        });
        Try("credit note on a paid bill can be refunded, and cancelled notes stop counting", () =>
        {
            var db = Regular(out _);
            var bill = db.Invoices[0];
            db.Receipts.Add(new Receipt { InvoiceId = bill.Id, Date = bill.Date, Amount = bill.Total });
            var (error, note) = CreditNotes.Issue(db, bill, new DateTime(2026, 6, 5), 10000, "Scope reduced");
            if (error != null) return false;
            var owed = Billing.Outstanding(db, bill) == -11800;
            var refunded = CreditNotes.Refund(db, bill, new DateTime(2026, 6, 6), 11800, "Bank transfer") is null && Billing.Outstanding(db, bill) == 0;
            var blocked = CreditNotes.Cancel(db, note!) != null;
            db.Receipts.RemoveAll(r => r.Amount < 0);
            return owed && refunded && blocked && CreditNotes.Cancel(db, note!) is null && !CreditNotes.Live(db).Any() && Tallies(db);
        });
        Try("GSTIN form and State are checked", () =>
            Compliance.CheckGstin("29ABCDE1234F1Z5", "29") is null && Compliance.CheckGstin("", "29") is null
            && Compliance.CheckGstin("abc", "29") != null && Compliance.CheckGstin("29ABCDE1234F1Z5", "27") != null);
        Try("future bills and large cash are refused", () =>
        {
            var db = Regular(out var client);
            return Billing.Issue(db, Draft(100, DateTime.Today.AddDays(1))) != null
                && Advances.Receive(db, client.Id, null, DateTime.Today, 2_00_000, "Cash").Error != null;
        });
        Try("returns include reverse charge, input credit and unbilled income", () =>
        {
            var db = Regular(out _);
            db.Expenses.Add(new Expense { Date = new DateTime(2026, 6, 2), Amount = 1000, ReverseCharge = true, RcmTax = 180, Vendor = "Advocate", Category = "Rent", Itc = true });
            db.Incomes.Add(new IncomeEntry { Date = new DateTime(2026, 6, 3), Amount = 5000 });
            var report = Filing.Report(db, Period.Year(2026));
            Compliance.Freeze(db);
            return report.Contains("Inward supplies on reverse charge") && report.Contains("Input tax credit, to check")
                && db.Expenses[0].SelfInvoice.StartsWith("SI/26-27/") && db.Expenses[0].Voucher.StartsWith("PV/") && Tallies(db);
        });
        Try("balance sheet balances with an asset, a journal and a second year", () =>
        {
            var db = Regular(out _);
            db.Assets.Add(new Asset { Name = "Computer", Date = new DateTime(2024, 5, 1), Cost = 100000, Rate = 40 });
            db.Journals.Add(new JournalEntry { Date = new DateTime(2024, 4, 1), Debit = "Cash", Credit = Books.Chart(db).First(a => Books.Group(db, a) == AccountGroup.Capital), Amount = 200000, Narration = "Opening" });
            var asset = Books.Depreciate(db.Assets[0], 2025).ToList();
            return asset is [{ Charge: 40000 }, { Charge: 24000, Closing: 36000 }] && Tallies(db) && Books.BalanceSheet(db, DateTime.Today).Contains("Fixed assets");
        });
        Try("payroll follows the company's rates and switches", () =>
        {
            var db = New();
            var e = new Employee { Name = "E", Gross = 30000, OnRolls = true };
            var off = Staff.Draft(db, e, DateTime.Today);
            db.Practice.Uses.Pf = db.Practice.Uses.ProfessionalTax = db.Practice.Uses.Esi = true;
            var on = Staff.Draft(db, e, DateTime.Today);
            return off.Pf == 0 && off.ProfessionalTax == 0 && on.Pf == 1800 && on.EmployerPf == 1800 && on.ProfessionalTax == 200 && on.Esi == 0;
        });

        Try("bank reconciliation explains unentered lines; return lists codes and documents", () =>
        {
            var db = Regular(out _);
            var bill = db.Invoices[0];
            db.Receipts.Add(new Receipt { Id = "r1", InvoiceId = bill.Id, Date = bill.Date, Amount = 1000, Mode = "Bank transfer" });
            db.BankLines.Add(new BankLine { Account = "A", Date = bill.Date, Amount = 1000, Credit = true, Balance = 1000, Match = BankMatch.Receipt, MatchId = "r1" });
            db.BankLines.Add(new BankLine { Account = "A", Date = bill.Date, Amount = 100, Credit = false, Balance = 900, Narration = "Charges" });
            var brs = Books.BankReconciliation(db, DateTime.Today);
            var gstr = Filing.Report(db, Period.Year(2026));
            return brs.Contains("Difference not explained | " + Money.Format(0) + " |") && brs.Contains("Charges")
                && gstr.Contains("table 12") && gstr.Contains("table 13");
        });

        // Fixes from the GST review.
        Database Gst(out Database d, GstMode mode = GstMode.Regular)
        {
            d = New(mode);
            d.Practice.StateCode = "29";
            d.Clients.Add(new Client { Id = "far", Name = "Far", Address = "Road", StateCode = "27" });
            return d;
        }
        Invoice To(Database db, string client, decimal amount, DateTime? date = null, Supply supply = Supply.Taxable)
        {
            var i = Draft(amount, date); i.ClientId = client; i.Supply = supply;
            if (Billing.Issue(db, i) is { } e) throw new Exception(e);
            return i;
        }
        string June(Database db) => Filing.Report(db, Period.Month(new DateTime(2026, 6, 1)));
        string Part(string report, string from, string to)
        {
            var a = report.IndexOf(from, StringComparison.Ordinal); var b = report.IndexOf(to, a + 1, StringComparison.Ordinal);
            return a < 0 ? "" : report[a..(b < 0 ? report.Length : b)];
        }

        Try("GST: service code, large B2C, table 3.2 and exempt table", () =>
        {
            Gst(out var db); To(db, "far", 300000); To(db, "c", 5000, supply: Supply.Exempt);
            var r = June(db);
            return Part(r, "table 12", "table 13").Contains("| B2C | 998321 |") && Part(r, "table 5:", "table 7").Contains("3,00,000.00")
                && Part(r, "table 7", "table 8").Contains("None.") && Part(r, "table 8", "table 9B").Contains("5,000.00") && Part(r, "table 3.2", "Input tax").Contains("Maharashtra");
        });
        Try("GST: consultant credit by fee date with their GSTIN, unpaid reversed after 180 days", () =>
        {
            Gst(out var db); db.Consultants.Add(new Consultant { Id = "k", Name = "K", Gstin = "29BBBBB0000B1Z5" });
            var fee = new ConsultantFee { ConsultantId = "k", Date = new DateTime(2026, 6, 2), Amount = 11800, Gst = 1800, SupplierInvoice = "K-1" };
            db.ConsultantFees.Add(fee); Staff.Post(db, fee); Compliance.Freeze(db);
            var c = GstReturns.Credits(db, Period.Month(new DateTime(2026, 6, 1)));
            return c is [{ Gstin: "29BBBBB0000B1Z5", Number: "K-1" }] && c[0].Tax.Total == 1800
                && Part(Filing.Report(db, Period.Month(new DateTime(2026, 11, 1))), "table 4", "table 6").Contains("unpaid after 180 days | 0.00 | 900.00 | 900.00 |");
        });
        Try("GST: reverse charge from another State is IGST; blocked credit; exempt reversal", () =>
        {
            Gst(out var db); To(db, "c", 100000); To(db, "c", 100000, supply: Supply.Exempt);
            db.Expenses.Add(new Expense { Date = new DateTime(2026, 6, 2), Amount = 10000, ReverseCharge = true, RcmTax = 1800, SupplierGstin = "27AAAAA0000A1Z5", Vendor = "V", Category = "Office rent" });
            db.Expenses.Add(new Expense { Date = new DateTime(2026, 6, 2), Amount = 11800, GstPaid = 1800, Blocked = true, Vendor = "Food", Category = "Other" });
            Compliance.Freeze(db);
            var r = June(db);
            return r.Contains("| 3.1(d) Inward supplies on reverse charge | 10,000.00 | 1,800.00 | 0.00 | 0.00 |")
                && r.Contains("rule 42 | 900.00 | 0.00 | 0.00 |") && r.Contains("section 17(5) | 0.00 | 900.00 | 900.00 |");
        });
        Try("GST: credit set-off never puts CGST against SGST", () =>
        {
            var (cash, left) = GstReturns.SetOff(new Gst(0, 0, 100), new Gst(0, 100, 0));
            var (cash2, left2) = GstReturns.SetOff(new Gst(50, 100, 100), new Gst(200, 0, 0));
            return cash == new Gst(0, 0, 100) && left == new Gst(0, 100, 0) && cash2 == new Gst(0, 0, 50) && left2 == default;
        });
        Try("GST: old reports keep their scheme; late credit note leaves tax; filed bills cannot be cancelled", () =>
        {
            Gst(out var db, GstMode.Composition); To(db, "c", 100000); db.Practice.GstMode = GstMode.Regular;
            if (!June(db).Contains("Total to pay: " + Money.Rs(6000))) return false;
            Gst(out var d2); var old = To(d2, "c", 100000, new DateTime(2025, 4, 5));
            var (_, note) = CreditNotes.Issue(d2, old, DateTime.Today, 100000, "x");
            var books = Books.Balances(d2, DateTime.Today).Sum(x => x.Balance) == 0;
            return note!.NoTaxAdjust && books && Filing.Report(d2, Period.Month(DateTime.Today)).Contains("| 3.1(a) Taxable supplies | 0.00 |") && Billing.Cancel(d2, old) != null;
        });
        Try("GST: composition counts advances and reverse charge, and ends at the limit", () =>
        {
            Gst(out var db, GstMode.Composition); Advances.Receive(db, "c", null, new DateTime(2026, 6, 1), 100000, "Bank transfer");
            db.Expenses.Add(new Expense { Date = new DateTime(2026, 6, 2), Amount = 10000, ReverseCharge = true, RcmTax = 1800, Vendor = "V", Category = "Office rent" });
            Compliance.Freeze(db);
            var counted = June(db).Contains("Total to pay: " + Money.Rs(7800));
            Gst(out var d2, GstMode.Composition); To(d2, "c", 4000000, new DateTime(2025, 6, 1));
            return counted && Billing.Issue(d2, Draft(6000000)) != null;
        });
        Try("GST: vouchers, government GST TDS, export and LUT, 2B match", () =>
        {
            Gst(out var db);
            var (_, a) = Advances.Receive(db, "far", null, new DateTime(2026, 6, 1), 1180, "Bank transfer");
            Advances.Refund(db, a!, new DateTime(2026, 6, 5));
            if (!Advances.Voucher(db, a!).Contains("Place of supply") || !Advances.RefundVoucher(db, a!).Contains(a!.RefundNumber) || a.RefundNumber.Length == 0) return false;
            var bill = To(db, "c", 1000);
            db.Receipts.Add(new Receipt { InvoiceId = bill.Id, Date = bill.Date, Amount = bill.Total - 20, GstTds = 20 });
            if (Billing.Outstanding(db, bill) != 0 || !June(db).Contains("government clients") || Books.Balances(db, DateTime.Today).Sum(x => x.Balance) != 0) return false;
            db.Clients.Add(new Client { Id = "abroad", Name = "A", Address = "x", Country = "Oman" });
            var x = Draft(1000, new DateTime(2026, 6, 2)); x.ClientId = "abroad"; x.Supply = Supply.ZeroRated;
            if (Billing.Issue(db, x) is null) return false;
            x.WithTax = true;
            if (Billing.Issue(db, x) is not null || x.Igst != 180 || x.PlaceOfSupply != "96") return false;
            db.Expenses.Add(new Expense { Date = new DateTime(2026, 6, 3), Amount = 118, GstPaid = 18, SupplierGstin = "29CCCCC0000C1Z5", SupplierInvoice = "INV/007", Vendor = "V", Category = "Other" });
            Compliance.Freeze(db);
            var (error, report) = Gstr2b.Match(db, "Supplier GSTIN,Invoice number,Invoice date,Taxable value,IGST,CGST,SGST\n29CCCCC0000C1Z5,inv-007,03-06-2026,100,0,9,9\n", Period.Month(new DateTime(2026, 6, 1)));
            return error is null && report!.Contains("## Matched (1)") && Gstr2b.Match(db, "a,b\n1,2", Period.Year(2026)).Error != null;
        });

        Try("companies are kept apart, listed, forgotten without deleting, and tagged in backups", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "arbs-co-" + Guid.NewGuid().ToString("N"));
            var old = new Store(root); old.Db.Practice.Name = "First Studio"; old.Save();
            if (Companies.List(root) is not [{ Name: "First Studio", Found: true }] || Companies.Last(root) != null) return false;
            var parent = Path.Combine(root, "Companies");
            var (error, b) = Companies.Create(root, parent, "Second: Studio?");
            if (error != null || Companies.List(root).Count != 2) return false;
            if (Companies.Create(root, parent, "second: studio?").Error is null || Companies.Create(root, parent, "  ").Error is null
                || Companies.Create(root, parent, "CON").Error is null || Companies.Create(root, "relative", "X").Error is null) return false;
            var second = new Store(b); second.Db.Clients.Add(new Client { Name = "Only here" }); second.Save();
            var apart = new Store(root).Db.Clients.Count == 0 && new Store(b).Db.Clients.Count == 1;
            var tags = Companies.Tag(root) != Companies.Tag(b);
            var zip = Backup.Create(second, Path.Combine(root + "-out"), Backup.DailyName(DateTime.Now, b));
            var named = Companies.NameIn(zip) == "Second: Studio?";
            Companies.Remember(root, b, "Second: Studio?");
            var last = Companies.Last(root)?.Folder == b;
            Companies.Forget(root, b);
            var kept = File.Exists(Path.Combine(b, Companies.FileName)) && Companies.List(root).Count == 1;
            File.WriteAllText(Path.Combine(root, "companies.json"), "damaged");
            var survives = Companies.List(root).Count == 1;
            Directory.Delete(root, true); Directory.Delete(root + "-out", true);
            return apart && tags && named && last && kept && survives;
        });

        Try("GST: blocked credit is recognised from the words, and not from professional membership", () =>
            GstCredit.BlockedReason("Staff welfare Hotel lunch") != null && GstCredit.BlockedReason("Gym membership") != null
            && GstCredit.BlockedReason("Professional membership COA") == null && GstCredit.BlockedReason("Printing Cartridge") == null);
        Try("GST: rule 42 by use and month, rule 43 over 60 months, year-end makes the year agree", () =>
        {
            Gst(out var db);
            To(db, "c", 100000, new DateTime(2025, 6, 10)); To(db, "c", 100000, new DateTime(2025, 7, 10)); To(db, "c", 100000, new DateTime(2025, 7, 11), Supply.Exempt);
            void Buy(int month, decimal gst, CreditUse use) => db.Expenses.Add(new Expense { Date = new DateTime(2025, month, 2), Amount = gst * 6, GstPaid = gst, Use = use, Vendor = "V", Category = "Office rent", SupplierGstin = "29BBBBB0000B1Z5", SupplierInvoice = "a" + month + use });
            Buy(6, 1800, CreditUse.Common); Buy(7, 200, CreditUse.Common); Buy(7, 100, CreditUse.ExemptOnly); Buy(7, 500, CreditUse.TaxableOnly);
            db.Assets.Add(new Asset { Name = "Plotter", Date = new DateTime(2025, 7, 1), Cost = 40000, Gst = 7200, SupplierGstin = "29BBBBB0000B1Z5" });
            Compliance.Freeze(db);
            var july = GstCredit.For(db, Period.Month(new DateTime(2025, 7, 1)));
            // July is half exempt: 100 of the common 200 and all of the exempt-only 100; the asset gives 7200/60/2.
            if (july.Exempt.Total != 200 || july.Capital.Total != 60) { Console.WriteLine($"  {july.Exempt} {july.Capital}"); return false; }
            var year = GstCredit.For(db, Period.Year(2025));
            var whole = (year.Exempt + year.YearEnd).Total;
            // Year: one third exempt, of common 2000, plus exempt-only 100.
            if (Math.Abs(whole - (2000m / 3 + 100)) > 0.05m) { Console.WriteLine($"  whole {whole} {year.YearEnd}"); return false; }
            var march = GstCredit.For(db, Period.Month(new DateTime(2026, 3, 1)));
            return march.YearEnd == GstCredit.YearEnd(db, 2025) && march.YearEnd.Total > 0;
        });
        Try("GST: an unpaid supplier is reversed after 180 days, reclaimed when paid, and the books stay square", () =>
        {
            Gst(out var db); To(db, "c", 100000, new DateTime(2025, 4, 2));
            var e = new Expense { Date = new DateTime(2025, 4, 5), Amount = 11800, GstPaid = 1800, Unpaid = true, Vendor = "V", Category = "Office rent", SupplierGstin = "29BBBBB0000B1Z5", SupplierInvoice = "u1" };
            db.Expenses.Add(e); Compliance.Freeze(db);
            var owed = Books.Balances(db, DateTime.Today);
            if (owed.Sum(x => x.Balance) != 0 || !owed.Any(x => x.ToString()!.Contains(Books.SupplierCreditors))) return false;
            if (GstCredit.Unpaid(db, Period.Month(new DateTime(2025, 10, 1))).Back.Total != 1800) return false;
            (e.Unpaid, e.PaidLater) = (false, new DateTime(2025, 12, 1));
            var square = Books.Balances(db, DateTime.Today).Sum(x => x.Balance) == 0;
            db.Practice.Basis = AccountingBasis.Cash;
            return square && Books.Balances(db, DateTime.Today).Sum(x => x.Balance) == 0
                && GstCredit.Unpaid(db, Period.Month(new DateTime(2025, 12, 1))).Again.Total == 1800;
        });
        Try("GST files: GSTR-1 and 3B hold the same tax as the report", () =>
        {
            Gst(out var db); To(db, "c", 100000); To(db, "far", 300000); To(db, "c", 5000, supply: Supply.Exempt);
            var month = Period.Month(new DateTime(2026, 6, 1));
            var one = GstFiles.Gstr1(db, month); var three = GstFiles.Gstr3b(db, month, new Gst(0, 5, 5));
            if (one.Error != null || three.Error != null) { Console.WriteLine($"  {one.Error} {three.Error}"); return false; }
            var a = System.Text.Json.JsonDocument.Parse(one.Json).RootElement;
            var b = System.Text.Json.JsonDocument.Parse(three.Json).RootElement;
            var det = b.GetProperty("sup_details").GetProperty("osup_det");
            var far = a.GetProperty("b2cl")[0].GetProperty("inv")[0];
            return a.GetProperty("fp").GetString() == "062026" && a.GetProperty("hsn").GetProperty("hsn_b2c").GetArrayLength() > 0
                && far.GetProperty("idt").GetString()!.Length == 10 && a.GetProperty("nil").GetProperty("inv").GetArrayLength() == 1
                && det.GetProperty("txval").GetDecimal() == 400000 && det.GetProperty("iamt").GetDecimal() == 54000
                && det.GetProperty("camt").GetDecimal() == 9000 && b.GetProperty("intr_ltfee").GetProperty("intr_details").GetProperty("camt").GetDecimal() == 5
                && GstFiles.Gstr1(db, Period.Year(2026)).Error != null;
        });
        Try("E-invoice: missing details are named, the file adds up, IRN is read back", () =>
        {
            Gst(out var db);
            var client = db.Client("c")!; client.Gstin = "29BBBBB0000B1Z5"; client.Address = "Road \"1\""; 
            var bill = To(db, "c", 1000.01m);
            var month = Period.Month(new DateTime(2026, 6, 1));
            if (EInvoice.File(db, month).Error is not { } why || !why.Contains("PIN")) return false;
            (db.Practice.Address, db.Practice.City, db.Practice.Pin) = ("Road", "Hosapete", "583201");
            (client.City, client.Pin) = ("Ballari", "583101");
            var file = EInvoice.File(db, month);
            if (file.Error != null) { Console.WriteLine("  " + file.Error); return false; }
            var v = System.Text.Json.JsonDocument.Parse(file.Json).RootElement[0];
            var val = v.GetProperty("ValDtls");
            var sum = val.GetProperty("AssVal").GetDecimal() + val.GetProperty("CgstVal").GetDecimal() + val.GetProperty("SgstVal").GetDecimal() + val.GetProperty("RndOffAmt").GetDecimal() + val.GetProperty("OthChrg").GetDecimal();
            if (sum != val.GetProperty("TotInvVal").GetDecimal()) return false;
            var irn = new string('a', 64);
            var (error, found) = EInvoice.Read("[{\"Irn\":\"" + irn + "\",\"AckNo\":123,\"AckDt\":\"2026-06-02 10:00:00\",\"DocDtls\":{\"No\":\"" + bill.Number + "\"}}]");
            var (count, not) = EInvoice.Record(db, found);
            return error == null && count == 1 && not.Count == 0 && bill.AckNo == "123" && Documents.Invoice(db, bill).Contains("IRN: " + irn)
                && EInvoice.Pending(db, month).Count == 0 && EInvoice.Read("nonsense").Error != null;
        });
        Try("GSTR-2B: the portal's JSON matches the books", () =>
        {
            Gst(out var db);
            db.Expenses.Add(new Expense { Date = new DateTime(2026, 6, 2), Amount = 11800, GstPaid = 1800, Vendor = "V", Category = "Office rent", SupplierGstin = "29BBBBB0000B1Z5", SupplierInvoice = "INV/7" });
            Compliance.Freeze(db);
            var json = "{\"data\":{\"docdata\":{\"b2b\":[{\"ctin\":\"29BBBBB0000B1Z5\",\"inv\":[{\"inum\":\"INV-7\",\"items\":[{\"cgst\":900,\"sgst\":900,\"igst\":0}]}]}],\"cdnr\":[{\"ctin\":\"29CCCCC0000C1Z5\",\"nt\":[{\"ntnum\":\"CN1\",\"typ\":\"C\",\"cgst\":9,\"sgst\":9}]}]}}}";
            var (error, report) = Gstr2b.MatchJson(db, json, Period.Month(new DateTime(2026, 6, 1)));
            return error == null && report!.Contains("## Matched (1)") && report.Contains("CN1") && Gstr2b.MatchJson(db, "{}", Period.Year(2026)).Error != null
                && Gstr2b.MatchJson(db, "[", Period.Year(2026)).Error != null;
        });
        Try("GST: due dates, late fee caps, interest and the annual working", () =>
        {
            Gst(out var db); To(db, "c", 100000);
            var june = Period.Month(new DateTime(2026, 6, 1));
            var late = Penalty.Work(db, GstForm.Gstr3B, june, new DateTime(2026, 7, 30), 36500, 1000000, false);
            var far = Penalty.Work(db, GstForm.Gstr3B, june, new DateTime(2027, 7, 30), 0, 1000000, false);
            var annual = Penalty.Work(db, GstForm.Gstr9, Period.Year(2025), new DateTime(2027, 1, 10), 0, 30000000, false);
            var report = Gstr9.Report(db, 2026);
            return late is { DaysLate: 10, LateFee: 500, Interest: 180 } && far.LateFee == 2000 && annual is { DaysLate: 10, LateFee: 500 }
                && report.Contains("| 4A To unregistered persons | 1,00,000.00 |") && report.Contains("## 9:") && report.Contains("## 17:");
        });
        Try("QR holds a signed e-invoice token", () => QrReader.Read(Qr.Encode(new string('a', 1500))) == new string('a', 1500));

        Try("letterhead: footer, watermark and copies are asked for as designed; old files get the defaults", () =>
        {
            Gst(out var db); var bill = To(db, "c", 1000);
            var d = db.Practice.Design;
            (d.FooterText, d.Watermark, d.WatermarkText, d.HeaderText) = ("Line one\n@image 5 x.png\n\nLine two", WatermarkKind.Text, "DRAFT", "My Studio\n# not a command");
            var doc = Documents.Invoice(db, bill);
            if (!doc.Contains("@pagenumbers") || !doc.Contains("@foot Line two") || !doc.Contains("@watermark text 8 DRAFT") || !doc.Contains("# My Studio") || !doc.Contains("\n@newcopy\n")) return false;
            // Typed lines stay text: none may become a command of its own.
            if (doc.Split('\n').Any(l => l.StartsWith("@image 5")) || !doc.Contains("^ # not a command")) return false;
            db.Practice.Letterhead = LetterheadStyle.PrePrinted;
            var paper = Documents.Invoice(db, bill);
            var old = System.Text.Json.JsonSerializer.Deserialize<Practice>("{\"Name\":\"x\"}")!;
            return !paper.Contains("@watermark") && !paper.Contains("@foot Line") && paper.Contains("@pagenumbers")
                && !doc.Contains("@footqr") && old.Design is { PageNumbers: true, Watermark: WatermarkKind.None } && old.Uses.Letters;
        });

        Try("client import: CSV and Excel files, the format itself, and bad rows", () =>
        {
            var folder = Directory.CreateTempSubdirectory("arbs-clients").FullName;
            try
            {
                var db = new Database();
                db.Clients.Add(new Client { Name = "Old Client" });
                var format = Path.Combine(folder, "format.csv");
                Store.WriteCsv(format, Clients.Template());
                if (Clients.Read(db, Spreadsheet.Read(format).Rows) is not { Clients.Count: 0, Errors.Count: 0 }) return false;

                // A minimal workbook: numbers are stored as numbers, as Excel does for phone and PIN.
                var book = Path.Combine(folder, "clients.xlsx");
                using (var zip = System.IO.Compression.ZipFile.Open(book, System.IO.Compression.ZipArchiveMode.Create))
                {
                    void Part(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(xml); }
                    static string Text(string v) => $"<c t=\"inlineStr\"><is><t>{v}</t></is></c>";
                    static string Number(string v) => $"<c><v>{v}</v></c>";
                    const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                    Part("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/></Types>");
                    Part("_rels/.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"{rel}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    Part("xl/workbook.xml", $"<workbook xmlns=\"{main}\" xmlns:r=\"{rel}\"><sheets><sheet name=\"S\" sheetId=\"1\" r:id=\"r1\"/></sheets></workbook>");
                    Part("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"r1\" Type=\"{rel}/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
                    Part("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{main}\"><sheetData>"
                        + "<row>" + Text("Name *") + Text("Phone") + Text("PIN code") + Text("State") + "</row>"
                        + "<row>" + Text("New Client") + Number("919000000000") + Number("583201") + Number("7") + "</row>"
                        + "<row>" + Text("old client") + "</row><row>" + Text("NEW CLIENT") + "</row>"
                        + "</sheetData></worksheet>");
                }
                var (rows, error) = Spreadsheet.Read(book);
                var import = Clients.Read(db, rows);
                if (error != null || import is not { Errors.Count: 0, Skipped.Count: 2, Clients: [{ Phone: "919000000000", Pin: "583201", StateCode: "07" }] }) return false;
                Clients.Apply(db, import);

                var bad = Clients.Read(db, [["Name", "State", "GSTIN"], ["A", "Atlantis", ""], ["", "", ""], ["B", "29", "nonsense"], ["C", "", ""]]);
                Clients.Apply(db, bad);
                File.WriteAllText(Path.Combine(folder, "broken.xlsx"), "not a workbook");
                return db.Clients.Count == 2 && bad.Errors.Count == 3 && Spreadsheet.Read(Path.Combine(folder, "broken.xlsx")).Error != null
                    && Spreadsheet.Read(Path.Combine(folder, "missing.csv")).Error != null;
            }
            finally { Directory.Delete(folder, true); }
        });

        Try("client's type of income sets the code, tax and books of its bills, not of project bills or old ones", () =>
        {
            Gst(out var db);
            var client = db.Client("c")!;
            var old = To(db, "c", 1000);
            client.IncomeType = IncomeKind.CommercialRent;
            var rent = To(db, "c", 1000);
            if (rent is not { Kind: IncomeKind.CommercialRent, Sac: "997212", Supply: Supply.Taxable }) return false;
            if (old.Kind != null || Income.TypeOf(db, old) != "Professional fees" || Income.TypeOf(db, rent) != "Commercial rent") return false;
            var doc = Documents.Invoice(db, rent);
            if (!doc.Contains("997212") || !doc.Contains("Type of income: Commercial rent")) return false;
            // A code typed on the client wins over the usual one.
            client.Sac = "997219";
            if (To(db, "c", 500).Sac != "997219") return false;
            client.Sac = ""; client.IncomeType = IncomeKind.ResidentialRent; client.Gstin = "";
            var home = To(db, "c", 1000);
            var books = Books.TrialBalance(db, DateTime.Today);
            if (home is not { Supply: Supply.Exempt, Cgst: 0, Sac: "997211" }) return false;
            var read = Clients.Read(new Database(), [["Name", "Type of income", "HSN/SAC"], ["A", "commercial rent", ""], ["B", "Salary", ""], ["C", "", "99x"]]);
            return books.Contains("Commercial rent") && books.Contains("Residential house rent") && read.Errors.Count == 2 && read.Clients is [{ IncomeType: IncomeKind.CommercialRent }]
                && Income.Rows(db, Billing.FinancialYear(home.Date)).Any(r => r.Head == "Residential house rent");
        });

        Try("bills of a project state the fee terms as they stood, and a reprint keeps them", () =>
        {
            Gst(out var db);
            var project = new Project { Id = "p", ClientId = "c", Title = "House", Category = "Individual house", CostOfWorks = 4_000_000, FeePercent = 7.5m };
            db.Projects.Add(project);
            Invoice Stage(string key, decimal amount)
            {
                var bill = new Invoice { ClientId = "c", ProjectId = "p", Date = DateTime.Today, Lines = [new InvoiceLine { Description = key, Amount = amount, StageKey = key }] };
                return Billing.Issue(db, bill) is null ? bill : throw new InvalidOperationException();
            }
            var first = Stage("1", 30_000);
            var second = Stage("2", 30_000);
            project.CostOfWorks = 9_000_000;
            var doc = Documents.Invoice(db, second);
            return first is { FeeTotal: 300_000, FeeBefore: 0 } && second.FeeBefore == 30_000
                && doc.Contains("Professional fee statement") && doc.Contains("Individual house") && doc.Contains("3,00,000.00 | 30,000.00 | 30,000.00 | 2,40,000.00")
                && !Documents.Invoice(db, new Invoice { ClientId = "c", Date = DateTime.Today, Lines = [new InvoiceLine { Description = "x", Amount = 100 }] }).Contains("fee statement");
        });

        Try("GST particulars are on the tax invoice in every template, and on the vouchers", () =>
        {
            Gst(out var db);
            var p = db.Practice;
            var bill = To(db, "c", 1000);
            foreach (var template in Enum.GetValues<Template>())
            {
                p.Design.Template = template;
                var doc = Documents.Invoice(db, bill);
                if (new[] { "TAX INVOICE", p.Gstin, bill.Number, "Date: ", "State: ", "Place of supply: ", "HSN/SAC", "Taxable value", "CGST @ 9%", "SGST @ 9%",
                        "Invoice total", "Tax payable on reverse charge", "Original for recipient", "Duplicate for supplier", "Authorised signatory" }.Any(x => !doc.Contains(x))) return false;
            }
            var (error, advance) = Advances.Receive(db, "c", null, DateTime.Today, 1180, "Bank");
            var voucher = Advances.Voucher(db, advance!);
            return error is null && new[] { "Our GSTIN", "CGST @ 9%", "SGST @ 9%", "Place of supply", "reverse charge" }.All(voucher.Contains);
        });

        Try("a bill made while unregistered stays without a GSTIN after registration", () =>
        {
            var db = New(GstMode.Unregistered);
            db.Practice.Gstin = "";
            var bill = Draft(1000); var proforma = Draft(1000);
            if (Billing.Issue(db, bill) is not null || Billing.IssueProforma(db, proforma) is not null) return false;
            (db.Practice.GstMode, db.Practice.Gstin) = (GstMode.Regular, "29ABCDE1234F1Z5");
            var note = CreditNotes.Issue(db, bill, bill.Date, 10, "Discount").Note;
            var documents = new List<string> { Documents.Invoice(db, bill), Documents.Proforma(db, proforma) };
            if (note != null) documents.Add(CreditNotes.Document(db, note));
            return documents.All(d => !d.Contains("GSTIN")) && db.Practice.Gstin.Length > 0;
        });

        Try("a credit note names the supplier and GSTIN once", () =>
        {
            Gst(out var db);
            var bill = To(db, "c", 1000);
            var doc = CreditNotes.Document(db, CreditNotes.Issue(db, bill, bill.Date, 10, "Discount").Note!);
            return doc.Split("| Our GSTIN |").Length == 2;
        });

        Console.WriteLine($"Extreme cases: {cases - failures} of {cases} passed.");
        return failures;
    }
}
