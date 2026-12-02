# Module 7 scenarios: ~/infra/naming, the team's naming module (a name <app>-<env>-<pet> and a config file per
# environment). The argument picks what is already there:
#   write         the module, initialised, no tests yet
#   unknown       plus a test file that fails with "Unknown condition value" (a plan run asserting an apply-time value)
#   mocks         the module, no tests (the exact name has to be tested in plan runs)
#   inconsistent  plus a test file whose override applies during plan to an apply run ("inconsistent final plan")
#   guards        the module without its validation and precondition
. "$DOJO_FILES/lib.sh"
mode=${1:-write}
mkdir -p ~/infra/naming/tests && cd ~/infra/naming
cat > versions.tf <<'EOF'
terraform {
  required_version = ">= 1.10"
  required_providers {
    local  = { source = "hashicorp/local", version = "~> 2.9" }
    random = { source = "hashicorp/random", version = "~> 3.9" }
  }
}
EOF
if [ "$mode" = guards ]; then
  cat > main.tf <<'EOF'
variable "app" {
  type        = string
  description = "Application name, lower case."
}

variable "env" {
  type        = string
  description = "dev, staging or prod."
}

resource "random_pet" "suffix" {
  length = 1
}

locals {
  name = "${var.app}-${var.env}-${random_pet.suffix.id}"
}

resource "local_file" "conf" {
  filename = "${path.module}/out/${var.env}.conf"
  content  = "name=${local.name}\nreplicas=${var.env == "prod" ? 3 : 1}\n"
}

output "name" {
  value = local.name
}
EOF
else
  cat > main.tf <<'EOF'
variable "app" {
  type        = string
  description = "Application name, lower case."
}

variable "env" {
  type        = string
  description = "dev, staging or prod."

  validation {
    condition     = contains(["dev", "staging", "prod"], var.env)
    error_message = "env must be dev, staging or prod."
  }
}

resource "random_pet" "suffix" {
  length = 1
}

locals {
  name = "${var.app}-${var.env}-${random_pet.suffix.id}"
}

resource "local_file" "conf" {
  filename = "${path.module}/out/${var.env}.conf"
  content  = "name=${local.name}\nreplicas=${var.env == "prod" ? 3 : 1}\n"

  lifecycle {
    precondition {
      condition     = length(var.app) <= 20
      error_message = "app must be at most 20 characters: names have a length limit in every cloud."
    }
  }
}

output "name" {
  value = local.name
}
EOF
fi
printf '.terraform/\n*.tfstate\n*.tfstate.*\nout/\n' > .gitignore
case $mode in
  unknown)
    cat > tests/naming.tftest.hcl <<'EOF'
variables {
  app = "shop"
}

run "prod_has_three_replicas" {
  command = plan

  variables {
    env = "prod"
  }

  assert {
    condition     = strcontains(local_file.conf.content, "replicas=3")
    error_message = "prod should run 3 replicas"
  }
}

run "dev_has_one_replica" {
  command = plan

  variables {
    env = "dev"
  }

  assert {
    condition     = strcontains(local_file.conf.content, "replicas=1")
    error_message = "dev should run 1 replica"
  }
}
EOF
    ;;
  inconsistent)
    cat > tests/content.tftest.hcl <<'EOF'
override_resource {
  target          = random_pet.suffix
  override_during = plan
  values = {
    id = "heron"
  }
}

variables {
  app = "shop"
  env = "dev"
}

run "name_in_plan" {
  command = plan

  assert {
    condition     = output.name == "shop-dev-heron"
    error_message = "name is ${output.name}"
  }
}

run "file_on_disk" {
  assert {
    condition     = local_file.conf.content == "name=shop-dev-heron\nreplicas=1\n"
    error_message = "content is ${local_file.conf.content}"
  }
}
EOF
    ;;
esac
tfinit .
note main "$(sha256sum main.tf | cut -d' ' -f1)"
