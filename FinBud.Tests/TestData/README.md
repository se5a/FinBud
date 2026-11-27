`sample-asb.csv` is entirely made up (fake bank/account numbers, payees and amounts).
It mimics the shape of an ASB CSV export: a preamble, the
`Date,Unique Id,Tran Type,Cheque Number,Payee,Memo,Amount` header, dd/MM/yyyy dates,
a UTF-8 BOM and CRLF line endings, plus deliberately bad rows (invalid date, amount and id)
and one duplicate Unique Id. Never put real statements in this folder.
