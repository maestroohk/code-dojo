# Module 8 scenarios. The argument picks one:
#   migrate  ~/infra/api, applied with Terraform, in Git: to be moved to OpenTofu
#   encrypt  ~/infra/deploy, managed with OpenTofu, its state (and backup) in plain text with a DB password inside
#   early    ~/infra/web, one folder whose dev state is the default terraform.tfstate; prod needs a state of its own
#   policy   ~/infra/policy: the team's plan policy, two real plan JSONs, and an approved secret rotation
. "$DOJO_FILES/lib.sh"
mode=${1:-migrate}
tofuinit() { (cd "$1" && tofu init -input=false -no-color >/dev/null); }
tofuapply() { (cd "$1" && tofu apply -input=false -auto-approve -no-color "${@:2}" >/dev/null); }
versions() {
  cat > versions.tf <<'EOF'
terraform {
  required_version = ">= 1.10"
  required_providers {
    local  = { source = "hashicorp/local", version = "~> 2.9" }
    random = { source = "hashicorp/random", version = "~> 3.9" }
  }
}
EOF
}
case $mode in
  migrate)
    mkdir -p ~/infra/api && cd ~/infra/api && versions
    cat > main.tf <<'EOF'
resource "random_pet" "api" {
  length = 2
}

resource "local_file" "api_conf" {
  filename = "${path.module}/out/api.conf"
  content  = "name=${random_pet.api.id}\n"
}
EOF
    tfinit . && tfapply .
    printf '.terraform/\n*.tfstate\n*.tfstate.*\nout/\nTICKET.txt\n' > .gitignore
    printf 'PLAT-777: the platform team moves to OpenTofu. Switch ~/infra/api over; the API keeps its name.\n' > TICKET.txt
    git init -q . && git add -A && git commit -qm "API config (Terraform)"
    note pet "$(terraform state show -no-color random_pet.api | sed -n 's/^ *id *= *"\(.*\)"/\1/p')"
    ;;
  encrypt)
    mkdir -p ~/infra/deploy && cd ~/infra/deploy && versions
    cat > main.tf <<'EOF'
resource "random_password" "db" {
  length  = 24
  special = false
}

resource "local_file" "motd" {
  filename = "${path.module}/out/motd.txt"
  content  = "deploy host\n"
}
EOF
    tofuinit . && tofuapply .
    sed -i 's/deploy host/deploy host (managed by OpenTofu)/' main.tf && tofuapply .
    note pw "$(jq -r '.resources[] | select(.type == "random_password") | .instances[0].attributes.result' terraform.tfstate)"
    head -c 32 /dev/urandom | base64 | tr -dc 'a-zA-Z0-9' | head -c 32 > ~/.state-passphrase
    chmod 600 ~/.state-passphrase
    printf 'SEC-410: the deploy state holds the DB password in plain text. Encrypt it at rest (key: ~/.state-passphrase).\n' > TICKET.txt
    ;;
  early)
    mkdir -p ~/infra/web && cd ~/infra/web && versions
    cat > main.tf <<'EOF'
variable "env" {
  type = string

  validation {
    condition     = contains(["dev", "prod"], var.env)
    error_message = "env must be dev or prod."
  }
}

resource "random_pet" "web" {
  prefix = var.env
}

resource "local_file" "web_conf" {
  filename = "${path.module}/out/${var.env}/web.conf"
  content  = "name=${random_pet.web.id}\nreplicas=${var.env == "prod" ? 3 : 1}\n"
}
EOF
    tofuinit . && tofuapply . -var env=dev
    note devpet "$(tofu state show -no-color random_pet.web | sed -n 's/^ *id *= *"\(.*\)"/\1/p')"
    ;;
  policy)
    mkdir -p ~/infra/policy/plans ~/infra/policy/policy && mkdir -p /tmp/pp && cd /tmp/pp && versions
    cat > main.tf <<'EOF'
resource "random_password" "db" {
  length  = 24
  special = false
}

resource "tls_private_key" "api" {
  algorithm = "ED25519"
}

resource "local_file" "motd" {
  filename = "${path.module}/out/motd.txt"
  content  = "hello\n"
}
EOF
    sed -i 's|^    random = |    tls    = { source = "hashicorp/tls", version = "~> 4.4" }\n    random = |' versions.tf
    tfinit . && tfapply .
    sed -i 's/hello/hello, world/' main.tf
    terraform plan -input=false -no-color -out=safe.tfplan >/dev/null
    terraform show -json safe.tfplan > ~/infra/policy/plans/safe.json
    # CHG-2291: the approved rotation of the database password (a longer password replaces the old one).
    sed -i 's/length  = 24/length  = 32/' main.tf
    terraform plan -input=false -no-color -out=rotate.tfplan >/dev/null
    terraform show -json rotate.tfplan > ~/infra/policy/plans/rotate.json
    cd ~/infra/policy && rm -rf /tmp/pp
    cat > policy/plan.rego <<'EOF'
package main

import rego.v1

secrets := {"random_password", "tls_private_key"}

deny contains msg if {
  some rc in input.resource_changes
  rc.type in secrets
  "delete" in rc.change.actions
  msg := sprintf("%s would be destroyed or replaced: rotate secrets with an approved change", [rc.address])
}
EOF
    cat > README.md <<'EOF'
# Plan policies

CI runs, on the JSON of every pull request's plan:

    conftest test plans/<pr>.json -p policy -d exceptions

`policy/` holds the rules (package `main`), `exceptions/` the approved exceptions as JSON data.
`conftest verify -p policy` runs the rules' unit tests.
EOF
    printf 'CHG-2291 (approved): rotate the database password (random_password.db) this Thursday.\n' > TICKET.txt
    ;;
esac
