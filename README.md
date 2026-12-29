# Architect's Billing Solution (ArBS)

Windows desktop app for an architect practising as a sole proprietor.

- Clients, projects, COA fee categories and stage-wise billing
- Bills by GST status: letterhead invoice (not registered), Bill of Supply (composition), Tax Invoice (regular), and proforma
- Receipts with TDS, expenses, appointments, letters, COA-based agreement
- Rent, commission and interest income, with reverse charge, TDS and an income statement
- Bank statement import (PDF or CSV) and reconciliation, done entirely on the computer
- Bills exported to CSV, and earlier bills imported from CSV
- Party-wise TDS receivable matched against Form 26AS / Form 168
- Password lock that encrypts the company file, with optional authenticator-app verification
- Dashboard with GST, income tax, payment, appointment and your own due dates
- Windows notifications, with options to stay in the notification area and start at sign-in
- Own logo and icon; see brand/BRAND.md
- Settings > Company setup: cash or mercantile basis, which features are in use, statutory rates, period lock
- Advances, reverse charge, debit and credit notes, fixed assets, journal vouchers, tax payments, balance sheet
- Backup to a folder you choose, and restore
- Multiple companies, each with its own file
- Company branding: logo, accent colour, letterhead header, footer with page numbers, watermark
- Four templates: Classic, Modern, Studio and Side band
- Bills for architects: professional fee statement by stage, COA registration under the signature
- Clients imported from Excel or CSV ([format](docs/CLIENT-IMPORT.md))
- Features switched on or off in Company setup
- GSTR-1, GSTR-3B and e-invoice files for upload on the portal; GSTR-2B match; GSTR-9 working; interest and late fee

## Build and run

Needs the .NET 10 SDK.

    dotnet run --project tests/ArBS.Tests          # tests
    dotnet publish src/ArBS.App -c Release -o dist # then run dist\ArBS.exe

## CSV formats

**Bills** (Billing > Invoices > More actions): one row for each line of a bill. Needed
columns: Number, Date (15-04-2026), Client, Description, Amount. "Blank CSV to fill in"
gives an example. Numbers and tax are taken as written; bills already in the books are
skipped, and any error rejects the whole file.

**Account statement** (Accounts > Bank reconciliation > Import statement): a heading row
with Date, then either Withdrawal and Deposit columns or an Amount column with Cr/Dr or a
sign. Narration and Balance are used when present.

## Lock and two-step verification

Settings > Security. The password (PBKDF2-SHA256, AES-256-GCM) encrypts the data file and
its backups, and cannot be recovered. The authenticator code (RFC 6238) is a check made by
the app, not part of the encryption key: someone who has the password and a copy of the file
can decrypt it without the phone. Exported CSV and PDF files are not encrypted.

## Data

ArBS starts by asking which company to open. Each company has its own folder with `arbs-data.json`, pictures,
attachments and daily copies in `backups`. New companies go in `Documents\ArBS\Companies` unless you choose
another folder; the list of companies is `Documents\ArBS\companies.json`. "Switch company" at the top right
restarts ArBS at the list. Reminders cover the company that is open. Set `ARBS_DATA` to use another folder
in place of `Documents\ArBS`.

## Installer

```
.\installer\build.ps1
```

The result is `installer\ArBS-Setup-0.7.1.exe`. It installs for the current user without administrator rights,
includes .NET, and leaves company files alone on uninstall.

## To confirm with an accountant or COA

Fee scale and stages were checked against coa.gov.in on 29 Dec 2026. GST rates and
limits (18%, composition 6% up to Rs 50 lakh, registration above Rs 20 lakh) are
editable where they are rates and should be confirmed before filing. The agreement
text is a summary of the COA conditions: have it reviewed before first use.

## Since the first version

- Several bank accounts, choice of which (or none) prints on a bill, UPI QR code, Save as PDF (pages are pictures, so text cannot be selected).
- The practice's logo on documents, and an About screen.
- Staff: employees on or off the payroll, monthly salaries, payslips, consultants paid by the practice or by the client.
- Credit notes, day book, cash and bank books, ledgers, trial balance, income and expenditure, salary register, filing report, edit log (Accounts > Reports).
- Keyword filter on bank reconciliation: words must all match; commas separate alternatives.
- See AUDIT.md for what the books do and do not cover.

## Licence

MIT, see [LICENSE](LICENSE). Third-party components are listed in [THIRD-PARTY.md](THIRD-PARTY.md).

ArBS is an aid to bookkeeping and returns, not professional advice. Check figures and files with your
accountant before filing; the portal files have not yet been tried on the GST portal.
