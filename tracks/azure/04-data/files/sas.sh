# Lesson 2 (and its cold rebuild): Azurite with a private invoices container and one invoice in it.
. "$DOJO_FILES/lib.sh"
dojo-azurite up
az storage container create -n invoices --connection-string "$AZURITE_CONNECTION_STRING" -o none
blob invoices 2026/inv-0042.pdf "Invoice 2026-0042 for Contoso Retail: 3 x keyboard, EUR 147.00"
