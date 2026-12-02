#!/usr/bin/env bash
# Scenarios for the buf terminal steps of tracks/rpc/03-schema-evolution. Each builds ~/catalog, a Git repository with a
# buf v2 workspace (buf.yaml, proto/shop/catalog/v1/catalog.proto), on a feature branch.
#   buf.sh lint       main has nothing yet; branch add-catalog adds the first schema, with lint errors
#   buf.sh breaking   main has the released v1; branch price-currency deletes and retypes fields without care
#   buf.sh boss       main has v1.4 (used by the mobile app); branch checkout-v2 is a pull request that fails CI
set -euo pipefail
H=/home/learner
R="$H/catalog"
P="$R/proto/shop/catalog/v1"
mkdir -p "$P" /opt/dojo/state
cd "$R"
git init -q
commit() { git add -A && GIT_AUTHOR_DATE="2026-11-${2:-20}T10:00:00Z" GIT_COMMITTER_DATE="2026-11-${2:-20}T10:00:00Z" git commit -q -m "$1"; }

buf_yaml() {
cat > "$R/buf.yaml" <<EOF
# buf v2 workspace: one module, the protos under proto/.
version: v2
modules:
  - path: proto
lint:
  use:
    - STANDARD
breaking:
  use:
    - $1
EOF
}

case "${1:-lint}" in
lint)
  buf_yaml FILE
  printf '# Catalog API\n\nProtobuf contracts of the catalog service. CI runs buf lint and buf breaking.\n' > README.md
  commit "Add buf workspace" 18
  git checkout -q -b add-catalog
  cat > "$P/catalog.proto" <<'EOF'
syntax = "proto3";

package shop.catalog.v1;

option csharp_namespace = "Shop.Catalog.V1";

// The product catalogue.
service Catalog {
  // One product by SKU.
  rpc GetProduct(GetProductRequest) returns (GetProductResponse);
}

enum Availability {
  IN_STOCK = 0;
  OUT_OF_STOCK = 1;
  DISCONTINUED = 2;
}

message Product {
  string sku = 1;
  string productName = 2;
  int64 price_cents = 3;
  Availability availability = 4;
}

message GetProductRequest {
  string sku = 1;
}

message GetProductResponse {
  Product product = 1;
}
EOF
  commit "Add the catalog API" 21
  ;;
breaking)
  buf_yaml WIRE_JSON
  cat > "$P/catalog.proto" <<'EOF'
syntax = "proto3";

package shop.catalog.v1;

option csharp_namespace = "Shop.Catalog.V1";

// The product catalogue.
service CatalogService {
  // One product by SKU.
  rpc GetProduct(GetProductRequest) returns (GetProductResponse);
}

message Product {
  string sku = 1;
  string name = 2;
  int64 price_cents = 3;
  int32 stock = 4;
  bool gift_wrap = 5;
}

message GetProductRequest {
  string sku = 1;
}

message GetProductResponse {
  Product product = 1;
}
EOF
  commit "Catalog API v1" 18
  git tag v1.0.0
  git checkout -q -b price-currency
  sed -i 's/  int64 price_cents = 3;/  string price = 3; \/\/ "129.00 EUR"/; /bool gift_wrap = 5;/d' "$P/catalog.proto"
  commit "Prices with a currency; drop gift wrap" 24
  ;;
boss)
  buf_yaml WIRE_JSON
  cat > "$P/catalog.proto" <<'EOF'
syntax = "proto3";

package shop.catalog.v1;

option csharp_namespace = "Shop.Catalog.V1";

// The product catalogue.
service CatalogService {
  // One product by SKU.
  rpc GetProduct(GetProductRequest) returns (GetProductResponse);
  // Products in a category, a page at a time.
  rpc ListProducts(ListProductsRequest) returns (ListProductsResponse);
}

enum Availability {
  AVAILABILITY_UNSPECIFIED = 0;
  AVAILABILITY_IN_STOCK = 1;
  AVAILABILITY_OUT_OF_STOCK = 2;
}

message Product {
  reserved 6;
  reserved "weight_grams";
  string sku = 1;
  string name = 2;
  int64 price_cents = 3;
  Availability availability = 4;
  repeated string tags = 5;
  string category_id = 7;
}

message GetProductRequest {
  string sku = 1;
}

message GetProductResponse {
  Product product = 1;
}

message ListProductsRequest {
  string category_id = 1;
  int32 page_size = 2;
  string page_token = 3;
}

message ListProductsResponse {
  repeated Product products = 1;
  string next_page_token = 2;
}
EOF
  commit "Catalog API v1.4" 12
  git tag v1.4.0
  git checkout -q -b checkout-v2
  # The pull request: tidy-ups that look harmless, and one new feature.
  sed -i 's/  int64 price_cents = 3;/  int64 price_cents = 3;\n  string currency = 6;/' "$P/catalog.proto"
  sed -i 's/  repeated string tags = 5;/  repeated string labels = 5;/' "$P/catalog.proto"
  sed -i 's/  AVAILABILITY_OUT_OF_STOCK = 2;/  AVAILABILITY_SOLD_OUT = 2;/' "$P/catalog.proto"
  sed -i 's/  int32 page_size = 2;/  int64 page_size = 2;/' "$P/catalog.proto"
  commit "Checkout v2: currency, labels, clearer names" 27
  ;;
esac
git checkout -q -- . 2>/dev/null || true
sha256sum "$R/buf.yaml" | cut -d' ' -f1 > /opt/dojo/state/buf-yaml.sha
chown -R learner:learner "$H"
