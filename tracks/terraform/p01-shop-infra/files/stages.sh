# The project's stages (sourced after lib.sh). Each sN.sh builds the repository ~/shop-infra as the stages before N
# left it, using these functions, so a learner can start any stage. The web tier is a random_pet (the server's name)
# and a config file; the database password is a random_password.
R=~/shop-infra
versions() { # $1 = folder
  cat > "$1/versions.tf" <<'EOF'
terraform {
  required_version = ">= 1.10"
  required_providers {
    local  = { source = "hashicorp/local", version = "~> 2.9" }
    random = { source = "hashicorp/random", version = "~> 3.9" }
  }
}
EOF
}
commit() { (cd $R && git add -A && git commit -qm "$1"); }

stage_flat() { # the starting point: one flat root module, dev applied
  mkdir -p $R && cd $R && versions .
  cat > main.tf <<'EOF'
variable "env" {
  type    = string
  default = "dev"
}

resource "random_pet" "web" {
  length = 2
  prefix = var.env
}

resource "local_file" "web_conf" {
  filename = "${path.root}/out/${var.env}/web.conf"
  content  = "name=${random_pet.web.id}\nreplicas=${var.env == "prod" ? 3 : 1}\n"
}

output "web_name" {
  value = random_pet.web.id
}
EOF
  printf '.terraform/\n*.tfstate\n*.tfstate.*\ntfplan\n*.tfplan\nout/\n' > .gitignore
  tfinit . && tfapply .
  note devpet "$(jq -r '.resources[] | select(.type == "random_pet") | .instances[0].attributes.id' terraform.tfstate)"
  git init -q . && commit "shop infra: dev web tier"
}

module_web() { # the module as stage 1 builds it; $1 = "guards" adds stage 3's validations
  mkdir -p $R/modules/web
  cat > $R/modules/web/main.tf <<'EOF'
variable "env" {
  type        = string
  description = "The environment: names the server and the config folder."
}

variable "replicas" {
  type        = number
  description = "How many web servers run."
}

resource "random_pet" "this" {
  length = 2
  prefix = var.env
}

resource "local_file" "conf" {
  filename = "${path.root}/out/${var.env}/web.conf"
  content  = "name=${random_pet.this.id}\nreplicas=${var.replicas}\n"
}

output "name" {
  description = "The web server's name."
  value       = random_pet.this.id
}

output "conf_file" {
  description = "Path of the rendered config file."
  value       = local_file.conf.filename
}
EOF
  versions $R/modules/web
  if [ "${1:-}" = guards ]; then
    python3 - "$R/modules/web/main.tf" <<'PY'
import sys
p = sys.argv[1]
s = open(p).read()
s = s.replace('  description = "The environment: names the server and the config folder."\n}',
  '  description = "The environment: names the server and the config folder."\n\n  validation {\n    condition     = contains(["dev", "staging", "prod"], var.env)\n    error_message = "env must be dev, staging or prod."\n  }\n}')
s = s.replace('  description = "How many web servers run."\n}',
  '  description = "How many web servers run."\n\n  validation {\n    condition     = var.replicas >= 1 && var.replicas <= 10\n    error_message = "replicas must be between 1 and 10."\n  }\n}')
open(p, "w").write(s)
PY
  fi
}

stage_module() { # stage 1 done: the root calls modules/web, moved blocks kept the server
  module_web
  cd $R
  cat > main.tf <<'EOF'
variable "env" {
  type    = string
  default = "dev"
}

module "web" {
  source   = "./modules/web"
  env      = var.env
  replicas = var.env == "prod" ? 3 : 1
}

moved {
  from = random_pet.web
  to   = module.web.random_pet.this
}

moved {
  from = local_file.web_conf
  to   = module.web.local_file.conf
}

output "web_name" {
  value = module.web.name
}
EOF
  tfinit . && tfapply .
  commit "Extract the web module"
}

env_root() { # $1 = env, $2 = replicas
  mkdir -p $R/envs/$1 && versions $R/envs/$1
  cat > $R/envs/$1/main.tf <<EOF
module "web" {
  source   = "../../modules/web"
  env      = "$1"
  replicas = $2
}

output "web_name" {
  value = module.web.name
}
EOF
}

stage_envs() { # stage 2 done: envs/dev (with the old state) and envs/prod, nothing at the root
  cd $R
  env_root dev 1 && env_root prod 3
  mv terraform.tfstate envs/dev/terraform.tfstate
  rm -rf main.tf versions.tf .terraform .terraform.lock.hcl terraform.tfstate.backup out
  tfinit envs/dev && tfapply envs/dev && tfinit envs/prod && tfapply envs/prod
  commit "One root module per environment"
}

stage_tests() { # stage 3 done: validations and tests in the module
  module_web guards
  mkdir -p $R/modules/web/tests
  cat > $R/modules/web/tests/web.tftest.hcl <<'EOF'
mock_provider "random" {
  override_during = plan

  mock_resource "random_pet" {
    defaults = {
      id = "prod-quiet-otter"
    }
  }
}

variables {
  env      = "prod"
  replicas = 3
}

run "prod_file" {
  command = plan

  assert {
    condition     = local_file.conf.filename == "./out/prod/web.conf"
    error_message = "file is ${local_file.conf.filename}"
  }

  assert {
    condition     = local_file.conf.content == "name=prod-quiet-otter\nreplicas=3\n"
    error_message = "content is ${local_file.conf.content}"
  }
}

run "rejects_qa" {
  command = plan

  variables {
    env = "qa"
  }

  expect_failures = [var.env]
}

run "rejects_zero_replicas" {
  command = plan

  variables {
    replicas = 0
  }

  expect_failures = [var.replicas]
}
EOF
  tfinit $R/modules/web
  for e in dev prod; do tfinit $R/envs/$e; done
  commit "Validations and tests for the web module"
}
