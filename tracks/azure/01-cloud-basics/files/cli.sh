# Lesson 3 (and its cold rebuild): Azurite with four blob containers, two of them readable by anyone.
. "$DOJO_FILES/lib.sh"
dojo-azurite up
cs="$AZURITE_CONNECTION_STRING"
for c in invoices:off product-images:blob exports:container logs:off; do
  az storage container create -n "${c%%:*}" --public-access "${c##*:}" --connection-string "$cs" -o none
done
az storage container metadata update -n exports --metadata owner=data-team --connection-string "$cs" -o none
echo "Invoice 2026-0042: 3 x keyboard" > /tmp/inv.txt
az storage blob upload -c exports -n customers-2026-11.csv -f /tmp/inv.txt --connection-string "$cs" --no-progress -o none
