# ArBS: GST consultant's review

29-12-2026. Done the way a GST consultant would review a client's billing and return working, by an AI assistant.
**It is not a professional's certificate or opinion.** Have a practising GST consultant confirm it.

## Status after fixes (29-12-2026)

The findings below are as first reported. Fixes were checked with automated tests on made-up data; no GST consultant
has reviewed them.

| Finding | Status |
|---------|--------|
| G1, G3, G5 to G13, G16 to G19, G26, G28, G29 | Fixed |
| G2 | Fixed for new entries: taxable income now needs an invoice. Old unbilled entries are shown in GSTR-1 and 3B with a warning |
| G4 | Fixed: enter the consultant's invoice number on the fee |
| G14, G20 | Fixed. Export with IGST is a tick on the bill |
| G15 | Partly: set-off by tax head is shown and GSTR-9 carries credit month to month; the Filing report and GSTR-3B file leave brought-forward credit to the portal ledger; the books do not net the GST accounts |
| G21 | Fixed: a purchase that looks blocked is asked about on saving and listed in the report. It goes by words, so check it |
| G22 | Fixed: rule 42 by use and month, year-end recalculation in the March return, rule 43 over 60 months |
| G23 | Fixed: expenses can be marked unpaid or paid later; 180-day reversal and reclaim |
| G24 | Fixed: GST claimed is entered on the asset |
| G25 | Fixed: reads the portal JSON or zip, and CSV |
| G27 | Fixed by due date: once GSTR-1 for the period has fallen due, a bill cannot be cancelled |
| G30 | Fixed: GSTR-9 working, interest and late fee calculator, LUT and GSTR-9 reminders |
| G31 | GSTR-1, GSTR-3B and e-invoice JSON files, IRN recording. **Not yet tried on the portal** |

## Opinion

- **Billing documents:** usable for ordinary domestic fee invoices and bills of supply.
- **Return working (GSTR-1, 3B, CMP-08):** **not fit to file from without correction.** One table is blank in the
  ordinary case, input credit can be wrong, and several tables a return needs are absent.

"Tested" below means reproduced on made-up data. "Read" means seen in the code only.

## A. Wrong figures or blank fields

| # | Finding | Evidence | What happens | Severity |
|---|---------|----------|--------------|----------|
| G1 | Service-code summary (table 12) has a **blank SAC** for ordinary fee invoices; the default 998321 is not applied there | Tested: ₹1,000 bill shows SAC empty | Table cannot be filed as shown | Critical |
| G2 | Income with no bill is added to 3B 3.1(a) but to no GSTR-1 table | Tested: ₹50,000 in 3B, GSTR-1 "None" | 3B outward tax now comes from GSTR-1 and cannot be edited on the portal (advisory, see sources), so the two cannot agree. A taxable supply needs an invoice | High |
| G3 | Consultant's GST credit: claimed when **paid**, while the books claim it when the fee is **entered** (mercantile) | Tested: June books ₹19,800, June 3B ₹0 | Books and returns disagree; credit claimed late | High |
| G4 | Consultant's GSTIN is not carried to the credit list, and there is no field for their invoice number | Tested: shows MISSING although GSTIN is entered | Cannot match with GSTR-2B | High |
| G5 | Reverse charge is always split into CGST and SGST | Tested: Maharashtra supplier, no IGST | Wrong tax head; paid to the wrong government | High |
| G6 | Changing GST status redraws old filing reports | Tested: composition year, viewed as Regular, shows 3.1(a) = 0 | Filed periods cannot be reproduced | High |
| G7 | Credit note after 30 November of the next year still reduces tax | Tested: 2025-26 bill, December 2026 note, 3B minus ₹9,000 tax. The form only warns | Tax short paid (s.34) | High |
| G8 | Advance received and billed in the same month is still listed in 11A | Tested | Table 11A overstated; only unadjusted advances belong there | Medium |

## B. Missing from the returns

