# Stage 3: one root per environment (stage 2); the module has no validations or tests.
. "$DOJO_FILES/lib.sh"
. "$DOJO_FILES/stages.sh"
stage_flat
stage_module
stage_envs
