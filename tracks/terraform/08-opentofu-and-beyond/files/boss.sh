# Module 8 boss: ~/infra/shop-api, a Git repository with a Makefile CI. The argument is the step:
#   1  applied with Terraform, state in plain text with the DB password: move to OpenTofu, encrypted
#   2  step 1 done; CI (make ci) still calls terraform and its tests use a Terraform-only argument
#   3  step 2 done; CHG-3001: the approved rotation of the DB password, through the policy gate
. "$DOJO_FILES/lib.sh"
step=${1:-1}
mkdir -p ~/infra/shop-api/tests ~/infra/shop-api/policy && cd ~/infra/shop-api
head -c 32 /dev/urandom | base64 | tr -dc 'a-zA-Z0-9' | head -c 32 > ~/.state-passphrase
chmod 600 ~/.state-passphrase
export TF_VAR_state_passphrase=$(cat ~/.state-passphrase)
cat > versions.tf <<'EOF'
terraform {
  required_version = ">= 1.10"
  required_providers {
    local  = { source = "hashicorp/local", version = "~> 2.9" }
    random = { source = "hashicorp/random", version = "~> 3.9" }
  }
}
EOF
cat > main.tf <<'EOF'
variable "env" {
  type    = string
  default = "prod"
}

resource "random_pet" "api" {
  length = 2
  prefix = var.env
}

resource "random_password" "db" {
  length  = 24
  special = false
}

resource "local_file" "api_conf" {
  filename = "${path.module}/out/api.conf"
  content  = "name=${random_pet.api.id}\n"
}

output "name" {
  value = random_pet.api.id
}
EOF
cat > tests/name.tftest.hcl <<'EOF'
mock_provider "random" {
  override_during = plan

  mock_resource "random_pet" {
    defaults = {
      id = "prod-quiet-otter"
    }
  }
}

run "name_is_the_pet" {
  command = plan

  assert {
    condition     = local_file.api_conf.content == "name=prod-quiet-otter\n"
    error_message = "content is ${local_file.api_conf.content}"
  }
}
EOF
cat > policy/plan.rego <<'EOF'
package main

import rego.v1

secrets := {"random_password", "tls_private_key"}

deny contains msg if {
  some rc in input.resource_changes
  rc.type in secrets
  "delete" in rc.change.actions
  not approved(rc.address)
  msg := sprintf("%s would be destroyed or replaced: rotate secrets with an approved change", [rc.address])
}

approved(address) if {
  some e in data.exceptions
  e.address == address
  e.ticket != ""
}
EOF
cat > policy/plan_test.rego <<'EOF'
package main

import rego.v1

replacing(address, type) := {"resource_changes": [{"address": address, "type": type, "change": {"actions": ["delete", "create"]}}]}

test_replacing_a_secret_is_denied if {
  count(deny) == 1 with input as replacing("random_password.db", "random_password")
}

test_an_approved_rotation_is_allowed if {
  count(deny) == 0 with input as replacing("random_password.db", "random_password")
    with data.exceptions as [{"address": "random_password.db", "ticket": "CHG-1"}]
}
EOF
mkdir -p exceptions && printf '{"exceptions": []}\n' > exceptions/approved.json
cat > Makefile <<'EOF'
# What CI runs on every pull request: make ci. The plan it checks is the one the merge job applies (tfplan).
TF ?= terraform

ci: fmt validate test policy

fmt:
	$(TF) fmt -recursive -check -diff

validate:
	$(TF) init -input=false -no-color >/dev/null && $(TF) validate -no-color

test:
	$(TF) test -no-color

policy:
	mkdir -p out
	$(TF) plan -input=false -no-color -out=tfplan >/dev/null
	$(TF) show -json tfplan > out/plan.json
	conftest verify -p policy --no-color
	conftest test out/plan.json -p policy -d exceptions --no-color

.PHONY: ci fmt validate test policy
EOF
printf '.terraform/\n*.tfstate\n*.tfstate.*\ntfplan\nout/\nTICKET.txt\n' > .gitignore
encryption() {
  cat > encryption.tf <<'EOF'
variable "state_passphrase" {
  type      = string
  sensitive = true
}

terraform {
  encryption {
    key_provider "pbkdf2" "team" {
      passphrase = var.state_passphrase
    }

    method "aes_gcm" "team" {
      keys = key_provider.pbkdf2.team
    }

    state {
      method   = method.aes_gcm.team
      enforced = true
    }
  }
}
EOF
  # Step 3: saved plans are encrypted too (step 2's work).
  [ "$step" = 3 ] && python3 - <<'PY'
p = "encryption.tf"
s = open(p).read()
s = s.replace("      enforced = true\n    }\n  }\n}\n", "      enforced = true\n    }\n\n    plan {\n      method   = method.aes_gcm.team\n      enforced = true\n    }\n  }\n}\n")
open(p, "w").write(s)
PY
  true
}
if [ "$step" = 1 ]; then
  tfinit . && tfapply .
  note pw "$(jq -r '.resources[] | select(.type == "random_password") | .instances[0].attributes.result' terraform.tfstate)"
  note pet "$(jq -r '.resources[] | select(.type == "random_pet") | .instances[0].attributes.id' terraform.tfstate)"
  cp terraform.tfstate terraform.tfstate.backup # what the next apply leaves behind anyway
  printf 'PLAT-800: shop-api moves to OpenTofu, and its state (it holds the DB password) must be encrypted at rest.\nThe team key is ~/.state-passphrase.\n' > TICKET.txt
  git init -q . && git add -A && git commit -qm "shop-api (Terraform)"
else
  encryption
  sed -i '/override_during = plan/,+1d' tests/name.tftest.hcl
  [ "$step" = 3 ] && sed -i 's/^TF ?= terraform$/TF ?= tofu/' Makefile
  (tofu init -input=false -no-color >/dev/null && tofu apply -input=false -auto-approve -no-color >/dev/null)
  rm -f terraform.tfstate.backup
  note pw "$(tofu show -json | jq -r '.values.root_module.resources[] | select(.type == "random_password") | .values.result')"
  note pet "$(tofu show -json | jq -r '.values.root_module.resources[] | select(.type == "random_pet") | .values.id')"
  [ "$step" = 2 ] && printf 'PLAT-801: CI still calls terraform. Make `make ci` run OpenTofu, green, and encrypt the saved plan it hands to the apply job.\n' > TICKET.txt
  [ "$step" = 3 ] && printf 'CHG-3001 (approved): rotate the shop-api database password to 32 characters. Through CI, as always.\n' > TICKET.txt
  git init -q . && git add -A && git commit -qm "shop-api on OpenTofu, encrypted"
fi
