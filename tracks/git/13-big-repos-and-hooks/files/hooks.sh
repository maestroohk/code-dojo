# Lesson 3: the parcel repository, cloned, with no hooks yet.
. "$DOJO_FILES/lib.sh"
. "$DOJO_FILES/probe.sh"
cloned_parcel 12
note main "$(git rev-parse main)"
