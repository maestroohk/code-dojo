# Lesson 2: production data with only the defaults for protection, and an incident note for the restore.
. "$DOJO_FILES/lib.sh"
infra recover.bicep
mkdir -p ~/incident
cat > ~/incident/note.txt <<'EOF'
INC-2291  20 Nov 2026
09:16 UTC  migration 0042 ran against shopdb in production and dropped the Discounts table.
09:15 UTC  last moment the data was known good.
Ask: restore shopdb as it was at 09:15 UTC into a new database shopdb-restored on the same server
(rg-shop-prod / sql-shop-prod), then copy the Discounts table back.
EOF
