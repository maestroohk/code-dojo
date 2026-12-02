# Lesson 3: the deploy identity's federated credential trusts the main branch, but the job runs in the production
# environment. Also the workflow that uses it.
. "$DOJO_FILES/lib.sh"
infra federation.bicep deploy.yml
mv ~/infra/federation.bicep ~/infra/main.bicep
mkdir -p ~/shop/.github/workflows
mv ~/infra/deploy.yml ~/shop/.github/workflows/deploy.yml
