# Shared helpers for the project's stages (sourced by the stage scripts here). They run as root in the learner's home,
# in a container with the real Azure CLI and Bicep and no network: the Bicep compiles and lints for real, and the
# checks read what it compiles to (dojo-arm). Each stage starts from the reference result of the stages before it,
# so every stage can be done on its own.
set -e -o pipefail

# lay STAGE : put the reference project of STAGE (files/ref/STAGE) in ~/shop/infra
lay() {
  rm -rf ~/shop/infra
  mkdir -p ~/shop
  cp -r "$DOJO_FILES/ref/$1" ~/shop/infra
  cat > ~/shop/README.md <<'EOF'
# shop on Azure

infra/main.bicep        the whole environment; modules/ holds one file per area
infra/main.bicepparam   the production values

Check your work:   for f in ~/shop/infra/main.bicep ~/shop/infra/modules/*.bicep; do dojo-lint "$f"; done
See the result:    dojo-arm ~/shop/infra/main.bicep | jq '.[] | {type, name, _module}'
Parameters:        bicep build-params ~/shop/infra/main.bicepparam --stdout | jq -r .parametersJson
EOF
}

echo "dojo: setting up the stage..."
