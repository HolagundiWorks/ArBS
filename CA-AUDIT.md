# ArBS: accountant's-eye review

29-12-2026. Done the way a chartered accountant would review a client's accounting system, by an AI assistant.
**It is not a CA's certificate or opinion**, and a practising CA should confirm it.

## Status after fixes (29-12-2026)

The findings below are as first reported. Fixes were checked with automated tests on made-up data; no accountant has
reviewed them.

| Finding | Status |
|---------|--------|
| A1, A3 to A7 | Fixed. A6: tax on unbilled income is worked on top of the amount entered |
| A2 | Fixed: whether input credit was claimed is now kept with each entry |
| B1 | Fixed: cash or mercantile is chosen in Settings > Company setup |
| B2 to B7 | Fixed. Opening balances are entered as journal vouchers |
| C1, C3 to C5, C7, C8 | Fixed |
| C2 | Partly: supplier GSTIN, invoice number and claim flag recorded; no match with GSTR-2B or blocked-credit rules |
| C6 | Partly: service-code and document summaries, challan and filing record; **no upload file, no GSTR-9** |
| D1 | Partly: works out TDS on consultant fees only, not on rent or salaries |
| D2 | Partly: challans recorded; **no quarterly TDS return data or certificates** |
| D3, D5, D6 | Fixed (D5 from a secondary source) |
| D4 | Partly: PF, ESI and professional tax from editable rates; **no income tax computation on salaries** |
| E1 to E3 | Fixed. Attached bills are not encrypted by the password lock |
| E4 | Left as it is (one user) |
| E5 | Backup to a folder you choose; it protects only if that folder is on another disk |
| E6 | Partly: imports refuse future dates and bad GSTINs; tax is still taken as written |

## Opinion

Qualified, adversely on two counts. ArBS is fit for **billing, collection follow-up and keeping a record of
entries**. It is **not yet fit to be relied on as the books of account or for filing returns** without an
accountant adjusting the figures: some reports are wrong in ordinary situations, the basis of accounting is
mixed, and there is no year-end or period lock.

## A. Wrong figures (each reproduced with a test case)

| # | Finding | Test result | Effect |
|---|---------|-------------|--------|
| A1 | Income and expenditure leaves out reimbursements recovered as pure agent, but keeps the matching cost | Fee ₹1,00,000, ₹5,000 paid for the client and recovered: surplus shows ₹95,000 | Surplus understated; disagrees with the trial balance |
| A2 | Changing GST status rewrites past years | Same year's rent shows ₹10,000 as Regular, ₹11,800 after switching to Composition | Filed years change after the fact |
| A3 | No year-end closing | Trial balance two years later still shows the first year's fees as an income balance | No year's trial balance is right after the first; no capital or surplus carried forward |
| A4 | Credit notes sit inside the GSTR-1 B2B table as negative invoices | Seen | GSTR-1 reports them in a separate credit-note table |
| A5 | Reverse-charge bills to registered clients are missing from GSTR-1 B2B | B2B shows "None" | Return would be incomplete |
| A6 | Taxable income without a bill is left out of GSTR-3B and output tax | ₹50,000 commission: 3.1(a) shows 0 | Tax short paid (the report does print a warning) |
| A7 | Any text is accepted as a GSTIN | Client GSTIN "abc" listed as B2B | Rejected uploads, wrong B2B/B2C split |

## B. Accounting and tax principles

| # | Gap | Why it matters | Severity |
|---|-----|----------------|----------|
| B1 | **Mixed basis of accounting**: income when billed, expenses when paid (consultants when billed) | Income tax allows cash or mercantile, not a mixture (s.145 of the 1961 Act; new section not checked). The practice must pick one | Critical |
| B2 | **Heads of income mixed**: house rent and interest are inside the professional account | Rent is house property and interest is other sources. Professional profit and gross receipts would be wrong | Critical |
| B3 | No opening balances, capital, drawings ledger, fixed assets, depreciation, loans or balance sheet | The accounts cannot be finalised; the bank book cannot agree with the statement | High |
| B4 | No period lock. Past receipts, expenses and salaries can be edited or deleted, and an earlier year's bill cancelled | Filed figures can change. The edit log records it but nothing prevents it | High |
| B5 | No journal voucher | Provisions, write-offs, bad debts, rounding and corrections cannot be entered | High |
| B6 | One "Bank" account in the books although several bank accounts exist | No bank-wise ledger or reconciliation statement with opening and closing balance | High |
| B7 | No gross-receipts figure with the cash share for presumptive tax | Needed to decide presumptive taxation and tax audit | Medium |

