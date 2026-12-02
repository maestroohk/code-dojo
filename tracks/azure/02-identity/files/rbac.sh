# Lesson 2 (and its cold rebuild): a template that grants the API Contributor on the resource group.
. "$DOJO_FILES/lib.sh"
infra rbac.bicep
mv ~/infra/rbac.bicep ~/infra/main.bicep
