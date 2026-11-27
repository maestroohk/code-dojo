# Lesson 1 (and its cold rebuild): the API on a Basic plan, no slot, no health check, as ~/infra/main.bicep.
. "$DOJO_FILES/lib.sh"
infra appservice.bicep main.bicep
