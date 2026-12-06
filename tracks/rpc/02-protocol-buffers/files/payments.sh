#!/usr/bin/env bash
# Scenario for the protoc terminal steps of tracks/rpc/02-protocol-buffers: the payments schema in ~/proto and three
# captured payloads in ~/dlq. The payloads are encoded here by protoc itself from text format, so they are real.
#   payments.sh decode     the schema, the payloads, an empty ~/answers
set -euo pipefail
H=/home/learner
mkdir -p "$H/proto/shop/payments/v1" "$H/dlq" "$H/answers" /opt/dojo/state
cat > "$H/proto/shop/payments/v1/payments.proto" <<'EOF'
syntax = "proto3";

package shop.payments.v1;

import "google/protobuf/timestamp.proto";

option csharp_namespace = "Shop.Payments.V1";

message Payment {
  string id = 1;
  int64 amount_cents = 2;
  string currency = 3;
  oneof method {
    Card card = 4;
    BankTransfer bank_transfer = 5;
  }
  map<string, string> labels = 6;
  optional int32 discount_percent = 7;
  google.protobuf.Timestamp created_at = 8;
}

message Card {
  string last4 = 1;
  string network = 2;
}

message BankTransfer {
  string iban_last4 = 1;
}
EOF
cd "$H/proto"
enc() { protoc -I . --encode shop.payments.v1.Payment shop/payments/v1/payments.proto; }
printf '%s\n' 'id: "pay-7781" amount_cents: 12900 currency: "EUR"' 'card { last4: "4242" network: "visa" }' \
  'labels { key: "channel" value: "web" }' 'discount_percent: 0' 'created_at { seconds: 1764494100 }' | enc > "$H/dlq/pay-7781.bin"
printf '%s\n' 'id: "pay-7782" amount_cents: 4500 currency: "EUR"' 'bank_transfer { iban_last4: "0019" }' | enc > "$H/dlq/pay-7782.bin"
# A payload from a newer producer: field 9 is not in this schema yet.
{ printf '%s\n' 'id: "pay-7790" amount_cents: 990 currency: "GBP"' | enc; printf '\x4a\x07\x72\x65\x66\x75\x6e\x64\x73'; } > "$H/dlq/pay-7790.bin"
# What the checks compare with.
protoc --decode_raw < "$H/dlq/pay-7790.bin" > /opt/dojo/state/raw-7790.txt
protoc -I . --decode shop.payments.v1.Payment shop/payments/v1/payments.proto < "$H/dlq/pay-7781.bin" > /opt/dojo/state/decoded-7781.txt
chown -R learner:learner "$H"