| # | Missing | Evidence | Severity |
|---|---------|----------|----------|
| G9 | **B2C Large** (GSTR-1 table 5): inter-state bills above ₹1 lakh to unregistered clients must be listed one by one | Tested: ₹3 lakh bill is merged into the State total | High |
| G10 | GSTR-3B table 3.2 (inter-state supplies to unregistered persons, by State) | Tested | High |
| G11 | GSTR-1 table 8 (exempt and nil-rated) | Tested | Medium |
| G12 | Table 12 split into B2B and B2C | Read | Medium |
| G13 | Table 13 leaves out receipt vouchers, refund vouchers, self-invoices and payment vouchers | Tested: advance received, not listed | Medium |
| G14 | 11A/11B give totals only, not by place of supply and rate; credit notes to large unregistered bills have no table | Read | Medium |
| G15 | Partly: set-off by tax head is shown and GSTR-9 carries credit month to month; the Filing report and GSTR-3B file leave brought-forward credit to the portal ledger; the books do not net the GST accounts |
| G16 | Composition: advances and reverse-charge tax are left out of CMP-08 | Tested: ₹1,00,000 advance and ₹1,800 reverse charge show tax payable ₹0 | High (composition) |

## C. Documents

| # | Finding | Evidence | Severity |
|---|---------|----------|----------|
| G17 | Receipt voucher has no place of supply or reverse-charge statement (rule 50) | Tested | Medium |
| G18 | No **refund voucher** (rule 51): a refunded advance only marks the receipt voucher | Tested | Medium |
| G19 | No **payment voucher** for reverse-charge purchases (s.31(3)(g)) | Read | Medium |
| G20 | Export bills: no client country, place of supply prints as our State, a blank LUT number is accepted, no option to export with IGST paid | Tested (first three) | Medium, if you have foreign or SEZ clients |

## D. Input tax credit

| # | Finding | Evidence | Severity |
|---|---------|----------|----------|
| G21 | Fixed: a purchase that looks blocked is asked about on saving and listed in the report. It goes by words, so check it |
| G22 | Fixed: rule 42 by use and month, year-end recalculation in the March return, rule 43 over 60 months |
| G23 | Fixed: expenses can be marked unpaid or paid later; 180-day reversal and reclaim |
| G24 | Credit on a fixed asset cannot be recorded: assets have no GST field | Read | Medium |
| G25 | Fixed: reads the portal JSON or zip, and CSV |

## E. Rules and controls

| # | Finding | Evidence | Severity |
|---|---------|----------|----------|
| G26 | Composition billing continues after eligibility is lost; only a warning | Tested: ₹60 lakh last year, Bill of Supply still issued | High |
| G27 | A filed month's bill can be cancelled unless you have set the period lock | Tested: last year's bill cancelled | Medium |
| G28 | **GST TDS by government clients (s.51, usually 2%)** has no field. Entered as TDS it would appear in the 26AS match | Read | High if you do government work |
| G29 | A bill can be issued with no SAC if the default is cleared | Tested | Low |
| G30 | Fixed: GSTR-9 working, interest and late fee calculator, LUT and GSTR-9 reminders |
| G31 | GSTR-1, GSTR-3B and e-invoice JSON files, IRN recording. **Not yet tried on the portal** |

## What holds up

Place of supply by property location, CGST/SGST against IGST on ordinary bills, composition and unregistered bills
carrying no tax, serial numbering within 16 characters, duplicate copy, credit and debit notes against an invoice,
tax on advances for regular taxpayers, self-invoice, rent treatment (residential, commercial, reverse charge),
registration and composition limit warnings, monthly, QRMP and composition due dates.

## Order of fixing

1. G1, G3, G4, G5 (wrong or blank today).
2. G9 to G11, G2, G8 (tables the return needs).
3. G15, G21, G22, G25 (input credit and set-off).
4. G6, G7, G26, G27 (protect filed periods and eligibility).
5. Vouchers, composition, government TDS, exports.

## Sources and confidence

Secondary sources (not the notifications or portal text; verify before relying):
[3B Table 3.2 locked](https://taxguru.in/goods-and-service-tax/gstn-advisory-reporting-values-table-3-2-gstr-3b-faqs.html),
[3B outward liability locked](https://progst.in/blog/reduce-gst-errors-using-automation),
[table 12 split](https://www.caclubindia.com/articles/the-hsn-reporting-changes-in-table12-of-gstr1-53570.asp),
[B2C Large ₹1 lakh](https://billbabu.com/blog/b2c-invoice-gst-b2cl-limit),
[e-invoicing ₹5 crore](https://cour.pro/gst-e-invoice-threshold-india-2026),
[rule 37](https://cleartax.in/s/rule-37-of-cgst-sgst-rules-itc-reversal-180-days),
[composition and rent](https://silviaconsulting.in/articles/composition-dealer-rcm-rent/).

Rules 42, 43, 46, 50, 51, and sections 16(4), 17(5), 31(3), 34 and 51 are cited from general knowledge and were not
looked up for this review. No real books or filed returns were examined.
