#!/usr/bin/env bash
# Scenarios for the grpcurl terminal steps of tracks/rpc/05-grpc-in-production. dojo-grpcd (the image's catalog
# service, catalog.proto) runs on 127.0.0.1:50051 without TLS.
#   grpcd.sh explore    reflection on, auth on (token in ~/README.txt)
#   grpcd.sh slow       reflection off (the .proto is in ~/contracts), SearchProducts takes 1.5 s
set -euo pipefail
H=/home/learner
mkdir -p "$H/answers" /opt/dojo/state
case "${1:-explore}" in
explore)
  dojo-grpcd start --auth
  cat > "$H/README.txt" <<'EOF'
The catalog service runs on 127.0.0.1:50051 (plaintext, development).
Every call needs the header:   authorization: Bearer dojo-dev-token
EOF
  ;;
slow)
  dojo-grpcd start --no-reflection --search-ms 1500
  mkdir -p "$H/contracts/shop/catalog/v1"
  cp /usr/local/share/proto/shop/catalog/v1/catalog.proto "$H/contracts/shop/catalog/v1/"
  ;;
esac
: > /var/log/dojo-grpcd.log.marker
chown -R learner:learner "$H"
