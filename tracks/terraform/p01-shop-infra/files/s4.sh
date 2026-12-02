# Stage 4: the module is tested (stage 3). CI gets a Makefile; tflint is set up; the policy folder is empty, and the
# prod root has a leftover the linter will find.
. "$DOJO_FILES/lib.sh"
. "$DOJO_FILES/stages.sh"
stage_flat
stage_module
stage_envs
stage_tests
cd $R
cat > .tflint.hcl <<'EOF'
plugin "terraform" {
  enabled = true
  preset  = "recommended"
}
EOF
cat > Makefile <<'EOF'
# What CI runs on every pull request: make ci. Cheapest checks first.
TF   ?= terraform
ENVS := dev prod

ci: fmt lint validate test plan policy

fmt:
	$(TF) fmt -recursive -check -diff

lint:
	tflint --recursive --no-color

validate:
	for e in $(ENVS); do (cd envs/$$e && $(TF) init -input=false -no-color >/dev/null && $(TF) validate -no-color) || exit 1; done

test:
	cd modules/web && $(TF) init -input=false -no-color >/dev/null && $(TF) test -no-color

# The plans the merge job will apply, as JSON for the policy.
plan:
	mkdir -p out
	for e in $(ENVS); do (cd envs/$$e && $(TF) plan -input=false -no-color -out=tfplan >/dev/null && $(TF) show -json tfplan > ../../out/$$e.json) || exit 1; done

policy:
	conftest verify -p policy --no-color
	conftest test out/*.json -p policy --no-color

.PHONY: ci fmt lint validate test plan policy
EOF
mkdir -p policy
sed -i '1i variable "region" {\n  type    = string\n  default = "eu-west-1"\n}\n' envs/prod/main.tf
commit "CI: a Makefile for every pull request"
note ci "$(cat Makefile .tflint.hcl | sha256sum | cut -d' ' -f1)"
