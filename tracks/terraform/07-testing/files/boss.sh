# Module 7 boss: ~/infra/naming as a Git repo with a Makefile CI. The argument is the step:
#   1  CI is red: two test files are wrong (a plan run asserting an apply-time value, expect_failures on the wrong object)
#   2  CI is green (step 1 done); v2 needs a region
#   3  v2 is done; make ci also checks formatting and must leave a JUnit report for the CI server
. "$DOJO_FILES/lib.sh"
step=${1:-1}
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
module_v1() {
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
      error_message = "app must be at most 20 characters."
    }
  }
}

output "name" {
  value = local.name
}
EOF
}
module_v2() {
  module_v1
  sed -i 's|^resource "random_pet"|variable "region" {\n  type        = string\n  description = "Where the app runs."\n  default     = "eu-west-1"\n\n  validation {\n    condition     = contains(["eu-west-1", "eu-central-1"], var.region)\n    error_message = "region must be eu-west-1 or eu-central-1."\n  }\n}\n\nresource "random_pet"|' main.tf
  sed -i 's|replicas=${var.env == "prod" ? 3 : 1}\\n"|replicas=${var.env == "prod" ? 3 : 1}\\nregion=${var.region}\\n"|' main.tf
}
naming_tests() { # $1 = "plan" for the broken version
  {
    printf 'variables {\n  app = "shop"\n}\n\nrun "prod_has_three_replicas" {\n'
    [ "$1" = plan ] && printf '  command = plan\n\n'
    printf '  variables {\n    env = "prod"\n  }\n\n  assert {\n    condition     = strcontains(local_file.conf.content, "replicas=3")\n    error_message = "prod should run 3 replicas"\n  }\n}\n\nrun "dev_has_one_replica" {\n'
    [ "$1" = plan ] && printf '  command = plan\n\n'
    printf '  variables {\n    env = "dev"\n  }\n\n  assert {\n    condition     = strcontains(local_file.conf.content, "replicas=1")\n    error_message = "dev should run 1 replica"\n  }\n}\n'
  } > tests/naming.tftest.hcl
}
guards_tests() { # $1 = the object the env test expects
  cat > tests/guards.tftest.hcl <<EOF
variables {
  app = "shop"
  env = "dev"
}

run "valid" {
  command = plan
}

run "rejects_qa" {
  command = plan

  variables {
    env = "qa"
  }

  expect_failures = [$1]
}

run "rejects_long_app" {
  command = plan

  variables {
    app = "a-very-long-application-name"
  }

  expect_failures = [local_file.conf]
}
EOF
}
region_tests() {
  cat > tests/region.tftest.hcl <<'EOF'
mock_provider "random" {
  override_during = plan

  mock_resource "random_pet" {
    defaults = {
      id = "otter"
    }
  }
}

variables {
  app = "shop"
  env = "dev"
}

run "region_in_file" {
  command = plan

  variables {
    region = "eu-central-1"
  }

  assert {
    condition     = local_file.conf.content == "name=shop-dev-otter\nreplicas=1\nregion=eu-central-1\n"
    error_message = "content is ${local_file.conf.content}"
  }
}

run "rejects_us_east_1" {
  command = plan

  variables {
    region = "us-east-1"
  }

  expect_failures = [var.region]
}
EOF
}
cat > Makefile <<'EOF'
# What CI runs on every pull request: make ci
TF ?= terraform

ci: validate test

validate:
	$(TF) init -input=false -no-color >/dev/null && $(TF) validate -no-color

test:
	$(TF) test -no-color

.PHONY: ci validate test
EOF
printf '.terraform/\n*.tfstate\n*.tfstate.*\nout/\n' > .gitignore
case $step in
  1) module_v1; naming_tests plan; guards_tests local_file.conf ;;
  2) module_v1; naming_tests apply; guards_tests var.env ;;
  3) module_v2; naming_tests apply; guards_tests var.env; region_tests
     # The v2 pull request came in badly formatted.
     sed -i 's/^  app = "shop"$/  app    =    "shop"/' tests/region.tftest.hcl
     sed -i 's/^ci: validate test$/ci: fmt validate test/; s/^\.PHONY: ci validate test$/.PHONY: ci fmt validate test/' Makefile
     printf '\nfmt:\n\t$(TF) fmt -recursive -check -diff\n' >> Makefile ;;
esac
tfinit .
git init -q . && git add -A && git commit -qm "naming module" && git tag v1.0.0
note main "$(sha256sum main.tf | cut -d' ' -f1)"