## C. GST

| # | Gap | Severity |
|---|-----|----------|
| C1 | No advances: no receipt voucher, refund voucher, advance register or tax on advance | High (Regular) |
| C2 | Input tax credit is just a figure typed on an expense: no supplier GSTIN, invoice number, eligibility or blocked-credit flag, no match with GSTR-2B | High (Regular) |
| C3 | No reverse charge on purchases: no self-invoice, payment voucher or register | High |
| C4 | No debit notes, no refunds; a credit note cannot exceed the unpaid amount or be cancelled | Medium |
| C5 | No exports or SEZ supplies (zero rating, LUT) | Medium |
| C6 | No GSTR-1 HSN and document-series summary in portal layout, no upload file, no GSTR-9 summary, no challan or return-filed record | Medium |
| C7 | No check of client State against GSTIN; no address required for a large bill to an unregistered client | Low |
| C8 | Advice text is out of date: the GST rules page still says "ArBS does not make credit notes yet" | Low |

## D. TDS, payroll and income tax

| # | Gap | Severity |
|---|-----|----------|
| D1 | Never tests whether the practice **must** deduct TDS (on consultants, rent, salary) from its turnover and the yearly limits; TDS is only what you type | High |
| D2 | No challans, so "TDS payable", PF and ESI balances cannot be traced to deposits; no quarterly return data or certificates | High |
| D3 | No warning for cash payments above ₹10,000 (disallowed) or cash receipts of ₹2 lakh or more (prohibited). Limits from the 1961 Act; not re-checked | Medium |
| D4 | No salary tax computation, PF/ESI applicability or professional-tax due date | Medium |
| D5 | Labels use old section numbers (194J, 44ADA). Under the 2025 Act sources give s.393 and s.58 | Low |
| D6 | TDS match shows value including GST; 26AS normally shows the amount on which tax was deducted | Low |

## E. Internal control

| # | Gap | Severity |
|---|-----|----------|
| E1 | Bills can be dated in the future (a bill a year ahead was accepted), which then blocks earlier-dated bills | Medium |
| E2 | No voucher numbers for receipts, payments or journals | Medium |
| E3 | Expense bills cannot be attached | Medium |
| E4 | One user, no maker and checker (acceptable for a sole proprietor) | Low |
| E5 | Backups stay on the same disk; the edit log goes with the file if an old copy is restored | High |
| E6 | Imported bills bypass the date-order rule, and their tax is taken as written | Low |

## What holds up

Invoice layouts for the three GST positions, serial numbering, composition bills of supply, place of supply by
property, frozen tax on issued bills, party-wise TDS against 26AS, payroll and consultant records, double entry
that balances, edit log, password lock with two-step verification.

## Corrections to AUDIT.md

AUDIT.md listed the trial balance and income and expenditure account as met. A1 to A3 and B1, B2 show that was
too generous.

## Order of fixing

1. A1 to A7 (wrong figures).
2. B1 and B2: choose cash or mercantile; separate the heads of income.
3. Year-end closing, opening balances and a period lock.
4. Input-credit register, advances, reverse charge.
5. TDS duty check, challans; then assets, depreciation and balance sheet.

## Limits of this review

Code reading and test cases on made-up data only; no real books were examined. Legal points are from general
knowledge unless a source is named, and were not checked against the statute. New section numbers:
[section map](https://taxguru.in/income-tax/income-tax-act-2025-1961-section-mapping-cheat-sheet-sections-day.html)
(secondary).
