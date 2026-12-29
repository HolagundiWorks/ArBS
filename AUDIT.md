# ArBS: audit against Indian bookkeeping and tax practice

Date: 29-12-2026. Scope: a sole-proprietor architect (unregistered, composition or regular GST).
This is a self-audit by the developer's assistant, not a chartered accountant's opinion. Have an accountant
check it before relying on the books for filing.

## Legal points relied on, and how sure they are

| Point | Source | Confidence |
|---|---|---|
| Architecture is a "specified profession" that must keep books (Income-tax Act 2025, s.62) | [eztax s.62](https://eztax.in/income-tax-act-2025/section-62) | Secondary reproduction |
| Books: cash book, journal (mercantile), ledger, copies of bills/receipts and originals of expenses of ₹250 or more; 7 tax years; daily backup on servers in India for electronic books (Rules 2026, r.46) | [Patron Accounting](https://www.patronaccounting.com/blog/books-of-account-rules-2026-rule-46) | **Unverified**: notified rule text not read |
| CGST r.56: advances account; no erasing or overwriting; electronic records keep a log of edits and deletions | [CBIC r.56](https://taxinformation.cbic.gov.in/content/html/tax_repository/gst/rules/cgst_rules/active/chapter7/rule56_v1.00.html) | Search extract of official text |
| GST records kept 72 months from the annual return due date | secondary summaries | Secondary |
| Credit note tax adjustment by 30 November after the year of supply (s.34) | [summary](https://busy.in/gst/guide-to-a-credit-note-under-gst/) | Secondary |

## Met

- Day book (journal) with debit and credit, client / consultant / employee / expense ledgers, cash book, bank book.
- Trial balance, income and expenditure account, salary register, payslips.
- Serially numbered tax invoices (original and duplicate), bills of supply, receipts register, proformas kept outside the books.
- Credit notes against invoices, carried into dues, ledgers, turnover and GST totals.
- Edit log: additions, changes (old and new value) and deletions recorded at every save; no switch to turn it off.
- GST summaries by period, SAC summary, TDS receivable party-wise against 26AS, turnover limit warnings.
- Deposits, drawings and equipment kept out of expenditure.

## Also met since the accountant-style review (see CA-AUDIT.md)

- Cash or mercantile basis, balance sheet, journal vouchers, opening balances, fixed assets and depreciation, period lock.
- Advances with receipt vouchers, reverse-charge purchases with self-invoices, debit notes, refunds, exports under LUT.
- Challans and filed returns recorded; bank reconciliation statement; expense bills attached; backup to a chosen folder.

## Partly met

- **Edit log**: the data file is on your own computer. Someone with the password could alter the file outside ArBS. It is a record, not proof against tampering.
- **Backups**: daily copies and your chosen backup folder. Keep that folder on another disk or on storage located in India.
- **Retention**: ArBS deletes no records; keeping the computer and copies for 7 years or more is up to you.
- **Input credit**: recorded, not matched with GSTR-2B.

## Not met

1. GSTR-1 / 3B / CMP-08 / GSTR-4 upload files (JSON) and GSTR-9. Reports are for typing into the portal.
2. E-invoicing and e-way bills (e-invoicing applies only above a turnover limit a small practice is unlikely to reach).
3. TDS returns (24Q/26Q) and Form 16/16A; PF and ESI return files.
4. Income tax computation, on salaries or for the practice, including presumptive taxation.
