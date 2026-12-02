# Lesson 1: two apps with no identity yet, as Bicep in ~/infra/main.bicep.
. "$DOJO_FILES/lib.sh"
infra apps.bicep
mv ~/infra/apps.bicep ~/infra/main.bicep
