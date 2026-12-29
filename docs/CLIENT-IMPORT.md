# Importing clients

Clients > **Import from Excel or CSV** reads `.xlsx`, `.xls` and `.csv`. Only the first sheet is read.
**More actions > Format to fill in** on the same page saves a blank file; [client-import-format.csv](client-import-format.csv) is the same.

The first row names the columns. Their order does not matter and only `Name` is required.

| Column | What to write |
|--------|---------------|
| Name | Client's name. Required |
| Type of income | `Professional fees` (also if blank), `Residential house rent`, `Commercial rent`, `Commission`, `Interest` or `Other income` |
| HSN/SAC | 4 to 8 digits. Blank: the usual code of the type of income |
| Contact person | |
| Address | |
| Town | Needed for an e-invoice |
| PIN code | Needed for an e-invoice |
| State | Name (`Karnataka`) or GST code (`29`). Blank: taken from the GSTIN, else your own State |
| Country | Only for a client outside India |
| Phone | |
| Email | |
| PAN | |
| GSTIN | 15 characters; its first two digits must match the State |
| TAN | If the client deducts TDS |

- A name already on your list is left as it is, and so is a repeat within the file.
- If any row is wrong, nothing is imported and the rows are listed.
- You see how many clients will be added before anything is saved.
- The example row is ignored.
